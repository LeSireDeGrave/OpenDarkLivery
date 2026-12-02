// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate.Tests;

internal sealed class AutoMeshLossQualification
{
    private readonly record struct Sample(Vector3 Point, double Area, int Cell, string Region);
    internal sealed record Measurement(double AreaSquareMetres, double At10Mm, double At25Mm, double At50Mm,
        double? MedianMillimetres, double? P95Millimetres);
    private readonly Sample[] _sample;
    private readonly AutoMeshSurfaceIndex _reference;
    private readonly DenseTarget _target;
    private readonly Dictionary<string, int[]> _regions;

    internal AutoMeshLossQualification(DenseTriangle[] reference, DenseTarget target, Vector3[] viewingEyes, Vector3[] probeEyes,
        CancellationToken token)
    {
        _target = target;
        _reference = new(reference.Select(t => new AutoMeshSurfaceIndex.Face(t.A, t.B, t.C)));
        var samples = new Sample[reference.Length * 3];
        Parallel.For(0, reference.Length, new ParallelOptions { CancellationToken = token }, i =>
        {
            var t = reference[i];
            var area = Vector3.Cross(t.B - t.A, t.C - t.A).Length() / 6d;
            if (!(area > 0)) return;
            for (var corner = 0; corner < 3; corner++)
            {
                var weight = corner == 0 ? new Vector3(4, 1, 1) / 6 : corner == 1 ? new Vector3(1, 4, 1) / 6 : new Vector3(1, 1, 4) / 6;
                var p = t.A * weight.X + t.B * weight.Y + t.C * weight.Z;
                var cell = t.Ua.HasValue ? Cell(t.Ua.Value * weight.X + t.Ub!.Value * weight.Y + t.Uc!.Value * weight.Z) : -1;
                var scope = viewingEyes.Any(eye => !_reference.Occludes(eye, p, .001f))
                    ? (cell >= 0 ? "Extérieur visible peinturable" : "Extérieur visible sans UV peinture")
                    : probeEyes.Any(eye => !_reference.Occludes(eye, p, .001f))
                        ? (cell >= 0 ? "Occulté peinturable" : "Occulté sans UV peinture")
                        : "Enclos selon les directions sondées";
                samples[3 * i + corner] = new(p, area, cell, scope);
            }
        });
        _sample = samples.Where(s => s.Area > 0).ToArray();
        _regions = _sample.Select((s, i) => (s.Region, i)).GroupBy(s => s.Region)
            .ToDictionary(g => g.Key, g => g.Select(x => x.i).ToArray());
        _regions.Add("Toutes surfaces", Enumerable.Range(0, _sample.Length).ToArray());
    }

    internal object Uv(IEnumerable<DenseCapture> captures, DenseFit fit, IReadOnlyDictionary<string,DenseCamera> cameras,
        DenseFrame referenceFrame, CancellationToken token)
    {
        var views = fit.Report.Views.Where(v => !v.Holdout && v.AzimuthDegrees.HasValue).Select(v => v.View).ToHashSet();
        var observations = captures.Where(c => views.Contains(c.Name)).SelectMany(c => c.Samples)
            .GroupBy(s => s.Key).ToDictionary(g => g.Key, g => g.Count(s => s.Value.Confidence > 0));
        var poses = cameras.Where(p => views.Contains(p.Key)).Select(p => (Camera:p.Value, Eye:referenceFrame.Convert(p.Value.Center))).ToArray();
        var exposed = new bool[_sample.Length];
        Parallel.For(0,exposed.Length,new ParallelOptions { CancellationToken = token },i =>
        {
            var s = _sample[i];
            if (s.Cell < 0) return;
            var world = referenceFrame.Source(s.Point);
            exposed[i] = poses.Any(p => p.Camera.Project(world) is { } pixel && pixel.X >= 0 && pixel.Y >= 0
                && pixel.X < p.Camera.Width && pixel.Y < p.Camera.Height && !_reference.Occludes(p.Eye,s.Point,.001f));
        });
        return _regions.ToDictionary(pair => pair.Key, pair =>
        {
            var samples = pair.Value.Select(id => _sample[id]).Where(s => s.Cell >= 0).ToArray();
            return new
            {
                KeyedArea = samples.Sum(s => s.Area),
                OpticallyExposedArea = pair.Value.Where(i => exposed[i]).Sum(i => _sample[i].Area),
                ExposedButNotDecodedArea = pair.Value.Where(i => exposed[i] && observations.GetValueOrDefault(_sample[i].Cell) == 0)
                    .Sum(i => _sample[i].Area),
                ObservedOrAmbiguousArea = samples.Where(s => observations.ContainsKey(s.Cell)).Sum(s => s.Area),
                DecodedArea = samples.Where(s => observations.GetValueOrDefault(s.Cell) > 0).Sum(s => s.Area),
                MultipleViewsArea = samples.Where(s => observations.GetValueOrDefault(s.Cell) > 1).Sum(s => s.Area),
                AcceptedCellArea = samples.Where(s => fit.Points[s.Cell].HasValue).Sum(s => s.Area)
            };
        });
    }

    internal (Dictionary<string, Measurement> Coverage, object Precision) Cloud(Vector3[] points, CancellationToken token)
    {
        var index = points.Length > 0 ? new AutoMeshSurfaceIndex(points.Select(p => new AutoMeshSurfaceIndex.Face(p,p,p))) : null;
        var precision = new (float Distance, double Area)[points.Length];
        Parallel.For(0, points.Length, new ParallelOptions { CancellationToken = token }, i =>
            precision[i] = (_reference.Nearest(points[i])!.Value.Distance, 1d));
        var error = Measure(precision);
        return (Coverage(index, token), new { Count = points.Length, error.MedianMillimetres, error.P95Millimetres,
            RmsMillimetres = points.Length > 0 ? Math.Sqrt(precision.Average(d => (double)d.Distance * d.Distance)) * 1000 : 0 });
    }

    internal Dictionary<string, Measurement> Mesh(IEnumerable<DenseTriangle> triangles, CancellationToken token)
    {
        var faces = triangles.Select(t => new AutoMeshSurfaceIndex.Face(t.A,t.B,t.C)).ToArray();
        return Coverage(faces.Length > 0 ? new(faces) : null, token);
    }

    private Dictionary<string, Measurement> Coverage(AutoMeshSurfaceIndex? index, CancellationToken token)
    {
        var estimates = new (float Distance, double Area)[_sample.Length];
        Parallel.For(0, estimates.Length, new ParallelOptions { CancellationToken = token }, i =>
            estimates[i] = (index?.Nearest(_sample[i].Point)?.Distance ?? float.PositiveInfinity, _sample[i].Area));
        return _regions.ToDictionary(pair => pair.Key, pair => Measure(pair.Value.Select(i => estimates[i]).ToArray()));
    }

    private static Measurement Measure((float Distance, double Area)[] samples)
    {
        Array.Sort(samples, (a,b) => a.Distance.CompareTo(b.Distance));
        var area = samples.Sum(s => s.Area);
        if (area <= 0) return new(0,0,0,0,null,null);
        double total = 0, near = 0, middle = 0, far = 0;
        float? median = null, p95 = null;
        var medianFound = false;
        foreach (var s in samples)
        {
            total += s.Area;
            if (s.Distance <= .010f) near += s.Area;
            if (s.Distance <= .025f) middle += s.Area;
            if (s.Distance <= .050f) far += s.Area;
            if (!medianFound && total >= area * .50) { median = Mm(s.Distance); medianFound = true; }
            if (total >= area * .95 && p95 == null) p95 = Mm(s.Distance);
        }
        return new(area, near / area, middle / area, far / area, median, p95);

        static float? Mm(float d) => float.IsFinite(d) ? d * 1000 : null;
    }

    private int Cell(Vector2 uv) => Math.Clamp((int)(uv.Y * _target.Height / _target.CellSize), 0, _target.Rows - 1) * _target.Columns
        + Math.Clamp((int)(uv.X * _target.Width / _target.CellSize), 0, _target.Columns - 1);
}
