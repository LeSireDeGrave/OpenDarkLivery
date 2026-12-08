// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record DenseSeamBenchmark(int ReferencePairs, int MatchedPairs,
    double? MedianMillimetres, double? P95Millimetres);

internal static class AutoMeshDecorationSeams
{
    private readonly record struct ChartEdge(Vector2 Start, Vector2 End, Vector2 Inside);

    internal static Dictionary<string, DenseSeamBenchmark> Compare(DenseTarget target,
        IReadOnlyList<DenseTriangle> reference, IReadOnlyDictionary<string, DenseTriangle[]> models, CancellationToken token)
    {
        var (truth, ambiguous) = AutoMeshDenseQualification.SampleAtlas(target, reference, token);
        var edges = new Dictionary<(Vector3, Vector3), ChartEdge>();
        var pairs = new HashSet<(int A, int B)>();
        foreach (var face in reference)
        {
            token.ThrowIfCancellationRequested();
            if (face.Ua is not { } a || face.Ub is not { } b || face.Uc is not { } c) continue;
            Edge(face.A, face.B, a, b, c);
            Edge(face.B, face.C, b, c, a);
            Edge(face.C, face.A, c, a, b);
        }

        var results = new Dictionary<string, DenseSeamBenchmark>(StringComparer.Ordinal);
        foreach (var (name, model) in models)
        {
            var (points, overlaps) = AutoMeshDenseQualification.SampleAtlas(target, model, token);
            var errors = new List<float>();
            foreach (var (a, b) in pairs)
            {
                if (overlaps[a] || overlaps[b] || points[a] is not { } first || points[b] is not { } second) continue;
                errors.Add(Vector3.Distance(first - second, truth[a]!.Value - truth[b]!.Value) * 1000);
            }
            errors.Sort();
            results.Add(name, new(pairs.Count, errors.Count, Quantile(.50), Quantile(.95)));

            double? Quantile(double rank) => errors.Count == 0 ? null : errors[(int)Math.Ceiling(rank * errors.Count) - 1];
        }
        return results;

        void Edge(Vector3 start, Vector3 end, Vector2 uvStart, Vector2 uvEnd, Vector2 uvInside)
        {
            if (start == end) return;
            if ((start.X, start.Y, start.Z).CompareTo((end.X, end.Y, end.Z)) > 0)
                (start, end, uvStart, uvEnd) = (end, start, uvEnd, uvStart);
            var key = (start, end);
            var current = new ChartEdge(uvStart, uvEnd, uvInside);
            if (edges.TryAdd(key, current)) return;
            var previous = edges[key];
            if (Vector2.DistanceSquared(previous.Start, current.Start) < 1e-10f
                && Vector2.DistanceSquared(previous.End, current.End) < 1e-10f) return;
            for (var i = 1; i < 4; i++)
            {
                var a = Cell(previous, i * .25f);
                var b = Cell(current, i * .25f);
                if (a >= 0 && b >= 0 && a != b) pairs.Add((Math.Min(a, b), Math.Max(a, b)));
            }
        }

        int Cell(ChartEdge edge, float fraction)
        {
            var size = new Vector2(target.Width, target.Height);
            var mid = Vector2.Lerp(edge.Start, edge.End, fraction);
            var toward = (edge.Inside - mid) * size;
            if (toward.LengthSquared() <= 1e-6f) return -1;
            var offset = Vector2.Normalize(toward) * Math.Min(target.CellSize, toward.Length() * .5f) / size;
            var p = (mid + offset) * size / target.CellSize;
            var x = (int)MathF.Floor(p.X);
            var y = (int)MathF.Floor(p.Y);
            if ((uint)x >= target.Columns || (uint)y >= target.Rows) return -1;
            var id = y * target.Columns + x;
            var sample = target.Uv(id);
            if (!AutoMeshRasterWire.Inside(sample, edge.Start, edge.End, edge.Inside)
                && !AutoMeshRasterWire.Inside(sample, edge.End, edge.Start, edge.Inside)) return -1;
            return !ambiguous[id] && truth[id].HasValue ? id : -1;
        }
    }
}
