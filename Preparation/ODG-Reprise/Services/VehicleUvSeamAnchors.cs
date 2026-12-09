// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Numerics;

namespace OpenDarkLivery.Candidate.Services;

internal sealed class VehicleUvSeamAnchors
{
    private readonly Dictionary<(Vector3 A, Vector3 B), (int First, int Second)> _seams = [];
    private readonly Dictionary<(long X, long Y, long Z), List<Vector3>> _vertices = [];
    private readonly float _radius;
    private readonly float _ambiguity;

    internal readonly record struct Alignment(Vector3 Start, Vector3 Delta, Vector3 FirstOffset, Vector3 SecondOffset,
        int FirstChart, int SecondChart)
    {
        internal Vector3 Convert(Vector3 point)
        {
            var along = Math.Clamp(Vector3.Dot(point - Start, Delta) / Delta.LengthSquared(), 0, 1);
            return point + Vector3.Lerp(FirstOffset, SecondOffset, along);
        }

        internal bool Covers(int chart) => chart == FirstChart || chart == SecondChart;
    }

    internal VehicleUvSeamAnchors(DenseTriangle[] reference, int[] charts, float radius, float ambiguity)
    {
        _radius = radius;
        _ambiguity = ambiguity;
        var borders = new Dictionary<(Vector3, Vector3), (int Chart, bool Reversed, int Count)>();
        for (var i = 0; i < reference.Length; i++)
        {
            if (charts[i] < 0) continue;
            var t = reference[i];
            AddEdge(t.A, t.B, charts[i]);
            AddEdge(t.B, t.C, charts[i]);
            AddEdge(t.C, t.A, charts[i]);
        }
        var registered = new HashSet<Vector3>();
        foreach (var (a, b) in _seams.Keys)
        {
            AddVertex(a);
            AddVertex(b);
        }

        void AddEdge(Vector3 a, Vector3 b, int chart)
        {
            if (a == b) return;
            var reverse = Compare(a, b) > 0;
            var edge = reverse ? (b, a) : (a, b);
            if (!borders.TryGetValue(edge, out var first))
            {
                borders.Add(edge, (chart, reverse, 1));
                return;
            }
            if (first.Count == 1 && first.Chart != chart && first.Reversed != reverse)
                _seams.Add(edge, (first.Chart, chart));
            else
                _seams.Remove(edge);
            borders[edge] = (first.Chart, first.Reversed, first.Count + 1);
        }

        void AddVertex(Vector3 point)
        {
            if (!registered.Add(point)) return;
            var key = Cell(point);
            if (!_vertices.TryGetValue(key, out var bin)) _vertices.Add(key, bin = []);
            bin.Add(point);
        }
    }

    internal Alignment? Find(DenseTriangle face)
    {
        if (_seams.Count == 0) return null;
        var a = Closest(face.A);
        var b = Closest(face.B);
        var c = Closest(face.C);
        Alignment? best = null;
        var support = 0f;
        Edge(face.A, face.B, a, b);
        Edge(face.B, face.C, b, c);
        Edge(face.C, face.A, c, a);
        return best;

        void Edge(Vector3 start, Vector3 end, Vector3? first, Vector3? second)
        {
            if (first is not { } x || second is not { } y || x == y) return;
            var key = Compare(x, y) < 0 ? (x, y) : (y, x);
            if (!_seams.TryGetValue(key, out var charts)) return;
            var delta = end - start;
            var length = delta.LengthSquared();
            if (length <= support || Vector3.Dot(delta, y - x) <= 0) return;
            support = length;
            best = new(start, delta, x - start, y - end, charts.First, charts.Second);
        }
    }

    private Vector3? Closest(Vector3 point)
    {
        var (x, y, z) = Cell(point);
        var nearest = _radius;
        var next = float.PositiveInfinity;
        Vector3? candidate = null;
        for (var dx = -1; dx <= 1; dx++)
        for (var dy = -1; dy <= 1; dy++)
        for (var dz = -1; dz <= 1; dz++)
        {
            if (!_vertices.TryGetValue((x + dx, y + dy, z + dz), out var bin)) continue;
            foreach (var vertex in bin)
            {
                var distance = Vector3.Distance(point, vertex);
                if (distance < nearest)
                {
                    if (candidate.HasValue) next = nearest;
                    nearest = distance;
                    candidate = vertex;
                }
                else if (distance < next) next = distance;
            }
        }
        return next - nearest <= _ambiguity ? null : candidate;
    }

    private (long, long, long) Cell(Vector3 point) =>
        ((long)Math.Floor(point.X / (double)_radius), (long)Math.Floor(point.Y / (double)_radius),
            (long)Math.Floor(point.Z / (double)_radius));

    private static int Compare(Vector3 a, Vector3 b) => (a.X, a.Y, a.Z).CompareTo((b.X, b.Y, b.Z));
}
