// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Column-vector affine: (x,y) -> (A*x+C*y+E, B*x+D*y+F).
/// L*R applies R first. Native geometry and its historical transforms remain intact.</summary>
public readonly record struct DocumentAffine(double A, double B, double C, double D, double E, double F)
{
    public static DocumentAffine Identity => new(1, 0, 0, 1, 0, 0);
    [JsonIgnore]
    public bool IsIdentity => this == Identity;
    [JsonIgnore]
    public double Determinant => A * D - B * C;
    public Point Apply(Point p) => new(A * p.X + C * p.Y + E, B * p.X + D * p.Y + F);
    public static DocumentAffine Translation(double x, double y) => new(1, 0, 0, 1, x, y);
    public static DocumentAffine Scale(double x, double y) => new(x, 0, 0, y, 0, 0);
    public static DocumentAffine ShearX(double factor) => new(1, 0, factor, 1, 0, 0);
    public static DocumentAffine ShearY(double factor) => new(1, factor, 0, 1, 0, 0);
    public static DocumentAffine Rotation(double degrees)
    {
        var r = degrees * Math.PI / 180; return new(Math.Cos(r), Math.Sin(r), -Math.Sin(r), Math.Cos(r), 0, 0);
    }
    public static DocumentAffine Around(Point p, DocumentAffine m) => Translation(p.X, p.Y) * m * Translation(-p.X, -p.Y);
    public static DocumentAffine operator *(DocumentAffine l, DocumentAffine r) => new(
        l.A*r.A+l.C*r.B, l.B*r.A+l.D*r.B, l.A*r.C+l.C*r.D, l.B*r.C+l.D*r.D,
        l.A*r.E+l.C*r.F+l.E, l.B*r.E+l.D*r.F+l.F);
    public bool TryInverse(out DocumentAffine inverse)
    {
        inverse = Identity;
        var max = Math.Max(Math.Max(Math.Abs(A), Math.Abs(B)), Math.Max(Math.Abs(C), Math.Abs(D)));
        var det = Determinant;
        if (!double.IsFinite(max + E + F + det) || max < 1e-9 || max > 1e9 || Math.Abs(det) <= 1e-12 * max * max) return false;
        inverse = new(D/det, -B/det, -C/det, A/det, (C*F-D*E)/det, (B*E-A*F)/det);
        return double.IsFinite(inverse.A+inverse.B+inverse.C+inverse.D+inverse.E+inverse.F);
    }
    public DocumentAffine Inverse() => TryInverse(out var result) ? result : throw new ArgumentException("Transformation affine singulière ou mal conditionnée.");
    public void Validate()
    {
        _ = Inverse();
        if(Math.Abs(E)>1e9 || Math.Abs(F)>1e9)throw new ArgumentException("Translation affine hors limites numériques.");
    }
    // Largest singular value, used to conservatively transport pointer tolerance.
    [JsonIgnore]
    public double MaxScale
    {
        get { var s=A*A+B*B+C*C+D*D; return Math.Sqrt((s+Math.Sqrt(Math.Max(0,s*s-4*Determinant*Determinant)))/2); }
    }
}

/// <summary>Documentary transform and hierarchy context, shared even by external IShape implementations.</summary>
public static class AffineGeometry
{
    private sealed class State { public DocumentAffine Transform = DocumentAffine.Identity; public IGroupShape? Parent; }
    private static readonly ConditionalWeakTable<IShape, State> States = new();
    public static DocumentAffine GetTransform(IShape shape) => States.TryGetValue(shape, out var state) ? state.Transform : DocumentAffine.Identity;
    public static void SetTransform(IShape shape, DocumentAffine transform)
    {
        ValidateTransform(shape,transform);States.GetOrCreateValue(shape).Transform=transform;
    }
    internal static void ValidateTransform(IShape shape, DocumentAffine transform)
    {
        transform.Validate();var parent=ParentTransform(shape);
        if(transform.IsIdentity && parent.IsIdentity)return;
        ValidateTree(shape,parent*transform);
    }
    private static void ValidateTree(IShape shape,DocumentAffine matrix)
    {
        matrix.Validate();
        if(shape is IGroupShape group) { foreach(var child in group.Children)ValidateTree(child,matrix*child.DocumentTransform);return; }
        foreach(var p in shape.Points)
        {
            var world=matrix.Apply(p);
            if(!double.IsFinite(world.X)||!double.IsFinite(world.Y))
                throw new ArgumentException("La transformation dépasse les limites géométriques du document.");
        }
    }
    internal static void SetParent(IShape shape, IGroupShape? parent) => States.GetOrCreateValue(shape).Parent = parent;
    public static IGroupShape? Parent(IShape shape) => States.TryGetValue(shape, out var state) ? state.Parent : null;
    public static DocumentAffine ParentTransform(IShape shape) => Parent(shape) is { } parent ? EffectiveTransform(parent) : DocumentAffine.Identity;
    public static DocumentAffine EffectiveTransform(IShape shape) => ParentTransform(shape) * shape.DocumentTransform;
    public static bool HasTransform(IShape shape) => shape is DynamicArrayShape || !shape.DocumentTransform.IsIdentity || shape is GroupShape { AffinePivot: not null } || shape is IGroupShape group && group.Children.Any(HasTransform);
    public static Point ToWorld(IShape shape, Point native) => EffectiveTransform(shape).Apply(native);
    public static Point ToNative(IShape shape, Point world) => EffectiveTransform(shape).Inverse().Apply(world);
    public static ShapeBounds NativeBounds(IShape shape) => shape is VectorMasterShape master ? NativeBounds(master.Geometry) : shape is ShapeBase b ? b.GetNativeBounds() : shape.GetWorldBounds();
    public static ShapeBounds TransformBounds(ShapeBounds b, DocumentAffine m) => Bounds(new[] {
        m.Apply(new(b.MinX,b.MinY)), m.Apply(new(b.MaxX,b.MinY)), m.Apply(new(b.MaxX,b.MaxY)), m.Apply(new(b.MinX,b.MaxY)) });
    private static ShapeBounds Bounds(IEnumerable<Point> points)
    {
        double x=double.PositiveInfinity,y=x,right=double.NegativeInfinity,bottom=right;
        foreach(var p in points) { x=Math.Min(x,p.X); y=Math.Min(y,p.Y); right=Math.Max(right,p.X); bottom=Math.Max(bottom,p.Y); }
        return double.IsPositiveInfinity(x) ? default : new(x,y,right,bottom);
    }
    internal static ShapeBounds WorldBounds(IShape shape, ShapeBounds native)
    {
        var m=EffectiveTransform(shape);
        // Text selection bounds must keep the same meaning before and after a
        // translation. The identity shortcut otherwise changes ink into layout.
        if(shape is ITextShape)return Bounds(TextRenderBounds.SelectionPoints(shape).Select(m.Apply));
        if(m.IsIdentity)return native;
        // A rigid translation preserves every native extremum and stroke
        // extent. Dense vector groups previously recomputed all path extrema
        // on their first move, despite already having exact native bounds.
        if(shape is ITypedPathShape&&m.A==1&&m.B==0&&m.C==0&&m.D==1)
            return new(native.MinX+m.E,native.MinY+m.F,native.MaxX+m.E,native.MaxY+m.F);
        if (shape.Type is ShapeType.Circle or ShapeType.Ellipse)
        {
            var p=shape.Points; var center=m.Apply(new((p[0].X+p[1].X)/2,(p[0].Y+p[1].Y)/2));
            var u=m.Apply(p[1]); var v=m.Apply(p[3]);
            var dx=Math.Sqrt(Math.Pow(u.X-center.X,2)+Math.Pow(v.X-center.X,2));
            var dy=Math.Sqrt(Math.Pow(u.Y-center.Y,2)+Math.Pow(v.Y-center.Y,2));
            return new(center.X-dx,center.Y-dy,center.X+dx,center.Y+dy);
        }
        if(shape is ImageShape)return Bounds(shape.Points.Select(m.Apply));
        if(shape is ITypedPathShape path)
        {
            var cache = path is PathShape concrete ? PathGeometryCache.For(concrete) : null;
            var half=path.Stroke.IsEnabled?path.Stroke.Width/2:0;
            if (cache?.WorldBounds is { } cached && cache.WorldStroke == half &&
                cache.WorldCap == path.Stroke.Cap && cache.WorldJoin == path.Stroke.LineJoin && cache.WorldMiter == path.Stroke.MiterLimit &&
                cache.WorldMatrix.A == m.A && cache.WorldMatrix.B == m.B &&
                cache.WorldMatrix.C == m.C && cache.WorldMatrix.D == m.D)
            {
                var dx = m.E-cache.WorldMatrix.E; var dy = m.F-cache.WorldMatrix.F;
                return new(cached.MinX+dx,cached.MinY+dy,cached.MaxX+dx,cached.MaxY+dy);
            }
            using var timing = InteractionPerformance.Measure("Path.WorldBounds.Compute");
            var result=PathBounds(path,m);
            var x=half*Math.Sqrt(m.A*m.A+m.C*m.C);var y=half*Math.Sqrt(m.B*m.B+m.D*m.D);
            var world = new ShapeBounds(result.MinX-x,result.MinY-y,result.MaxX+x,result.MaxY+y);
            world = PathStrokeGeometry.IncludeBounds(path, world, m);
            if (cache != null) { cache.WorldBounds = world; cache.WorldMatrix = m; cache.WorldStroke = half;
                cache.WorldCap = path.Stroke.Cap; cache.WorldJoin = path.Stroke.LineJoin; cache.WorldMiter = path.Stroke.MiterLimit; }
            return world;
        }
        if(shape is IRoundedPolygonShape rounded)return Bounds(rounded.RoundedGeometry.Corners.SelectMany(c=>CornerExtrema(c,m)));
        if(shape is not ITypedPathShape && shape is not ILineShape && shape is not IRoundedPolygonShape)
            return Bounds(shape.Points.Select(m.Apply));
        return TransformBounds(native,m);
    }
    // Same extrema traversal as world paint bounds, without stroke expansion.
    internal static ShapeBounds PathBounds(ITypedPathShape path, DocumentAffine matrix)
    {
        if(path is CompoundPathShape compound)return compound.GeometryBounds(matrix);
        if(path is not PathShape concrete)return ComputePathBounds(path,matrix);
        var cache=PathGeometryCache.For(concrete);
        var bounds=cache.AffineBounds??=new();
        if(bounds.TryGetValue(matrix,out var saved))return saved;
        var result=ComputePathBounds(path,matrix);
        if(bounds.Count>=2)bounds.Clear();
        bounds[matrix]=result;return result;
    }
    internal static ShapeBounds ComputePathBounds(ITypedPathShape path, DocumentAffine matrix)
    {
        using var timing = InteractionPerformance.Measure("PathGeometry.Bounds.Compute");
        return Bounds((path is CompoundPathShape compound ? compound.Contours : new[] { path })
            .SelectMany(p => PathExtrema(p, matrix)));
    }

    private static IEnumerable<Point> PathExtrema(ITypedPathShape path, DocumentAffine m)
    {
        var corners=path.RoundedGeometry.Corners;
        foreach(var corner in corners)foreach(var p in CornerExtrema(corner,m))yield return p;
        for(var i=0;i<path.Segments.Count;i++)
            if(path.Segments[i] is PathCubicBezierSegment cubic)
            {
                var b=CubicBezierGeometry.Bounds(m.Apply(corners[i].TangentOut),m.Apply(cubic.Control1),m.Apply(cubic.Control2),m.Apply(corners[(i+1)%corners.Count].TangentIn));
                yield return new(b.MinX,b.MinY);yield return new(b.MaxX,b.MaxY);
            }
    }
    private static IEnumerable<Point> CornerExtrema(RoundedCorner c,DocumentAffine m)
    {
        yield return m.Apply(c.TangentIn);yield return m.Apply(c.TangentOut);
        if(c.Radius<=GeometryConstants.Tolerance)yield break;
        static double Normalize(double a)=>(a%(2*Math.PI)+2*Math.PI)%(2*Math.PI);
        foreach(var angle in new[]{Math.Atan2(m.C,m.A),Math.Atan2(m.C,m.A)+Math.PI,Math.Atan2(m.D,m.B),Math.Atan2(m.D,m.B)+Math.PI})
            if((c.SweepAngle>=0?Normalize(angle-c.StartAngle):Normalize(c.StartAngle-angle))<=Math.Abs(c.SweepAngle)+1e-12)
                yield return m.Apply(new(c.Center.X+c.Radius*Math.Cos(angle),c.Center.Y+c.Radius*Math.Sin(angle)));
    }
    /// <summary>Apply one world-space gesture to selection roots atomically; descendants retain their own matrices.</summary>
    public static void ApplyWorld(IEnumerable<IShape> selection, DocumentAffine delta)
    {
        delta.Validate();
        if (delta.IsIdentity) return;
        var selected=selection.Distinct().ToHashSet();
        bool HasSelectedAncestor(IShape s) { for(var p=Parent(s);p!=null;p=Parent(p))if(selected.Contains(p))return true; return false; }
        var changes=selected.Where(s=>!HasSelectedAncestor(s)).Select(s=>
        {
            var parent=ParentTransform(s); var value=parent.Inverse()*delta*parent*s.DocumentTransform;
            ValidateTransform(s,value); return (Shape:s, Value:value);
        }).ToArray();
        foreach(var change in changes)change.Shape.DocumentTransform=change.Value;
    }
}
