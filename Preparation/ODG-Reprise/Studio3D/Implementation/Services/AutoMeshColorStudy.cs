// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal sealed class AutoMeshColorStudy(DenseFrame frame, IDisposable memory) : IDisposable
{
    private sealed record View(DenseCamera Camera, byte[] Colors, float[] Depth, Vector3 Center);
    private readonly List<View> _views = [];
    internal int Views => _views.Count;
    internal const string FileName = "reference-couleur.png";

    internal static AutoMeshColorStudy Read(DenseFit fit, IReadOnlyList<DenseCapture> captures,
        IReadOnlyDictionary<string, DenseCamera> cameras, AutoMeshPart observed, AutoMeshPart hull, CancellationToken token)
    {
        var frames = captures.Where(c => !c.Holdout && cameras.ContainsKey(c.Name))
            .Select(c => (Capture: c, Path: Path.Combine(Path.GetDirectoryName(c.AnchorPath)!, FileName)))
            .Where(x => File.Exists(x.Path)).ToArray();
        var result = new AutoMeshColorStudy(fit.Frame,
            RasterMemoryBudget.Reserve(frames.Sum(x => 8L * x.Capture.Width * x.Capture.Height)));
        try
        {
            foreach (var (capture, path) in frames)
            {
                token.ThrowIfCancellationRequested();
                var camera = cameras[capture.Name];
                using var bitmap = AutoMeshDensePattern.ReadBitmap(path);
                if ((bitmap.Width, bitmap.Height) != (camera.Width, camera.Height)
                    || (bitmap.Width, bitmap.Height) != (capture.Width, capture.Height)) continue;
                var depth = new float[checked(camera.Width * camera.Height)];
                foreach (var mesh in new[] { observed, hull })
                foreach (var face in AutoMeshSurfaceIndex.Faces(mesh))
                {
                    token.ThrowIfCancellationRequested();
                    if (Project(fit.Frame, camera, face.A) is not { } a || Project(fit.Frame, camera, face.B) is not { } b
                        || Project(fit.Frame, camera, face.C) is not { } c) continue;
                    AutoMeshDenseQualification.Raster(a.Pixel, b.Pixel, c.Pixel, camera.Width, camera.Height, (x, y, u, v, w) =>
                    {
                        var i = y * camera.Width + x;
                        depth[i] = Math.Max(depth[i], a.Inverse * u + b.Inverse * v + c.Inverse * w);
                    });
                }
                result._views.Add(new(camera, bitmap.GetPixelSpan().ToArray(), depth, fit.Frame.Convert(camera.Center)));
            }
            return result;
        }
        catch
        {
            result.Dispose();
            throw;
        }
    }

    internal AutoMeshColorEvidence At(Vector3 point, Vector3 normal, float spacing)
    {
        var views = 0;
        var dark = 0;
        var red = 0;
        var bright = 0;
        foreach (var view in _views)
        {
            if (Vector3.Dot(Vector3.Normalize(view.Center - point), normal) < .25f
                || Project(frame, view.Camera, point) is not { } hit) continue;
            var x = (int)MathF.Floor(hit.Pixel.X);
            var y = (int)MathF.Floor(hit.Pixel.Y);
            if ((uint)x >= view.Camera.Width || (uint)y >= view.Camera.Height) continue;
            var i = y * view.Camera.Width + x;
            if (view.Depth[i] <= 0 || 1 / hit.Inverse - 1 / view.Depth[i] > spacing * 1.5f / frame.Scale) continue;
            i *= 4;
            var (r, g, b) = (view.Colors[i], view.Colors[i + 1], view.Colors[i + 2]);
            views++;
            var max = Math.Max(r, Math.Max(g, b));
            var min = Math.Min(r, Math.Min(g, b));
            if (max < 76) dark++;
            if (r > 82 && r > 1.55f * Math.Max(g, b)) red++;
            if (min > 135 && max - min < 58) bright++;
        }
        return new(views, dark, red, bright);
    }

    private static (Vector2 Pixel, float Inverse)? Project(DenseFrame frame, DenseCamera camera, Vector3 p)
    {
        var local = Vector3.Transform(frame.Source(p), camera.Rotation) + camera.Translation;
        if (!(local.Z > 1e-6f)) return null;
        return (new((float)(camera.Fx * local.X / local.Z + camera.Cx),
            (float)(camera.Fy * local.Y / local.Z + camera.Cy)), 1 / local.Z);
    }

    public void Dispose() => memory.Dispose();
}
