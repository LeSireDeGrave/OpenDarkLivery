// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using Avalonia.Media.Imaging;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Services;

internal static class WorkshopGameLogos
{
    private const int MaxBytes = 8 * 1024 * 1024;
    private const int MaxEdge = 4096;
    private static readonly System.Collections.Generic.Dictionary<(string,bool),(string Path,long Stamp,byte[] Png)> Cache = new();

    internal static string PathFor(string game, bool light)
    {
        if (game is not ("lmu" or "ams2" or "acevo" or "acr" or "ac" or "iracing" or "pmr"))
            throw new ArgumentException("Jeu inconnu.", nameof(game));
        return Path.Combine(CandidatePaths.DataDirectory, "game-logos", game + (light ? "-light.png" : "-dark.png"));
    }

    internal static Bitmap? Load(string game, bool light)
    {
        try
        {
            var path=PathFor(game,light);
            var stamp=File.GetLastWriteTimeUtc(path).Ticks;
            lock(Cache)
                if(Cache.TryGetValue((game,light),out var cached) && cached.Path==path && cached.Stamp==stamp)
                    return new Bitmap(new MemoryStream(cached.Png,false));
            using var file = OpenBounded(path);
            using var pixels = ReadPng(file);
            var bounds = VisibleBounds(pixels);
            using var cropped = new SKBitmap();
            if (!pixels.ExtractSubset(cropped, bounds)) return null;
            var scale=Math.Min(1,Math.Min(612d/bounds.Width,168d/bounds.Height));
            var info=new SKImageInfo(Math.Max(1,(int)Math.Round(bounds.Width*scale)),Math.Max(1,(int)Math.Round(bounds.Height*scale)));
            using var small=cropped.Resize(info,new SKSamplingOptions(SKFilterMode.Linear));
            using var png=small.Encode(SKEncodedImageFormat.Png,100);
            var bytes=png.ToArray();
            lock(Cache) Cache[(game,light)]=(path,stamp,bytes);
            return new Bitmap(new MemoryStream(bytes,false));
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException
            or ArgumentException or InvalidOperationException or NotSupportedException)
        { return null; }
    }

    internal static void Associate(string game, bool light, string source)
    {
        using var file = OpenBounded(source);
        var target = PathFor(game, light);
        using (var pixels = ReadPng(file)) VisibleBounds(pixels);
        if (string.Equals(Path.GetFullPath(source), target, StringComparison.OrdinalIgnoreCase)) return;
        file.Position = 0;
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var staged = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var output = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                file.CopyTo(output);
            File.Move(staged, target, overwrite: true);
        }
        finally { File.Delete(staged); }
    }

    private static FileStream OpenBounded(string path)
    {
        var stream = File.OpenRead(path);
        if (stream.Length is > 0 and <= MaxBytes) return stream;
        stream.Dispose();
        throw new InvalidDataException("Choisissez un PNG transparent de 8 Mio maximum.");
    }

    private static SKBitmap ReadPng(Stream stream)
    {
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        using var data = SKData.CreateCopy(memory.GetBuffer().AsSpan(0, (int)memory.Length));
        using var codec = SKCodec.Create(data);
        if (codec == null || codec.EncodedFormat != SKEncodedImageFormat.Png || codec.FrameCount > 1
            || codec.Info.Width is < 1 or > MaxEdge || codec.Info.Height is < 1 or > MaxEdge)
            throw new InvalidDataException("Choisissez un PNG fixe de 4 096 px maximum par côté.");
        if (codec.Info.AlphaType == SKAlphaType.Opaque)
            throw new InvalidDataException("Le PNG doit contenir un logo visible sur un fond transparent.");
        var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        var pixels = new SKBitmap(info);
        if (codec.GetPixels(info, pixels.GetPixels()) == SKCodecResult.Success) return pixels;
        pixels.Dispose();
        throw new InvalidDataException("Le PNG est illisible.");
    }

    private static SKRectI VisibleBounds(SKBitmap pixels)
    {
        var rgba = pixels.GetPixelSpan();
        var left = pixels.Width;
        var top = pixels.Height;
        var right = 0;
        var bottom = 0;
        var hasBackground = false;
        for (var y = 0; y < pixels.Height; y++)
        {
            var offset = y * pixels.RowBytes + 3;
            var first = 0;
            while (first < pixels.Width && rgba[offset + first * 4] == 0) first++;
            if (first == pixels.Width)
            {
                hasBackground = true;
                continue;
            }
            var last = pixels.Width - 1;
            while (rgba[offset + last * 4] == 0) last--;
            hasBackground |= first > 0 || last < pixels.Width - 1;
            for (var x = first + 1; !hasBackground && x < last; x++)
                hasBackground = rgba[offset + x * 4] == 0;
            left = Math.Min(left, first);
            right = Math.Max(right, last + 1);
            top = Math.Min(top, y);
            bottom = y + 1;
        }
        if (!hasBackground || left >= right)
            throw new InvalidDataException("Le PNG doit contenir un logo visible sur un fond transparent.");
        return new SKRectI(left, top, right, bottom);
    }
}
