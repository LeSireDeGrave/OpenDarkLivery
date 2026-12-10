// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;

namespace OpenDarkLivery.Candidate.Services;

internal readonly record struct DenseTriangle(Vector3 A, Vector3 B, Vector3 C, Vector2? Ua, Vector2? Ub, Vector2? Uc, int Material = -1);
internal sealed record DenseBenchmark(string Model, string View, bool Independent, double? SilhouetteIoU, double? PaintedSilhouetteIoU,
    int ObservedUvCells, int UvCellsOnMesh, int VisibleUvCells, double? GraphicRmsPixels, double? MedianAtlasPixels,
    double? MedianDecorationScale, double? MirroredFraction, int AccessiblePaintPixels, int ComplementOccludedUvCells,
    int ComplementOccludedPaintPixels, double? MedianDecorationRotationDegrees = null,
    double? P95DecorationRotationDegrees = null, int DecorationTransformSamples = 0);

internal sealed partial class StudioModel
{
    internal int QualificationPaintMaterial(int uvSet)
    {
        if (PreferredBodyMaterial() is { } body && HasUsableAtlas(uvSet, body)) return body;
        return _triangles.Where(triangle => HasMap(triangle.A) && HasMap(triangle.B) && HasMap(triangle.C))
            .GroupBy(triangle => triangle.Material).OrderByDescending(group => group.Count())
            .Select(group => group.Key).FirstOrDefault();

        bool HasMap(ModelCorner corner) => uvSet < corner.Maps.Length && corner.Maps[uvSet] > 0;
    }

    internal IEnumerable<DenseTriangle> GeometryForQualification(int uvSet, int? material, float wheelCenter)
    {
        var axle = new Vector3(0, wheelCenter, 0);
        foreach (var face in _triangles)
        {
            yield return new(_positions[face.A.Position] - axle, _positions[face.B.Position] - axle, _positions[face.C.Position] - axle,
                Uv(face, face.A), Uv(face, face.B), Uv(face, face.C), face.Material);
        }
        Vector2? Uv(ModelTriangle face, ModelCorner corner) =>
            (material == null || face.Material == material) && uvSet < corner.Maps.Length && corner.Maps[uvSet] > 0
                ? _uvs[corner.Maps[uvSet]] : null;
    }
}

internal static class AutoMeshDenseQualification
{
    private readonly record struct Pixel(float InverseDepth, Vector2 Uv, bool HasUv);
    private readonly record struct Projection(Vector2 Pixel, float InverseDepth);

    internal static DenseBenchmark[] Compare(string model, DenseTriangle[] triangles, DenseFit fit,
        IReadOnlyList<DenseCapture> captures, IReadOnlyDictionary<string, DenseCamera> cameras, CancellationToken token)
    {
        var target = fit.Report.Target;
        var (atlas, overlaps) = SampleAtlas(target, triangles, token);
        return captures.Where(c => cameras.ContainsKey(c.Name))
            .Select(c => Evaluate(c, cameras[c.Name])).ToArray();

        DenseBenchmark Evaluate(DenseCapture capture, DenseCamera camera)
        {
            var pixels = new Pixel[checked(capture.Width * capture.Height)];
            var paintDepth = new float[pixels.Length];
            foreach (var t in triangles)
            {
                token.ThrowIfCancellationRequested();
                if (Project(t.A) is not { } a || Project(t.B) is not { } b || Project(t.C) is not { } c) continue;
                Raster(a.Pixel, b.Pixel, c.Pixel, capture.Width, capture.Height, (x, y, u, v, w) =>
                {
                    var i = y * capture.Width + x;
                    var depth = u * a.InverseDepth + v * b.InverseDepth + w * c.InverseDepth;
                    if (t.Ua.HasValue && t.Ub.HasValue && t.Uc.HasValue)
                        paintDepth[i] = Math.Max(paintDepth[i], depth);
                    if (depth <= pixels[i].InverseDepth) return;
                    pixels[i] = t.Ua is { } sa && t.Ub is { } sb && t.Uc is { } sc
                        ? new(depth, (u * a.InverseDepth * sa + v * b.InverseDepth * sb + w * c.InverseDepth * sc) / depth, true)
                        : new(depth, default, false);
                });
            }
            var silhouette = Silhouette("silhouette.png", false);
            var paintedSilhouette = Silhouette("surface-peinte.png", true);
            var observedUv = new Dictionary<int, Vector2>();
            var errors = new List<double>();
            double square = 0;
            var visits = 0;
            var covered = 0;
            var occludedCells = 0;
            foreach (var (id, sample) in capture.Samples)
            {
                if (sample.Confidence <= 0) continue;
                var pixel = pixels[(int)sample.Pixel.Y * capture.Width + (int)sample.Pixel.X];
                if (pixel.HasUv)
                {
                    observedUv[id] = pixel.Uv;
                    errors.Add(Vector2.Distance(pixel.Uv * new Vector2(target.Width, target.Height),
                        target.Uv(id) * new Vector2(target.Width, target.Height)));
                }
                if (overlaps[id] || atlas[id] is not { } modelPoint) continue;
                covered++;
                if (Project(modelPoint) is not { } mapped || mapped.Pixel.X < 0 || mapped.Pixel.Y < 0
                    || mapped.Pixel.X >= capture.Width || mapped.Pixel.Y >= capture.Height) continue;
                var location = (int)mapped.Pixel.Y * capture.Width + (int)mapped.Pixel.X;
                var visible = pixels[location];
                if (Occluded(location) && paintDepth[location] <= mapped.InverseDepth * 1.005f) occludedCells++;
                if (visible.InverseDepth > mapped.InverseDepth * 1.005f) continue;
                visits++;
                square += Vector2.DistanceSquared(sample.Pixel, mapped.Pixel);
            }
            var scales = new List<double>();
            var rotations = new List<double>();
            var mirrored = 0;
            foreach (var (id, uv) in observedUv)
            {
                if (id % target.Columns + 1 >= target.Columns || !observedUv.TryGetValue(id + 1, out var right)
                    || !observedUv.TryGetValue(id + target.Columns, out var below)) continue;
                var horizontal = (right - uv) * new Vector2(target.Width, target.Height) / target.CellSize;
                var vertical = (below - uv) * new Vector2(target.Width, target.Height) / target.CellSize;
                var det = Cross(horizontal, vertical);
                if (Math.Abs(det) < .001 || horizontal.Length() > 5 || vertical.Length() > 5) continue;
                if (det < 0) mirrored++;
                else rotations.Add(Math.Abs(Math.Atan2(horizontal.Y - vertical.X, horizontal.X + vertical.Y)) * 180 / Math.PI);
                scales.Add(Math.Sqrt(Math.Abs(det)));
            }
            return new(model, capture.Name, capture.Holdout, silhouette, paintedSilhouette, capture.Samples.Count - capture.Ambiguous,
                covered, visits, visits == 0 ? null : Math.Sqrt(square / visits), Median(errors),
                Median(scales), scales.Count == 0 ? null : (double)mirrored / scales.Count,
                pixels.Count(p => p.HasUv), occludedCells, Enumerable.Range(0, pixels.Length).Count(Occluded),
                Median(rotations), rotations.Count == 0 ? null : rotations[(int)Math.Ceiling(.95 * rotations.Count) - 1],
                scales.Count);

            bool Occluded(int i) => paintDepth[i] > 0 && !pixels[i].HasUv
                && (1 / paintDepth[i] - 1 / pixels[i].InverseDepth) * fit.Frame.Scale > .003f;

            double? Silhouette(string file, bool painted)
            {
                var path = Path.Combine(Path.GetDirectoryName(capture.AnchorPath)!, file);
                if (!File.Exists(path)) return null;
                using var mask = AutoMeshDensePattern.ReadBitmap(path);
                if (mask.Width != capture.Width || mask.Height != capture.Height)
                    throw new InvalidDataException($"Le masque {file} de {capture.Name} doit avoir la résolution de l'ancre.");
                var rgba = mask.GetPixelSpan();
                long union = 0, intersection = 0;
                for (var i = 0; i < pixels.Length; i++)
                {
                    var observed = rgba[i * 4] > 127;
                    var projected = painted ? pixels[i].HasUv : pixels[i].InverseDepth > 0;
                    if (observed || projected) union++;
                    if (observed && projected) intersection++;
                }
                return union == 0 ? null : (double)intersection / union;
            }

            Projection? Project(Vector3 point)
            {
                var local = Vector3.Transform(fit.Frame.Source(point), camera.Rotation) + camera.Translation;
                if (!(local.Z > 1e-6f)) return null;
                return new(new((float)(camera.Fx * local.X / local.Z + camera.Cx),
                    (float)(camera.Fy * local.Y / local.Z + camera.Cy)), 1 / local.Z);
            }
        }
    }

    internal static (Vector3?[] Positions, bool[] Ambiguous) SampleAtlas(DenseTarget target,
        IEnumerable<DenseTriangle> triangles, CancellationToken token)
    {
        var atlas = new Vector3?[checked(target.Columns * target.Rows)];
        var overlaps = new bool[atlas.Length];
        var resolution = new Vector2((float)target.Width / target.CellSize, (float)target.Height / target.CellSize);
        foreach (var t in triangles)
        {
            token.ThrowIfCancellationRequested();
            if (t.Ua is not { } a || t.Ub is not { } b || t.Uc is not { } c) continue;
            Raster(a * resolution, b * resolution, c * resolution, target.Columns, target.Rows, (x, y, _, _, _) =>
            {
                var id = y * target.Columns + x;
                if (!Weights(target.Uv(id), a, b, c, out var u, out var v, out var w)) return;
                var p = u * t.A + v * t.B + w * t.C;
                if (atlas[id] is { } known && Vector3.DistanceSquared(known, p) > .000004f) overlaps[id] = true;
                else atlas[id] = p;
            }, boundsOnly: true);
        }
        return (atlas, overlaps);
    }

    private static double? Median(List<double> values)
    {
        if (values.Count == 0) return null;
        values.Sort();
        return values[values.Count / 2];
    }

    internal static void Raster(Vector2 a, Vector2 b, Vector2 c, int width, int height,
        Action<int, int, float, float, float> set, bool boundsOnly = false)
    {
        var left = (int)Math.Clamp(MathF.Floor(MathF.Min(a.X, MathF.Min(b.X, c.X))), 0, width - 1);
        var top = (int)Math.Clamp(MathF.Floor(MathF.Min(a.Y, MathF.Min(b.Y, c.Y))), 0, height - 1);
        var right = (int)Math.Clamp(MathF.Ceiling(MathF.Max(a.X, MathF.Max(b.X, c.X))), 0, width - 1);
        var bottom = (int)Math.Clamp(MathF.Ceiling(MathF.Max(a.Y, MathF.Max(b.Y, c.Y))), 0, height - 1);
        for (var y = top; y <= bottom; y++)
        for (var x = left; x <= right; x++)
        {
            if (boundsOnly) { set(x, y, 0, 0, 0); continue; }
            if (Weights(new(x + .5f, y + .5f), a, b, c, out var u, out var v, out var w)) set(x, y, u, v, w);
        }
    }

    private static bool Weights(Vector2 p, Vector2 a, Vector2 b, Vector2 c, out float u, out float v, out float w)
    {
        var determinant = Cross(b - a, c - a);
        v = Cross(p - a, c - a) / determinant;
        w = Cross(b - a, p - a) / determinant;
        u = 1 - v - w;
        return Math.Abs(determinant) > 1e-20f && Math.Min(u, Math.Min(v, w)) >= -.00003f;
    }
    private static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;
}
