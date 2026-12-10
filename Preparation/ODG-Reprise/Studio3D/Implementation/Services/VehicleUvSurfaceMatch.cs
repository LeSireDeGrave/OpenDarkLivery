// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;

namespace OpenDarkLivery.Candidate.Services;

internal enum SurfaceUvStatus { Unverified, Projected, AnchoredSeam, InterpolatedSeam, Distance, Normal, NonPaint, Ambiguous, Seam, Inverted, Distortion, Occluded, Degenerate }

internal sealed record SurfaceUvFace(SurfaceUvStatus Status, AdaptedUvTriangle? Uvs = null,
    SurfaceUvPatch[]? Patches = null, float Distance = 0, float Residual = 0);

// Each corner is expressed in barycentric coordinates of the unchanged candidate face.
internal readonly record struct SurfaceUvPatch(Vector3 A, Vector3 B, Vector3 C, AdaptedUvTriangle Uvs);

internal sealed record SurfaceUvOptions(float DistanceMetres, float MinimumNormalDot = .65f,
    float MaximumUvResidual = 2f / 1024, IReadOnlyList<DenseCamera>? Cameras = null)
{
    internal static SurfaceUvOptions Default { get; } = new(.012f);
}

internal sealed record SurfaceUvTransfer(SurfaceUvFace[] Faces, Dictionary<SurfaceUvStatus, double> Area,
    double ReferencePaintArea, Vector3 CandidateSpan, Vector3 ReferenceSpan, Vector3 CentreOffset)
{
    internal double TransferredArea => Area.GetValueOrDefault(SurfaceUvStatus.Projected)
        + Area.GetValueOrDefault(SurfaceUvStatus.AnchoredSeam)
        + Area.GetValueOrDefault(SurfaceUvStatus.InterpolatedSeam);

    internal IEnumerable<(DenseTriangle Triangle, int Chart)> Geometry(DenseTriangle[] candidate)
    {
        for (var i = 0; i < candidate.Length; i++)
        {
            var t = candidate[i];
            var face = Faces[i];
            if (face.Uvs is { } uv)
                yield return (t with { Ua = uv.A, Ub = uv.B, Uc = uv.C }, uv.Island);
            else if (face.Patches is { } patches)
                foreach (var patch in patches)
                    yield return (new(Point(t, patch.A), Point(t, patch.B), Point(t, patch.C),
                        patch.Uvs.A, patch.Uvs.B, patch.Uvs.C, t.Material), patch.Uvs.Island);
            else
                yield return (t with { Ua = null, Ub = null, Uc = null }, -1);
        }
    }

    internal static Vector3 Point(DenseTriangle t, Vector3 weight) => t.A + weight.Y * (t.B - t.A) + weight.Z * (t.C - t.A);
}

internal sealed class VehicleUvSurfaceMatch
{
    private readonly DenseTriangle[] _reference;
    private readonly int[] _charts;
    private readonly AutoMeshSurfaceIndex.Face[] _faces;
    private readonly AutoMeshSurfaceIndex _index;
    private readonly VehicleUvSeamAnchors _seams;
    private readonly SurfaceUvOptions _options;
    private readonly float _ambiguity;
    private const float EdgePrecision = .00002f;
    private static readonly Vector3[] ProbeWeights =
    [
        new(.8f, .1f, .1f), new(.1f, .8f, .1f), new(.1f, .1f, .8f),
        new(.46f, .46f, .08f), new(.08f, .46f, .46f), new(.46f, .08f, .46f)
    ];

    internal VehicleUvSurfaceMatch(DenseTriangle[] reference, int[] charts, SurfaceUvOptions options)
    {
        if (reference.Length != charts.Length || !charts.Any(chart => chart >= 0))
            throw new InvalidDataException("Aucune surface peignable dans l’atlas de référence.");
        _reference = reference;
        _charts = charts;
        _options = options;
        _faces = reference.Select(Face).ToArray();
        _index = new(_faces);
        _ambiguity = Math.Max(EdgePrecision, options.DistanceMetres * .05f);
        _seams = new(reference, charts, options.DistanceMetres, EdgePrecision);
    }

    internal static int[] Charts(StudioModel model, int uv, int? material, int count)
    {
        var mesh = model.Mesh(uv, material);
        var charts = Enumerable.Repeat(-1, count).ToArray();
        for (var i = 0; i < mesh.Faces.Length; i++) charts[mesh.Faces[i].SourceTriangle] = mesh.Islands[i];
        return charts;
    }

    internal SurfaceUvTransfer Transfer(DenseTriangle[] candidate, CancellationToken token, IReadOnlySet<int>? preserved = null)
    {
        var results = new SurfaceUvFace[candidate.Length];
        var candidateIndex = _options.Cameras is { Count: > 0 } ? new AutoMeshSurfaceIndex(candidate.Select(Face)) : null;
        Parallel.For(0, candidate.Length, new ParallelOptions { CancellationToken = token }, index =>
        {
            if (preserved?.Contains(index) == true)
            {
                results[index] = new(SurfaceUvStatus.Unverified);
                return;
            }
            results[index] = Match(candidate[index], candidateIndex);
        });
        var area = results.Select((result, i) => (result.Status, Area(candidate[i])))
            .GroupBy(item => item.Status).ToDictionary(group => group.Key, group => group.Sum(item => item.Item2));
        var (candidateSpan, candidateCentre) = Bounds(candidate);
        var (referenceSpan, referenceCentre) = Bounds(_reference);
        var referenceArea = _reference.Select((triangle, i) => _charts[i] >= 0 ? Area(triangle) : 0).Sum();
        return new(results, area, referenceArea, candidateSpan, referenceSpan, candidateCentre - referenceCentre);
    }

    private SurfaceUvFace Match(DenseTriangle source, AutoMeshSurfaceIndex? candidateIndex)
    {
        var first = MatchCore(source, candidateIndex);
        if (first.Uvs != null || first.Status is SurfaceUvStatus.InterpolatedSeam or SurfaceUvStatus.Occluded or SurfaceUvStatus.Degenerate
            or SurfaceUvStatus.Distance or SurfaceUvStatus.NonPaint) return first;
        if (_seams.Find(source) is not { } alignment) return first;
        var anchored = MatchCore(source, candidateIndex, alignment);
        if (anchored.Uvs == null) return first;
        return anchored with { Status = SurfaceUvStatus.AnchoredSeam };
    }

    private SurfaceUvFace MatchCore(DenseTriangle source, AutoMeshSurfaceIndex? candidateIndex,
        VehicleUvSeamAnchors.Alignment? alignment = null)
    {
        var face = Face(source);
        var normal = face.Normal;
        if (!float.IsFinite(normal.X) || Area(source) <= 1e-12) return new(SurfaceUvStatus.Degenerate);
        var centre = face.Center;
        var status = Project(centre, out var hit);
        if (status == SurfaceUvStatus.Seam && candidateIndex == null)
            return TrySeam(SurfaceUvStatus.Ambiguous, requireMultipleCharts: true);
        if (status != SurfaceUvStatus.Projected) return new(status);
        var chart = _charts[hit.Triangle];
        if (alignment is { } anchor && !anchor.Covers(chart)) return new(SurfaceUvStatus.Seam);
        var centreUv = Uv(hit.Triangle, hit.Point);
        if (candidateIndex != null && !VisibleFromCalibratedViews(centre, hit.Point, normal, chart, candidateIndex))
            return new(SurfaceUvStatus.Occluded);

        var first = Corner(source.A);
        var second = Corner(source.B);
        var third = Corner(source.C);
        if (first is not { } a || second is not { } b || third is not { } c)
            return TrySeam();
        var target = _reference[hit.Triangle];
        var originalCross = StudioModel.Cross(target.Ua!.Value, target.Ub!.Value, target.Uc!.Value);
        var cross = StudioModel.Cross(a, b, c);
        if (cross * originalCross < 0) return TrySeam(SurfaceUvStatus.Inverted, requireMultipleCharts: true);
        var ratio = Math.Abs(cross / originalCross) * Area(target) / Area(source);
        if (Math.Abs(cross) <= 1e-12 || !double.IsFinite(ratio) || ratio is < .25 or > 4)
            return TrySeam(SurfaceUvStatus.Distortion);
        var residual = Vector2.Distance((a + b + c) / 3, centreUv);
        foreach (var weight in ProbeWeights)
        {
            var point = SurfaceUvTransfer.Point(source, weight);
            status = Project(point, out var probe);
            if (status == SurfaceUvStatus.Seam) return TrySeam(SurfaceUvStatus.Ambiguous, requireMultipleCharts: true);
            if (status != SurfaceUvStatus.Projected) return new(status);
            if (_charts[probe.Triangle] != chart) return TrySeam();
            residual = Math.Max(residual, Vector2.Distance(a * weight.X + b * weight.Y + c * weight.Z, Uv(probe.Triangle, probe.Point)));
        }
        return residual <= _options.MaximumUvResidual
            ? new(SurfaceUvStatus.Projected, new(chart, a, b, c), Distance: Vector3.Distance(centre, hit.Point), Residual: residual)
            : TrySeam(SurfaceUvStatus.Distortion);

        SurfaceUvStatus Project(Vector3 original, out AutoMeshSurfaceIndex.Hit projected)
        {
            var status = Locate(alignment?.Convert(original) ?? original, normal, out projected);
            if (status != SurfaceUvStatus.Projected || alignment == null) return status;
            return Vector3.DistanceSquared(original, projected.Point) <= _options.DistanceMetres * _options.DistanceMetres
                ? status : SurfaceUvStatus.Distance;
        }

        Vector2? Corner(Vector3 point)
        {
            // Corners on a seam may legitimately have two coordinates. The interior selects the side.
            // Use the same coordinates on shared vertices as the already verified faces in this chart.
            if (_index.Nearest(point, _options.DistanceMetres, eligible: i => _charts[i] == chart) is not { } corner)
                return null;
            return Uv(corner.Triangle, corner.Point);
        }

        SurfaceUvFace TrySeam(SurfaceUvStatus reason = SurfaceUvStatus.Seam, bool requireMultipleCharts = false)
        {
            if (alignment != null) return new(reason);
            // Only reconstruct cuts that can be traced to a complete, nonoverlapping planar partition.
            var patches = VehicleUvSeamClip.Cut(source, normal, _reference, _charts, _index,
                Math.Max(EdgePrecision, _options.DistanceMetres * .45f), requireMultipleCharts);
            return patches == null ? new(reason) : new(SurfaceUvStatus.InterpolatedSeam, Patches: patches);
        }
    }

    private SurfaceUvStatus Locate(Vector3 point, Vector3 normal, out AutoMeshSurfaceIndex.Hit hit)
    {
        hit = default;
        if (_index.Nearest(point, _options.DistanceMetres) is not { } nearest) return SurfaceUvStatus.Distance;
        if (_index.Nearest(point, _options.DistanceMetres, normal, _options.MinimumNormalDot) is not { } aligned)
            return SurfaceUvStatus.Normal;
        if (_charts[aligned.Triangle] < 0 || (_charts[nearest.Triangle] < 0 && nearest.Distance + _ambiguity < aligned.Distance))
            return SurfaceUvStatus.NonPaint;
        if (nearest.Distance + _ambiguity < aligned.Distance &&
            Vector3.Dot(normal, _faces[nearest.Triangle].Normal) < _options.MinimumNormalDot)
            return SurfaceUvStatus.Normal;

        var chart = _charts[aligned.Triangle];
        if (_index.Nearest(point, Math.Min(_options.DistanceMetres, aligned.Distance + _ambiguity),
            normal, _options.MinimumNormalDot, i => _charts[i] >= 0 && _charts[i] != chart) is { } alternate)
        {
            // Distance ties on a real adjoining edge are handled by the face or its seam partition.
            var sameContact = Vector3.DistanceSquared(aligned.Point, alternate.Point) < EdgePrecision * EdgePrecision;
            var shared = SharedVertices(_faces[aligned.Triangle], _faces[alternate.Triangle]);
            var adjoining = OnEdge(alternate) && aligned.Distance < alternate.Distance && shared > 0;
            if (!adjoining && shared == 2 && !(sameContact && OnEdge(aligned) && OnEdge(alternate)))
                return SurfaceUvStatus.Seam;
            if (!adjoining && !(sameContact && OnEdge(aligned) && OnEdge(alternate))) return SurfaceUvStatus.Ambiguous;
        }
        hit = aligned;
        return SurfaceUvStatus.Projected;
    }

    private bool VisibleFromCalibratedViews(Vector3 point, Vector3 reference, Vector3 normal, int chart,
        AutoMeshSurfaceIndex candidate)
    {
        var confirmations = 0;
        foreach (var camera in _options.Cameras!)
        {
            if (camera.Project(point) is not { } pixel || pixel.X < 0 || pixel.Y < 0
                || pixel.X >= camera.Width || pixel.Y >= camera.Height) continue;
            var ray = camera.Ray(pixel);
            if (Vector3.Dot(ray, normal) > -.35f) continue;
            var eye = camera.Center;
            if (candidate.Occludes(eye, point, EdgePrecision * 5)) continue;
            var tolerance = _options.DistanceMetres;
            var maximum = Vector3.Distance(eye, point) + 3 * tolerance;
            if (_index.FirstSurfaceHit(eye, ray, maximum) is { } hit && _charts[hit.Triangle] == chart
                && Vector3.DistanceSquared(hit.Point, reference) <= 9 * tolerance * tolerance && ++confirmations >= 2)
                return true;
        }
        return false;
    }

    private bool OnEdge(AutoMeshSurfaceIndex.Hit hit)
    {
        var bary = Barycentric(_reference[hit.Triangle], hit.Point);
        return Math.Min(bary.X, Math.Min(bary.Y, bary.Z)) <= .0001f;
    }

    private static int SharedVertices(AutoMeshSurfaceIndex.Face a, AutoMeshSurfaceIndex.Face b) =>
        ContainsVertex(b, a.A) + ContainsVertex(b, a.B) + ContainsVertex(b, a.C);

    private static int ContainsVertex(AutoMeshSurfaceIndex.Face face, Vector3 point) =>
        face.A == point || face.B == point || face.C == point ? 1 : 0;

    private Vector2 Uv(int index, Vector3 point) => Vector2.Clamp(Uv(_reference[index], point), Vector2.Zero, Vector2.One);

    internal static Vector2 Uv(DenseTriangle face, Vector3 point)
    {
        var weight = Barycentric(face, point);
        return face.Ua!.Value * weight.X + face.Ub!.Value * weight.Y + face.Uc!.Value * weight.Z;
    }

    internal static Vector3 Barycentric(DenseTriangle t, Vector3 point)
    {
        var ab = t.B - t.A;
        var ac = t.C - t.A;
        var p = point - t.A;
        var normal = Vector3.Cross(ab, ac);
        var denominator = normal.LengthSquared();
        var b = Vector3.Dot(Vector3.Cross(p, ac), normal) / denominator;
        var c = Vector3.Dot(Vector3.Cross(ab, p), normal) / denominator;
        return new(1 - b - c, b, c);
    }

    internal static AutoMeshSurfaceIndex.Face Face(DenseTriangle t) => new(t.A, t.B, t.C);
    internal static double Area(DenseTriangle t) => .5 * Vector3.Cross(t.B - t.A, t.C - t.A).Length();

    private static (Vector3 Span, Vector3 Centre) Bounds(DenseTriangle[] triangles)
    {
        var min = new Vector3(float.PositiveInfinity);
        var max = new Vector3(float.NegativeInfinity);
        foreach (var t in triangles)
        {
            min = Vector3.Min(min, Vector3.Min(t.A, Vector3.Min(t.B, t.C)));
            max = Vector3.Max(max, Vector3.Max(t.A, Vector3.Max(t.B, t.C)));
        }
        return (max - min, (max + min) / 2);
    }
}
