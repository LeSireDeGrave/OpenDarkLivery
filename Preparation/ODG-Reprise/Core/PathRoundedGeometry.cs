// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Exact typed line/arc traversal derived from logical Path nodes.</summary>
public static class PathRoundedGeometry
{
    public static ShapeBounds Bounds(ITypedPathShape path)
    {
        if (path is not PathShape cachedPath) return ComputeBounds(path);
        var cache = PathGeometryCache.For(cachedPath);
        return cache.Bounds ??= ComputeBounds(path);
    }

    private static ShapeBounds ComputeBounds(ITypedPathShape path)
    {
        using var performance = OpenDarkLivery.Candidate.Core.InteractionPerformance.Measure("PathRoundedGeometry.ComputeBounds");
        var corners = path.RoundedGeometry.Corners;
        var points = new List<Point>();
        var edgeCount = path.IsClosed ? corners.Count : corners.Count - 1;
        for (var edge = 0; edge < edgeCount; edge++)
        {
            var next = (edge + 1) % corners.Count;
            points.Add(corners[edge].TangentOut); points.Add(corners[next].TangentIn);
            if (path.Segments[edge] is PathCubicBezierSegment cubic)
            {
                var bounds = CubicBezierGeometry.Bounds(corners[edge].TangentOut, cubic.Control1, cubic.Control2, corners[next].TangentIn);
                points.Add(new Point(bounds.MinX, bounds.MinY)); points.Add(new Point(bounds.MaxX, bounds.MaxY));
            }
            AddArcExtrema(points, corners[next]);
        }
        if (points.Count == 0) points.AddRange(path.Nodes.Select(node => node.Position));
        return new ShapeBounds(points.Min(p => p.X), points.Min(p => p.Y), points.Max(p => p.X), points.Max(p => p.Y));
    }

    public static IEnumerable<StrokeSegment> EnumerateStraightSegments(ITypedPathShape path)
    {
        var points = Tessellate(path);
        for (var i = 1; i < points.Count; i++) yield return new StrokeSegment(points[i - 1], points[i]);
    }

    public static IReadOnlyList<Point> Tessellate(ITypedPathShape path, double error = 0.001)
    {
        if (path is not PathShape cachedPath) return ComputeTessellation(path, error);
        var cache = PathGeometryCache.For(cachedPath);
        if (cache.Points == null || cache.Error != error)
        {
            cache.Points = ComputeTessellation(path, error).AsReadOnly();
            cache.Error = error;
        }
        return cache.Points;
    }

    private static List<Point> ComputeTessellation(ITypedPathShape path, double error)
    {
        using var performance = OpenDarkLivery.Candidate.Core.InteractionPerformance.Measure("PathRoundedGeometry.ComputeTessellation");
        var corners = path.RoundedGeometry.Corners;
        var result = new List<Point> { corners[0].TangentOut };
        var edgeCount = path.IsClosed ? corners.Count : corners.Count - 1;
        for (var edge = 0; edge < edgeCount; edge++)
        {
            var next = (edge + 1) % corners.Count;
            var segment = path.Segments[edge];
            if (segment is PathCubicBezierSegment cubic)
                foreach (var point in CubicBezierGeometry.Tessellate(corners[edge].TangentOut, cubic.Control1,
                    cubic.Control2, corners[next].TangentIn, error).Skip(1)) Add(result, point);
            else
                Add(result, corners[next].TangentIn);
            AddArc(result, corners[next], error);
        }
        return result;
    }

    public static double Length(ITypedPathShape path) => Length(path, DocumentAffine.Identity);

    /// <summary>Geometric contour length in the specified frame, without stroke.
    /// Affine arcs retain their analytic derivative rather than being tessellated.</summary>
    public static double Length(ITypedPathShape path, DocumentAffine matrix)
    {
        if (path is CompoundPathShape compound) return compound.Contours.Sum(c => Length(c, matrix));
        var cache = path is PathShape concrete ? PathGeometryCache.For(concrete) : null;
        if (cache?.Length is { } saved && cache.LengthMatrix == matrix) return saved;
        var corners = path.RoundedGeometry.Corners; var total = 0d;
        var edgeCount = path.IsClosed ? corners.Count : corners.Count - 1;
        for (var edge = 0; edge < edgeCount; edge++)
        {
            var next = (edge + 1) % corners.Count;
            total += path.Segments[edge] is PathCubicBezierSegment cubic
                ? CubicBezierGeometry.Length(matrix.Apply(corners[edge].TangentOut), matrix.Apply(cubic.Control1),
                    matrix.Apply(cubic.Control2), matrix.Apply(corners[next].TangentIn))
                : matrix.Apply(corners[edge].TangentOut).DistanceTo(matrix.Apply(corners[next].TangentIn));
            var corner = corners[next];
            if (matrix.IsIdentity) total += corner.Radius * Math.Abs(corner.SweepAngle);
            else if (corner.Radius > GeometryConstants.Tolerance)
                total += GeometryIntegration.ArcLength(t =>
                {
                    var angle = corner.StartAngle + corner.SweepAngle * t;
                    var dx = -corner.Radius * corner.SweepAngle * Math.Sin(angle);
                    var dy = corner.Radius * corner.SweepAngle * Math.Cos(angle);
                    return new(matrix.A * dx + matrix.C * dy, matrix.B * dx + matrix.D * dy);
                });
        }
        if (cache != null) { cache.Length = total; cache.LengthMatrix = matrix; }
        return total;
    }

    private static void AddArc(List<Point> points, RoundedCorner corner, double error)
    {
        if (corner.Radius <= GeometryConstants.Tolerance) { Add(points, corner.TangentOut); return; }
        var step = 2 * Math.Acos(Math.Clamp(1 - error / corner.Radius, -1, 1));
        var count = Math.Max(1, (int)Math.Ceiling(Math.Abs(corner.SweepAngle) / step));
        for (var index = 1; index <= count; index++)
        {
            var angle = corner.StartAngle + corner.SweepAngle * index / count;
            Add(points, new Point(corner.Center.X + corner.Radius * Math.Cos(angle),
                corner.Center.Y + corner.Radius * Math.Sin(angle)));
        }
    }
    private static void Add(List<Point> points, Point point)
    { if (points.Count == 0 || points[^1].DistanceTo(point) > GeometryConstants.Tolerance) points.Add(point); }

    private static void AddArcExtrema(List<Point> points, RoundedCorner corner)
    {
        if (corner.Radius <= GeometryConstants.Tolerance) return;
        points.Add(corner.TangentOut);
        foreach (var angle in new[] { 0d, Math.PI / 2, Math.PI, -Math.PI / 2 })
            if (AngleIsOnSweep(angle, corner.StartAngle, corner.SweepAngle))
                points.Add(new Point(corner.Center.X + corner.Radius * Math.Cos(angle),
                    corner.Center.Y + corner.Radius * Math.Sin(angle)));
    }
    private static bool AngleIsOnSweep(double angle, double start, double sweep)
    {
        var delta = NormalizeAngle(angle - start);
        return sweep >= 0 ? delta <= sweep + GeometryConstants.Tolerance :
            NormalizeAngle(start - angle) <= -sweep + GeometryConstants.Tolerance;
    }
    private static double NormalizeAngle(double angle)
    { while (angle < 0) angle += 2 * Math.PI; while (angle >= 2 * Math.PI) angle -= 2 * Math.PI; return angle; }
}
