// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Certificates over the exact dyadic values of the stored doubles, not sampled pixels.</summary>
internal static class PathSimplificationCertificate
{
    // Every finite IEEE double is an integer multiple of 2^-1074.
    internal static BigInteger Q(double value)
    {
        if (!double.IsFinite(value)) throw new PathSimplificationException("Coordonnées non finies.");
        var bits = BitConverter.DoubleToInt64Bits(value);
        var exponent = (int)((bits >> 52) & 2047);
        var fraction = bits & 0x000fffffffffffffL;
        var n = exponent == 0 ? new BigInteger(fraction) : new BigInteger(fraction | (1L << 52)) << (exponent - 1);
        return bits < 0 ? -n : n;
    }

    internal readonly record struct P(BigInteger X, BigInteger Y)
    {
        public static P operator +(P a, P b) => new(a.X + b.X, a.Y + b.Y);
        public static P operator -(P a, P b) => new(a.X - b.X, a.Y - b.Y);
        public static P operator *(P p, int k) => new(p.X * k, p.Y * k);
    }
    internal static P Exact(Point p) => new(Q(p.X), Q(p.Y));
    private static BigInteger Cross(P a, P b) => a.X * b.Y - a.Y * b.X;
    private static BigInteger Dot(P a, P b) => a.X * b.X + a.Y * b.Y;
    internal static bool Straight(Point a, Point b, Point c)
    {
        var x = Exact(a); var y = Exact(b); var z = Exact(c);
        return Cross(y - x, z - x).IsZero && Dot(y - x, y - z) <= 0;
    }

    internal static Point[] Controls(PathSegmentState s, Point a, Point b) => s.Kind == PathSegmentKind.Line
        ? new[] { a, b } : new[] { a, s.Control1, s.Control2, b };

    // A strictly monotone projection of the curve follows from nondecreasing
    // Bernstein control projections and distinct projected endpoints.
    internal static bool Monotone(IEnumerable<Point> controls, Point a, Point b)
    {
        var axis = Exact(b) - Exact(a);
        if (axis == default) return false;
        BigInteger? previous = null;
        foreach (var p in controls)
        {
            var projection = Dot(Exact(p), axis);
            if (previous is { } old && projection < old) return false;
            previous = projection;
        }
        return true;
    }
    internal static bool Advances(Point start, Point end, Point axisStart, Point axisEnd) =>
        Dot(Exact(end) - Exact(start), Exact(axisEnd) - Exact(axisStart)) > 0;

    // Degree-three controls with common denominator 3, including exact line elevation.
    private static P[] Cubic(PathSegmentState s, Point a, Point b)
    {
        var x = Exact(a); var y = Exact(b);
        return s.Kind == PathSegmentKind.Line
            ? new[] { x * 3, x * 2 + y, x + y * 2, y * 3 }
            : new[] { x * 3, Exact(s.Control1) * 3, Exact(s.Control2) * 3, y * 3 };
    }
    internal static bool ExactHalf(PathSegmentState left, PathSegmentState right, PathSegmentState candidate, Point a, Point b, Point c)
        => Differences(left, right, candidate, a, b, c).All(p => p == default);

    private static IEnumerable<P> Differences(PathSegmentState left, PathSegmentState right,
        PathSegmentState candidate, Point a, Point b, Point c)
    {
        var p = Cubic(candidate, a, c);
        // de Casteljau at 1/2. All controls have denominator 24, without floating arithmetic.
        var l = new[] { p[0] * 8, (p[0] + p[1]) * 4, (p[0] + p[1] * 2 + p[2]) * 2, p[0] + p[1] * 3 + p[2] * 3 + p[3] };
        var r = new[] { l[3], (p[1] + p[2] * 2 + p[3]) * 2, (p[2] + p[3]) * 4, p[3] * 8 };
        var oldL = Cubic(left, a, b); var oldR = Cubic(right, b, c);
        for (var i = 0; i < 4; i++) { yield return oldL[i] * 8 - l[i]; yield return oldR[i] * 8 - r[i]; }
    }
    internal static double Error(PathSegmentState left, PathSegmentState right, PathSegmentState candidate,
        Point a, Point b, Point c, DocumentAffine matrix)
    {
        var aa = Q(matrix.A); var bb = Q(matrix.B); var cc = Q(matrix.C); var dd = Q(matrix.D);
        var bound = BigInteger.Zero;
        foreach (var p in Differences(left, right, candidate, a, b, c))
        {
            // L1 norm dominates Euclidean distance. Bernstein weights are positive and sum to one.
            var n = BigInteger.Abs(aa * p.X + cc * p.Y) + BigInteger.Abs(bb * p.X + dd * p.Y);
            bound = BigInteger.Max(bound, n);
        }
        // Denominator 24 * 2^2148; round UP both the division and conversion.
        return UpperDyadic((bound + 23) / 24, 2148);
    }
    private static double UpperDyadic(BigInteger n, int exponent)
    {
        if (n.IsZero) return 0;
        var shift = Math.Max(0, checked((int)n.GetBitLength()) - 52);
        var rounded = (n + (BigInteger.One << shift) - 1) >> shift;
        var value = Math.ScaleB((double)rounded, shift - exponent);
        return double.IsFinite(value) ? Math.BitIncrement(value) : double.PositiveInfinity;
    }

    internal sealed class Budget(CancellationToken token)
    {
        private int work;
        internal void Tick()
        {
            token.ThrowIfCancellationRequested();
            if (++work > 100_000) throw new PathSimplificationException("Budget de certification dépassé (100 000 contrôles). Aucun changement appliqué.");
        }
    }

    internal static P[] Hull(IEnumerable<Point> points)
    {
        var input = points.Select(Exact).Distinct().OrderBy(p => p.X).ThenBy(p => p.Y).ToArray();
        if (input.Length < 3) return input;
        var lower = new List<P>(); var upper = new List<P>();
        void Add(List<P> h, P p)
        {
            while (h.Count >= 2 && Cross(h[^1] - h[^2], p - h[^1]) <= 0) h.RemoveAt(h.Count - 1);
            h.Add(p);
        }
        foreach (var p in input) Add(lower, p);
        foreach (var p in input.Reverse()) Add(upper, p);
        return lower.Take(lower.Count - 1).Concat(upper.Take(upper.Count - 1)).ToArray();
    }

    // Exact separating-axis test. A contact is permitted only if its entire
    // possible intersection is ONE explicitly shared endpoint.
    internal static bool Separated(P[] a, P[] b, HashSet<P> allowed, Budget budget)
    {
        budget.Tick();
        foreach (var polygon in new[] { a, b })
        for (var edge = 0; edge < polygon.Length; edge++)
        {
            var d = polygon[(edge + 1) % polygon.Length] - polygon[edge];
            if (d == default) continue;
            foreach (var axis in new[] { d, new P(-d.Y, d.X) })
            {
                var pa = a.Select(p => Dot(p, axis)).ToArray(); var pb = b.Select(p => Dot(p, axis)).ToArray();
                var loA = pa.Min(); var hiA = pa.Max(); var loB = pb.Min(); var hiB = pb.Max();
                if (hiA < loB || hiB < loA) return true;
                if (hiA == loB && Contact(a, pa, hiA, b, pb, loB, allowed)) return true;
                if (hiB == loA && Contact(a, pa, loA, b, pb, hiB, allowed)) return true;
            }
        }
        return false;
    }
    private static bool Contact(P[] a, BigInteger[] pa, BigInteger va, P[] b, BigInteger[] pb, BigInteger vb, HashSet<P> allowed)
    {
        var fa = a.Where((_, i) => pa[i] == va).ToArray(); var fb = b.Where((_, i) => pb[i] == vb).ToArray();
        return fa.Length == 1 && allowed.Contains(fa[0]) && fb.Contains(fa[0]) ||
            fb.Length == 1 && allowed.Contains(fb[0]) && fa.Contains(fb[0]);
    }
}
