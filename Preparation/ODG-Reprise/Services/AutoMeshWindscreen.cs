// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record WindscreenView(string Name, bool Independent, double BaselineIoU, double CandidateIoU);
internal sealed record WindscreenReport(string? Reason, int GuideSamples, int Triangles, WindscreenView[] Views);
internal sealed record WindscreenResult(AutoMeshPart? Candidate, bool Accepted, WindscreenReport Report);

internal static class AutoMeshWindscreen
{
    private static readonly Vector3 Outward = Vector3.Normalize(new(0, 1, 1));
    private static readonly Vector3 Across = Vector3.UnitX;
    private static readonly Vector3 Along = Vector3.Cross(Outward, Across);
    private const float ContourTolerancePixels = 2f;

    internal static WindscreenResult Build(DenseFit fit, IReadOnlyList<DenseCapture> captures,
        IReadOnlyDictionary<string, DenseCamera> cameras, AutoMeshPart[] paint, AutoMeshPart? previous,
        float spacing, CancellationToken token)
    {
        var target = AutoMeshForm.MaskName(AutoMeshVehiclePart.Windscreen);
        var observations = captures.Where(capture => !capture.CloseUp && cameras.ContainsKey(capture.Name))
            .Select(capture => (Capture: capture, Path: Path.Combine(Path.GetDirectoryName(capture.AnchorPath)!, target)))
            .Where(item => File.Exists(item.Path)).ToArray();
        if (observations.Count(item => !item.Capture.Holdout) < 3)
            return new(null, false, new("Trois contours complets calibrés sont requis pour déterminer le pare-brise.", 0, 0, []));
        using var budget = RasterMemoryBudget.Reserve(observations.Sum(item => (long)item.Capture.Width * item.Capture.Height * 2));
        var masks = observations.Select(item => ReadMask(item.Capture, cameras[item.Capture.Name], item.Path)).ToArray();
        var training = masks.Where(mask => !mask.Independent).ToArray();
        if (training.Length < 3)
            return new(null, false, new("Trois contours complets calibrés sont requis pour déterminer le pare-brise.", 0, 0, []));

        // The silhouette intersection bounds the search in 3D. Neither its mesh nor the previous
        // defective part supplies the output topology or the acceptance criterion.
        var bounds = AutoMeshPerspectiveHull.Reconstruct(fit, captures.Where(capture => !capture.CloseUp).ToArray(),
            cameras, spacing / 2, token, target).Surface;
        var support = new AutoMeshSurfaceIndex(AutoMeshSurfaceIndex.Faces(bounds));
        var min = bounds.Points.Select(Project).Aggregate(Vector2.Min);
        var max = bounds.Points.Select(Project).Aggregate(Vector2.Max);
        var depthMin = bounds.Points.Min(point => Vector3.Dot(point, Outward)) - spacing;
        var depthMax = bounds.Points.Max(point => Vector3.Dot(point, Outward)) + spacing;
        var extent = max - min;
        var center = (max + min) / 2;
        var guide = new List<(Vector2 Uv, float Depth)>();
        var guideWidth = Math.Max(2, checked((int)MathF.Ceiling(extent.X / spacing)));
        var guideHeight = Math.Max(2, checked((int)MathF.Ceiling(extent.Y / spacing)));
        for (var y = 0; y < guideHeight; y++)
        {
            token.ThrowIfCancellationRequested();
            for (var x = 0; x < guideWidth; x++)
            {
                var at = min + extent * new Vector2((x + .5f) / guideWidth, (y + .5f) / guideHeight);
                var origin = at.X * Across + at.Y * Along;
                var toward = support.FirstHit(origin + depthMax * Outward, -Outward, depthMax - depthMin);
                var away = support.FirstHit(origin + depthMin * Outward, Outward, depthMax - depthMin);
                if (toward is { } front && away is { } back)
                    guide.Add((at, Vector3.Dot((front.Point + back.Point) / 2, Outward)));
            }
        }
        if (guide.Count < 20 || FitTrend() is not { } model)
            return new(null, false, new("Les contours ne bornent pas une nappe régulière dans le repère calibré.", guide.Count, 0, []));
        var approximationCenter = Surface(center);
        var trimMasks = training.Where(mask =>
            MathF.Abs(Vector3.Dot(Vector3.Normalize(fit.Frame.Convert(mask.Camera.Center) - approximationCenter), Outward)) >= .25f).ToArray();
        if (trimMasks.Length < 3) trimMasks = training;

        var paintFaces = paint.SelectMany(AutoMeshSurfaceIndex.Faces).ToArray();
        var paintIndex = paintFaces.Length == 0 ? null : new AutoMeshSurfaceIndex(paintFaces);
        var pitch = spacing * .60f;
        var width = checked((int)MathF.Ceiling(extent.X / pitch) + 3);
        var height = checked((int)MathF.Ceiling(extent.Y / pitch) + 3);
        using var triangulationBudget = RasterMemoryBudget.Reserve(checked(width * (long)height * 160));
        var parameters = new List<Vector2>(checked(width * height));
        var valid = new bool[checked(width * height)];
        var points = new List<Vector3>(valid.Length);
        var normals = new List<Vector3>(valid.Length);
        var indices = new List<uint>();
        var cuts = new Dictionary<(int, int), int>();
        for (var y = 0; y < height; y++)
        {
            token.ThrowIfCancellationRequested();
            for (var x = 0; x < width; x++)
            {
                var uv = min + new Vector2(x - 1, y - 1) * pitch;
                var i = AddVertex(uv);
                valid[i] = Supported(points[i]);
            }
        }
        for (var y = 0; y < height - 1; y++)
        {
            token.ThrowIfCancellationRequested();
            for (var x = 0; x < width - 1; x++)
            {
                var a = y * width + x;
                Clip(a, a + 1, a + width);
                Clip(a + 1, a + width + 1, a + width);
            }
        }
        if (indices.Count == 0)
            return new(null, false, new("Les intersections du contour et de la peinture ne laissent aucune surface.", guide.Count, 0, []));

        var mesh = new AutoMeshPart("Pare-brise · surface reconstruite 016", 10, points.ToArray(), normals.ToArray(),
            null, indices.ToArray());
        var views = masks.Select(mask => new WindscreenView(mask.Name, mask.Independent,
            previous == null ? 0 : mask.Compare(previous, fit.Frame, token), mask.Compare(mesh, fit.Frame, token))).ToArray();
        var control = views.Where(view => view.Independent).ToArray();
        var accepted = control.Length >= 2 && control.All(view => view.CandidateIoU >= .77
            && view.CandidateIoU >= view.BaselineIoU - .035)
            && control.Average(view => view.CandidateIoU) >= Math.Max(.88, control.Average(view => view.BaselineIoU) - .01);
        var reason = accepted ? null : control.Length < 2
            ? "Deux contours complets réservés au contrôle sont requis avant le remplacement."
            : "Le nouveau vitrage ne respecte pas suffisamment les contours indépendants.";
        return new(mesh, accepted, new(reason, guide.Count, indices.Count / 3, views));

        Vector3[]? FitTrend()
        {
            const int count = 6;
            var matrix = new float[count * count];
            var rhs = new Vector3[count];
            Span<float> basis = stackalloc float[count];
            Vector3[]? coefficients = null;
            for (var pass = 0; pass < 3; pass++)
            {
                Array.Clear(matrix);
                Array.Clear(rhs);
                foreach (var (position, depth) in guide)
                {
                    Basis(position, basis);
                    var weight = coefficients == null ? 1f
                        : MathF.Min(1, spacing * .45f / MathF.Max(1e-8f, MathF.Abs(depth - Height(position, coefficients))));
                    for (var i = 0; i < count; i++)
                    {
                        rhs[i].X += weight * basis[i] * depth;
                        for (var j = 0; j < count; j++) matrix[i * count + j] += weight * basis[i] * basis[j];
                    }
                }
                if (!AutoMeshParametricFit.Solve(matrix, rhs, count)) return null;
                coefficients = (Vector3[])rhs.Clone();
            }
            return coefficients;
        }

        float Height(Vector2 uv, Vector3[] shape)
        {
            Span<float> terms = stackalloc float[6];
            Basis(uv, terms);
            var sum = 0f;
            for (var i = 0; i < shape.Length; i++) sum += terms[i] * shape[i].X;
            return sum;
        }

        void Basis(Vector2 uv, Span<float> terms)
        {
            var p = (uv - center) / extent;
            terms[0] = 1; terms[1] = p.X; terms[2] = p.Y;
            terms[3] = p.X * p.X; terms[4] = p.X * p.Y; terms[5] = p.Y * p.Y;
        }

        Vector3 Surface(Vector2 uv) => uv.X * Across + uv.Y * Along + Height(uv, model) * Outward;
        bool Supported(Vector3 point)
        {
            var original = fit.Frame.Source(point);
            return trimMasks.All(mask => mask.Supports(original));
        }

        int AddVertex(Vector2 uv)
        {
            var vertex = points.Count;
            points.Add(Surface(uv));
            parameters.Add(uv);
            var upper = (uv - center) / extent;
            var du = (model[1].X + 2 * upper.X * model[3].X + upper.Y * model[4].X) / extent.X;
            var dv = (model[2].X + upper.X * model[4].X + 2 * upper.Y * model[5].X) / extent.Y;
            normals.Add(Vector3.Normalize(Outward - du * Across - dv * Along));
            return vertex;
        }

        void Clip(int a, int b, int c)
        {
            Span<int> polygon = stackalloc int[4];
            var length = 0;
            Edge(c, a, polygon, ref length);
            Edge(a, b, polygon, ref length);
            Edge(b, c, polygon, ref length);
            for (var i = 1; i + 1 < length; i++)
            {
                var (x, y, z) = (polygon[0], polygon[i], polygon[i + 1]);
                var face = new AutoMeshSurfaceIndex.Face(points[x], points[y], points[z]);
                if (!float.IsFinite(face.Normal.LengthSquared()) || (paintIndex?.Crosses(face) ?? false)
                    || (paintIndex?.Nearest(face.Center, .0015f, face.Normal, .5f) != null)) continue;
                indices.Add((uint)x); indices.Add((uint)y); indices.Add((uint)z);
            }
        }

        void Edge(int start, int end, Span<int> polygon, ref int length)
        {
            if (valid[start] != valid[end])
            {
                var key = start < end ? (start, end) : (end, start);
                if (!cuts.TryGetValue(key, out var cut))
                {
                    var inside = parameters[valid[start] ? start : end];
                    var outside = parameters[valid[start] ? end : start];
                    for (var i = 0; i < 7; i++)
                    {
                        var middle = (inside + outside) / 2;
                        if (Supported(Surface(middle))) inside = middle;
                        else outside = middle;
                    }
                    cut = AddVertex(inside);
                    cuts.Add(key, cut);
                }
                polygon[length++] = cut;
            }
            if (valid[end]) polygon[length++] = end;
        }
    }

    internal static (AutoMeshPart[] Parts, Dictionary<string, AutoMeshSurfaceInfo> Evidence, int Removed) Assemble(
        AutoMeshPart[] input, IReadOnlyDictionary<string, AutoMeshSurfaceInfo> evidence, AutoMeshPart mesh,
        float spacing, CancellationToken token)
    {
        var replacement = new AutoMeshSurfaceIndex(AutoMeshSurfaceIndex.Faces(mesh));
        var kept = new List<AutoMeshPart>();
        var metadata = new Dictionary<string, AutoMeshSurfaceInfo>(StringComparer.Ordinal);
        var removed = 0;
        foreach (var original in input)
        {
            var part = original;
            token.ThrowIfCancellationRequested();
            var source = evidence[part.Name];
            if (part.Uvs == null && !source.VerifiedUv && source.Evidence == AutoMeshEvidence.SegmentedComponent
                && source.Part == AutoMeshVehiclePart.Windscreen)
            {
                removed += part.Indices.Length / 3;
                continue;
            }
            var name = part.Name;
            if (part.Uvs == null && !source.VerifiedUv
                && source.Evidence is AutoMeshEvidence.ApproximateEnvelope or AutoMeshEvidence.ReconstructedJoin)
            {
                var radius = spacing * (source.Part is AutoMeshVehiclePart.Window or AutoMeshVehiclePart.Windscreen or AutoMeshVehiclePart.Unknown ? 2 : .70f);
                var indices = new List<uint>(part.Indices.Length);
                var i = 0;
                foreach (var face in AutoMeshSurfaceIndex.Faces(part))
                {
                    if (i % 1536 == 0) token.ThrowIfCancellationRequested();
                    var c = face.Center;
                    if (Vector3.Dot(face.Normal, Outward) > .20f && Hits(c, radius)
                        && Hits(Vector3.Lerp(c, face.A, .67f), radius) && Hits(Vector3.Lerp(c, face.B, .67f), radius)
                        && Hits(Vector3.Lerp(c, face.C, .67f), radius)) removed++;
                    else { indices.Add(part.Indices[i]); indices.Add(part.Indices[i + 1]); indices.Add(part.Indices[i + 2]); }
                    i += 3;
                }
                if (indices.Count == 0) continue;
                part = part with { Indices = indices.ToArray() };
            }
            kept.Add(part);
            metadata.Add(name, source);
        }
        kept.Add(mesh);
        metadata.Add(mesh.Name, new(AutoMeshEvidence.SegmentedComponent, AutoMeshVehiclePart.Windscreen,
            AutoMeshMaterialFamily.Glass, 0, "Nappe construite sur contours calibrés, contrôlée dans des vues réservées", false, false));
        return (kept.ToArray(), metadata, removed);

        bool Hits(Vector3 point, float radius) => replacement.FirstHit(point + Outward * radius, -Outward, radius * 2) != null;
    }

    private static Vector2 Project(Vector3 point) => new(Vector3.Dot(point, Across), Vector3.Dot(point, Along));

    private static Mask ReadMask(DenseCapture capture, DenseCamera camera, string path)
    {
        using var bitmap = AutoMeshDensePattern.ReadBitmap(path);
        if (bitmap.Width != camera.Width || bitmap.Height != camera.Height)
            throw new InvalidDataException($"Le contour du pare-brise {capture.Name} doit avoir la résolution de la caméra.");
        var pixels = new byte[checked(bitmap.Width * bitmap.Height)];
        var rgba = bitmap.GetPixelSpan();
        for (var i = 0; i < pixels.Length; i++) pixels[i] = rgba[i * 4];
        if (!pixels.Any(pixel => pixel >= 128)) throw new InvalidDataException($"Contour de pare-brise vide. {capture.Name}");
        return new(capture.Name, capture.Holdout, camera, pixels);
    }

    private sealed record Mask(string Name, bool Independent, DenseCamera Camera, byte[] Pixels)
    {
        internal bool Supports(Vector3 point)
        {
            if (Camera.Project(point) is not { } p) return false;
            var x = (int)MathF.Floor(p.X);
            var y = (int)MathF.Floor(p.Y);
            for (var row = Math.Max(0, y - (int)ContourTolerancePixels); row <= Math.Min(y + (int)ContourTolerancePixels, Camera.Height - 1); row++)
            for (var col = Math.Max(0, x - (int)ContourTolerancePixels); col <= Math.Min(x + (int)ContourTolerancePixels, Camera.Width - 1); col++)
            {
                if (Vector2.DistanceSquared(p, new(col + .5f, row + .5f)) <= ContourTolerancePixels * ContourTolerancePixels
                    && Pixels[row * Camera.Width + col] >= 128) return true;
            }
            return false;
        }

        internal double Compare(AutoMeshPart mesh, DenseFrame frame, CancellationToken token)
        {
            var visible = new bool[Pixels.Length];
            foreach (var triangle in AutoMeshSurfaceIndex.Faces(mesh))
            {
                token.ThrowIfCancellationRequested();
                if (Camera.Project(frame.Source(triangle.A)) is not { } a || Camera.Project(frame.Source(triangle.B)) is not { } b
                    || Camera.Project(frame.Source(triangle.C)) is not { } c) continue;
                AutoMeshDenseQualification.Raster(a, b, c, Camera.Width, Camera.Height,
                    (x, y, _, _, _) => visible[y * Camera.Width + x] = true);
            }
            var intersection = 0;
            var union = 0;
            for (var i = 0; i < visible.Length; i++)
            {
                var expected = Pixels[i] >= 128;
                if (visible[i] && expected) intersection++;
                if (visible[i] || expected) union++;
            }
            return union == 0 ? 0 : (double)intersection / union;
        }
    }
}
