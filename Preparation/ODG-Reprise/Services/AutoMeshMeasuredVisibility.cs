// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal sealed class AutoMeshMeasuredVisibility(DenseFrame frame, IDisposable memory) : IDisposable
{
    private const int PixelStep = 3;
    private sealed record View(DenseCamera Camera, Vector3 Center, int Width, int Height, float[] Depth, bool[] VerifiedSamples);
    private readonly List<View> _views = [];
    internal int Views => _views.Count;

    internal static AutoMeshMeasuredVisibility Raster(DenseFit fit, IReadOnlyList<DenseCapture> captures,
        IReadOnlyDictionary<string, DenseCamera> cameras, CancellationToken token, AutoMeshPart? extraPaint = null,
        bool protectFullPaint = false, IEnumerable<AutoMeshPart>? additionalPaint = null)
    {
        var usable = captures.Where(c => !c.Holdout && c.Samples.Count > c.Ambiguous && cameras.ContainsKey(c.Name))
            .Select(c => (Capture: c, Camera: cameras[c.Name], Width: (c.Width + PixelStep - 1) / PixelStep,
                Height: (c.Height + PixelStep - 1) / PixelStep)).ToArray();
        var result = new AutoMeshMeasuredVisibility(fit.Frame,
            RasterMemoryBudget.Reserve(usable.Sum(x => 6L * x.Width * x.Height)));
        try
        {
            var faces = AutoMeshSurfaceIndex.Faces(fit.Surface)
                .Concat(extraPaint == null ? [] : AutoMeshSurfaceIndex.Faces(extraPaint))
                .Concat(additionalPaint?.SelectMany(AutoMeshSurfaceIndex.Faces) ?? []).ToArray();
            foreach (var (capture, camera, width, height) in usable)
            {
                token.ThrowIfCancellationRequested();
                if ((capture.Width, capture.Height) != (camera.Width, camera.Height)) continue;
                var support = new bool[checked(width * height)];
                var verified = new bool[support.Length];
                foreach (var (id, sample) in capture.Samples)
                {
                    if (sample.Confidence <= 0) continue;
                    var x = (int)(sample.Pixel.X / PixelStep);
                    var y = (int)(sample.Pixel.Y / PixelStep);
                    for (var v = Math.Max(0, y - 1); v <= Math.Min(height - 1, y + 1); v++)
                    for (var u = Math.Max(0, x - 1); u <= Math.Min(width - 1, x + 1); u++)
                        support[v * width + u] = true;
                    if ((uint)x < width && (uint)y < height && (uint)id < fit.Points.Length && fit.Points[id] is { } known
                        && camera.Project(fit.Frame.Source(known.Position)) is { } projected
                        && Vector2.DistanceSquared(projected, sample.Pixel) <= 3.24f)
                        verified[y * width + x] = true;
                }
                var depth = new float[support.Length];
                var center = fit.Frame.Convert(camera.Center);
                foreach (var t in faces)
                {
                    if ((!protectFullPaint && Vector3.Dot(t.Normal, center - t.Center) <= 0)
                        || Project(fit.Frame, camera, t.A) is not { } a || Project(fit.Frame, camera, t.B) is not { } b
                        || Project(fit.Frame, camera, t.C) is not { } c) continue;
                    AutoMeshDenseQualification.Raster(a.Pixel, b.Pixel, c.Pixel, width, height, (x, y, u, v, w) =>
                    {
                        var i = y * width + x;
                        if (protectFullPaint || support[i])
                            depth[i] = Math.Max(depth[i], a.Inverse * u + b.Inverse * v + c.Inverse * w);
                    });
                }
                result._views.Add(new(camera, center, width, height, depth, verified));
            }
            return result;
        }
        catch
        {
            result.Dispose();
            throw;
        }
    }

    internal bool Conflicts(Vector3 point, Vector3 normal, float spacing, bool protectPaint = false)
    {
        Vector3? first = null;
        foreach (var view in _views)
        {
            var look = Vector3.Normalize(view.Center - point);
            if (Vector3.Dot(look, normal) < .20f || first is { } previous && Vector3.Dot(previous, look) > .9848f
                || Project(frame, view.Camera, point) is not { } p)
                continue;
            var x = (int)MathF.Floor(p.Pixel.X);
            var y = (int)MathF.Floor(p.Pixel.Y);
            if ((uint)x >= view.Width || (uint)y >= view.Height) continue;
            var index = y * view.Width + x;
            var depth = view.Depth[index];
            if (depth <= 0) continue;
            var gap = (1 / depth - 1 / p.Inverse) * frame.Scale;
            if (gap < (protectPaint ? .12f : .2f) * spacing) continue;
            if (protectPaint && view.VerifiedSamples[index] && Vector3.Dot(look, normal) > .43f) return true;
            if (gap > Math.Max(.15f, 7 * spacing)) continue;
            // A close duplicate with strong incidence already contradicts a supported UV sample in this view.
            if (protectPaint && gap < 1.3f * spacing && Vector3.Dot(look, normal) > .58f) return true;
            if (first.HasValue) return true;
            first = look;
        }
        return false;
    }

    internal bool OccludesPaint(AutoMeshSurfaceIndex.Face face, float toleranceMetres)
    {
        foreach (var view in _views)
        {
            if (Project(frame, view.Camera, face.A) is not { } a || Project(frame, view.Camera, face.B) is not { } b
                || Project(frame, view.Camera, face.C) is not { } c) continue;
            var conflict = false;
            AutoMeshDenseQualification.Raster(a.Pixel, b.Pixel, c.Pixel, view.Width, view.Height, (x, y, u, v, w) =>
            {
                var paint = view.Depth[y * view.Width + x];
                var candidate = a.Inverse * u + b.Inverse * v + c.Inverse * w;
                if (paint > 0 && (1 / paint - 1 / candidate) * frame.Scale > toleranceMetres)
                    conflict = true;
            });
            if (conflict) return true;
        }
        return false;
    }

    private static (Vector2 Pixel, float Inverse)? Project(DenseFrame frame, DenseCamera camera, Vector3 point)
    {
        var p = Vector3.Transform(frame.Source(point), camera.Rotation) + camera.Translation;
        return p.Z > 1e-6f
            ? (new((float)(camera.Fx * p.X / p.Z + camera.Cx) / PixelStep,
                (float)(camera.Fy * p.Y / p.Z + camera.Cy) / PixelStep), 1 / p.Z)
            : null;
    }

    public void Dispose() => memory.Dispose();
}
