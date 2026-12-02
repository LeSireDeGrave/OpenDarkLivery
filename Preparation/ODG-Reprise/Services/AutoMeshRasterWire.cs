// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Threading;
using OpenDarkLivery.Candidate.Core;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Services;

internal enum AutoMeshWireInk { Automatic, Dark, Light, Alpha }
internal sealed record AutoMeshWireLayer(string Name, int Left, int Top, ImagePixels Pixels)
{
    public override string ToString() => Name;
}
internal sealed record AutoMeshWireSource(int Width, int Height, AutoMeshWireLayer[] Layers)
{
    internal static AutoMeshWireSource Read(string path)
    {
        if (LayeredArtwork.Supports(path))
        {
            var file = LayeredArtwork.Read(path);
            return new(file.Width, file.Height, Flatten(file.Layers, "").ToArray());
        }
        using var stream = File.OpenRead(path);
        using var codec = SKCodec.Create(stream) ?? throw new InvalidDataException("Le filaire PNG est illisible.");
        if (codec.EncodedFormat != SKEncodedImageFormat.Png || codec.FrameCount > 1)
            throw new InvalidDataException("Le filaire doit être un PNG statique, un PSD ou un XCF.");
        var (width,height) = (codec.Info.Width,codec.Info.Height);
        var bytes = RasterMemoryBudget.PixelBytes(width,height);
        using var budget = RasterMemoryBudget.Reserve(bytes * 2,width,height);
        using var srgb = SKColorSpace.CreateSrgb();
        var rgba = new byte[checked((int)bytes)];
        if (codec.GetPixels(new SKImageInfo(width,height,SKColorType.Rgba8888,SKAlphaType.Unpremul,srgb),rgba) != SKCodecResult.Success)
            throw new InvalidDataException("Le filaire PNG est incomplet.");
        return new(width,height,[new(Path.GetFileName(path),0,0,ImagePixels.FromRgba(width,height,rgba))]);

        static IEnumerable<AutoMeshWireLayer> Flatten(IEnumerable<ArtworkLayer> layers, string name)
        {
            foreach (var item in layers)
            {
                if (item.Pixels is { } pixels) yield return new(name + item.Name, item.Left, item.Top, pixels);
                if (item.Children is { } child)
                    foreach (var layer in Flatten(child, name + item.Name + " / ")) yield return layer;
            }
        }
    }
}

internal sealed record AutoMeshWireFace(int[] Boundary, int[] Triangles, int Chart);
internal sealed record AutoMeshRasterWire(int Width, int Height, Vector2[] Vertices, AutoMeshWireFace[] Faces, Vector2[] Junctions,
    int OpenEnds, int RejectedContours, AutoMeshWireInk Ink)
{
    private static readonly (int X, int Y)[] Offset = [(1,0),(1,1),(0,1),(-1,1),(-1,0),(-1,-1),(0,-1),(1,-1)];

    internal static AutoMeshRasterWire Trace(AutoMeshWireSource source, AutoMeshWireLayer layer, AutoMeshWireInk ink,
        float contrast, CancellationToken token)
    {
        if (!(contrast > 0 && contrast <= 1)) throw new InvalidDataException("Le contraste du filaire doit être entre 0 et 100 %.");
        var (w, h) = (checked(source.Width + 2), checked(source.Height + 2));
        using var budget = RasterMemoryBudget.Reserve(checked((long)w * h * 6));
        var mask = new byte[checked(w * h)];
        var rgba = layer.Pixels.Rgba;
        if (ink == AutoMeshWireInk.Automatic)
        {
            var transparent = 0;
            var border = 0L;
            var count = 0;
            for (var y = 0; y < layer.Pixels.Height; y++)
            for (var x = 0; x < layer.Pixels.Width; x++)
            {
                var i = (y * layer.Pixels.Width + x) * 4;
                if (rgba[i + 3] < 32) transparent++;
                if (x != 0 && y != 0 && x != layer.Pixels.Width - 1 && y != layer.Pixels.Height - 1) continue;
                border += Luma(rgba[i], rgba[i + 1], rgba[i + 2]);
                count++;
            }
            ink = transparent > (long)layer.Pixels.Width * layer.Pixels.Height / 4
                ? AutoMeshWireInk.Alpha : border > 127L * count ? AutoMeshWireInk.Dark : AutoMeshWireInk.Light;
        }
        for (var y = Math.Max(0, -layer.Top); y < Math.Min(layer.Pixels.Height, source.Height - layer.Top); y++)
        {
            token.ThrowIfCancellationRequested();
            for (var x = Math.Max(0, -layer.Left); x < Math.Min(layer.Pixels.Width, source.Width - layer.Left); x++)
            {
                var i = (y * layer.Pixels.Width + x) * 4;
                var luma = Luma(rgba[i], rgba[i + 1], rgba[i + 2]);
                var level = ink == AutoMeshWireInk.Alpha ? rgba[i + 3] / 255f
                    : rgba[i + 3] / 255f * (ink == AutoMeshWireInk.Dark ? 1 - luma / 255f : luma / 255f);
                if (level >= contrast) mask[(y + layer.Top + 1) * w + x + layer.Left + 1] = 1;
            }
        }
        var change = new List<int>();
        bool removed;
        do
        {
            removed = false;
            for (var pass = 0; pass <= 1; pass++)
            {
                token.ThrowIfCancellationRequested();
                for (var i = w + 1; i < mask.Length - w - 1; i++)
                {
                    if (mask[i] == 0) continue;
                    var neighbours = Neighbours(i);
                    var degree = BitOperations.PopCount(neighbours);
                    if (degree is < 2 or > 6) continue;
                    var shift = ((neighbours << 1) | (neighbours >> 7)) & 255;
                    if (BitOperations.PopCount(neighbours & ~shift) != 1) continue;
                    var keep = pass == 0 ? (neighbours & 0x45) == 0x45 || (neighbours & 0x15) == 0x15
                        : (neighbours & 0x51) == 0x51 || (neighbours & 0x54) == 0x54;
                    if (!keep) change.Add(i);
                }
                removed |= change.Count != 0;
                foreach (var i in change) mask[i] = 0;
                change.Clear();
            }
        } while (removed);

        var adjacency = new byte[mask.Length];
        var edges = new Queue<int>();
        var junctions = new List<Vector2>();
        var open = 0;
        for (var i = w + 1; i < mask.Length - w - 1; i++)
        {
            if (mask[i] == 0) continue;
            var bits = Neighbours(i);
            for (var d = 1; d < 8; d += 2)
                if ((bits & ((1u << (d - 1)) | (1u << ((d + 1) & 7)))) != 0) bits &= ~(1u << d);
            adjacency[i] = (byte)bits;
            var degree = BitOperations.PopCount(bits);
            if (degree < 2) { edges.Enqueue(i); open++; }
            if (degree > 2) junctions.Add(Position(i));
        }
        while (edges.TryDequeue(out var i))
        {
            var row = (uint)adjacency[i];
            if (BitOperations.PopCount(row) != 1) continue;
            var d = BitOperations.TrailingZeroCount(row);
            var next = Step(i, d);
            adjacency[i] = 0;
            adjacency[next] &= (byte)~(1 << ((d + 4) & 7));
            if (BitOperations.PopCount((uint)adjacency[next]) == 1) edges.Enqueue(next);
        }
        var visited = new byte[mask.Length];
        var vertices = new List<Vector2>();
        var indices = new Dictionary<int, int>();
        var faces = new List<AutoMeshWireFace>();
        var rejected = 0;
        var chart = -1;
        var connected = new HashSet<int>();
        for (var start = w + 1; start < adjacency.Length - w - 1; start++)
        {
            if ((start & 8191) == 0) token.ThrowIfCancellationRequested();
            if (adjacency[start] == 0 || !connected.Add(start)) continue;
            chart++;
            var component = new List<int> { start };
            for (var cursor = 0; cursor < component.Count; cursor++)
            {
                var node = component[cursor];
                for (var d = 0; d < 8; d++)
                    if ((adjacency[node] & (1 << d)) != 0 && connected.Add(Step(node,d))) component.Add(Step(node,d));
            }
            foreach (var a in component)
            for (var edge = 0; edge < 8; edge++)
            {
                if ((adjacency[a] & (1 << edge)) == 0 || (visited[a] & (1 << edge)) != 0) continue;
                var cycle = new List<int>();
                var next = a;
                var direction = edge;
                do
                {
                    visited[next] |= (byte)(1 << direction);
                    cycle.Add(next);
                    next = Step(next, direction);
                    var reverse = (direction + 4) & 7;
                    do { reverse = (reverse + 7) & 7; } while ((adjacency[next] & (1 << reverse)) == 0);
                    direction = reverse;
                } while ((visited[next] & (1 << direction)) == 0);
                if (cycle.Count < 3 || next != a || direction != edge) continue;
                var area = 0f;
                for (var j = 0; j < cycle.Count; j++) area += Cross(Position(cycle[j]), Position(cycle[(j + 1) % cycle.Count]));
                if (area <= 0) continue;
                var simplified = cycle.Where((point,j) => BitOperations.PopCount((uint)adjacency[point]) != 2
                    || Cross(Position(point) - Position(cycle[(j + cycle.Count - 1) % cycle.Count]),
                        Position(cycle[(j + 1) % cycle.Count]) - Position(point)) != 0).ToArray();
                if (simplified.Length < 3 || simplified.Distinct().Count() != simplified.Length) { rejected++; continue; }
                var polygon = simplified.Select(Vertex).ToArray();
                var triangles = Triangulate(polygon, vertices, token);
                if (triangles.Length == 0) { rejected++; continue; }
                faces.Add(new(polygon, triangles, chart));
            }
        }
        if (faces.Count == 0) throw new InvalidDataException("Le calque ne contient aucun contour fermé triangulable. Vérifiez le calque, la polarité et le contraste.");
        return new(source.Width, source.Height, vertices.ToArray(), faces.ToArray(), junctions.ToArray(), open, rejected, ink);

        int Step(int i, int d) => i + Offset[d].Y * w + Offset[d].X;
        uint Neighbours(int i)
        {
            uint result = 0;
            for (var d = 0; d < 8; d++) result |= (uint)mask[Step(i,d)] << d;
            return result;
        }
        Vector2 Position(int id) => new(id % w - .5f, id / w - .5f);
        int Vertex(int pixel)
        {
            if (indices.TryGetValue(pixel, out var index)) return index;
            indices.Add(pixel, index = vertices.Count);
            vertices.Add(Position(pixel));
            return index;
        }
        static int Luma(int r, int g, int b) => (r * 54 + g * 183 + b * 19) >> 8;
    }

    internal string Svg()
    {
        var svg = new StringBuilder(FormattableString.Invariant(
            $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {Width} {Height}\"><g stroke=\"#078da4\" fill=\"none\">"));
        foreach (var f in Faces)
        {
            svg.Append("<polygon points=\"");
            foreach (var i in f.Boundary) svg.Append(FormattableString.Invariant($"{Vertices[i].X},{Vertices[i].Y} "));
            svg.AppendLine("\"/>");
        }
        svg.Append("</g><g fill=\"#bd4a27\">");
        foreach (var p in Junctions) svg.Append(FormattableString.Invariant($"<circle cx=\"{p.X}\" cy=\"{p.Y}\" r=\"1\"/>"));
        return svg.Append("</g></svg>").ToString();
    }

    internal Vector2[] Uvs() => Vertices.Select(v => v / new Vector2(Width, Height)).ToArray();

    private static int[] Triangulate(int[] polygon, IReadOnlyList<Vector2> vertices, CancellationToken token)
    {
        var remaining = polygon.ToList();
        var result = new List<int>((polygon.Length - 2) * 3);
        while (remaining.Count > 3)
        {
            token.ThrowIfCancellationRequested();
            var found = false;
            for (var i = 0; i < remaining.Count; i++)
            {
                var (a,b,c) = (remaining[(i + remaining.Count - 1) % remaining.Count], remaining[i], remaining[(i + 1) % remaining.Count]);
                var p = vertices[a]; var q = vertices[b]; var r = vertices[c];
                if (Cross(q-p,r-p) <= 0 || remaining.Any(v => v != a && v != b && v != c && Inside(vertices[v],p,q,r))) continue;
                result.Add(a); result.Add(b); result.Add(c);
                remaining.RemoveAt(i);
                found = true;
                break;
            }
            if (!found) return [];
        }
        if (Cross(vertices[remaining[1]] - vertices[remaining[0]], vertices[remaining[2]] - vertices[remaining[0]]) <= 0) return [];
        result.AddRange(remaining);
        return result.ToArray();
    }

    internal static bool Inside(Vector2 p, Vector2 a, Vector2 b, Vector2 c) =>
        Cross(b-a,p-a) >= 0 && Cross(c-b,p-b) >= 0 && Cross(a-c,p-c) >= 0;
    internal static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;
}
