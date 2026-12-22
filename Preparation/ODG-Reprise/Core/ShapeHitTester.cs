/*
 * OpenDarkGrave - Logiciel de gravure laser open-source
 *
 * Copyright (C) 2026 LeSireDeGrave (Pinel S.)
 *
 * Ce programme est un logiciel libre : vous pouvez le redistribuer
 * et/ou le modifier selon les termes de la GNU General Public License
 * telle que publiee par la Free Software Foundation, version 3 ou
 * (a votre choix) toute version ulterieure.
 *
 * Ce programme est distribue dans l'espoir qu'il sera utile,
 * mais SANS AUCUNE GARANTIE ; sans meme la garantie implicite de
 * COMMERCIALISATION ou d'ADAPTATION A UN OBJET PARTICULIER.
 * Consultez la GNU General Public License pour plus de details.
 *
 * Vous avez du recevoir une copie de la GNU General Public License
 * avec ce programme. Si ce n'est pas le cas, consultez :
 * <https://www.gnu.org/licenses/gpl-3.0.html>.
 */

using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

public readonly record struct ShapeHitResult(IShape Shape, double Distance);

public static class ShapeHitTester
{
    public static ShapeHitResult? FindTopmost(IEnumerable<IShape> shapes, Point position, double worldTolerance)
    {
        ArgumentNullException.ThrowIfNull(shapes);
        if (!double.IsFinite(worldTolerance) || worldTolerance < 0)
            throw new ArgumentOutOfRangeException(nameof(worldTolerance));
        foreach (var shape in shapes.Reverse())
            if (HitTest(shape, position, worldTolerance))
                return new ShapeHitResult(shape, DistanceTo(shape, position));
        return null;
    }
    public const double ScreenHitTolerance = EditingInteractionMetrics.ScreenHitTolerancePx;

    /// <summary>Compatibility facade for callers that only need a boolean result.</summary>
    public static bool HitTest(IShape shape, Point worldPoint, double worldTolerance)
    {
        if (shape is VectorMasterShape master) return HitTest(master.WorldProjection(), worldPoint, worldTolerance);
        using var performance = OpenDarkLivery.Candidate.Core.InteractionPerformance.Measure("ShapeHitTester.HitTest");
        if (shape is DynamicArrayShape array) return array.HitTest(worldPoint, worldTolerance);
        if (shape is IGroupShape group) return group.Children.Any(child => child.IsVisible && HitTest(child, worldPoint, worldTolerance));
        if (shape is LinkedCloneShape clone) return HitTest(clone.Materialize(), worldPoint, worldTolerance);
        var m=AffineGeometry.EffectiveTransform(shape);
        // Straight text places the actual outlines in world space before applying
        // the screen tolerance. Inverting by MaxScale would stretch that tolerance.
        if(m.IsIdentity || shape is TextShape { PathBinding: null })return HitTestNative(shape,worldPoint,worldTolerance);
        if(!m.TryInverse(out var inverse))return false;
        return HitTestNative(shape,inverse.Apply(worldPoint),worldTolerance*inverse.MaxScale);
    }

    private static bool HitTestNative(IShape shape, Point worldPoint, double worldTolerance)
    {
        if (shape is IGroupShape group)
            return group.Children.Any(child => child.IsVisible && HitTest(child, worldPoint, worldTolerance));
        if (shape is LinkedCloneShape clone) return HitTest(clone.Materialize(), worldPoint, worldTolerance);
        if (!double.IsFinite(worldPoint.X) || !double.IsFinite(worldPoint.Y))
            throw new ArgumentOutOfRangeException(nameof(worldPoint));
        if (!double.IsFinite(worldTolerance) || worldTolerance < 0)
            throw new ArgumentOutOfRangeException(nameof(worldTolerance));

        if (shape is TextShape { PathBinding: not null, PathVisualState: { } textPath })
            return textPath.DistanceToInk(worldPoint) <= worldTolerance;

        if (shape is ITextShape)
            return DistanceToNative(shape,worldPoint) <= worldTolerance;
        if (shape is ImageShape image)
        {
            if(image.Clip is { } clip)
                return image.PixelPlacement.TryInverse(out var inverse) &&
                    clip.Contains(inverse.Apply(worldPoint),worldTolerance*inverse.MaxScale);
            return IsInsidePolygon(shape.Points,worldPoint)||DistanceToClosedBoundary(worldPoint,shape.Points)<=worldTolerance;
        }

        if (shape is ILineShape line)
            return StrokeGeometry.HitTest(line, worldPoint, worldTolerance);
        if (shape is ITypedPathShape path)
        {
            if (path is CompoundPathShape compound)
                return HitCompound(compound, worldPoint, worldTolerance);
            var bounds = AffineGeometry.NativeBounds(shape);
            var margin = worldTolerance;
            if (worldPoint.X < bounds.MinX - margin || worldPoint.X > bounds.MaxX + margin ||
                worldPoint.Y < bounds.MinY - margin || worldPoint.Y > bounds.MaxY + margin) return false;
            var points = PathRoundedGeometry.Tessellate(path);
            if (path.IsClosed && path.VisualStyle.FillEnabled && IsInsidePolygon(points, worldPoint)) return true;
            return PathStrokeGeometry.Hit(path, worldPoint, worldTolerance);
        }
        if (shape is IRoundedPolygonShape rounded && rounded.RoundedGeometry.Corners.Any(corner => corner.Radius > GeometryConstants.Tolerance))
            return DistanceToPaintedPolygon(shape, rounded.RoundedGeometry.Tessellate(), worldPoint) <= worldTolerance;
        return ShapeCatalog.Get(shape.Type).GeometryKind switch
        {
            ShapeGeometryKind.ClosedPolygon => shape.VisualStyle.FillEnabled && IsInsidePolygon(shape.Points, worldPoint) ||
                shape.VisualStyle.Stroke.IsEnabled && DistanceToClosedBoundary(worldPoint, shape.Points) <= shape.VisualStyle.Stroke.Width / 2 + worldTolerance,
            ShapeGeometryKind.Ellipse => shape.VisualStyle.FillEnabled
                ? HitEllipse(shape, worldPoint, worldTolerance)
                : shape.VisualStyle.Stroke.IsEnabled && Math.Abs(DistanceToEllipseBoundary(shape, worldPoint)) <= shape.VisualStyle.Stroke.Width / 2 + worldTolerance,
            ShapeGeometryKind.OpenPath => HitOpenSegments(shape.Points, worldPoint, worldTolerance),
            _ => DistanceToNative(shape, worldPoint) <= worldTolerance
        };
    }

    public static ShapeHitResult? FindClosest(
        IEnumerable<IShape> shapes,
        Point position,
        double worldTolerance)
    {
        ArgumentNullException.ThrowIfNull(shapes);
        if (!double.IsFinite(worldTolerance) || worldTolerance < 0)
            throw new ArgumentOutOfRangeException(nameof(worldTolerance));

        ShapeHitResult? closest = null;
        foreach (var shape in shapes)
        {
            var distance = DistanceTo(shape, position);
            if (distance > worldTolerance)
                continue;

            // On equal distances, the later shape wins, matching visual stacking.
            if (closest is null || distance <= closest.Value.Distance)
                closest = new ShapeHitResult(shape, distance);
        }

        return closest;
    }

    public static double DistanceTo(IShape shape, Point position)
    {
        if (shape is VectorMasterShape master) return DistanceTo(master.WorldProjection(), position);
        if(shape is IGroupShape group)return group.Children.Where(c=>c.IsVisible).Select(c=>DistanceTo(c,position)).DefaultIfEmpty(double.PositiveInfinity).Min();
        if(shape is LinkedCloneShape clone)return DistanceTo(clone.Materialize(),position);
        var m=AffineGeometry.EffectiveTransform(shape);
        if(m.IsIdentity || shape is TextShape { PathBinding: null })return DistanceToNative(shape,position);
        return m.TryInverse(out var inverse)?DistanceToNative(shape,inverse.Apply(position))/inverse.MaxScale:double.PositiveInfinity;
    }
    private static double DistanceToNative(IShape shape, Point position)
    {
        if (shape is TextShape { PathBinding: not null, PathVisualState: { } textPath })
            return textPath.DistanceToInk(position);
        if (shape is LinkedCloneShape clone) return DistanceTo(clone.Materialize(), position);
        ArgumentNullException.ThrowIfNull(shape);
        if (shape is IGroupShape hierarchy)
            return hierarchy.Children.Where(child => child.IsVisible).Select(child => DistanceTo(child, position))
                .DefaultIfEmpty(double.PositiveInfinity).Min();
        if (shape.Points.Count == 0)
            return double.PositiveInfinity;

        if (shape is TextShape text)
            return text.DistanceToRenderedInk?.Invoke(text, position) ?? double.PositiveInfinity;
        if (shape is ImageShape image)
        {
            if(image.Clip is { } clip)return image.PixelPlacement.TryInverse(out var inverse)?clip.DistanceTo(inverse.Apply(position))/inverse.MaxScale:double.PositiveInfinity;
            return IsInsidePolygon(shape.Points,position)?0:DistanceToClosedBoundary(position,shape.Points);
        }

        if (shape is ILineShape line)
            return StrokeGeometry.DistanceToVisibleGeometry(line, position);
        if (shape is ITypedPathShape path)
        {
            if (path is CompoundPathShape compound)
            {
                var contours = compound.Contours.Select(contour => PathRoundedGeometry.Tessellate(contour)).ToArray();
                if (path.VisualStyle.FillEnabled && InsideCompound(contours, position, compound.FillRule)) return 0;
                return path.VisualStyle.Stroke.IsEnabled
                    ? PathStrokeGeometry.Distance(path, position, contours.Select((points, i) => DistanceToClosedOrOpen(points, compound.Contours[i].IsClosed, position)).Min())
                    : double.PositiveInfinity;
            }
            var points = PathRoundedGeometry.Tessellate(path);
            if (path.IsClosed && path.VisualStyle.FillEnabled && IsInsidePolygon(points, position)) return 0;
            return path.VisualStyle.Stroke.IsEnabled
                ? PathStrokeGeometry.Distance(path, position, DistanceToClosedOrOpen(points, path.IsClosed, position))
                : double.PositiveInfinity;
        }
        if (shape is IRoundedPolygonShape rounded && rounded.RoundedGeometry.Corners.Any(corner => corner.Radius > GeometryConstants.Tolerance))
            return DistanceToPaintedPolygon(shape, rounded.RoundedGeometry.Tessellate(), position);
        return ShapeCatalog.Get(shape.Type).GeometryKind switch
        {
            ShapeGeometryKind.Line when shape.Points.Count >= 2 =>
                DistanceToSegment(position, shape.Points[0], shape.Points[1]),
            ShapeGeometryKind.OpenPath when shape.Points.Count >= 2 =>
                DistanceToPolyline(position, shape.Points),
            ShapeGeometryKind.Circle when shape.Points.Count >= 4 =>
                DistanceToEllipse(shape, position),
            ShapeGeometryKind.Ellipse when shape.Points.Count >= 4 =>
                DistanceToEllipse(shape, position),
            ShapeGeometryKind.ClosedPolygon when shape.Points.Count >= 3 =>
                DistanceToPaintedPolygon(shape, shape.Points, position),
            _ => double.PositiveInfinity
        };
    }

    private static double DistanceToPaintedPolygon(IShape shape, IReadOnlyList<Point> points, Point point) =>
        shape.VisualStyle.FillEnabled && IsInsidePolygon(points, point) ? 0 :
        shape.VisualStyle.Stroke.IsEnabled
            ? Math.Max(0, DistanceToClosedBoundary(point, points) - shape.VisualStyle.Stroke.Width / 2)
            : double.PositiveInfinity;

    private static bool HitCompound(CompoundPathShape path, Point point, double tolerance)
    {
        var contours = path.Contours.Select(contour => PathRoundedGeometry.Tessellate(contour)).ToArray();
        if (path.VisualStyle.FillEnabled && InsideCompound(contours, point, path.FillRule)) return true;
        return PathStrokeGeometry.Hit(path, point, tolerance);
    }

    private static bool InsideCompound(IEnumerable<IReadOnlyList<Point>> contours, Point point, PathFillRule rule)
    {
        var winding = 0;
        foreach (var points in contours)
            for (var i = 0; i < points.Count; i++)
            {
                var a = points[i]; var b = points[(i + 1) % points.Count];
                var side = (b.X - a.X) * (point.Y - a.Y) - (point.X - a.X) * (b.Y - a.Y);
                if (a.Y <= point.Y && b.Y > point.Y && side > 0) winding++;
                else if (a.Y > point.Y && b.Y <= point.Y && side < 0) winding--;
            }
        return rule == PathFillRule.NonZero ? winding != 0 : (winding & 1) != 0;
    }

    private static double DistanceToPolyline(Point point, IReadOnlyList<Point> points)
    {
        var distance = double.PositiveInfinity;
        for (var i = 1; i < points.Count; i++)
            distance = Math.Min(distance, DistanceToSegment(point, points[i - 1], points[i]));
        return distance;
    }

    private static double DistanceToClosedOrOpen(IReadOnlyList<Point> points, bool closed, Point point) =>
        closed ? DistanceToClosedBoundary(point, points) : DistanceToPolyline(point, points);

    private static double DistanceToClosedBoundary(Point point, IReadOnlyList<Point> points)
    {
        var distance = DistanceToPolyline(point, points);
        return points.Count > 2 ? Math.Min(distance, DistanceToSegment(point, points[^1], points[0])) : distance;
    }

    private static double DistanceToEllipseBoundary(IShape shape, Point point)
    {
        var center = new Point((shape.Points[0].X + shape.Points[1].X) / 2,
            (shape.Points[0].Y + shape.Points[1].Y) / 2);
        var rotation = Math.Atan2(shape.Points[1].Y - shape.Points[0].Y,
            shape.Points[1].X - shape.Points[0].X) * 180 / Math.PI;
        var local = RotateAround(point, center, -rotation);
        var x = local.X - center.X; var y = local.Y - center.Y;
        var rx = shape.Points[0].DistanceTo(shape.Points[1]) / 2;
        var ry = shape.Points[2].DistanceTo(shape.Points[3]) / 2;
        if (rx <= 0 || ry <= 0) return double.PositiveInfinity;
        var normalized = Math.Sqrt(x * x / (rx * rx) + y * y / (ry * ry));
        return normalized == 0 ? -Math.Min(rx, ry) : Math.Sqrt(x * x + y * y) * (1 - 1 / normalized);
    }

    private static bool HitOpenSegments(
        IReadOnlyList<Point> points,
        Point point,
        double tolerance)
    {
        if (points.Count == 1)
            return points[0].DistanceTo(point) <= tolerance;
        for (var index = 1; index < points.Count; index++)
        {
            if (DistanceToSegment(point, points[index - 1], points[index]) <= tolerance)
                return true;
        }
        return false;
    }

    private static bool HitClosedPolygon(
        IReadOnlyList<Point> points,
        Point point,
        double tolerance)
    {
        if (points.Count < 3)
            return HitOpenSegments(points, point, tolerance);
        if (IsInsidePolygon(points, point))
            return true;
        for (var index = 0; index < points.Count; index++)
        {
            if (DistanceToSegment(point, points[index], points[(index + 1) % points.Count]) <= tolerance)
                return true;
        }
        return false;
    }

    private static bool IsInsidePolygon(IReadOnlyList<Point> points, Point point)
    {
        var inside = false;
        for (int current = 0, previous = points.Count - 1;
             current < points.Count;
             previous = current++)
        {
            var a = points[current];
            var b = points[previous];
            if ((a.Y > point.Y) != (b.Y > point.Y) &&
                point.X < (b.X - a.X) * (point.Y - a.Y) / (b.Y - a.Y) + a.X)
            {
                inside = !inside;
            }
        }
        return inside;
    }

    private static bool HitEllipse(IShape shape, Point point, double tolerance)
    {
        if (shape.Points.Count < 4)
            return HitOpenSegments(shape.Points, point, tolerance);
        var center = new Point(
            (shape.Points[0].X + shape.Points[1].X) / 2,
            (shape.Points[0].Y + shape.Points[1].Y) / 2);
        var rotation = Math.Atan2(
            shape.Points[1].Y - shape.Points[0].Y,
            shape.Points[1].X - shape.Points[0].X) * 180 / Math.PI;
        var local = RotateAround(
            point,
            center,
            -rotation);
        var radiusX = shape.Points[0].DistanceTo(shape.Points[1]) / 2 + tolerance;
        var radiusY = shape.Points[2].DistanceTo(shape.Points[3]) / 2 + tolerance;
        if (radiusX <= 0 || radiusY <= 0)
            return HitOpenSegments(shape.Points, point, tolerance);
        var normalizedX = (local.X - center.X) / radiusX;
        var normalizedY = (local.Y - center.Y) / radiusY;
        return normalizedX * normalizedX + normalizedY * normalizedY <= 1;
    }

    private static Point RotateAround(Point point, Point pivot, double degrees)
    {
        if (degrees == 0)
            return point;
        var radians = degrees * Math.PI / 180;
        var cosine = Math.Cos(radians);
        var sine = Math.Sin(radians);
        var x = point.X - pivot.X;
        var y = point.Y - pivot.Y;
        return new Point(
            pivot.X + x * cosine - y * sine,
            pivot.Y + x * sine + y * cosine);
    }

    private static double DistanceToCircle(Point point, Point left, Point right)
    {
        var center = new Point((left.X + right.X) / 2, (left.Y + right.Y) / 2);
        var radius = left.DistanceTo(right) / 2;
        return Math.Max(0, center.DistanceTo(point) - radius);
    }

    private static double DistanceToEllipse(IShape shape, Point point)
    {
        var boundary = DistanceToEllipseBoundary(shape, point);
        if (shape.VisualStyle.FillEnabled && boundary <= 0) return 0;
        return shape.VisualStyle.Stroke.IsEnabled
            ? Math.Max(0, Math.Abs(boundary) - shape.VisualStyle.Stroke.Width / 2)
            : shape.VisualStyle.FillEnabled ? Math.Max(0, boundary) : double.PositiveInfinity;
    }

    private static double DistanceToRectangle(Point point, IReadOnlyList<Point> points)
    {
        var inside = false;
        for (var i = 0; i < points.Count; i++)
        {
            var j = i == 0 ? points.Count - 1 : i - 1;
            var a = points[i];
            var b = points[j];
            if ((a.Y > point.Y) != (b.Y > point.Y) &&
                point.X < (b.X - a.X) * (point.Y - a.Y) / (b.Y - a.Y) + a.X)
                inside = !inside;
        }
        if (inside)
            return 0;

        var distance = double.PositiveInfinity;
        for (var i = 0; i < points.Count; i++)
            distance = Math.Min(distance,
                DistanceToSegment(point, points[i], points[(i + 1) % points.Count]));
        return distance;
    }

    private static double DistanceToBounds(Point point, IReadOnlyList<Point> points)
    {
        var minX = double.PositiveInfinity;
        var minY = double.PositiveInfinity;
        var maxX = double.NegativeInfinity;
        var maxY = double.NegativeInfinity;
        foreach (var candidate in points)
        {
            minX = Math.Min(minX, candidate.X);
            minY = Math.Min(minY, candidate.Y);
            maxX = Math.Max(maxX, candidate.X);
            maxY = Math.Max(maxY, candidate.Y);
        }

        var dx = Math.Max(Math.Max(minX - point.X, 0), point.X - maxX);
        var dy = Math.Max(Math.Max(minY - point.Y, 0), point.Y - maxY);
        return Math.Sqrt(dx * dx + dy * dy);
    }

    internal static double DistanceToSegment(Point point, Point start, Point end)
    {
        var dx = end.X - start.X;
        var dy = end.Y - start.Y;
        var lengthSquared = dx * dx + dy * dy;
        if (lengthSquared <= double.Epsilon)
            return point.DistanceTo(start);

        var t = Math.Clamp(
            ((point.X - start.X) * dx + (point.Y - start.Y) * dy) / lengthSquared,
            0,
            1);
        return point.DistanceTo(new Point(start.X + t * dx, start.Y + t * dy));
    }
}
