// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

public enum ShapeTopology { Open, Closed, NotAPath }

public static class ShapeTopologyInspector
{
    public static ShapeTopology GetTopology(IShape shape) => shape switch
    {
        ITypedPathShape path => path.IsClosed ? ShapeTopology.Closed : ShapeTopology.Open,
        ILineShape or ISpiralShape => ShapeTopology.Open,
        ITextShape => ShapeTopology.NotAPath,
        _ when shape.Type is ShapeType.Rectangle or ShapeType.Circle or ShapeType.Ellipse or
            ShapeType.Triangle or ShapeType.Diamond or ShapeType.Polygon or ShapeType.RegularPolygon or ShapeType.Star
            => ShapeTopology.Closed,
        _ => ShapeTopology.NotAPath
    };
}

/// <summary>Conversion géométrique indépendante de l'UI, réutilisable par ODG et ODV.</summary>
public static class ShapeToPathConverter
{
    // Approximation cubique exacte aux extrémités et tangente d'un arc circulaire :
    // distance des contrôles = 4/3 * tan(|angle|/4) * rayon.
    public static bool CanConvert(IShape shape) => shape is VectorMasterShape master ? !master.IsComposed : shape is not ITypedPathShape and not ITextShape and not LinkedCloneShape &&
        ShapeTopologyInspector.GetTopology(shape) is ShapeTopology.Open or ShapeTopology.Closed;

    public static ITypedPathShape Convert(IShape shape, double maximumArcSweepRadians = Math.PI / 2)
    {
        ArgumentNullException.ThrowIfNull(shape);
        if (shape is VectorMasterShape master) return master.ToPath();
        if (!double.IsFinite(maximumArcSweepRadians) || maximumArcSweepRadians < Math.PI / 128 || maximumArcSweepRadians > Math.PI / 2)
            throw new ArgumentOutOfRangeException(nameof(maximumArcSweepRadians));
        if (!CanConvert(shape)) throw new NotSupportedException($"{shape.Type} ne peut pas être converti par ce moteur.");
        // Preserve the canonical arc subdivision used by the existing glass contour,
        // so its segment attachments remain meaningful after primitive conversion.
        if (shape.VisualStyle.StainedGlass != null) maximumArcSweepRadians = Math.Min(maximumArcSweepRadians, Math.PI / 8);
        PathShape result;
        if (shape.Type is ShapeType.Circle or ShapeType.Ellipse)
            result = Ellipse(shape, maximumArcSweepRadians);
        else if (shape is IRoundedPolygonShape rounded && rounded.RoundedGeometry.Corners.Any(c => c.Radius > GeometryConstants.Tolerance))
            result = Rounded(rounded.RoundedGeometry, maximumArcSweepRadians);
        else
            result = Polyline(shape.Points, ShapeTopologyInspector.GetTopology(shape) == ShapeTopology.Closed);
        var canonical = new PathShape(result.Nodes.Select(node => new PathNode(node.Position, node.Id,
                node.CornerRadius, node.CornerProfile, node.NodeType)), result.Segments, result.IsClosed,
            new StrokeStyle(), rotation: shape.RotationDegrees);
        CopyPresentation(shape, canonical);
        return canonical;
    }

    private static PathShape Polyline(IReadOnlyList<Point> points, bool closed)
    {
        if (points.Count < 2) throw new InvalidOperationException("La géométrie ne contient pas assez de points.");
        return new PathShape(points, closed);
    }

    private static PathShape Ellipse(IShape shape, double maximumArcSweepRadians)
    {
        var center = new Point((shape.Points[0].X + shape.Points[1].X) / 2,
            (shape.Points[0].Y + shape.Points[1].Y) / 2);
        var x = Subtract(shape.Points[1], center);
        var y = Subtract(shape.Points[3], center);
        if (maximumArcSweepRadians < Math.PI / 2)
        {
            var count = (int)Math.Ceiling(Math.PI * 2 / maximumArcSweepRadians);
            var step = Math.PI * 2 / count; var alpha = 4d / 3 * Math.Tan(step / 4);
            Point At(double t) => Add(center, Add(Scale(x, Math.Cos(t)), Scale(y, Math.Sin(t))));
            Point Tangent(double t) => Add(Scale(x, -Math.Sin(t)), Scale(y, Math.Cos(t)));
            var preciseNodes = Enumerable.Range(0, count).Select(i => new PathNode(At(i * step), nodeType: BezierNodeType.Smooth)).ToArray();
            var preciseSegments = Enumerable.Range(0, count).Select(i => (IPathSegment)new PathCubicBezierSegment(Guid.NewGuid(),
                preciseNodes[i].Id, preciseNodes[(i + 1) % count].Id,
                Add(preciseNodes[i].Position, Scale(Tangent(i * step), alpha)),
                Subtract(preciseNodes[(i + 1) % count].Position, Scale(Tangent((i + 1) * step), alpha))));
            return new PathShape(preciseNodes, preciseSegments, true, new StrokeStyle());
        }
        const double kappa = 0.5522847498307936; // 4/3*tan(pi/8)
        var nodes = new[]
        {
            new PathNode(Add(center, x), nodeType: BezierNodeType.Smooth),
            new PathNode(Add(center, y), nodeType: BezierNodeType.Smooth),
            new PathNode(Subtract(center, x), nodeType: BezierNodeType.Smooth),
            new PathNode(Subtract(center, y), nodeType: BezierNodeType.Smooth)
        };
        var segments = new List<IPathSegment>();
        for (var index = 0; index < 4; index++)
        {
            var next = (index + 1) % 4;
            var startTangent = index switch { 0 => y, 1 => Negate(x), 2 => Negate(y), _ => x };
            var endTangent = next switch { 0 => y, 1 => Negate(x), 2 => Negate(y), _ => x };
            segments.Add(new PathCubicBezierSegment(Guid.NewGuid(), nodes[index].Id, nodes[next].Id,
                Add(nodes[index].Position, Scale(startTangent, kappa)),
                Subtract(nodes[next].Position, Scale(endTangent, kappa))));
        }
        return new PathShape(nodes, segments, true, new StrokeStyle());
    }

    private static PathShape Rounded(RoundedPolygonGeometry geometry, double maximumArcSweepRadians)
    {
        var nodes = new List<PathNode>();
        var segments = new List<IPathSegment>();
        void AddNode(Point point, IPathSegment? segment = null)
        {
            var node = new PathNode(point, nodeType: segment is PathCubicBezierSegment ? BezierNodeType.Smooth : BezierNodeType.Angle);
            if (segment != null)
                segments.Add(segment switch
                {
                    PathLineSegment line => line with { EndNodeId = node.Id },
                    PathCubicBezierSegment cubic => cubic with { EndNodeId = node.Id },
                    _ => throw new NotSupportedException()
                });
            nodes.Add(node);
        }
        var first = geometry.Corners[^1].TangentOut;
        AddNode(first);
        foreach (var corner in geometry.Corners)
        {
            if (nodes[^1].Position.DistanceTo(corner.TangentIn) > GeometryConstants.Tolerance)
                AddNode(corner.TangentIn, new PathLineSegment(Guid.NewGuid(), nodes[^1].Id, Guid.Empty));
            if (corner.Radius > GeometryConstants.Tolerance)
            {
                if (maximumArcSweepRadians < Math.PI / 2)
                {
                    var count = Math.Max(1, (int)Math.Ceiling(Math.Abs(corner.SweepAngle) / maximumArcSweepRadians));
                    for (var i = 0; i < count; i++)
                    {
                        var start = corner.StartAngle + corner.SweepAngle * i / count;
                        var end = corner.StartAngle + corner.SweepAngle * (i + 1) / count;
                        var factor = 4d / 3 * Math.Tan((end - start) / 4) * corner.Radius;
                        var startPoint = new Point(corner.Center.X + corner.Radius * Math.Cos(start), corner.Center.Y + corner.Radius * Math.Sin(start));
                        var endPoint = i == count - 1 ? corner.TangentOut : new Point(corner.Center.X + corner.Radius * Math.Cos(end), corner.Center.Y + corner.Radius * Math.Sin(end));
                        AddNode(endPoint, new PathCubicBezierSegment(Guid.NewGuid(), nodes[^1].Id, Guid.Empty,
                            new Point(startPoint.X - factor * Math.Sin(start), startPoint.Y + factor * Math.Cos(start)),
                            new Point(endPoint.X + factor * Math.Sin(end), endPoint.Y - factor * Math.Cos(end))));
                    }
                    continue;
                }
                var alpha = 4d / 3 * Math.Tan(Math.Abs(corner.SweepAngle) / 4) * corner.Radius;
                var sign = Math.Sign(corner.SweepAngle);
                var startVector = Subtract(corner.TangentIn, corner.Center);
                var endVector = Subtract(corner.TangentOut, corner.Center);
                var c1 = Add(corner.TangentIn, Scale(new Point(-startVector.Y, startVector.X), sign * alpha / corner.Radius));
                var c2 = Subtract(corner.TangentOut, Scale(new Point(-endVector.Y, endVector.X), sign * alpha / corner.Radius));
                AddNode(corner.TangentOut, new PathCubicBezierSegment(Guid.NewGuid(), nodes[^1].Id, Guid.Empty, c1, c2));
            }
        }
        if (nodes[^1].Position.DistanceTo(nodes[0].Position) <= GeometryConstants.Tolerance)
        {
            var duplicate = nodes[^1]; nodes.RemoveAt(nodes.Count - 1);
            var last = segments[^1];
            segments[^1] = last switch
            {
                PathLineSegment line => line with { EndNodeId = nodes[0].Id },
                PathCubicBezierSegment cubic => cubic with { EndNodeId = nodes[0].Id },
                _ => last
            };
        }
        else segments.Add(new PathLineSegment(Guid.NewGuid(), nodes[^1].Id, nodes[0].Id));
        return new PathShape(nodes, segments, true, new StrokeStyle());
    }

    private static void CopyPresentation(IShape source, PathShape target)
    {
        target.Name = source.Name;
        if (source.RotationPivotMode == RotationPivotMode.Custom)
            target.SetRotationPivot(new Point(source.RotationPivotX, source.RotationPivotY));
        target.VisualStyle.FillEnabled = source.VisualStyle.FillEnabled;
        target.VisualStyle.FillColor = source.VisualStyle.FillColor; target.VisualStyle.FillKey=source.VisualStyle.FillKey; target.VisualStyle.FillGradient = source.VisualStyle.FillGradient; target.VisualStyle.StainedGlass = source.VisualStyle.StainedGlass;
        target.VisualStyle.Opacity = source.VisualStyle.Opacity;
        target.VisualStyle.Stroke.IsEnabled = source.VisualStyle.Stroke.IsEnabled;
        target.VisualStyle.Stroke.Color = source.VisualStyle.Stroke.Color;
        target.VisualStyle.Stroke.Width = source.VisualStyle.Stroke.Width;
        target.VisualStyle.Stroke.Cap = source.VisualStyle.Stroke.Cap;
        target.IsSelected = source.IsSelected;
        target.Tag = source.Tag;
    }

    private static Point Add(Point a, Point b) => new(a.X + b.X, a.Y + b.Y);
    private static Point Subtract(Point a, Point b) => new(a.X - b.X, a.Y - b.Y);
    private static Point Scale(Point p, double scale) => new(p.X * scale, p.Y * scale);
    private static Point Negate(Point p) => new(-p.X, -p.Y);
}
