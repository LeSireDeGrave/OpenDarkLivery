// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record AutoMeshAim(float X, float Y, float Z, float DistanceMetres)
{
    internal Vector3 Centre => new(X,Y,Z);
}
internal sealed record AutoMeshViewSuggestion(int Azimuth, int Elevation, double VisibleWeightedSquareMetres, string[] Regions,
    AutoMeshAim? CloseUp = null, int PotentialUvCells = 0);
internal sealed record AutoMeshAcquisitionResult(AutoMeshPart[] Visualization, Dictionary<string, double> InsufficientArea,
    AutoMeshViewSuggestion[] Directions, int DepthViews, double ObservedArea = 0);

internal static class AutoMeshAcquisitionMap
{
    private readonly record struct AreaPatch(Vector3 Center, Vector3 Normal, double Area);
    private readonly record struct CandidateCell(Vector3 Point, Vector3 Normal, Vector3 PreviousRay);

    internal static AutoMeshAcquisitionResult Build(AutoMeshPart surface, DenseFit fit, string? depthDirectory,
        IReadOnlyList<DenseCapture> captures, IReadOnlyDictionary<string, DenseCamera> cameras, CancellationToken token,
        bool targetMissingUv = false)
    {
        var paths = captures.Where(c => !c.Holdout && depthDirectory != null && cameras.ContainsKey(c.Name))
            .Select(c => (Camera: cameras[c.Name], Path: Path.Combine(depthDirectory!, c.Name + ".png.geometric.bin")))
            .Where(item => File.Exists(item.Path)).ToArray();
        using var budget = RasterMemoryBudget.Reserve(paths.Sum(item => new FileInfo(item.Path).Length));
        var depth = paths.Select(item => AutoMeshDepthFusion.Read(item.Path, item.Camera, fit.Frame)).ToArray();
        var measured = new AutoMeshSurfaceIndex(AutoMeshSurfaceIndex.Faces(fit.Surface));
        var faces = AutoMeshSurfaceIndex.Faces(surface).ToArray();
        var missing = new bool[faces.Length];
        var directlyObserved = new bool[faces.Length];
        Parallel.For(0, faces.Length, new ParallelOptions { CancellationToken = token }, i =>
        {
            var face = faces[i];
            directlyObserved[i] = measured.Nearest(face.Center, .013f, face.Normal, .55f) != null;
            missing[i] = !directlyObserved[i] && !HasDepth(face.Center, face.Normal);
        });
        var uncertain = new List<uint>();
        var supported = new List<uint>();
        var tiles = new Dictionary<(int, int, int), AreaPatch>();
        var low = surface.Points.Aggregate(Vector3.Min);
        var high = surface.Points.Aggregate(Vector3.Max);
        var semantics = new AutoMeshSemantics(low, high, (float)fit.Report.WheelbaseMetres);
        double observedArea = 0;
        for (var i = 0; i < faces.Length; i++)
        {
            if ((i & 4095) == 0) token.ThrowIfCancellationRequested();
            var f = faces[i];
            var p = f.Center;
            var area = Vector3.Cross(f.B - f.A, f.C - f.A).Length() / 2f;
            var n = f.Normal;
            if (!float.IsFinite(n.LengthSquared())) continue;
            if (directlyObserved[i]) observedArea += area;
            var paintGap = targetMissingUv && !directlyObserved[i] && semantics.LikelyPaintable(p,n);
            var gap = missing[i] || paintGap;
            var bucket = gap ? uncertain : supported;
            bucket.Add(surface.Indices[3 * i]); bucket.Add(surface.Indices[3 * i + 1]); bucket.Add(surface.Indices[3 * i + 2]);
            if (!gap) continue;
            var key = ((int)MathF.Floor(p.X / .09f), (int)MathF.Floor(p.Y / .09f), (int)MathF.Floor(p.Z / .09f));
            var previous = tiles.GetValueOrDefault(key);
            tiles[key] = new(previous.Center + p * area, previous.Normal + n * area, previous.Area + area);
        }
        var parts = new List<AutoMeshPart>();
        if (supported.Count > 0)
            parts.Add(surface with { Name = "Observations cohérentes", Indices = supported.ToArray(), Uvs = null, Material = 8 });
        if (uncertain.Count > 0)
            parts.Add(surface with { Name = "Couverture à compléter", Indices = uncertain.ToArray(), Uvs = null, Material = 7 });

        var model = new AutoMeshSurfaceIndex(faces);
        var center = (low + high) / 2;
        var span = (high - low).Length();
        var hints = targetMissingUv && fit.Cells != null ? FindCells() : Array.Empty<CandidateCell>();
        var existing = captures.Where(c => !c.Holdout && cameras.ContainsKey(c.Name))
            .Select(c => Vector3.Normalize(fit.Frame.Convert(cameras[c.Name].Center) - (low + high) / 2)).ToArray();
        var patches = tiles.Values.Where(p => p.Area > 0 && p.Normal.LengthSquared() > 0)
            .Select(p => new AreaPatch(p.Center / (float)p.Area, Vector3.Normalize(p.Normal), p.Area)).ToArray();
        var names = patches.Select(p =>
        {
            var part = semantics.Classify(p.Center, p.Normal, false, default).Part;
            return part == AutoMeshVehiclePart.Unknown ? "Relief à documenter" : AutoMeshSemantics.Name(part);
        }).ToArray();
        var areas = Enumerable.Range(0, patches.Length).GroupBy(i => names[i])
            .ToDictionary(g => g.Key, g => g.Sum(i => patches[i].Area), StringComparer.Ordinal);
        var directions = Enumerable.Range(0, 12).SelectMany(a => new[] { -25, 8, 34, 58 }
            .Select(e => (Azimuth: a * 30, Elevation: e))).ToArray();
        var reports = new AutoMeshViewSuggestion?[directions.Length];
        Parallel.For(0, directions.Length, new ParallelOptions { CancellationToken = token }, i =>
        {
            var (azimuth, elevation) = directions[i];
            var u = azimuth * MathF.PI / 180;
            var v = elevation * MathF.PI / 180;
            var direction = new Vector3(MathF.Sin(u) * MathF.Cos(v), MathF.Sin(v), MathF.Cos(u) * MathF.Cos(v));
            var novel = existing.Select(x => 1 - Vector3.Dot(direction, x)).DefaultIfEmpty(1).Min();
            if (novel < .008) return;
            var eye = center + direction * span * 1.35f;
            var roles = new Dictionary<string, double>(StringComparer.Ordinal);
            for (var j = 0; j < patches.Length; j++)
            {
                var p = patches[j];
                var weight = Vector3.Dot(p.Normal, Vector3.Normalize(eye - p.Center));
                if (weight < .3f || model.Occludes(eye, p.Center, .022f)) continue;
                roles[names[j]] = roles.GetValueOrDefault(names[j]) + p.Area * weight;
            }
            if (roles.Count > 0)
                reports[i] = new(azimuth, elevation, roles.Values.Sum(), roles.OrderByDescending(x => x.Value).Select(x => x.Key).ToArray(),
                    PotentialUvCells: Predict(eye, center));
        });
        var ranked = reports.OfType<AutoMeshViewSuggestion>().OrderByDescending(x => x.PotentialUvCells)
            .ThenByDescending(x => x.VisibleWeightedSquareMetres).ToArray();
        var close = new List<AutoMeshViewSuggestion>();
        foreach (var group in Enumerable.Range(0, patches.Length).GroupBy(i => names[i]))
        {
            var id = group.OrderByDescending(i => patches[i].Area).First();
            var patch = patches[id];
            // A local target retains a useful baseline while filling the frame with the selected region.
            if (group.Key == "Relief à documenter" || group.Sum(i => patches[i].Area) > .3 * areas.Values.Sum()) continue;
            var regionArea = group.Sum(i => patches[i].Area);
            var distance = Math.Clamp(3.2f * MathF.Sqrt((float)regionArea), .75f, Math.Max(.75f, (high - low).Length() * .60f));
            var u = MathF.Atan2(patch.Normal.X, patch.Normal.Z);
            var v = Math.Clamp(MathF.Asin(patch.Normal.Y), -.72f, 1.15f);
            var view = new Vector3(MathF.Sin(u) * MathF.Cos(v), MathF.Sin(v), MathF.Cos(u) * MathF.Cos(v));
            if (model.Occludes(patch.Center + view * distance, patch.Center, .022f)) continue;
            close.Add(new((int)MathF.Round((u * 180 / MathF.PI + 360) % 360), (int)MathF.Round(v * 180 / MathF.PI),
                patch.Area, [group.Key], new(patch.Center.X, patch.Center.Y, patch.Center.Z, distance),
                Predict(patch.Center + view * distance, patch.Center)));
        }
        return new(parts.ToArray(), areas, [..ranked, ..close.OrderByDescending(x => x.PotentialUvCells)
            .ThenByDescending(x => x.VisibleWeightedSquareMetres)], depth.Length, observedArea);

        CandidateCell[] FindCells()
        {
            var observations = new Dictionary<int, (DenseCamera Camera, DenseObservation Sample)>();
            foreach (var capture in captures)
            {
                if (capture.Holdout || !cameras.TryGetValue(capture.Name, out var camera)) continue;
                foreach (var (id, sample) in capture.Samples)
                    if (sample.Confidence > 0 && fit.Cells![id] is DenseCellState.SingleRay or DenseCellState.NoParallax
                        && (!observations.TryGetValue(id, out var previous) || sample.Confidence > previous.Sample.Confidence))
                        observations[id] = (camera, sample);
            }
            var result = new List<CandidateCell>();
            foreach (var (camera, sample) in observations.Values)
            {
                token.ThrowIfCancellationRequested();
                var origin = fit.Frame.Convert(camera.Center);
                var ray = Vector3.Normalize(fit.Frame.Convert(camera.Center + camera.Ray(sample.Pixel)) - origin);
                if (model.FirstHit(origin, ray, Vector3.Distance(origin, center) + span) is not { } hit) continue;
                var normal = Vector3.Dot(hit.Normal, ray) < 0 ? hit.Normal : -hit.Normal;
                result.Add(new(hit.Point, normal, -ray));
            }
            return result.ToArray();
        }

        int Predict(Vector3 eye, Vector3 focus)
        {
            var count = 0;
            var forward = Vector3.Normalize(focus - eye);
            foreach (var hint in hints)
            {
                var toward = Vector3.Normalize(eye - hint.Point);
                if (Vector3.Dot(toward, -forward) < .91f || Vector3.Dot(toward, hint.Normal) < .24f
                    || Vector3.Dot(toward, hint.PreviousRay) > .987f || model.Occludes(eye, hint.Point, .025f)) continue;
                count++;
            }
            return count;
        }

        bool HasDepth(Vector3 p, Vector3 normal)
        {
            Vector3? first = null;
            var world = fit.Frame.Source(p);
            foreach (var view in depth)
            {
                var viewDirection = Vector3.Normalize(view.Center - p);
                if (Vector3.Dot(viewDirection, normal) < .48f) continue;
                var camera = view.Camera;
                var q = Vector3.Transform(world, camera.Rotation) + camera.Translation;
                if (!(q.Z > 0)) continue;
                var x = (float)(camera.Fx * (q.X / q.Z) + camera.Cx);
                var y = (float)(camera.Fy * (q.Y / q.Z) + camera.Cy);
                var value = view.Depth(x, y, .06f / fit.Frame.Scale);
                if (value <= 0 || Math.Abs(value - q.Z) * fit.Frame.Scale > .018f) continue;
                if (first is { } previous && Vector3.Dot(previous, viewDirection) < .992f) return true;
                first ??= viewDirection;
            }
            return false;
        }
    }
}
