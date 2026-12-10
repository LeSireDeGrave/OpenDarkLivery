// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using System.Threading;
using OpenDarkLivery.Candidate.Core;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record DenseTarget(string Game, string Vehicle, string GuideHash, int Width, int Height, int CellSize = 8)
{
    internal static DenseTarget For(LiveryProject project) =>
        new(project.Game, project.Vehicle, project.GuideHash, project.Width, project.Height);

    internal int Columns => (Width + CellSize - 1) / CellSize;
    internal int Rows => (Height + CellSize - 1) / CellSize;
    internal int HorizontalBits => BitOperations.Log2((uint)Math.Max(1, Columns - 1)) + 1;
    internal int VerticalBits => BitOperations.Log2((uint)Math.Max(1, Rows - 1)) + 1;
    internal int Pairs => (HorizontalBits + VerticalBits + 2) / 3;
    internal Vector2 Uv(int id) => new(
        (id % Columns * CellSize + Math.Min(CellSize, Width - id % Columns * CellSize) * .5f) / Width,
        (id / Columns * CellSize + Math.Min(CellSize, Height - id / Columns * CellSize) * .5f) / Height);
}

internal sealed record DenseObservation(Vector2 Pixel, float Confidence);
internal sealed record DenseCapture(string Name, string AnchorPath, int Width, int Height,
    IReadOnlyDictionary<int, DenseObservation> Samples, int Ambiguous, double Sharpness, bool Holdout, bool CloseUp = false);

internal static class AutoMeshDensePattern
{
    private readonly record struct Component(Vector2 Center, float Weight, int Count, float Radius);
    internal const string ColorName = "customskin.tga";
    internal const string RegionName = "customskin_region.tga";
    internal static readonly string[] GameFiles = [ColorName, RegionName];
    internal static readonly string[] ImageExtensions = [".png", ".jpg", ".jpeg", ".bmp", ".webp"];

    internal static IEnumerable<string> Frames(DenseTarget target)
    {
        yield return "ancre";
        yield return "clair";
        yield return "sombre";
        for (var pair = 1; pair <= target.Pairs; pair++)
        {
            yield return $"code-{pair:00}-plus";
            yield return $"code-{pair:00}-moins";
        }
    }

    internal static string Export(string parent, DenseTarget target, CancellationToken token)
    {
        if (target.Width is < 1 or > 4096 || target.Height is < 1 or > 4096 || target.CellSize <= 0)
            throw new InvalidDataException("Le template LMU doit respecter les dimensions TGA du jeu.");
        var root = Path.Combine(parent, LiveryDelivery.NewLiveryName("Mire-UV-AutoMesh-003"));
        Directory.CreateDirectory(root);
        var rgba = new byte[checked(target.Width * target.Height * 4)];
        WriteTga(Path.Combine(root, RegionName), target.Width, target.Height, rgba, alpha: false, token);
        foreach (var frame in Frames(target))
        {
            token.ThrowIfCancellationRequested();
            ParallelFill(target, frame, rgba, token);
            var directory = Directory.CreateDirectory(Path.Combine(root, frame));
            WriteTga(Path.Combine(directory.FullName, ColorName), target.Width, target.Height, rgba, alpha: true, token);
        }
        File.WriteAllText(Path.Combine(root, "mire.json"),
            JsonSerializer.Serialize(new { Version = 1, Target = target, Frames = Frames(target).ToArray() }));
        File.WriteAllText(Path.Combine(root, "CAPTURE.txt"),
            "AutoMesh-003 · une série par position de caméra\r\n" +
            "Installer le TGA de régions commun avec le TGA de couleur du dossier ancre. Dans le showroom, utiliser Reload.\r\n" +
            "Pour chaque orientation, garder caméra, éclairage, résolution et cadrage fixes pendant toute la série.\r\n" +
            "Enregistrer un PNG par mire avec le nom de son dossier, dans un même dossier par pose.\r\n" +
            "Changer uniquement le TGA de couleur entre les images. Conserver quelques poses indépendantes pour le contrôle.\r\n" +
            string.Join("\r\n", Frames(target)));
        return root;
    }

    // Stream the LMU uncompressed, top-origin BGRA paint and BGR regions.
    private static void WriteTga(string path, int width, int height, byte[] rgba, bool alpha, CancellationToken token)
    {
        using var output = new BinaryWriter(new FileStream(path, FileMode.CreateNew));
        output.Write(new byte[] { 0, 0, 2, 0, 0, 0, 0, 0, 0, 0, 0, 0 });
        output.Write((ushort)width);
        output.Write((ushort)height);
        var channels = alpha ? 4 : 3;
        output.Write((byte)(channels * 8));
        output.Write((byte)(alpha ? 0x28 : 0x20));
        var row = new byte[width * channels];
        for (var y = 0; y < height; y++)
        {
            token.ThrowIfCancellationRequested();
            for (var x = 0; x < width; x++)
            {
                var at = (y * width + x) * 4;
                var to = x * channels;
                row[to] = rgba[at + 2];
                row[to + 1] = rgba[at + 1];
                row[to + 2] = rgba[at];
                if (alpha) row[to + 3] = 255;
            }
            output.Write(row);
        }
    }

    private static void ParallelFill(DenseTarget target, string frame, byte[] rgba, CancellationToken token)
    {
        var pair = frame.StartsWith("code-", StringComparison.Ordinal) ? int.Parse(frame.AsSpan(5, 2)) - 1 : -1;
        var inverse = frame.EndsWith("-moins", StringComparison.Ordinal);
        System.Threading.Tasks.Parallel.For(0, target.Height, new() { CancellationToken = token }, y =>
        {
            for (var x = 0; x < target.Width; x++)
            {
                var at = (y * target.Width + x) * 4;
                if (pair < 0)
                {
                    var value = frame == "ancre" ? Anchor(x, y) : frame == "clair" ? (byte)235 : (byte)18;
                    rgba[at] = rgba[at + 1] = rgba[at + 2] = value;
                    continue;
                }
                for (var channel = 0; channel < 3; channel++)
                {
                    var bit = pair * 3 + channel;
                    var u = bit < target.HorizontalBits;
                    var axisBit = u ? bit : bit - target.HorizontalBits;
                    var coordinate = u ? x / target.CellSize : y / target.CellSize;
                    var gray = coordinate ^ coordinate >> 1;
                    rgba[at + channel] = ((gray & 1 << axisBit) != 0) != inverse ? (byte)235 : (byte)18;
                }
            }
        });
    }

    internal static byte Anchor(int x, int y)
    {
        // Asymmetric, aperiodic bands at several scales for feature matching and focus assessment.
        return (byte)(22 + 105 * (Hash(x / 32, y / 32) & 1)
            + 66 * (Hash(x / 12, y / 12) >> 3 & 1) + 39 * (Hash(x / 5, y / 5) >> 8 & 1));
        static uint Hash(int x, int y)
        {
            var value = unchecked((uint)x * 0x9E3779B9u ^ (uint)y * 0x85EBCA77u ^ 0x1234ABCDu);
            value = (value ^ value >> 16) * 0x7FEB352Du;
            return (value ^ value >> 15) * 0x846CA68Bu;
        }
    }

    internal static DenseCapture Read(string directory, DenseTarget target, bool holdout, CancellationToken token)
    {
        var files = Directory.EnumerateFiles(directory)
            .Where(file => ImageExtensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
            .ToLookup(file => Path.GetFileNameWithoutExtension(file), StringComparer.OrdinalIgnoreCase);
        string FileFor(string key)
        {
            var matches = files[key].ToArray();
            if (matches.Length != 1) throw new InvalidDataException($"Image {key} absente ou en double dans {Path.GetFileName(directory)}.");
            return matches[0];
        }
        var anchorPath = FileFor("ancre");
        using var anchor = ReadBitmap(anchorPath);
        var width = anchor.Width;
        var height = anchor.Height;
        using var bright = Open("clair");
        using var dark = Open("sombre");
        var whites = bright.GetPixelSpan();
        var blacks = dark.GetPixelSpan();
        var texture = anchor.GetPixelSpan();
        var count = checked(width * height);
        var codes = new int[count];
        var confidence = new byte[count];
        for (var i = 0; i < count; i++)
        {
            var at = i * 4;
            var span = (int)whites[at] - blacks[at];
            for (var c = 1; c < 3; c++) span = Math.Min(span, (int)whites[at + c] - blacks[at + c]);
            if (span >= 26) confidence[i] = 255;
        }
        for (var pair = 0; pair < target.Pairs; pair++)
        {
            token.ThrowIfCancellationRequested();
            using var plus = Open($"code-{pair + 1:00}-plus");
            using var minus = Open($"code-{pair + 1:00}-moins");
            var positive = plus.GetPixelSpan();
            var negative = minus.GetPixelSpan();
            for (var i = 0; i < count; i++)
            {
                if (confidence[i] == 0) continue;
                for (var c = 0; c < 3 && pair * 3 + c < target.HorizontalBits + target.VerticalBits; c++)
                {
                    var at = i * 4 + c;
                    var lo = blacks[at];
                    var hi = whites[at];
                    var a = positive[at];
                    var b = negative[at];
                    var delta = a - b;
                    var span = hi - lo;
                    if (Math.Abs(delta) < Math.Max(12, span * .32) || Math.Abs(a + b - hi - lo) > Math.Max(24, span * .55))
                    {
                        confidence[i] = 0;
                        break;
                    }
                    confidence[i] = (byte)Math.Min(confidence[i], Math.Abs(delta) * 255 / span);
                    if (delta > 0) codes[i] |= 1 << (pair * 3 + c);
                }
            }
        }
        var mask = (1 << target.HorizontalBits) - 1;
        double focus = 0;
        var focusCount = 0;
        for (var i = 0; i < count; i++)
        {
            if (confidence[i] == 0) { codes[i] = -1; continue; }
            var u = Binary(codes[i] & mask);
            var v = Binary(codes[i] >> target.HorizontalBits);
            codes[i] = u < target.Columns && v < target.Rows ? v * target.Columns + u : -1;
            if (codes[i] < 0 || i % width == 0 || i % width == width - 1 || i < width || i >= count - width) continue;
            var laplacian = 4 * Luminance(texture, i) - Luminance(texture, i - 1) - Luminance(texture, i + 1)
                - Luminance(texture, i - width) - Luminance(texture, i + width);
            focus += laplacian * laplacian;
            focusCount++;
        }
        var components = new Dictionary<int, Component>();
        var ambiguous = new HashSet<int>();
        var queue = new List<int>();
        for (var i = 0; i < count; i++)
        {
            if (i % width == 0) token.ThrowIfCancellationRequested();
            var id = codes[i];
            if (id < 0) continue;
            queue.Clear();
            Visit(i);
            double x = 0, y = 0, weight = 0;
            int left = width, right = 0, top = height, bottom = 0;
            for (var q = 0; q < queue.Count; q++)
            {
                var j = queue[q];
                var column = j % width;
                var line = j / width;
                var quality = confidence[j];
                left = Math.Min(left, column);
                right = Math.Max(right, column);
                top = Math.Min(top, line);
                bottom = Math.Max(bottom, line);
                x += (column + .5) * quality;
                y += (line + .5) * quality;
                weight += quality;
                if (column > 0) Visit(j - 1);
                if (column + 1 < width) Visit(j + 1);
                if (line > 0)
                {
                    if (column > 0) Visit(j - width - 1);
                    Visit(j - width);
                    if (column + 1 < width) Visit(j - width + 1);
                }
                if (line + 1 < height)
                {
                    if (column > 0) Visit(j + width - 1);
                    Visit(j + width);
                    if (column + 1 < width) Visit(j + width + 1);
                }
            }
            // A single resolved pixel can contribute across views. Ignore isolated low-confidence components.
            if (queue.Count == 1 && weight < 135) continue;
            var sample = new Component(new((float)(x / weight), (float)(y / weight)), (float)weight, queue.Count,
                .5f * new Vector2(right - left + 1, bottom - top + 1).Length());
            if (!components.TryAdd(id, sample))
            {
                var previous = components[id];
                var gap = Vector2.Distance(previous.Center, sample.Center);
                if (gap <= previous.Radius + sample.Radius + 1.15f)
                {
                    var total = previous.Weight + sample.Weight;
                    var center = (previous.Weight * previous.Center + sample.Weight * sample.Center) / total;
                    components[id] = new(center, total, previous.Count + sample.Count,
                        Math.Max(previous.Radius + Vector2.Distance(previous.Center, center),
                            sample.Radius + Vector2.Distance(sample.Center, center)));
                }
                else ambiguous.Add(id);
            }

            void Visit(int index)
            {
                if (codes[index] != id) return;
                codes[index] = -1;
                queue.Add(index);
            }
        }
        var observations = components.ToDictionary(p => p.Key, p => ambiguous.Contains(p.Key) ? new DenseObservation(default, 0)
            : new DenseObservation(p.Value.Center, p.Value.Weight / (255 * p.Value.Count)));
        return new(Path.GetFileName(Path.TrimEndingDirectorySeparator(directory)), anchorPath, width, height,
            observations, ambiguous.Count, focusCount == 0 ? 0 : focus / focusCount, holdout);

        SKBitmap Open(string key)
        {
            var bitmap = ReadBitmap(FileFor(key));
            if (bitmap.Width == width && bitmap.Height == height) return bitmap;
            bitmap.Dispose();
            throw new InvalidDataException($"La résolution a changé dans la pose {Path.GetFileName(directory)}.");
        }
    }

    private static int Binary(int gray)
    {
        var value = gray;
        while ((gray >>= 1) != 0) value ^= gray;
        return value;
    }

    internal static SKBitmap ReadBitmap(string path)
    {
        using var input = File.OpenRead(path);
        using var codec = SKCodec.Create(input) ?? throw new InvalidDataException($"Image illisible : {path}");
        RasterMemoryBudget.Ensure(4L * codec.Info.Width * codec.Info.Height);
        var bitmap = new SKBitmap(new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Opaque));
        if (codec.GetPixels(bitmap.Info, bitmap.GetPixels()) == SKCodecResult.Success) return bitmap;
        bitmap.Dispose();
        throw new InvalidDataException($"Image incomplète : {path}");
    }

    private static int Luminance(Span<byte> rgba, int pixel)
    {
        var at = pixel * 4;
        return (54 * rgba[at] + 183 * rgba[at + 1] + 19 * rgba[at + 2]) >> 8;
    }
}
