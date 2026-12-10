// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record AutoMeshDepthReport(int Cards, int SupportedVertices, int MovedVertices, int RejectedForContinuity,
    IReadOnlyDictionary<string, double> MissingAreaSquareMetres);
internal sealed record AutoMeshDepthResult(AutoMeshHullResult Hull, bool[] Supported, AutoMeshDepthReport Report);

internal static class AutoMeshDepthFusion
{
    internal sealed record DepthView(DenseCamera Camera, int Width, int Height, float[] Values, Vector3 Center)
    {
        internal float Depth(float x, float y, float jump)
        {
            var u = x * Width / Camera.Width - .5f;
            var v = y * Height / Camera.Height - .5f;
            if (u < 0 || v < 0 || u >= Width - 1 || v >= Height - 1) return 0;
            var left = (int)u;
            var top = (int)v;
            var i = top * Width + left;
            var (a, b, c, d) = (Values[i], Values[i + 1], Values[i + Width], Values[i + Width + 1]);
            var min = Math.Min(Math.Min(a, b), Math.Min(c, d));
            var max = Math.Max(Math.Max(a, b), Math.Max(c, d));
            if (!(min > 0) || !float.IsFinite(max) || max - min > jump) return 0;
            return float.Lerp(float.Lerp(a, b, u - left), float.Lerp(c, d, u - left), v - top);
        }
    }

    internal static AutoMeshDepthResult Fuse(string? folder, DenseFit fit, AutoMeshHullResult hull,
        IReadOnlyList<DenseCapture> captures, IReadOnlyDictionary<string, DenseCamera> cameras, CancellationToken token)
    {
        var spacing = (float)hull.VoxelMetres;
        var mesh = hull.Surface;
        var paths = captures.Where(c => !c.Holdout && cameras.ContainsKey(c.Name) && folder != null)
            .Select(c => (Camera: cameras[c.Name], Path: Path.Combine(folder!, c.Name + ".png.geometric.bin")))
            .Where(item => File.Exists(item.Path)).ToArray();
        using var budget = RasterMemoryBudget.Reserve(paths.Sum(item => new FileInfo(item.Path).Length)
            + 48L * mesh.Points.Length);
        var views = paths.Select(item => Read(item.Path, item.Camera, fit.Frame)).ToArray();
        var original = mesh.Points;
        var moved = (Vector3[])original.Clone();
        var shifts = new float[original.Length];
        var supported = new bool[original.Length];
        if (views.Length >= 2)
        {
            var verified = new AutoMeshSurfaceIndex(AutoMeshSurfaceIndex.Faces(fit.Surface));
            Parallel.For(0, original.Length, new ParallelOptions { CancellationToken = token },
                () => new List<(float Shift, Vector3 Direction)>(views.Length), (i, _, samples) =>
                {
                    var point = original[i];
                    var normal = mesh.Normals[i];
                    if (verified.Nearest(point, spacing * .60f, normal) != null) return samples;
                    samples.Clear();
                    foreach (var view in views)
                        if (Project(view, fit.Frame, point, normal, spacing) is { } sample)
                            samples.Add(sample);
                    if (samples.Count < 2) return samples;
                    samples.Sort((x,y) => x.Shift.CompareTo(y.Shift));
                    var start = 0;
                    var bestStart = 0;
                    var bestCount = 0;
                    for (var end = 0; end < samples.Count; end++)
                    {
                        while (samples[end].Shift - samples[start].Shift > spacing * 1.25f) start++;
                        if (end - start + 1 <= bestCount) continue;
                        var reference = samples[start].Direction;
                        if (!samples.Skip(start + 1).Take(end - start).Any(s => Vector3.Dot(reference, s.Direction) < .9962f)) continue;
                        bestStart = start;
                        bestCount = end - start + 1;
                    }
                    if (bestCount < 2) return samples;
                    var value = samples[bestStart + bestCount / 2].Shift;
                    shifts[i] = Math.Clamp(value, -spacing * 9, spacing * .40f);
                    supported[i] = true;
                    return samples;
                }, _ => { });
        }

        var rejected = 0;
        if (supported.Any(x => x))
        {
            var weighted = new float[original.Length];
            var weights = new float[original.Length];
            // Smooth only in coherent depth neighborhoods and keep the original shell at unsupported edges.
            for (var i = 0; i < mesh.Indices.Length; i += 3)
            {
                var (a, b, c) = (mesh.Indices[i], mesh.Indices[i + 1], mesh.Indices[i + 2]);
                Edge(a,b); Edge(b,c); Edge(c,a);
            }
            for (var i = 0; i < original.Length; i++)
            {
                if (!supported[i] || weights[i] == 0) { supported[i] = false; continue; }
                moved[i] += mesh.Normals[i] * float.Lerp(shifts[i], weighted[i] / weights[i], .56f);
            }
            // Revert a connected set of bad updates until all triangles retain their orientation.
            var updates = new Queue<int>();
            var incidence = new List<int>?[moved.Length];
            for (var i = 0; i < mesh.Indices.Length; i += 3)
            {
                Link(mesh.Indices[i], i); Link(mesh.Indices[i + 1], i); Link(mesh.Indices[i + 2], i);
                updates.Enqueue(i);
            }
            while (updates.TryDequeue(out var i))
            {
                if ((i & 4095) == 0) token.ThrowIfCancellationRequested();
                var (a, b, c) = (mesh.Indices[i], mesh.Indices[i + 1], mesh.Indices[i + 2]);
                if (!supported[a] && !supported[b] && !supported[c]) continue;
                var before = Vector3.Cross(original[b] - original[a], original[c] - original[a]);
                var after = Vector3.Cross(moved[b] - moved[a], moved[c] - moved[a]);
                if (Vector3.Dot(before, after) >= .12f * before.LengthSquared()
                    && Math.Max(Vector3.Distance(moved[a], moved[b]), Math.Max(
                        Vector3.Distance(moved[b], moved[c]), Vector3.Distance(moved[c], moved[a]))) < spacing * 2.4f)
                    continue;
                var vertex = a;
                if (Vector3.DistanceSquared(moved[b], original[b]) > Vector3.DistanceSquared(moved[vertex], original[vertex])) vertex = b;
                if (Vector3.DistanceSquared(moved[c], original[c]) > Vector3.DistanceSquared(moved[vertex], original[vertex])) vertex = c;
                if (!supported[vertex] || moved[vertex] == original[vertex]) continue;
                supported[vertex] = false;
                moved[vertex] = original[vertex];
                rejected++;
                foreach (var face in incidence[vertex]!) updates.Enqueue(face);
            }

            void Link(uint vertex, int face) => (incidence[vertex] ??= []).Add(face);
            void Edge(uint a, uint b)
            {
                if (!supported[a] || !supported[b]) return;
                var w = Math.Max(0, Vector3.Dot(mesh.Normals[a], mesh.Normals[b]));
                if (Math.Abs(shifts[a] - shifts[b]) > spacing * 2) return;
                weighted[a] += w * shifts[b]; weights[a] += w;
                weighted[b] += w * shifts[a]; weights[b] += w;
            }
        }
        var missing = new Dictionary<string, double>();
        var normals = new Vector3[moved.Length];
        for (var i = 0; i < mesh.Indices.Length; i += 3)
        {
            var (a, b, c) = (mesh.Indices[i], mesh.Indices[i + 1], mesh.Indices[i + 2]);
            var cross = Vector3.Cross(moved[b] - moved[a], moved[c] - moved[a]);
            normals[a] += cross; normals[b] += cross; normals[c] += cross;
            if (supported[a] && supported[b] && supported[c]) continue;
            var n = Vector3.Abs(cross);
            var direction = n.Y >= n.X && n.Y >= n.Z ? (cross.Y > 0 ? "dessus" : "dessous ou vue basse")
                : n.Z >= n.X ? (cross.Z > 0 ? "avant" : "arrière") : (cross.X > 0 ? "côté gauche" : "côté droit");
            missing[direction] = missing.GetValueOrDefault(direction) + cross.Length() / 2d;
        }
        var count = supported.Count(x => x);
        var displacement = Enumerable.Range(0, moved.Length).Count(i => moved[i] != original[i]);
        for (var i = 0; i < normals.Length; i++)
            normals[i] = normals[i].LengthSquared() > 0 ? Vector3.Normalize(normals[i]) : mesh.Normals[i];
        var depthHull = displacement == 0 ? hull : hull with { Surface = mesh with { Points = moved, Normals = normals } };
        return new(depthHull, supported, new(views.Length, count, displacement, rejected, missing));
    }

    private static (float Shift, Vector3 Direction)? Project(DepthView view, DenseFrame frame, Vector3 point, Vector3 normal, float spacing)
    {
        var direction = Vector3.Normalize(view.Center - point);
        if (Vector3.Dot(direction, normal) < .49f) return null;
        var camera = view.Camera;
        var p = Vector3.Transform(frame.Source(point), camera.Rotation) + camera.Translation;
        var n = Vector3.Transform((normal.X * frame.Lateral + normal.Y * frame.Up + normal.Z * frame.Front) / frame.Scale, camera.Rotation);
        if (Math.Abs(n.Z * frame.Scale) <= .34f) return null;
        var shift = 0f;
        for (var i = 0; i < 4; i++)
        {
            var trial = p + n * shift;
            if (!(trial.Z > 0)) return null;
            var x = (float)(camera.Fx * trial.X / trial.Z + camera.Cx);
            var y = (float)(camera.Fy * trial.Y / trial.Z + camera.Cy);
            var depth = view.Depth(x, y, spacing * 2 / frame.Scale);
            if (!(depth > 0)) return null;
            var step = (depth - trial.Z) / n.Z;
            if (Math.Abs(step) < spacing * .34f) return (shift + step, direction);
            shift += step;
            if (shift < -9 * spacing || shift > spacing * 1.1f) return null;
        }
        return null;
    }

    internal static DepthView Read(string path, DenseCamera camera, DenseFrame frame)
    {
        using var stream = File.OpenRead(path);
        var width = Field(stream);
        var height = Field(stream);
        var channels = Field(stream);
        if (width <= 0 || height <= 0 || channels != 1
            || Math.Abs((double)width / height - (double)camera.Width / camera.Height) > 2d / height
            || stream.Length - stream.Position != 4L * width * height || (long)width * height > Array.MaxLength)
            throw new InvalidDataException($"Carte de profondeur COLMAP invalide ou incompatible · {Path.GetFileName(path)}");
        var depth = new float[width * height];
        stream.ReadExactly(MemoryMarshal.AsBytes(depth.AsSpan()));
        return new(camera, width, height, depth, frame.Convert(camera.Center));
    }

    private static int Field(Stream stream)
    {
        Span<char> digits = stackalloc char[10];
        var count = 0;
        while (stream.ReadByte() is var b && b != '&')
        {
            if (count == digits.Length || b < '0' || b > '9') throw new InvalidDataException("En-tête de profondeur COLMAP invalide.");
            digits[count++] = (char)b;
        }
        if (!int.TryParse(digits[..count], NumberStyles.None, CultureInfo.InvariantCulture, out var value))
            throw new InvalidDataException("En-tête de profondeur COLMAP invalide.");
        return value;
    }
}
