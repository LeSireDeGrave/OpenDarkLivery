// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using OpenDarkLivery.Candidate.Viewport;

namespace OpenDarkLivery.Candidate.Core;

public enum PointSnapKind { None, Vertex, Endpoint, Midpoint, Center, Contour, Intersection, Guide, Grid }
public readonly record struct PointSnap(Point Position, PointSnapKind Kind = PointSnapKind.None)
{
    public SnapAnchor? ReferenceAnchor { get; init; }
    public string Label => Kind switch { PointSnapKind.Vertex => "Sommet / nœud", PointSnapKind.Endpoint => "Extrémité",
        PointSnapKind.Midpoint => "Milieu", PointSnapKind.Center => "Centre", PointSnapKind.Contour => "Contour",
        PointSnapKind.Intersection => "Intersection", PointSnapKind.Guide => "Guide", PointSnapKind.Grid => "Grille", _ => "Libre" };
}

public sealed partial class ShapeSnapService
{
    public const double PointTolerancePixels = 8;

    /// <summary>Read-only point query shared with the Path/guide infrastructure. Locked objects remain measurable.
    /// A constraint filters incompatible targets instead of moving a snapped point off its geometry.</summary>
    public PointSnap FindPoint(Point candidate, IEnumerable<IShape> shapes, IEnumerable<WorkspaceGuide> guides,
        double pixelsPerMm, bool enabled = true, double gridStepMm = 0, Func<Point, bool>? compatible = null, GuideOrientation? movementAxis = null)
    {
        if (!double.IsFinite(pixelsPerMm) || pixelsPerMm <= 0) throw new ArgumentOutOfRangeException(nameof(pixelsPerMm));
        if (!double.IsFinite(candidate.X) || !double.IsFinite(candidate.Y)) throw new ArgumentOutOfRangeException(nameof(candidate));
        if (!double.IsFinite(gridStepMm) || gridStepMm < 0) throw new ArgumentOutOfRangeException(nameof(gridStepMm));
        if (!enabled) return new(candidate);
        var tolerance = PointTolerancePixels / pixelsPerMm;
        var discrete = new List<SnapAnchor>(); var contours = new List<Point>();
        void AddContour(Point point) { if ((compatible?.Invoke(point) ?? true) && candidate.DistanceTo(point) <= tolerance) contours.Add(point); }
        void Line(Point a, Point b, Guid id)
        {
            discrete.Add(new(new Point((a.X + b.X) / 2, (a.Y + b.Y) / 2), SnapAnchorKind.EdgeMidpoint, id));
            AddContour(PathNodeEditingInteraction.Project(candidate, a, b));
            if (movementAxis is { } axis)
            {
                var denominator = axis == GuideOrientation.Horizontal ? b.Y-a.Y : b.X-a.X;
                if (Math.Abs(denominator)>1e-12)
                {
                    var t=(axis == GuideOrientation.Horizontal ? candidate.Y-a.Y : candidate.X-a.X)/denominator;
                    if(t>=0 && t<=1)AddContour(new(a.X+t*(b.X-a.X),a.Y+t*(b.Y-a.Y)));
                }
            }
        }
        void CurveContacts(Func<double,Point> at)
        {
            if(movementAxis is not { } axis)return;
            double Offset(Point p)=>axis==GuideOrientation.Horizontal?p.Y-candidate.Y:p.X-candidate.X;
            const int samples=64;
            for(var i=0;i<samples;i++)
            {
                var left=i/(double)samples;var right=(i+1d)/samples;var a=Offset(at(left));var b=Offset(at(right));
                if(Math.Abs(a)<1e-10)AddContour(at(left));
                if(a*b>0)continue;
                for(var j=0;j<48;j++){var mid=(left+right)/2;var value=Offset(at(mid));if(a*value<=0)right=mid;else{left=mid;a=value;}}
                AddContour(at((left+right)/2));
            }
        }
        void Arc(RoundedCorner corner, DocumentAffine matrix)
        {
            if (corner.Radius <= GeometryConstants.Tolerance) return;
            AddContour(matrix.Apply(corner.TangentIn)); AddContour(matrix.Apply(corner.TangentOut));
            Point At(double t) => matrix.Apply(new(corner.Center.X+corner.Radius*Math.Cos(corner.StartAngle+t*corner.SweepAngle),
                corner.Center.Y+corner.Radius*Math.Sin(corner.StartAngle+t*corner.SweepAngle)));
            CurveContacts(At);
            if(!matrix.IsIdentity)
            {
                var closest=Enumerable.Range(0,65).MinBy(i=>candidate.DistanceTo(At(i/64d)));
                var left=Math.Max(0,(closest-1d)/64);var right=Math.Min(1,(closest+1d)/64);
                for(var i=0;i<48;i++){var a=left+(right-left)/3;var b=right-(right-left)/3;if(candidate.DistanceTo(At(a))<=candidate.DistanceTo(At(b)))right=b;else left=a;}
                AddContour(At((left+right)/2));return;
            }
            var angle = Math.Atan2(candidate.Y - corner.Center.Y, candidate.X - corner.Center.X);
            static double Normalize(double v) => (v % (2 * Math.PI) + 2 * Math.PI) % (2 * Math.PI);
            var delta = corner.SweepAngle >= 0 ? Normalize(angle - corner.StartAngle) : Normalize(corner.StartAngle - angle);
            if (delta <= Math.Abs(corner.SweepAngle) + 1e-12)
                AddContour(new(corner.Center.X + corner.Radius * Math.Cos(angle), corner.Center.Y + corner.Radius * Math.Sin(angle)));
        }
        void Visit(IShape input, DocumentAffine? inherited = null)
        {
            if (!input.IsVisible) return;
            if (input is IGroupShape group) { foreach (var child in group.Children) Visit(child); return; }
            var shape = input is LinkedCloneShape clone ? clone.Materialize() : input;
            var matrix=inherited is { } parent?parent*shape.DocumentTransform:AffineGeometry.EffectiveTransform(shape);
            if (shape is CompoundPathShape compound) { foreach (var contour in compound.Contours) Visit(contour,matrix); return; }
            var anchors=ShapeSnapAnchorProvider.GetAnchors(shape);
            discrete.AddRange(inherited is { } basis?anchors.Select(a=>a with {Position=basis.Apply(a.Position)}):anchors);
            if (shape is ITypedPathShape path)
            {
                var corners = path.RoundedGeometry.Corners;
                for (var i = 0; i < path.Segments.Count; i++)
                {
                    var next = (i + 1) % corners.Count; var a = corners[i].TangentOut; var b = corners[next].TangentIn;
                    if (path.Segments[i] is PathCubicBezierSegment cubic)
                    {
                        var p0=matrix.Apply(a);var c1=matrix.Apply(cubic.Control1);var c2=matrix.Apply(cubic.Control2);var p1=matrix.Apply(b);
                        var t=CubicBezierGeometry.FindClosestParameter(p0,c1,c2,p1,candidate);
                        AddContour(CubicBezierGeometry.Evaluate(p0,c1,c2,p1,t));
                        CurveContacts(t=>CubicBezierGeometry.Evaluate(p0,c1,c2,p1,t));
                    }
                    else Line(matrix.Apply(a), matrix.Apply(b), shape.Id);
                    Arc(corners[next],matrix);
                }
                return;
            }
            if (shape.Type is ShapeType.Circle or ShapeType.Ellipse)
            {
                AddContour(ClosestEllipsePoint(shape, candidate));
                var center=matrix.Apply(new(shape.PositionX,shape.PositionY));
                var u=matrix.Apply(shape.Points[1]);var v=matrix.Apply(shape.Points[3]);
                CurveContacts(t=>new(center.X+(u.X-center.X)*Math.Cos(t*Math.PI*2)+(v.X-center.X)*Math.Sin(t*Math.PI*2),
                    center.Y+(u.Y-center.Y)*Math.Cos(t*Math.PI*2)+(v.Y-center.Y)*Math.Sin(t*Math.PI*2)));
                return;
            }
            if (shape is IRoundedPolygonShape rounded)
            {
                var corners = rounded.RoundedGeometry.Corners;
                for (var i = 0; i < corners.Count; i++)
                { var next = (i + 1) % corners.Count; Line(matrix.Apply(corners[i].TangentOut), matrix.Apply(corners[next].TangentIn), shape.Id); Arc(corners[next],matrix); }
                return;
            }
            var framePoints=shape is ImageShape image?image.SelectionPoints:shape.Points;
            for (var i = 1; i < framePoints.Count; i++) Line(matrix.Apply(framePoints[i - 1]), matrix.Apply(framePoints[i]), shape.Id);
            if (framePoints.Count > 2 && (ShapeTopologyInspector.GetTopology(shape) == ShapeTopology.Closed || shape is ITextShape or ImageShape))
                Line(matrix.Apply(framePoints[^1]), matrix.Apply(framePoints[0]), shape.Id);
        }
        foreach (var shape in shapes) Visit(shape);
        var anchors = discrete.Where(a => compatible?.Invoke(a.Position) ?? true).ToArray();
        // Prioritize actual vertices/endpoints, then midpoints/centers, then continuous contours.
        foreach (var kinds in new[] { new[] { SnapAnchorKind.Vertex, SnapAnchorKind.PathNode, SnapAnchorKind.Endpoint },
            new[] { SnapAnchorKind.EdgeMidpoint }, new[] { SnapAnchorKind.Center, SnapAnchorKind.CardinalPoint } })
            if (FindClosestAnchor(candidate, anchors.Where(a => kinds.Contains(a.Kind)), tolerance) is { } hit)
                return new(hit.Position, hit.Anchor.Kind switch { SnapAnchorKind.Endpoint => PointSnapKind.Endpoint,
                    SnapAnchorKind.EdgeMidpoint => PointSnapKind.Midpoint, SnapAnchorKind.Center => PointSnapKind.Center,
                    SnapAnchorKind.CardinalPoint => PointSnapKind.Contour, _ => PointSnapKind.Vertex }) { ReferenceAnchor = hit.Anchor };
        if (contours.Count > 0) return new(contours.OrderBy(candidate.DistanceTo).First(), PointSnapKind.Contour);
        var bounds = new ShapeBounds(candidate.X, candidate.Y, candidate.X, candidate.Y);
        var guideSnap = Calculate(bounds, Array.Empty<ShapeBounds>(), guides, tolerance, new(true, true, false));
        var guided = new Point(candidate.X + guideSnap.X.Correction, candidate.Y + guideSnap.Y.Correction);
        if ((guideSnap.X.Type != SnapTargetType.None || guideSnap.Y.Type != SnapTargetType.None) && candidate.DistanceTo(guided) <= tolerance && (compatible?.Invoke(guided) ?? true))
            return new(guided, guideSnap.X.Type != SnapTargetType.None && guideSnap.Y.Type != SnapTargetType.None ? PointSnapKind.Intersection : PointSnapKind.Guide);
        foreach (var axisPoint in new[] { new Point(guided.X, candidate.Y), new Point(candidate.X, guided.Y) }.OrderBy(candidate.DistanceTo))
            if (candidate.DistanceTo(axisPoint) > 0 && candidate.DistanceTo(axisPoint) <= tolerance && (compatible?.Invoke(axisPoint) ?? true))
                return new(axisPoint, PointSnapKind.Guide);
        if (gridStepMm > 0)
        {
            var grid = new Point(Math.Round(candidate.X / gridStepMm) * gridStepMm, Math.Round(candidate.Y / gridStepMm) * gridStepMm);
            if(movementAxis == GuideOrientation.Horizontal)grid=new(grid.X,candidate.Y);
            if(movementAxis == GuideOrientation.Vertical)grid=new(candidate.X,grid.Y);
            if (candidate.DistanceTo(grid) <= tolerance && (compatible?.Invoke(grid) ?? true)) return new(grid, PointSnapKind.Grid);
        }
        return new(candidate);
    }

    // Ellipse cardinal points define its exact affine frame, including rotation/reflection.
    // Optimize the analytic ellipse parameter; do not substitute a polygon or cubic approximation.
    private static Point ClosestEllipsePoint(IShape shape, Point target)
    {
        var center = new Point(shape.PositionX, shape.PositionY);
        var x = new Point((shape.Points[1].X - shape.Points[0].X) / 2, (shape.Points[1].Y - shape.Points[0].Y) / 2);
        var y = new Point((shape.Points[3].X - shape.Points[2].X) / 2, (shape.Points[3].Y - shape.Points[2].Y) / 2);
        var matrix=AffineGeometry.EffectiveTransform(shape);
        Point At(double t) => matrix.Apply(new(center.X + x.X * Math.Cos(t) + y.X * Math.Sin(t), center.Y + x.Y * Math.Cos(t) + y.Y * Math.Sin(t)));
        const int samples = 64; var step = 2 * Math.PI / samples;
        var best = Enumerable.Range(0, samples).MinBy(i => target.DistanceTo(At(i * step)));
        var left = (best - 1) * step; var right = (best + 1) * step;
        for (var i = 0; i < 64; i++)
        {
            var a = left + (right - left) / 3; var b = right - (right - left) / 3;
            if (target.DistanceTo(At(a)) <= target.DistanceTo(At(b))) right = b; else left = a;
        }
        return At((left + right) / 2);
    }
}
