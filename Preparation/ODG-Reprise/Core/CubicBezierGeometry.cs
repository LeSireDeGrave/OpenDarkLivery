// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Pure world-mm geometry for one canonical cubic Bézier segment.</summary>
public static class CubicBezierGeometry
{
    public const double DefaultToleranceMm = 0.001;
    private const int MaximumSubdivisionDepth = 32;

    public static Point Evaluate(Point p0, Point c1, Point c2, Point p1, double t)
    {
        Validate(p0, nameof(p0)); Validate(c1, nameof(c1)); Validate(c2, nameof(c2)); Validate(p1, nameof(p1));
        if (!double.IsFinite(t) || t < 0 || t > 1) throw new ArgumentOutOfRangeException(nameof(t));
        var u = 1 - t; var uu = u * u; var tt = t * t;
        return new Point(uu * u * p0.X + 3 * uu * t * c1.X + 3 * u * tt * c2.X + tt * t * p1.X,
            uu * u * p0.Y + 3 * uu * t * c1.Y + 3 * u * tt * c2.Y + tt * t * p1.Y);
    }

    public static ShapeBounds Bounds(Point p0, Point c1, Point c2, Point p1)
    {
        Validate(p0, nameof(p0)); Validate(c1, nameof(c1)); Validate(c2, nameof(c2)); Validate(p1, nameof(p1));
        var points = new List<Point> { p0, p1 };
        foreach (var t in Extrema(p0.X, c1.X, c2.X, p1.X)) points.Add(Evaluate(p0, c1, c2, p1, t));
        foreach (var t in Extrema(p0.Y, c1.Y, c2.Y, p1.Y)) points.Add(Evaluate(p0, c1, c2, p1, t));
        return new ShapeBounds(points.Min(p => p.X), points.Min(p => p.Y), points.Max(p => p.X), points.Max(p => p.Y));
    }

    public static IReadOnlyList<Point> Tessellate(Point p0, Point c1, Point c2, Point p1,
        double tolerance = DefaultToleranceMm)
    {
        ValidateTolerance(tolerance); Validate(p0, nameof(p0)); Validate(c1, nameof(c1)); Validate(c2, nameof(c2)); Validate(p1, nameof(p1));
        var result = new List<Point> { p0 };
        Subdivide(p0, c1, c2, p1, tolerance, 0, result);
        return result;
    }

    public static double Length(Point p0, Point c1, Point c2, Point p1, double tolerance = GeometryIntegration.ArcLengthToleranceMm)
    {
        ValidateTolerance(tolerance); Validate(p0, nameof(p0)); Validate(c1, nameof(c1)); Validate(c2, nameof(c2)); Validate(p1, nameof(p1));
        var segment = new TextPathSegment(TextPathSegmentKind.Cubic, p0, c1, c2, p1);
        return GeometryIntegration.ArcLength(segment.Derivative, tolerance);
    }

    public static CubicBezierSubdivision SubdivideAt(Point p0, Point c1, Point c2, Point p1, double t)
    {
        Validate(p0, nameof(p0)); Validate(c1, nameof(c1)); Validate(c2, nameof(c2)); Validate(p1, nameof(p1));
        if (!double.IsFinite(t) || t <= 0 || t >= 1) throw new ArgumentOutOfRangeException(nameof(t));
        var a = Lerp(p0, c1, t); var b = Lerp(c1, c2, t); var c = Lerp(c2, p1, t);
        var d = Lerp(a, b, t); var e = Lerp(b, c, t); var point = Lerp(d, e, t);
        return new CubicBezierSubdivision(point, a, d, e, c);
    }

    public static double FindClosestParameter(Point p0, Point c1, Point c2, Point p1, Point target)
    {
        Validate(target, nameof(target));
        const int samples = 64;
        var best = 0; var bestDistance = double.PositiveInfinity;
        for (var i = 0; i <= samples; i++)
        {
            var distance = SquaredDistance(Evaluate(p0, c1, c2, p1, i / (double)samples), target);
            if (distance < bestDistance) { bestDistance = distance; best = i; }
        }
        var left = Math.Max(0, (best - 1d) / samples); var right = Math.Min(1, (best + 1d) / samples);
        for (var i = 0; i < 48; i++)
        {
            var first = left + (right - left) / 3; var second = right - (right - left) / 3;
            if (SquaredDistance(Evaluate(p0, c1, c2, p1, first), target) <=
                SquaredDistance(Evaluate(p0, c1, c2, p1, second), target)) right = second; else left = first;
        }
        return (left + right) / 2;
    }

    private static Point Lerp(Point a, Point b, double t) =>
        new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);
    private static double SquaredDistance(Point a, Point b)
    { var dx = a.X - b.X; var dy = a.Y - b.Y; return dx * dx + dy * dy; }

    internal static IEnumerable<double> Extrema(double p0, double c1, double c2, double p1,
        double coefficientTolerance = GeometryConstants.Tolerance)
    {
        var a = -p0 + 3 * c1 - 3 * c2 + p1;
        var b = 2 * (p0 - 2 * c1 + c2);
        var c = c1 - p0;
        if (Math.Abs(a) <= coefficientTolerance)
        {
            if (Math.Abs(b) > coefficientTolerance) { var t = -c / b; if (t > 0 && t < 1) yield return t; }
            yield break;
        }
        var discriminant = b * b - 4 * a * c;
        if (discriminant < 0) yield break;
        var root = Math.Sqrt(discriminant);
        var first = (-b + root) / (2 * a); var second = (-b - root) / (2 * a);
        if(coefficientTolerance==0)
        {
            // Intersection callers need small coefficients retained. The stable
            // quadratic formula avoids cancellation when the cubic term is tiny.
            var q=-.5*(b+Math.CopySign(root,b));
            first=q/a;second=q==0?first:c/q;
        }
        if (first > 0 && first < 1) yield return first;
        if (second > 0 && second < 1 && Math.Abs(second - first) > coefficientTolerance) yield return second;
    }

    private static void Subdivide(Point p0, Point c1, Point c2, Point p1, double tolerance, int depth, List<Point> result)
    {
        if (depth >= MaximumSubdivisionDepth || Math.Max(DistanceToLine(c1, p0, p1), DistanceToLine(c2, p0, p1)) <= tolerance)
        { result.Add(p1); return; }
        var a = Mid(p0, c1); var b = Mid(c1, c2); var c = Mid(c2, p1);
        var d = Mid(a, b); var e = Mid(b, c); var middle = Mid(d, e);
        Subdivide(p0, a, d, middle, tolerance, depth + 1, result);
        Subdivide(middle, e, c, p1, tolerance, depth + 1, result);
    }
    private static Point Mid(Point a, Point b) => new((a.X + b.X) / 2, (a.Y + b.Y) / 2);
    private static double DistanceToLine(Point point, Point start, Point end)
    {
        var dx = end.X - start.X; var dy = end.Y - start.Y;
        var length = Math.Sqrt(dx * dx + dy * dy);
        return length <= GeometryConstants.Tolerance ? point.DistanceTo(start) :
            Math.Abs(dy * point.X - dx * point.Y + end.X * start.Y - end.Y * start.X) / length;
    }
    private static void Validate(Point point, string name)
    { if (!double.IsFinite(point.X) || !double.IsFinite(point.Y)) throw new ArgumentOutOfRangeException(name); }
    private static void ValidateTolerance(double tolerance)
    { if (!double.IsFinite(tolerance) || tolerance <= 0) throw new ArgumentOutOfRangeException(nameof(tolerance)); }
}

public readonly record struct CubicBezierSubdivision(Point Point, Point LeftControl1, Point LeftControl2,
    Point RightControl1, Point RightControl2);
