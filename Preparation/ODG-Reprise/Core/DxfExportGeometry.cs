// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using ACadSharp.Entities;
using CSMath;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Reads native geometry. Never constructs or edits an ODG Path.</summary>
internal sealed class DxfExportGeometry(DocumentAffine matrix, double mmPerUnit)
{
    internal const double CurveToleranceMm = .0001;
    private XYZ Map(Point p)
    {
        p = matrix.Apply(p);
        if (!double.IsFinite(p.X) || !double.IsFinite(p.Y)) throw new NotSupportedException("Coordonnées non finies.");
        return new(p.X / mmPerUnit, -p.Y / mmPerUnit, 0);
    }
    private static Point Mix(Point a, Point b, double t) => new(a.X + (b.X-a.X)*t, a.Y + (b.Y-a.Y)*t);
    private bool Similarity => Math.Abs(matrix.A*matrix.C+matrix.B*matrix.D) <= 1e-12*matrix.MaxScale*matrix.MaxScale &&
        Math.Abs(matrix.A*matrix.A+matrix.B*matrix.B-matrix.C*matrix.C-matrix.D*matrix.D) <= 1e-12*matrix.MaxScale*matrix.MaxScale;

    internal IReadOnlyList<Entity> Convert(IShape shape)
    {
        if (shape is VectorMasterShape master) return Convert(master.Geometry);
        if (shape is ITextShape) throw new NotSupportedException("Texte : export TEXT/MTEXT et polices SHX reporté.");
        if (shape is ImageShape) throw new NotSupportedException("Image : hors export DXF géométrique.");
        if (shape is LinkedCloneShape) throw new NotSupportedException("Clone lié : convertir explicitement en objet indépendant avant export.");
        if (shape is CompoundPathShape compound)
            return compound.Contours.SelectMany(c => new DxfExportGeometry(matrix*c.DocumentTransform, mmPerUnit).Convert(c)).ToArray();
        if (shape is ITypedPathShape path) return new[] { Path(path) };
        if (shape is ILineShape) return new Entity[] { new Line { StartPoint = Map(shape.Points[0]), EndPoint = Map(shape.Points[1]) } };
        if (shape is EllipseShape)
        {
            var center = Mix(shape.Points[0], shape.Points[1], .5);
            return new[] { Ellipse(center, new(shape.Points[1].X-center.X, shape.Points[1].Y-center.Y),
                new(shape.Points[3].X-center.X, shape.Points[3].Y-center.Y)) };
        }
        // Legacy Arc/Bezier have no canonical curve contract in the common renderer.
        // Do not invent a circular or Bézier interpretation of their point lists.
        if (shape.Type is ShapeType.Arc or ShapeType.Bezier or ShapeType.Custom)
            throw new NotSupportedException("Forme historique sans courbe native définie : export non pris en charge.");
        if (shape is IRoundedPolygonShape rounded)
        {
            var corners = rounded.RoundedGeometry.Corners;
            if (corners.Any(c => c.Radius > GeometryConstants.Tolerance))
                return new[] { Rounded(corners, true, null) };
        }
        if (shape.Points.Count < 2) throw new NotSupportedException("Contour sans segment.");
        return new Entity[] { Polyline(shape.Points, shape.Type is not (ShapeType.Polyline or ShapeType.Spiral)) };
    }

    private LwPolyline Polyline(IEnumerable<Point> points, bool closed)
    {
        var poly = new LwPolyline { IsClosed = closed };
        foreach (var p in points) { var v = Map(p); poly.Vertices.Add(new LwPolyline.Vertex(new XY(v.X,v.Y))); }
        return poly;
    }
    private Entity Path(ITypedPathShape path)
    {
        // Straight heavy paths use their canonical nodes directly, without bounds,
        // rounded geometry, tessellation, or rebuilding the compatibility Points list.
        var curves = path.Segments.Any(s => s is PathCubicBezierSegment);
        if (!path.Nodes.Any(n => n.CornerRadius > GeometryConstants.Tolerance && n.CornerProfile != CornerProfile.Sharp))
        {
            if (!curves) return Polyline(path.Nodes.Select(n => n.Position), path.IsClosed);
            var spans = new List<Span>(path.Segments.Count);
            for (int i=0;i<path.Segments.Count;i++)
            {
                var a=path.Nodes[i].Position; var b=path.Nodes[(i+1)%path.Nodes.Count].Position;
                spans.Add(path.Segments[i] is PathCubicBezierSegment c ? new(a,c.Control1,c.Control2,b) : Straight(a,b));
            }
            return Spline(spans,path.IsClosed);
        }
        return Rounded(path.RoundedGeometry.Corners,path.IsClosed,path.Segments);
    }
    private Entity Rounded(IReadOnlyList<RoundedCorner> corners, bool closed, IReadOnlyList<IPathSegment>? segments)
    {
        var edgeCount=closed?corners.Count:corners.Count-1;
        if (Similarity && (segments == null || segments.All(s => s is PathLineSegment)))
        {
            var poly = new LwPolyline { IsClosed=closed };
            Add(corners[0].TangentOut,0);
            for(int i=0;i<edgeCount;i++)
            {
                var c=corners[(i+1)%corners.Count];
                var bulge=c.Radius > GeometryConstants.Tolerance ? -Math.Sign(matrix.Determinant)*Math.Tan(c.SweepAngle/4) : 0;
                // The last vertex of a closed polyline owns the closing arc.
                if (!closed || i<edgeCount-1 || bulge!=0) Add(c.TangentIn,bulge);
                if (bulge!=0 && (!closed || i<edgeCount-1)) Add(c.TangentOut,0);
            }
            return poly;
            void Add(Point p,double bulge) { var v=Map(p);poly.Vertices.Add(new LwPolyline.Vertex(new XY(v.X,v.Y)){Bulge=bulge}); }
        }
        var spans=new List<Span>();
        for(int i=0;i<edgeCount;i++)
        {
            var a=corners[i].TangentOut;var c=corners[(i+1)%corners.Count];
            spans.Add(segments?[i] is PathCubicBezierSegment cubic ? new(a,cubic.Control1,cubic.Control2,c.TangentIn) : Straight(a,c.TangentIn));
            if(c.Radius>GeometryConstants.Tolerance) AddArc(spans,c);
        }
        return Spline(spans,closed);
    }
    private readonly record struct Span(Point Start,Point Control1,Point Control2,Point End);
    private static Span Straight(Point a,Point b) => new(a,Mix(a,b,1d/3),Mix(a,b,2d/3),b);
    private void AddArc(List<Span> spans,RoundedCorner c)
    {
        // Cubic Hermite remainder bound in final physical mm, including affine scale.
        var step=Math.Min(Math.PI/2,Math.Pow(384*CurveToleranceMm/(Math.Sqrt(2)*c.Radius*matrix.MaxScale),.25));
        var count=Math.Max(1,(int)Math.Ceiling(Math.Abs(c.SweepAngle)/step));
        if(count>100000)throw new NotSupportedException("Arc trop grand pour la tolérance d'export.");
        for(int i=0;i<count;i++)
        {
            var t=c.StartAngle+c.SweepAngle*i/count;var h=c.SweepAngle/count;var u=t+h;
            Point At(double angle)=>new(c.Center.X+c.Radius*Math.Cos(angle),c.Center.Y+c.Radius*Math.Sin(angle));
            var a=i==0?c.TangentIn:At(t);var b=i==count-1?c.TangentOut:At(u);
            spans.Add(new(a,new(a.X-h*c.Radius*Math.Sin(t)/3,a.Y+h*c.Radius*Math.Cos(t)/3),
                new(b.X+h*c.Radius*Math.Sin(u)/3,b.Y-h*c.Radius*Math.Cos(u)/3),b));
        }
    }
    private Spline Spline(IReadOnlyList<Span> spans,bool closed)
    {
        var spline=new Spline { Degree=3, Flags=closed?SplineFlags.Closed:SplineFlags.None };
        spline.ControlPoints.Add(Map(spans[0].Start));
        spline.Knots.AddRange(new double[]{0,0,0,0});
        for(int i=0;i<spans.Count;i++)
        {
            var s=spans[i];spline.ControlPoints.Add(Map(s.Control1));spline.ControlPoints.Add(Map(s.Control2));spline.ControlPoints.Add(Map(s.End));
            for(int k=0;k<(i==spans.Count-1?4:3);k++)spline.Knots.Add(i+1);
        }
        return spline;
    }
    private Entity Ellipse(Point center,Point u,Point v)
    {
        var c=Map(center);var a=Map(new(center.X+u.X,center.Y+u.Y));var b=Map(new(center.X+v.X,center.Y+v.Y));
        var ux=a.X-c.X;var uy=a.Y-c.Y;var vx=b.X-c.X;var vy=b.Y-c.Y;
        // Left singular axes of the final 2x2 ellipse basis. This preserves shear.
        var xx=ux*ux+vx*vx;var yy=uy*uy+vy*vy;var xy=ux*uy+vx*vy;
        var angle=.5*Math.Atan2(2*xy,xx-yy);
        var largest=(xx+yy+Math.Sqrt((xx-yy)*(xx-yy)+4*xy*xy))/2;
        var major=Math.Sqrt(largest);var minor=Math.Abs(ux*vy-uy*vx)/major;
        if(!double.IsFinite(major+minor)||minor<=0)throw new NotSupportedException("Ellipse dégénérée.");
        if(Math.Abs(major-minor)<=1e-12*major) return new Circle { Center=c,Radius=major };
        return new Ellipse { Center=c,MajorAxisEndPoint=new(major*Math.Cos(angle),major*Math.Sin(angle),0),RadiusRatio=minor/major };
    }
}
