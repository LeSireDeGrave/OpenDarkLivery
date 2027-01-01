// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

public enum StrokeCap { Butt, Round, Square }
public enum StrokeJoin { Miter, Round, Bevel }
public enum StrokeDashStyle { Solid, Dashed, Dotted, DashDot, Custom }
public enum StrokeMarker { None, Arrow, OpenArrow, Circle, Square, Diamond }

/// <summary>Appearance of an open vector axis, expressed exclusively in world millimetres.</summary>
public sealed class StrokeStyle
{
    public const double DefaultWidth = 0.5;
    public const double MinWidth = 0.01;
    public const double MaxWidth = 100;
    public const double DefaultMarkerSize = 5;
    public const double MinMarkerSize = 0.1;
    public const double MaxMarkerSize = 1_000;
    public const int MaxDashPatternEntries = 64;

    private double _width = DefaultWidth;
    private double _miterLimit = 10;
    private double _dashOffset;
    private double _markerSize = DefaultMarkerSize;
    private double[] _dashPattern = Array.Empty<double>();

    public bool IsEnabled { get; set; } = true;
    internal InkKey? Key {get;set;}
    private VectorColor _color=VectorColor.Black;
    public VectorColor Color {get=>_color;set{_color=value;Key=null;}}

    public double Width { get => _width; set => _width = ValidateRange(value, MinWidth, MaxWidth, nameof(Width)); }
    public StrokeCap Cap { get; set; } = StrokeCap.Round;
    public StrokeJoin LineJoin { get; set; } = StrokeJoin.Miter;
    // Dimensionless ratio, not a width. The upper bound is the finite range of the float renderer.
    public double MiterLimit
    {
        get => _miterLimit;
        set => _miterLimit = double.IsFinite(value) && value >= 1 && value <= float.MaxValue
            ? value : throw new ArgumentOutOfRangeException(nameof(MiterLimit));
    }
    public StrokeDashStyle DashStyle { get; set; }
    public IReadOnlyList<double> DashPattern
    {
        get => _dashPattern;
        set => _dashPattern = ValidatePattern(value).ToArray();
    }
    public double DashOffset
    {
        get => _dashOffset;
        set => _dashOffset = double.IsFinite(value) ? value : throw new ArgumentOutOfRangeException(nameof(DashOffset));
    }
    public StrokeMarker StartMarker { get; set; }
    public StrokeMarker EndMarker { get; set; }
    public double MarkerSize { get => _markerSize; set => _markerSize = ValidateRange(value, MinMarkerSize, MaxMarkerSize, nameof(MarkerSize)); }

    public IReadOnlyList<double> EffectiveDashPattern => DashStyle switch
    {
        StrokeDashStyle.Solid => Array.Empty<double>(),
        StrokeDashStyle.Dashed => new[] { 5d, 2d },
        StrokeDashStyle.Dotted => new[] { MinWidth, 2d },
        StrokeDashStyle.DashDot => new[] { 5d, 2d, MinWidth, 2d },
        StrokeDashStyle.Custom => _dashPattern,
        _ => throw new InvalidOperationException("Style de tiret inconnu.")
    };

    public StrokeStyle Clone()
    {
        var clone = new StrokeStyle { IsEnabled = IsEnabled, Color = Color, Key=Key, Width = Width, Cap = Cap, LineJoin = LineJoin, MiterLimit = MiterLimit, DashStyle = DashStyle,
            DashOffset = DashOffset, StartMarker = StartMarker, EndMarker = EndMarker, MarkerSize = MarkerSize };
        if (_dashPattern.Length > 0) clone.DashPattern = _dashPattern;
        return clone;
    }

    public void Validate()
    {
        _ = ValidateRange(Width, MinWidth, MaxWidth, nameof(Width));
        MiterLimit = MiterLimit;
        if (!Enum.IsDefined(LineJoin)) throw new ArgumentOutOfRangeException(nameof(LineJoin));
        _ = ValidateRange(MarkerSize, MinMarkerSize, MaxMarkerSize, nameof(MarkerSize));
        if (!Enum.IsDefined(Cap) || !Enum.IsDefined(DashStyle) || !Enum.IsDefined(StartMarker) || !Enum.IsDefined(EndMarker))
            throw new ArgumentOutOfRangeException(nameof(StrokeStyle), "Une valeur d'énumération du trait est inconnue.");
        if (!double.IsFinite(DashOffset)) throw new ArgumentOutOfRangeException(nameof(DashOffset));
        if (DashStyle == StrokeDashStyle.Custom) _ = ValidatePattern(_dashPattern);
    }

    private static IEnumerable<double> ValidatePattern(IEnumerable<double>? pattern)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        var values = pattern.ToArray();
        if (values.Length == 0 || values.Length > MaxDashPatternEntries || values.Any(value => !double.IsFinite(value) || value <= 0 || value > GeometryConstants.MaxCoordinate))
            throw new ArgumentOutOfRangeException(nameof(pattern), "Le motif personnalisé doit contenir de 1 à 64 longueurs positives finies.");
        return values;
    }

    private static double ValidateRange(double value, double min, double max, string name) =>
        double.IsFinite(value) && value >= min && value <= max ? value : throw new ArgumentOutOfRangeException(name);
}

public readonly record struct StrokeSegment(Point Start, Point End);
public sealed record StrokeMarkerGeometry(StrokeMarker Kind, IReadOnlyList<Point> Points, Point Center, double Radius, bool IsClosed, bool IsFilled);

/// <summary>Single source of truth for visible stroke segments, markers, bounds and hit-testing.</summary>
public static class StrokeGeometry
{
    public static IReadOnlyList<StrokeSegment> VisibleSegments(ILineShape line)
    {
        var start = line.Points[0]; var end = line.Points[1]; var length = start.DistanceTo(end);
        var pattern = line.Stroke.EffectiveDashPattern;
        if (pattern.Count == 0) return new[] { new StrokeSegment(start, end) };
        var ux = (end.X - start.X) / length; var uy = (end.Y - start.Y) / length;
        var cycle = pattern.Sum(); var position = -Modulo(line.Stroke.DashOffset, cycle); var index = 0;
        while (position + pattern[index] <= 0) { position += pattern[index]; index = (index + 1) % pattern.Count; }
        var result = new List<StrokeSegment>();
        while (position < length)
        {
            var next = position + pattern[index];
            if (index % 2 == 0 && next > 0)
            {
                var a = Math.Max(0, position); var b = Math.Min(length, next);
                if (b > a) result.Add(new StrokeSegment(new Point(start.X + ux * a, start.Y + uy * a), new Point(start.X + ux * b, start.Y + uy * b)));
            }
            position = next; index = (index + 1) % pattern.Count;
        }
        return result;
    }

    public static StrokeMarkerGeometry? Marker(ILineShape line, bool start)
    {
        var kind = start ? line.Stroke.StartMarker : line.Stroke.EndMarker;
        if (kind == StrokeMarker.None) return null;
        var tip = line.Points[start ? 0 : 1]; var other = line.Points[start ? 1 : 0];
        var length = tip.DistanceTo(other); var ux = (tip.X - other.X) / length; var uy = (tip.Y - other.Y) / length;
        var px = -uy; var py = ux; var size = line.Stroke.MarkerSize; var back = new Point(tip.X - ux * size, tip.Y - uy * size);
        return kind switch
        {
            StrokeMarker.Arrow => new(kind, new[] { tip, new Point(back.X + px * size * .45, back.Y + py * size * .45), new Point(back.X - px * size * .45, back.Y - py * size * .45) }, tip, 0, true, true),
            StrokeMarker.OpenArrow => new(kind, new[] { new Point(back.X + px * size * .45, back.Y + py * size * .45), tip, new Point(back.X - px * size * .45, back.Y - py * size * .45) }, tip, 0, false, false),
            StrokeMarker.Circle => new(kind, Array.Empty<Point>(), new Point(tip.X - ux * size / 2, tip.Y - uy * size / 2), size / 2, true, true),
            StrokeMarker.Square => Polygon(kind, tip, ux, uy, px, py, size, false),
            StrokeMarker.Diamond => Polygon(kind, tip, ux, uy, px, py, size, true),
            _ => null
        };
    }

    public static ShapeBounds Bounds(ILineShape line)
    {
        if (!line.Stroke.IsEnabled)
        {
            var a = line.Points[0]; var b = line.Points[1];
            return new ShapeBounds(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));
        }
        var start = line.Points[0]; var end = line.Points[1]; var length = start.DistanceTo(end);
        var ux = (end.X - start.X) / length; var uy = (end.Y - start.Y) / length;
        var px = -uy; var py = ux; var half = line.Stroke.Width / 2;
        var along = line.Stroke.Cap == StrokeCap.Square ? half : 0;
        var points = new List<Point>
        {
            new(start.X - ux * along + px * half, start.Y - uy * along + py * half),
            new(start.X - ux * along - px * half, start.Y - uy * along - py * half),
            new(end.X + ux * along + px * half, end.Y + uy * along + py * half),
            new(end.X + ux * along - px * half, end.Y + uy * along - py * half)
        };
        if (line.Stroke.Cap == StrokeCap.Round)
        {
            points.Add(new Point(start.X - half, start.Y - half)); points.Add(new Point(start.X + half, start.Y + half));
            points.Add(new Point(end.X - half, end.Y - half)); points.Add(new Point(end.X + half, end.Y + half));
        }
        foreach (var marker in new[] { Marker(line, true), Marker(line, false) }.Where(marker => marker != null))
        {
            points.AddRange(marker!.Points);
            if (marker.Radius > 0) { points.Add(new Point(marker.Center.X - marker.Radius, marker.Center.Y - marker.Radius)); points.Add(new Point(marker.Center.X + marker.Radius, marker.Center.Y + marker.Radius)); }
        }
        return new ShapeBounds(points.Min(p => p.X), points.Min(p => p.Y), points.Max(p => p.X), points.Max(p => p.Y));
    }

    public static bool HitTest(ILineShape line, Point point, double editingTolerance)
    {
        if (!line.Stroke.IsEnabled) return false;
        var tolerance = line.Stroke.Width / 2 + editingTolerance;
        if (VisibleSegments(line).Any(segment => ShapeHitTester.DistanceToSegment(point, segment.Start, segment.End) <= tolerance)) return true;
        return new[] { Marker(line, true), Marker(line, false) }.Any(marker => marker != null && HitMarker(marker, point, editingTolerance));
    }

    public static double DistanceToVisibleGeometry(ILineShape line, Point point)
    {
        if (!line.Stroke.IsEnabled) return double.PositiveInfinity;
        var distance = VisibleSegments(line).Min(segment =>
            Math.Max(0, ShapeHitTester.DistanceToSegment(point, segment.Start, segment.End) - line.Stroke.Width / 2));
        foreach (var marker in new[] { Marker(line, true), Marker(line, false) }.Where(marker => marker != null))
        {
            if (HitMarker(marker!, point, 0)) return 0;
            if (marker!.Radius > 0) distance = Math.Min(distance, Math.Max(0, marker.Center.DistanceTo(point) - marker.Radius));
            else
            {
                for (var index = 1; index < marker.Points.Count; index++)
                    distance = Math.Min(distance, ShapeHitTester.DistanceToSegment(point, marker.Points[index - 1], marker.Points[index]));
                if (marker.IsClosed) distance = Math.Min(distance, ShapeHitTester.DistanceToSegment(point, marker.Points[^1], marker.Points[0]));
            }
        }
        return distance;
    }

    private static bool HitMarker(StrokeMarkerGeometry marker, Point point, double tolerance)
    {
        if (marker.Radius > 0) return marker.Center.DistanceTo(point) <= marker.Radius + tolerance;
        if (marker.IsClosed && IsInside(marker.Points, point)) return true;
        for (var i = 1; i < marker.Points.Count; i++) if (ShapeHitTester.DistanceToSegment(point, marker.Points[i - 1], marker.Points[i]) <= tolerance) return true;
        return marker.IsClosed && ShapeHitTester.DistanceToSegment(point, marker.Points[^1], marker.Points[0]) <= tolerance;
    }

    private static bool IsInside(IReadOnlyList<Point> polygon, Point point)
    {
        var inside = false;
        for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
            if ((polygon[i].Y > point.Y) != (polygon[j].Y > point.Y) && point.X < (polygon[j].X - polygon[i].X) * (point.Y - polygon[i].Y) / (polygon[j].Y - polygon[i].Y) + polygon[i].X) inside = !inside;
        return inside;
    }

    private static StrokeMarkerGeometry Polygon(StrokeMarker kind, Point tip, double ux, double uy, double px, double py, double size, bool diamond)
    {
        var center = new Point(tip.X - ux * size / 2, tip.Y - uy * size / 2);
        var points = diamond
            ? new[] { tip, new Point(center.X + px * size / 2, center.Y + py * size / 2), new Point(tip.X - ux * size, tip.Y - uy * size), new Point(center.X - px * size / 2, center.Y - py * size / 2) }
            : new[] { new Point(center.X + ux * size / 2 + px * size / 2, center.Y + uy * size / 2 + py * size / 2), new Point(center.X + ux * size / 2 - px * size / 2, center.Y + uy * size / 2 - py * size / 2), new Point(center.X - ux * size / 2 - px * size / 2, center.Y - uy * size / 2 - py * size / 2), new Point(center.X - ux * size / 2 + px * size / 2, center.Y - uy * size / 2 + py * size / 2) };
        return new(kind, points, center, 0, true, true);
    }

    private static double Modulo(double value, double divisor) => (value % divisor + divisor) % divisor;
}
