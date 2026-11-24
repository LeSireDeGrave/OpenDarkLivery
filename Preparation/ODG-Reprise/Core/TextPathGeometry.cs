// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Collections.Immutable;

namespace OpenDarkLivery.Candidate.Core;

public readonly record struct TextPathFrame(Point Position, Point Tangent)
{
    public Point Normal => new(-Tangent.Y, Tangent.X);
}

/// <summary>Document-mm arc-length parameterization of the current contour.
/// Ellipses and round corners retain their analytic geometry. Cubics are integrated
/// adaptively, never flattened according to the viewport scale.</summary>
public sealed class TextPathGeometry
{
    public const double ArcLengthToleranceMm = GeometryIntegration.ArcLengthToleranceMm;
    private readonly Curve[] _curves;
    private readonly double[] _ends;
    public double Length { get; }
    public bool IsClosed { get; }
    public double SignedArea { get; }

    internal InternalTextPath Capture(ITextShape text) => new(_curves.Select(c => c.Definition).ToImmutableArray(),
        IsClosed, new Point(text.PositionX, text.PositionY), text.RotationDegrees);
    internal static TextPathGeometry FromSegments(IEnumerable<TextPathSegment> segments, bool closed) =>
        new(segments.Select(s => new Curve(s)), closed);

    private TextPathGeometry(IEnumerable<Curve> curves, bool closed)
    {
        _curves = curves.Where(c => c.Length > 1e-12).ToArray();
        if (_curves.Length == 0) throw new ArgumentException("Empty contour.");
        IsClosed = closed;
        _ends = new double[_curves.Length];
        for (var i = 0; i < _curves.Length; i++) _ends[i] = Length += _curves[i].Length;
        if (!double.IsFinite(Length)) throw new ArgumentException("Invalid contour length.");
        if (closed)
            SignedArea = _curves.Sum(c => GeometryIntegration.Integrate(t =>
            {
                var p = c.At(t); var d = c.Derivative(t);
                return (p.X * d.Y - p.Y * d.X) / 2;
            }, 0, 1, ArcLengthToleranceMm));
    }

    public static bool CanUse(IShape shape) => shape is not ITextShape and not IGroupShape and not LinkedCloneShape &&
        (shape is CompoundPathShape compound ? compound.Contours.Count == 1 :
            shape is ITypedPathShape || ShapeToPathConverter.CanConvert(shape));

    public static bool TryCreate(IShape? shape, out TextPathGeometry geometry)
    {
        geometry = null!;
        if (shape == null || !CanUse(shape)) return false;
        try { geometry = FromShape(shape); return true; }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException) { return false; }
    }

    internal TextPathGeometry Transformed(DocumentAffine matrix) => matrix.IsIdentity ? this : FromSegments(_curves.Select(c=>c.Definition.Transform(matrix)),IsClosed);
    public static TextPathGeometry FromShape(IShape shape) => FromNativeShape(shape).Transformed(AffineGeometry.EffectiveTransform(shape));
    private static TextPathGeometry FromNativeShape(IShape shape)
    {
        if (!CanUse(shape)) throw new NotSupportedException("The support must have one unambiguous contour.");
        if (shape is CompoundPathShape compound) shape = compound.Contours[0];
        var curves = new List<Curve>();
        void Line(Point a, Point b) => curves.Add(new(new TextPathSegment(TextPathSegmentKind.Line, a, b)));
        void Arc(RoundedCorner corner)
        {
            if (corner.Radius <= GeometryConstants.Tolerance) return;
            var start = corner.StartAngle; var sweep = corner.SweepAngle; var r = corner.Radius;
            curves.Add(new(new TextPathSegment(TextPathSegmentKind.EllipticArc, corner.Center,
                new(r, 0), new(0, r), StartAngle: start, SweepAngle: sweep)));
        }
        if (shape.Type is ShapeType.Circle or ShapeType.Ellipse)
        {
            var center = Lerp(shape.Points[0], shape.Points[1], .5);
            var x = Sub(shape.Points[1], center); var y = Sub(shape.Points[3], center);
            // Top, right, bottom, left in the primitive's own frame.
            for (var i = 0; i < 4; i++)
            {
                var start = -Math.PI / 2 + i * Math.PI / 2;
                curves.Add(new(new TextPathSegment(TextPathSegmentKind.EllipticArc, center, x, y,
                    StartAngle: start, SweepAngle: Math.PI / 2)));
            }
            return new(curves, true);
        }
        if (shape is ITypedPathShape path)
        {
            var corners = path.RoundedGeometry.Corners;
            for (var i = 0; i < path.Segments.Count; i++)
            {
                var next = (i + 1) % corners.Count;
                var a = corners[i].TangentOut; var b = corners[next].TangentIn;
                if (path.Segments[i] is PathCubicBezierSegment cubic)
                {
                    var c1 = cubic.Control1; var c2 = cubic.Control2;
                    curves.Add(new(new TextPathSegment(TextPathSegmentKind.Cubic, a, c1, c2, b)));
                }
                else Line(a, b);
                Arc(corners[next]);
            }
            return new(curves, path.IsClosed);
        }
        if (shape is IRoundedPolygonShape rounded)
        {
            var corners = rounded.RoundedGeometry.Corners;
            for (var i = 0; i < corners.Count; i++)
            {
                var next = (i + 1) % corners.Count;
                Line(corners[i].TangentOut, corners[next].TangentIn); Arc(corners[next]);
            }
            return new(curves, true);
        }
        var closed = ShapeTopologyInspector.GetTopology(shape) == ShapeTopology.Closed;
        for (var i = 0; i < shape.Points.Count - (closed ? 0 : 1); i++)
            Line(shape.Points[i], shape.Points[(i + 1) % shape.Points.Count]);
        return new(curves, closed);
    }

    /// <summary>Closed distances wrap. Open overflow continues along the endpoint
    /// tangent, keeping characters visible rather than silently truncating them.</summary>
    public TextPathFrame AtDistance(double distance)
    {
        if (!double.IsFinite(distance)) throw new ArgumentOutOfRangeException(nameof(distance));
        if (IsClosed) distance = Wrap(distance, Length);
        if (distance < 0) return Extend(_curves[0].Frame(0), distance);
        if (distance > Length) return Extend(_curves[^1].Frame(1), distance - Length);
        var i = Array.BinarySearch(_ends, distance);
        if (i < 0) i = ~i;
        i = Math.Min(i, _curves.Length - 1);
        var local = distance - (i == 0 ? 0 : _ends[i - 1]);
        return _curves[i].Frame(_curves[i].ParameterAtLength(local));
    }

    public double ClosestDistance(Point target)
    {
        var best = double.PositiveInfinity; var result = 0d; var start = 0d;
        foreach (var curve in _curves)
        {
            const int samples = 64;
            var distances = Enumerable.Range(0, samples + 1).Select(i => curve.At((double)i / samples).DistanceTo(target)).ToArray();
            for (var i = 0; i <= samples; i++)
            {
                if (i > 0 && distances[i] > distances[i - 1] || i < samples && distances[i] > distances[i + 1]) continue;
                var left = Math.Max(0, (i - 1d) / samples); var right = Math.Min(1, (i + 1d) / samples);
                for (var j = 0; j < 60; j++)
                {
                    var a = left + (right - left) / 3; var b = right - (right - left) / 3;
                    if (curve.At(a).DistanceTo(target) < curve.At(b).DistanceTo(target)) right = b; else left = a;
                }
                var t = (left + right) / 2; var d = curve.At(t).DistanceTo(target);
                if (d < best) { best = d; result = start + curve.LengthTo(t); }
            }
            start += curve.Length;
        }
        return IsClosed ? Wrap(result, Length) : result;
    }

    public static double Wrap(double value, double length) => ((value % length) + length) % length;
    public static TextPathFrame Extend(TextPathFrame frame, double distance) => frame with { Position = Add(frame.Position, Mul(frame.Tangent, distance)) };
    internal static Point Add(Point a, Point b) => new(a.X + b.X, a.Y + b.Y);
    internal static Point Sub(Point a, Point b) => new(a.X - b.X, a.Y - b.Y);
    internal static Point Mul(Point a, double s) => new(a.X * s, a.Y * s);
    private static Point Lerp(Point a, Point b, double t) => Add(a, Mul(Sub(b, a), t));

    private sealed class Curve
    {
        private const int Stations = GeometryIntegration.Stations;
        private readonly double[] _lengths = new double[Stations + 1];
        public readonly Func<double, Point> At, Derivative;
        public TextPathSegment Definition { get; }
        public double Length { get; }
        public Curve(TextPathSegment definition)
        {
            Definition = definition;
            At = definition.At; Derivative = definition.Derivative;
            for (var i = 1; i <= Stations; i++)
                _lengths[i] = _lengths[i - 1] + Integral((i - 1d) / Stations, (double)i / Stations);
            Length = _lengths[Stations];
        }
        private double Integral(double a, double b) => GeometryIntegration.SpeedIntegral(
            Derivative, a, b, ArcLengthToleranceMm / Stations);
        public double LengthTo(double t)
        {
            var i = Math.Min(Stations, (int)(t * Stations));
            return _lengths[i] + (i == Stations ? 0 : Integral((double)i / Stations, t));
        }
        public double ParameterAtLength(double distance)
        {
            if (distance <= 0) return 0; if (distance >= Length) return 1;
            var station = Array.BinarySearch(_lengths, distance);
            if (station >= 0) return (double)station / Stations;
            station = ~station;
            var lo = (station - 1d) / Stations; var hi = (double)station / Stations;
            var t = lo + (hi - lo) * (distance - _lengths[station - 1]) / (_lengths[station] - _lengths[station - 1]);
            for (var i = 0; i < 48; i++)
            {
                var error = LengthTo(t) - distance;
                if (Math.Abs(error) <= ArcLengthToleranceMm) return t;
                if (error > 0) hi = t; else lo = t;
                var d = Derivative(t); var speed = Math.Sqrt(d.X * d.X + d.Y * d.Y);
                var next = speed > 1e-12 ? t - error / speed : double.NaN;
                t = next > lo && next < hi ? next : (lo + hi) / 2;
            }
            return t;
        }
        public TextPathFrame Frame(double t)
        {
            var d = Derivative(t); var length = Math.Sqrt(d.X * d.X + d.Y * d.Y);
            if (length < 1e-12)
            {
                d = Sub(At(Math.Min(1, t + 1e-6)), At(Math.Max(0, t - 1e-6)));
                length = Math.Sqrt(d.X * d.X + d.Y * d.Y);
            }
            return new(At(t), length > 1e-12 ? Mul(d, 1 / length) : new(1, 0));
        }
    }

}
