// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;

namespace OpenDarkLivery.Candidate.Services;

internal enum DenseWheel { RearLeft, RearRight, FrontLeft, FrontRight }
internal sealed record DenseWheelMark(string View, DenseWheel Wheel, float X, float Y);
internal sealed record DenseWheelCenter(DenseWheel Wheel, Vector3 Position, float ErrorPixels);
internal sealed record DenseViewMetrics(string View, bool Holdout, int UvSamples, int AmbiguousCodes,
    double Sharpness, int ReprojectedSamples, double? RmsPixels, double? MedianPixels,
    double? AzimuthDegrees, double? ElevationDegrees);
internal sealed record DenseDimensions(float ObservedWidthMetres, float ObservedHeightMetres, float ObservedLengthMetres);
internal sealed record DenseReport(int Version, DenseTarget Target, string CameraSource, string ScaleSource,
    double WheelbaseMetres, double ScaleMetresPerUnit, double MaxWheelErrorPixels, int ObservedCells,
    int AcceptedPoints, int MeshedCells, int Triangles, int AmbiguousCells, int UnresolvedAmbiguousCells, int ApproximationTriangles,
    int ReferenceCells, double? PotentialSeamGapMedianMetres, int CorrectedSeamVertices, DenseDimensions ObservedDimensions,
    DenseViewMetrics[] Views);
internal enum DenseCellState : byte { Unseen, AmbiguousOnly, SingleRay, NoParallax, Inconsistent, Overlapping, Accepted, AcceptedConflict }
internal sealed record DenseFit(AutoMeshPart Surface, DensePoint?[] Points, DenseReport Report, DenseFrame Frame,
    DenseCellState[]? Cells = null, DenseWheelCenter[]? WheelCenters = null);
internal sealed record DenseReuse(DenseFit Fit, IReadOnlySet<int> ChangedCells);
internal readonly record struct DensePoint(Vector3 Position, Vector3 Evidence, float Error);
internal readonly record struct DenseFrame(Vector3 Origin, Vector3 Lateral, Vector3 Up, Vector3 Front, float Scale)
{
    internal Vector3 Convert(Vector3 point)
    {
        var d = point - Origin;
        return Scale * new Vector3(Vector3.Dot(d, Lateral), Vector3.Dot(d, Up), Vector3.Dot(d, Front));
    }

    internal Vector3 Source(Vector3 point) =>
        Origin + (point.X * Lateral + point.Y * Up + point.Z * Front) / Scale;
}

internal static class AutoMeshDense
{
    private readonly record struct RaySample(DenseCamera Camera, Vector2 Pixel, Vector3 Origin, Vector3 Direction, float Weight);
    private const float MinParallax = .0436194f; // sin(2.5°)
    private const float PixelTolerance = 2.25f;

    internal static DenseFit Reconstruct(DenseTarget target, IReadOnlyList<DenseCapture> captures,
        IReadOnlyDictionary<string, DenseCamera> cameras, IReadOnlyList<DenseWheelMark> marks,
        double wheelbase, string scaleSource, string cameraSource, IProgress<string>? progress, CancellationToken token,
        DenseReuse? reuse = null)
    {
        if (!(wheelbase > 0) || !double.IsFinite(wheelbase) || string.IsNullOrWhiteSpace(scaleSource))
            throw new InvalidDataException("Indiquez un empattement mesuré et sa source.");
        if (captures.Select(capture => capture.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != captures.Count)
            throw new InvalidDataException("Les noms de poses doivent être distincts.");
        var valid = captures.Where(c => cameras.ContainsKey(c.Name)).ToArray();
        foreach (var capture in valid)
        {
            var camera = cameras[capture.Name];
            if (camera.Width != capture.Width || camera.Height != capture.Height)
                throw new InvalidDataException($"La résolution de la caméra {capture.Name} diffère de la série.");
        }
        var fitViews = valid.Where(c => !c.Holdout && c.Samples.Count > c.Ambiguous).ToArray();
        if (fitViews.Length < 2) throw new InvalidDataException("Des observations communes depuis des caméras distinctes sont requises.");
        var frame = Align(marks, cameras, fitViews, wheelbase, out var wheels);
        if (reuse?.Fit is not { Cells: not null } previous || previous.Frame != frame || previous.Report.Target != target)
            reuse = null;
        var ambiguous = fitViews.SelectMany(c => c.Samples.Where(p => p.Value.Confidence <= 0).Select(p => p.Key)).ToHashSet();
        var points = reuse == null ? new DensePoint?[checked(target.Columns * target.Rows)] : (DensePoint?[])reuse.Fit.Points.Clone();
        var cells = reuse == null ? new DenseCellState[points.Length] : (DenseCellState[])reuse.Fit.Cells!.Clone();
        progress?.Report("Fusion des cellules UV et triangulation multivue");
        Parallel.For(0, target.Rows, new ParallelOptions { CancellationToken = token }, () => new List<RaySample>(fitViews.Length),
            (row, _, rays) =>
            {
                for (var x = 0; x < target.Columns; x++)
                {
                    var id = row * target.Columns + x;
                    if (reuse != null && (!reuse.ChangedCells.Contains(id) || points[id].HasValue)) continue;
                    points[id] = null;
                    rays.Clear();
                    foreach (var capture in fitViews)
                        if (capture.Samples.TryGetValue(id, out var sample) && sample.Confidence > 0)
                            rays.Add(From(cameras[capture.Name], sample.Pixel, sample.Confidence));
                    var ambiguousInView = ambiguous.Contains(id);
                    if (rays.Count < 2)
                    {
                        cells[id] = ambiguousInView ? DenseCellState.AmbiguousOnly
                            : rays.Count == 1 ? DenseCellState.SingleRay : DenseCellState.Unseen;
                        continue;
                    }
                    if (!HasParallax(rays))
                    {
                        cells[id] = DenseCellState.NoParallax;
                        continue;
                    }
                    var point = Triangulate(rays, out var conflict, rejectSecondGroup: ambiguousInView);
                    if (point is not { } found)
                    {
                        cells[id] = conflict ? DenseCellState.Overlapping : DenseCellState.Inconsistent;
                        continue;
                    }
                    var position = frame.Convert(found.Position);
                    points[id] = new(position, frame.Convert(found.Position + found.Evidence) - position, found.Error);
                    cells[id] = conflict ? DenseCellState.AcceptedConflict : DenseCellState.Accepted;
                }
                return rays;
            }, _ => { });
        progress?.Report("Maillage des cellules observées · normales et raccords UV");
        var surface = Mesh(target, points, fitViews, cameras, frame, token, out var seam, out var corrections, out var meshed);
        var views = captures.Select(capture => Measure(capture, cameras.GetValueOrDefault(capture.Name), points, frame)).ToArray();
        var bounds = surface.Points.Aggregate(Vector3.Max) - surface.Points.Aggregate(Vector3.Min);
        var observed = cells.Count(state => state != DenseCellState.Unseen);
        var inconsistent = Enumerable.Range(0, cells.Length)
            .Count(i => (cells[i] is DenseCellState.Overlapping or DenseCellState.AcceptedConflict) && !ambiguous.Contains(i));
        var unresolved = Enumerable.Range(0, cells.Length)
            .Count(i => !points[i].HasValue && (ambiguous.Contains(i) || cells[i] == DenseCellState.Overlapping));
        var report = new DenseReport(1, target, cameraSource, scaleSource, wheelbase, frame.Scale, wheels.Max(wheel => wheel.ErrorPixels),
            observed, points.Count(p => p.HasValue), meshed, surface.Indices.Length / 3, ambiguous.Count + inconsistent, unresolved,
            0, target.Columns * target.Rows, seam, corrections, new(bounds.X, bounds.Y, bounds.Z), views);
        return new(surface, points, report, frame, cells, wheels);
    }

    private static DenseFrame Align(IReadOnlyList<DenseWheelMark> marks, IReadOnlyDictionary<string, DenseCamera> cameras,
        DenseCapture[] fitViews, double wheelbase, out DenseWheelCenter[] centers)
    {
        var names = fitViews.Select(x => x.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var wheels = new Dictionary<DenseWheel, DensePoint>();
        foreach (var wheel in Enum.GetValues<DenseWheel>())
        {
            var rays = new List<RaySample>();
            foreach (var mark in marks.Where(m => m.Wheel == wheel && names.Contains(m.View)).DistinctBy(m => m.View, StringComparer.OrdinalIgnoreCase))
            {
                var camera = cameras[mark.View];
                if (!(mark.X >= 0 && mark.X < camera.Width && mark.Y >= 0 && mark.Y < camera.Height))
                    throw new InvalidDataException("Un centre de roue est hors de son image.");
                rays.Add(From(camera, new(mark.X, mark.Y), 1));
            }
            if (Triangulate(rays, out _, 5f) is not { } point)
                throw new InvalidDataException($"Centre de roue {WheelLabel(wheel)} à relever dans des vues suffisamment espacées et cohérentes.");
            wheels.Add(wheel, point);
        }
        var back = (At(DenseWheel.RearLeft) + At(DenseWheel.RearRight)) / 2;
        var front = (At(DenseWheel.FrontLeft) + At(DenseWheel.FrontRight)) / 2;
        var axis = front - back;
        var length = axis.Length();
        var frontTrack = At(DenseWheel.FrontRight) - At(DenseWheel.FrontLeft);
        var rearTrack = At(DenseWheel.RearRight) - At(DenseWheel.RearLeft);
        var lateral = (frontTrack + rearTrack) / 2;
        if (!(length > 1e-6f && lateral.Length() / length is > .35f and < 1.15f)
            || Math.Abs(Vector3.Dot(Vector3.Normalize(lateral), Vector3.Normalize(axis))) > .2
            || Vector3.Dot(frontTrack, rearTrack) <= 0)
            throw new InvalidDataException("Les axes des roues sont incohérents. Vérifiez le côté et l'essieu des repères.");
        var z = axis / length;
        // ODL uses the vehicle's left as +X when +Z points forward in a right-handed, Y-up frame.
        var y = Vector3.Normalize(Vector3.Cross(z, -lateral));
        var x = Vector3.Cross(y, z);
        var scale = (float)(wheelbase / length);
        if (!float.IsFinite(scale) || scale <= 0) throw new InvalidDataException("Échelle de reconstruction hors plage.");
        var frame = new DenseFrame((back + front) / 2, x, y, z, scale);
        centers = wheels.Select(pair => new DenseWheelCenter(pair.Key, frame.Convert(pair.Value.Position), pair.Value.Error)).ToArray();
        return frame;

        Vector3 At(DenseWheel wheel) => wheels[wheel].Position;
    }

    internal static string WheelLabel(DenseWheel wheel) => wheel switch
    {
        DenseWheel.RearLeft => "arrière gauche",
        DenseWheel.RearRight => "arrière droit",
        DenseWheel.FrontLeft => "avant gauche",
        _ => "avant droit"
    };

    private static RaySample From(DenseCamera camera, Vector2 pixel, float weight) =>
        new(camera, pixel, camera.Center, camera.Ray(pixel), weight);

    private static DensePoint? Triangulate(List<RaySample> rays, out bool conflict, float tolerance = PixelTolerance,
        bool rejectSecondGroup = false)
    {
        conflict = false;
        if (rays.Count < 2) return null;
        if (Fit(rays) is { } initial && rays.All(ray => Error(ray, initial) <= tolerance) && HasParallax(rays))
            return Evidence(rays, initial);
        if (rays.Count == 2) return null;
        List<RaySample>? best = null;
        List<RaySample>? alternate = null;
        var inliers = new List<RaySample>(rays.Count);
        for (var i = 0; i < rays.Count - 1; i++)
        for (var j = i + 1; j < rays.Count; j++)
        {
            var a = rays[i];
            var b = rays[j];
            if (!Separated(a, b) || Pair(a, b) is not { } seed || Error(a, seed) > tolerance || Error(b, seed) > tolerance) continue;
            inliers.Clear();
            foreach (var ray in rays)
                if (Error(ray, seed) <= tolerance) inliers.Add(ray);
            if (best == null || inliers.Count > best.Count)
            {
                if (best != null && !best.Any(inliers.Contains) && (alternate == null || best.Count > alternate.Count))
                    alternate = best;
                best = [.. inliers];
            }
            else if (!inliers.Any(best.Contains) && (alternate == null || inliers.Count > alternate.Count))
                alternate = [.. inliers];
        }
        conflict = best != null && alternate != null && alternate.Count >= (rejectSecondGroup ? 2 : Math.Max(2, best.Count * .6));
        if (conflict || best == null || best.Count * 2 <= rays.Count || Fit(best) is not { } fit
            || best.Any(ray => Error(ray, fit) > tolerance)) return null;
        return Evidence(best, fit);
    }

    private static bool HasParallax(List<RaySample> rays)
    {
        for (var a = 0; a < rays.Count - 1; a++)
        for (var b = a + 1; b < rays.Count; b++)
            if (Separated(rays[a], rays[b])) return true;
        return false;
    }

    private static bool Separated(RaySample a, RaySample b) =>
        Vector3.DistanceSquared(a.Origin, b.Origin) > 1e-12f
        && Vector3.Cross(a.Direction, b.Direction).LengthSquared() >= MinParallax * MinParallax;

    private static float Error(RaySample ray, Vector3 point) =>
        ray.Camera.Project(point) is { } projected ? Vector2.Distance(projected, ray.Pixel) : float.PositiveInfinity;

    private static Vector3? Pair(RaySample a, RaySample b)
    {
        var baseline = a.Origin - b.Origin;
        var c = Vector3.Dot(a.Direction, b.Direction);
        var da = Vector3.Dot(a.Direction, baseline);
        var db = Vector3.Dot(b.Direction, baseline);
        var divisor = 1 - c * c;
        var t = (c * db - da) / divisor;
        var s = (db - c * da) / divisor;
        return t > 0 && s > 0 ? (a.Origin + t * a.Direction + b.Origin + s * b.Direction) / 2 : null;
    }

    private static Vector3? Fit(List<RaySample> rays)
    {
        Vector3 a = default, b = default, c = default, rhs = default;
        var origin = rays[0].Origin;
        foreach (var ray in rays)
        {
            var d = ray.Direction;
            var r = ray.Origin - origin;
            a += ray.Weight * (Vector3.UnitX - d.X * d);
            b += ray.Weight * (Vector3.UnitY - d.Y * d);
            c += ray.Weight * (Vector3.UnitZ - d.Z * d);
            rhs += ray.Weight * (r - Vector3.Dot(d, r) * d);
        }
        var determinant = Vector3.Dot(a, Vector3.Cross(b, c));
        if (!(determinant > 1e-7f)) return null;
        return origin + new Vector3(Vector3.Dot(rhs, Vector3.Cross(b, c)),
            Vector3.Dot(a, Vector3.Cross(rhs, c)), Vector3.Dot(a, Vector3.Cross(b, rhs))) / determinant;
    }

    private static DensePoint Evidence(List<RaySample> rays, Vector3 point)
    {
        var direction = Vector3.Zero;
        var error = 0f;
        foreach (var ray in rays)
        {
            direction -= ray.Weight * ray.Direction;
            var pixel = Error(ray, point);
            error += pixel * pixel;
        }
        return new(point, direction, MathF.Sqrt(error / rays.Count));
    }

    private static AutoMeshPart Mesh(DenseTarget target, DensePoint?[] points, DenseCapture[] views,
        IReadOnlyDictionary<string, DenseCamera> cameras, DenseFrame frame, CancellationToken token,
        out double? seam, out int corrections, out int used)
    {
        var columns = target.Columns;
        var step = new List<float>();
        for (var i = 0; i < points.Length; i++)
        {
            if (points[i] is not { } a) continue;
            if (i % columns + 1 < columns && points[i + 1] is { } b) step.Add(Vector3.Distance(a.Position, b.Position));
            if (i + columns < points.Length && points[i + columns] is { } c) step.Add(Vector3.Distance(a.Position, c.Position));
        }
        if (step.Count == 0) throw new InvalidDataException("Aucune cellule UV voisine reconstruite. Capturez des vues rapprochées, nettes et recouvrantes.");
        step.Sort();
        var medianStep = step[step.Count / 2];
        var maxLength = Math.Clamp(4 * medianStep, .012f, .14f);
        var indices = new List<uint>();
        var positions = new List<Vector3>();
        var normals = new List<Vector3>();
        var uv = new List<Vector2>();
        var count = new Dictionary<(uint, uint), int>();
        var map = new Dictionary<int, uint>();
        for (var y = 0; y + 1 < target.Rows; y++)
        {
            token.ThrowIfCancellationRequested();
            for (var x = 0; x + 1 < columns; x++)
            {
                var a = y * columns + x;
                var b = a + 1;
                var c = a + columns;
                var d = c + 1;
                var first = Candidate(a, b, d);
                var second = Candidate(a, d, c);
                var third = Candidate(a, b, c);
                var fourth = Candidate(b, d, c);
                var ad = (first.HasValue ? 1 : 0) + (second.HasValue ? 1 : 0);
                var bc = (third.HasValue ? 1 : 0) + (fourth.HasValue ? 1 : 0);
                if (ad > bc || (ad == bc && Edge(a, d) <= Edge(b, c)))
                {
                    Add(a, b, d, first);
                    Add(a, d, c, second);
                }
                else
                {
                    Add(a, b, c, third);
                    Add(b, d, c, fourth);
                }
            }
        }
        if (indices.Count == 0) throw new InvalidDataException("Les points sont trop dispersés pour mailler une surface observée.");
        for (var i = 0; i < normals.Count; i++)
            normals[i] = normals[i].LengthSquared() > 0 ? Vector3.Normalize(normals[i]) : Vector3.UnitY;
        (seam, corrections) = CorrectSeams(positions, normals, uv, count, maxLength * .5f, medianStep * .30f, target);
        used = positions.Count;
        return new("Carrosserie observée · AutoMesh-003", 0, positions.ToArray(), normals.ToArray(), uv.ToArray(), indices.ToArray());

        float Edge(int a, int b) => points[a] is { } p && points[b] is { } q
            ? Vector3.Distance(p.Position, q.Position) : float.PositiveInfinity;

        Vector3? Candidate(int a, int b, int c)
        {
            if (Edge(a, b) > maxLength || Edge(b, c) > maxLength || Edge(a, c) > maxLength) return null;
            var p = points[a]!.Value;
            var q = points[b]!.Value;
            var r = points[c]!.Value;
            var normal = Vector3.Cross(q.Position - p.Position, r.Position - p.Position);
            if (!(normal.LengthSquared() > 1e-15f)) return null;
            // Each face must be jointly supported by an image, with the same winding in the model and in that image.
            foreach (var view in views)
            {
                if (!view.Samples.TryGetValue(a, out var s) || !view.Samples.TryGetValue(b, out var t)
                    || !view.Samples.TryGetValue(c, out var u) || Math.Min(s.Confidence, Math.Min(t.Confidence, u.Confidence)) <= 0) continue;
                var camera = cameras[view.Name];
                if (!Agrees(camera, p.Position, s.Pixel) || !Agrees(camera, q.Position, t.Pixel)
                    || !Agrees(camera, r.Position, u.Pixel)) continue;
                var sign = Vector3.Dot(normal, frame.Convert(camera.Center) - p.Position);
                var cross = (t.Pixel.X - s.Pixel.X) * (u.Pixel.Y - s.Pixel.Y) - (t.Pixel.Y - s.Pixel.Y) * (u.Pixel.X - s.Pixel.X);
                if (Math.Abs(cross) > .05 && sign * cross < 0)
                    return Vector3.Dot(normal, p.Evidence + q.Evidence + r.Evidence) >= 0 ? normal : -normal;
            }
            return null;
        }

        bool Agrees(DenseCamera camera, Vector3 position, Vector2 pixel) =>
            camera.Project(frame.Source(position)) is { } projected && Vector2.Distance(projected, pixel) <= PixelTolerance;

        void Add(int a, int b, int c, Vector3? direction)
        {
            if (direction is not { } normal) return;
            var ia = Index(a);
            var ib = Index(b);
            var ic = Index(c);
            if (Vector3.Dot(Vector3.Cross(positions[(int)ib] - positions[(int)ia], positions[(int)ic] - positions[(int)ia]), normal) < 0)
                (ib, ic) = (ic, ib);
            indices.Add(ia); indices.Add(ib); indices.Add(ic);
            normals[(int)ia] += normal;
            normals[(int)ib] += normal;
            normals[(int)ic] += normal;
            Record(ia, ib); Record(ib, ic); Record(ia, ic);
        }

        uint Index(int id)
        {
            if (map.TryGetValue(id, out var value)) return value;
            value = (uint)positions.Count;
            map.Add(id, value);
            positions.Add(points[id]!.Value.Position);
            normals.Add(Vector3.Zero);
            uv.Add(target.Uv(id));
            return value;
        }

        void Record(uint a, uint b)
        {
            var edge = a < b ? (a, b) : (b, a);
            count[edge] = count.GetValueOrDefault(edge) + 1;
        }
    }

    private static (double? MeasuredGap, int Corrected) CorrectSeams(List<Vector3> p, List<Vector3> n, List<Vector2> uv,
        Dictionary<(uint, uint), int> edges, float radius, float tolerance, DenseTarget target)
    {
        var border = edges.Where(edge => edge.Value == 1).SelectMany(edge => new[] { (int)edge.Key.Item1, (int)edge.Key.Item2 }).ToHashSet();
        var voxel = border.ToLookup(i => Bin(p[i]));
        var gaps = new List<float>();
        var candidates = new Dictionary<int, int>();
        foreach (var a in border)
        {
            var (x, y, z) = Bin(p[a]);
            var nearest = radius;
            var nearestVertex = -1;
            for (var dx = -1; dx <= 1; dx++)
            for (var dy = -1; dy <= 1; dy++)
            for (var dz = -1; dz <= 1; dz++)
            foreach (var b in voxel[(x + dx, y + dy, z + dz)])
            {
                if (a == b || Vector2.Distance(uv[a], uv[b]) < 8f / Math.Min(target.Columns, target.Rows)
                    || Vector3.Dot(n[a], n[b]) < .94f) continue;
                var distance = Vector3.Distance(p[a], p[b]);
                if (distance >= nearest) continue;
                nearest = distance;
                nearestVertex = b;
            }
            if (nearest < radius) gaps.Add(nearest);
            if (nearestVertex >= 0 && nearest <= tolerance) candidates.Add(a, nearestVertex);
        }
        var corrected = 0;
        // Move only reciprocal endpoints within a fraction of one measured UV step. Keep UVs on each side.
        var adjunct = edges.Where(edge => edge.Value == 1)
            .SelectMany(e => new[] { ((int)e.Key.Item1, (int)e.Key.Item2), ((int)e.Key.Item2, (int)e.Key.Item1) }).ToLookup(e => e.Item1, e => e.Item2);
        foreach (var (a, b) in candidates)
        {
            if (a >= b || candidates.GetValueOrDefault(b, -1) != a || !adjunct[a].Any(neighbor =>
                candidates.TryGetValue(neighbor, out var opposite) && adjunct[b].Contains(opposite)
                && candidates.GetValueOrDefault(opposite, -1) == neighbor)) continue;
            p[a] = p[b] = (p[a] + p[b]) * .5f;
            n[a] = n[b] = Vector3.Normalize(n[a] + n[b]);
            corrected += 2;
        }
        gaps.Sort();
        return (gaps.Count == 0 ? null : gaps[gaps.Count / 2], corrected);
        (int, int, int) Bin(Vector3 v) => ((int)MathF.Floor(v.X / radius), (int)MathF.Floor(v.Y / radius), (int)MathF.Floor(v.Z / radius));
    }

    private static DenseViewMetrics Measure(DenseCapture capture, DenseCamera? camera, DensePoint?[] points, DenseFrame frame)
    {
        var errors = new List<double>();
        double? azimuth = null, elevation = null;
        if (camera != null)
        {
            var center = frame.Convert(camera.Center);
            azimuth = Math.Atan2(center.X, center.Z) * 180 / Math.PI;
            elevation = Math.Atan2(center.Y, Math.Sqrt(center.X * center.X + center.Z * center.Z)) * 180 / Math.PI;
            foreach (var (id, sample) in capture.Samples)
                if (sample.Confidence > 0 && points[id] is { } p && camera.Project(frame.Source(p.Position)) is { } projected)
                    errors.Add(Vector2.Distance(projected, sample.Pixel));
        }
        errors.Sort();
        return new(capture.Name, capture.Holdout, capture.Samples.Count - capture.Ambiguous, capture.Ambiguous, capture.Sharpness,
            errors.Count, errors.Count == 0 ? null : Math.Sqrt(errors.Average(x => x * x)),
            errors.Count == 0 ? null : errors[errors.Count / 2], azimuth, elevation);
    }
}
