// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using SkiaSharp;
using static OpenDarkLivery.Candidate.Core.PathArrangementGeometry;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Planar half-edge arrangement in document coordinates, followed by Skia PathOps
/// clipping against the nonzero source area. Construction and region curves retain cubics.
/// Candidate intersections use adaptive subdivision at 0.001 mm, followed by refinement
/// on the canonical curves. Faces merge consecutive pieces of the same curve.
/// Numerical vertex coincidence is 1e-8 mm; visual snap tolerances never enter this engine.</summary>
public static class StainedGlassGeometry
{
    public const double CurveToleranceMm=PathArrangementGeometry.CurveToleranceMm;
    internal static IReadOnlyList<Point> Flatten(StainedGlassPath path)=>ContourGeometry.Flatten(path.ToPath(),CurveToleranceMm);
    private static IEnumerable<Edge> Edges(StainedGlassPath path)
    {
        var nodes=path.Nodes.ToDictionary(n=>n.Id,n=>n.Position);
        foreach(var s in path.Segments)
        {
            var curve=new Curve(nodes[s.Start],nodes[s.End],s.Kind==PathSegmentKind.CubicBezier?s.Control1:null,s.Kind==PathSegmentKind.CubicBezier?s.Control2:null,path.Id.ToString("N"));
            if(curve.C1 is not { } c1){if(curve.A.DistanceTo(curve.B)>Epsilon)yield return new(curve,0,1);continue;}
            foreach(var edge in Subdivide(curve,curve.A,c1,curve.C2!.Value,curve.B,0,1,0))yield return edge;
        }
    }
    private static SKPath Native(IEnumerable<StainedGlassPath> paths,Point origin)=>BooleanGeometry.BuildPath(paths.Select(p=>p.ToPath()),origin);
    private static SKPath FacePath(Face face,Point origin)
    {
        var p=new SKPath();SKPoint NativePoint(Point v)=>new((float)(v.X-origin.X),(float)(v.Y-origin.Y));
        p.MoveTo(NativePoint(face.Points[0]));
        for(var i=0;i<face.Edges.Length;i++)
        {
            var first=face.Edges[i];var last=first;
            while(i+1<face.Edges.Length&&ReferenceEquals(first.Curve,face.Edges[i+1].Curve)&&Math.Abs(last.End-face.Edges[i+1].Start)<1e-9){last=face.Edges[++i];}
            var end=first.Curve.At(last.End);
            if(first.Curve.C1==null){p.LineTo(NativePoint(end));continue;}
            // Restrict a cubic using endpoint derivatives, equivalent to de Casteljau.
            var start=first.Curve.At(first.Start);var d0=first.Curve.Derivative(first.Start);var d1=first.Curve.Derivative(last.End);var dt=(last.End-first.Start)/3;
            p.CubicTo(NativePoint(new(start.X+d0.X*dt,start.Y+d0.Y*dt)),NativePoint(new(end.X-d1.X*dt,end.Y-d1.Y*dt)),NativePoint(end));
        }
        p.Close();return p;
    }
    private static ITypedPathShape CanonicalFace(Face face, Func<int,Point>? vertex = null, Func<int,bool>? keepVertex = null)
    {
        static double Endpoint(Curve curve,double t)
        {
            // The graph already identifies vertices within Epsilon. Refined
            // contacts between adjacent source cubics can be a few ulps off
            // their common endpoint; use that original endpoint verbatim.
            if(Math.Abs(t)<=1e-8&&curve.At(t).DistanceTo(curve.A)<=Epsilon)return 0;
            if(Math.Abs(1-t)<=1e-8&&curve.At(t).DistanceTo(curve.B)<=Epsilon)return 1;
            return t;
        }
        var nodes=new List<PathNode>{new(vertex?.Invoke(face.Edges[0].A) ?? face.Edges[0].Curve.At(Endpoint(face.Edges[0].Curve,face.Edges[0].Start)))};
        var segments=new List<IPathSegment>();
        for(var i=0;i<face.Edges.Length;i++)
        {
            var first=face.Edges[i];var last=first;
            while(i+1<face.Edges.Length&&ReferenceEquals(first.Curve,face.Edges[i+1].Curve)&&Math.Abs(last.End-face.Edges[i+1].Start)<1e-9 && keepVertex?.Invoke(last.B) != true)
                last=face.Edges[++i];
            var t0=Endpoint(first.Curve,first.Start);var t1=Endpoint(first.Curve,last.End);
            var start=nodes[^1];var end=i==face.Edges.Length-1?nodes[0]:new PathNode(vertex?.Invoke(last.B) ?? first.Curve.At(t1));
            if(i!=face.Edges.Length-1)nodes.Add(end);
            if(first.Curve.C1==null)segments.Add(new PathLineSegment(Guid.NewGuid(),start.Id,end.Id));
            else
            {
                // Whole original curves are copied, without even evaluating an
                // equivalent restriction that would round their control points.
                var whole=t0==0&&t1==1;var reverse=t0==1&&t1==0;
                var d0=first.Curve.Derivative(t0);var d1=first.Curve.Derivative(t1);var dt=(t1-t0)/3;
                var c1=whole?first.Curve.C1.Value:reverse?first.Curve.C2!.Value:new Point(start.Position.X+d0.X*dt,start.Position.Y+d0.Y*dt);
                var c2=whole?first.Curve.C2!.Value:reverse?first.Curve.C1.Value:new Point(end.Position.X-d1.X*dt,end.Position.Y-d1.Y*dt);
                segments.Add(new PathCubicBezierSegment(Guid.NewGuid(),start.Id,end.Id,c1,c2));
            }
        }
        return new PathShape(nodes,segments,true,new StrokeStyle());
    }
    private static double Area(SKPath path,Point origin,IShape source)
    {
        if(path.IsEmpty)return 0;
        var shape=BooleanGeometry.ReadResult(path,origin,source) as ITypedPathShape;
        return shape==null?0:Math.Abs(ContourGeometry.Contours(shape).Sum(c=>SignedArea(ContourGeometry.Flatten(c,CurveToleranceMm))));
    }
    public static StainedGlassFill Calculate(IShape source,IEnumerable<StainedGlassPath> boundaries,StainedGlassFill? previous=null,
        IReadOnlyList<StainedGlassAttachment>? attachments=null)
        => CalculateCore(source, boundaries, previous, attachments);

    // Cutting keeps passive holes in sourceArea without using them as graph separators.
    // The public Vitrail entry point retains its established full-outline policy.
    internal static StainedGlassFill CalculateCutPartition(IShape source, IEnumerable<StainedGlassPath> boundaries,
        Action<IReadOnlyList<Guid>>? graphContours = null)
    {
        var cuts = boundaries.ToArray();
        var passive = PathCutTopology.PassiveHoleContours((ITypedPathShape)source, cuts);
        return CalculateCore(source, cuts, null, null, passive, graphContours);
    }

    // Polygon materialization needs native shared edges, not float clipping output.
    // This entry point is deliberately separate from normal Segment/Bezier Vitrail.
    internal static StainedGlassFill CalculatePolygonMaterialization(IShape source, StainedGlassFill previous)
    {
        // Use the persisted outline identities. Re-converting a primitive generates
        // unrelated node/segment IDs and invalidates its stored attachments.
        var outline = new CompoundPathShape(previous.Outline.Select(p => p.ToPath()),
            source.Name, source.RotationDegrees) { FillRule = PathFillRule.NonZero };
        ContourGeometry.CopyStyle(source, outline);
        outline.DocumentTransform = source.DocumentTransform;
        return CalculateCore(outline, previous.Boundaries, previous, previous.Attachments, preservePolygonFaces: true);
    }

    // Polyline materialization uses the same native graph correspondence, including
    // curved outlines. Normal Segment/Bezier publication is not changed.
    internal static StainedGlassFill CalculatePolylineMaterialization(IShape source, StainedGlassFill previous) =>
        CalculatePolygonMaterialization(source, previous);

    private static StainedGlassFill CalculateCore(IShape source, IEnumerable<StainedGlassPath> boundaries,
        StainedGlassFill? previous, IReadOnlyList<StainedGlassAttachment>? attachments,
        IReadOnlySet<int>? passiveContours = null, Action<IReadOnlyList<Guid>>? graphContours = null,
        bool preservePolygonFaces = false)
    {
        StainedGlassEditing.Validate(source);
        if (source is VectorMasterShape { IsComposed: true } master)
        {
            var composedCuts = boundaries.ToArray();
            var regions = new List<StainedGlassRegion>();
            var endpoints = new List<Point>();
            foreach (var part in master.Appearance)
            {
                // Each stored region is an independent source area for the existing engine.
                var local = Calculate(part, composedCuts, previous);
                regions.AddRange(local.Regions.Select(r => r with { Identity = "" }));
                endpoints.AddRange(local.OpenEndpoints);
            }
            var used = new HashSet<Guid>();
            regions = regions.Select(r => used.Add(r.Id) ? r : r with { Id = Guid.NewGuid() }).ToList();
            var composedOutline = ContourGeometry.Contours(master.Geometry).Select((p,i) =>
                StainedGlassPath.FromPath(p, previous?.Outline.ElementAtOrDefault(i)?.Id));
            var composed = new StainedGlassFill(composedOutline, composedCuts, regions, previous?.ExpectedRegions ?? regions.Count,
                previous?.ActiveRegionId, endpoints.Distinct(), attachments);
            ValidatePartition(composed);
            return composed;
        }
        var typed=StainedGlassEditing.SourcePath(source);
        var outline=ContourGeometry.Contours(typed).Select((p,i)=>StainedGlassPath.FromPath(p,passiveContours != null ? p.Id : previous?.Outline.ElementAtOrDefault(i)?.Id)).ToArray();
        if(typed.Nodes.Any(n=>n.CornerRadius>0))
        {
            var center=source.GetWorldBounds();var o=new Point(center.CenterX,center.CenterY);
            using var native=Native(outline,o);
            if(BooleanGeometry.ReadResult(native,o,source) is not ITypedPathShape canonical)throw new InvalidOperationException("Contour sans aire fermée.");
            outline=ContourGeometry.Contours(canonical).Select((p,i)=>StainedGlassPath.FromPath(p,previous?.Outline.ElementAtOrDefault(i)?.Id)).ToArray();
        }
        var cuts=boundaries.ToArray();
        if(cuts.Length>256 || cuts.Select(b=>b.Id).Distinct().Count()!=cuts.Length)throw new InvalidOperationException("Trop de séparations ou identités dupliquées.");
        // A passive hole remains in sourceArea, but cannot generate a graph face
        // or split a material region merely by existing next to the finite blade.
        var graphOutline = outline.Where((_, i) => passiveContours?.Contains(i) != true).ToArray();
        graphContours?.Invoke(graphOutline.Select(c => c.Id).ToArray());
        var edges=graphOutline.Concat(cuts).SelectMany(Edges).ToArray();
        if(edges.Length>12000)throw new InvalidOperationException("Cette géométrie est trop complexe pour le Mode Vitrail V1.");
        for(var i=0;i<edges.Length;i++)for(var j=i+1;j<edges.Length;j++)Intersect(edges[i],edges[j]);
        var graph=Build(edges,cuts.Select(c=>c.Id.ToString("N")).ToArray());
        var faces=graph.Faces;var outgoing=graph.Outgoing;var Vertex=graph.Vertex;
        // A polygon's materialized regions must use the SAME graph vertex on
        // either side of an edge. Re-evaluating the reversed carrier can differ
        // by an ulp even after float clipping is removed. At stored endpoints,
        // prefer the original outline/cutter point verbatim.
        var polygonVertices = preservePolygonFaces ? outline.Concat(cuts).SelectMany(p=>p.Nodes).Select(n=>n.Position).ToArray() : null;
        Point PolygonVertex(int index)
        {
            var point = graph.Vertices[index];
            foreach (var original in polygonVertices!) if (original.DistanceTo(point) <= Epsilon) return original;
            return point;
        }
        StainedGlassPath[] PolygonOutline()
        {
            return outline.Select(contour =>
            {
                // Source half-edges are in original contour order. Merge adaptive
                // curve subdivisions, but retain every true junction with a cutter.
                var halves=graph.Halves.Where(h=>h.Curve.Owner==contour.Id.ToString("N") && h.Start<h.End).ToArray();
                var native=CanonicalFace(new Face(Array.Empty<Point>(),halves,"",0,""),PolygonVertex,
                    index=>graph.Outgoing[index].Count>2);
                var nodes=native.Nodes.Select(n=>
                {
                    var original=contour.Nodes.FirstOrDefault(p=>p.Position.Equals(n.Position));
                    return original == null ? new PathNode(n.Position,n.Id,nodeType:n.NodeType)
                        : new PathNode(n.Position,original.Id,original.CornerRadius,original.CornerProfile,original.NodeType);
                }).ToArray();
                var ids=native.Nodes.Zip(nodes).ToDictionary(p=>p.First.Id,p=>p.Second.Id);
                var segments=native.Segments.Select(s=>s switch
                {
                    PathLineSegment line => (IPathSegment)(line with {StartNodeId=ids[line.StartNodeId],EndNodeId=ids[line.EndNodeId]}),
                    PathCubicBezierSegment cubic => cubic with {StartNodeId=ids[cubic.StartNodeId],EndNodeId=ids[cubic.EndNodeId]},
                    _=>throw new NotSupportedException()
                });
                return StainedGlassPath.FromPath(new PathShape(nodes,segments,true,new StrokeStyle()),contour.Id);
            }).ToArray();
        }
        var bounds=source.GetWorldBounds();var origin=new Point(bounds.CenterX,bounds.CenterY);
        using var sourceArea=Native(outline,origin);
        // Passive rings remain source geometry, not graph separators or PathOps
        // output. In particular a touching XOR hole must not be converted into
        // separate material lobes by clipping every face against that hole.
        using var graphArea=Native(graphOutline,origin);
        var passiveHoles=outline.Where((_,i)=>passiveContours?.Contains(i)==true).ToArray();
        var assignedHoles=new HashSet<Guid>();
        var nativeFaces=faces.Select(f=>FacePath(f,origin)).ToArray();var result=new List<StainedGlassRegion>();
        try
        {
            for(var i=0;i<faces.Count;i++)
            {
                using var face=new SKPath(nativeFaces[i]);
                var nested=false;
                // Disconnected nested cycles are holes of the enclosing face.
                for(var j=0;j<faces.Count;j++)if(faces[j].Area<faces[i].Area)
                {
                    using var outside=new SKPath();
                    if(!nativeFaces[j].Op(nativeFaces[i],SKPathOp.Difference,outside))throw new InvalidOperationException("Calcul Vitrail impossible.");
                    if(outside.IsEmpty)
                    {nested=true;using var sub=new SKPath();if(!face.Op(nativeFaces[j],SKPathOp.Difference,sub))throw new InvalidOperationException("Calcul Vitrail impossible.");face.Reset();face.FillType=sub.FillType;face.AddPath(sub);}
                }
                using var clipped=new SKPath();
                if(!face.Op(passiveHoles.Length>0?graphArea:sourceArea,SKPathOp.Intersect,clipped))throw new InvalidOperationException("Calcul Vitrail impossible.");
                // The empty mask is also "contained" by a difference query.
                // Never promote its un-clipped graph face to painted material.
                if (preservePolygonFaces && clipped.IsEmpty) continue;
                var path=(passiveHoles.Length>0 || preservePolygonFaces)&&!nested&&PathCutTopology.Contains(graphArea,nativeFaces[i])?
                    CanonicalFace(faces[i], preservePolygonFaces ? PolygonVertex : null):BooleanGeometry.ReadResult(clipped,origin,source) as ITypedPathShape;
                if(path==null)continue;
                var contours=ContourGeometry.Contours(path).Select(p=>StainedGlassPath.FromPath(p)).ToList();
                foreach(var hole in passiveHoles)
                {
                    using var holeArea=Native(new[]{hole},origin);
                    // Test the face before subtracting nested island cycles:
                    // that artificial island void is already inside this hole.
                    if(!PathCutTopology.Contains(nativeFaces[i],holeArea)||!PathCutTopology.Contains(graphArea,holeArea))continue;
                    if(!assignedHoles.Add(hole.Id))throw new InvalidOperationException("Trou attribué à plusieurs pièces de coupe.");
                    // An independent island was subtracted from this graph face.
                    // Its boundary is already inside the passive hole; retaining
                    // both negative rings would add material by double winding.
                    contours.RemoveAll(c=>
                    {
                        using var area=Native(new[]{c},origin);
                        return PathCutTopology.Contains(holeArea,area);
                    });
                    contours.Add(hole);
                }
                result.Add(new(Guid.NewGuid(),Array.AsReadOnly(contours.ToArray()),source.VisualStyle.FillColor,faces[i].Topology,faces[i].Identity));
            }
            if(assignedHoles.Count!=passiveHoles.Length)throw new InvalidOperationException("Un trou intact n’a pas de pièce de coupe propriétaire.");
            // Only unique topology words may claim a persistent identity. Ambiguous
            // faces retain the established geometric correspondence instead.
            foreach(var group in result.Select((r,i)=>(r,i)).GroupBy(x=>x.r.Identity).Where(g=>g.Count()>1))
                foreach(var item in group)result[item.i]=item.r with {Identity=""};
            // Largest overlap wins. Active region wins merges; ties use the old persistent ID.
            var used=new HashSet<Guid>();
            var matched=new HashSet<int>();
            if(previous!=null)
                for(var i=0;i<result.Count;i++)
                {
                    if(result[i].Identity.Length==0)continue;
                    var old=previous.RegionMemory.SingleOrDefault(r=>r.Identity==result[i].Identity);
                    if(old==null||!used.Add(old.Id))continue;
                    result[i]=result[i] with {Id=old.Id,Color=old.Color};matched.Add(i);
                }
            for(var i=0;i<result.Count;i++)
            {
                if(previous==null)break;
                if(matched.Contains(i))continue;
                using var next=Native(result[i].Contours,origin);
                var matches=previous.Regions.Select(old=>
                {
                    using var oldPath=Native(old.Contours,origin);using var overlap=new SKPath();
                    if(!next.Op(oldPath,SKPathOp.Intersect,overlap))throw new InvalidOperationException("Correspondance des régions impossible.");
                    var overlapArea=Area(overlap,origin,source);var oldArea=Area(oldPath,origin,source);
                    return (Region:old,Area:overlapArea,Absorbed:overlapArea>=oldArea*.95);
                }).Where(x=>x.Area>1e-10).OrderByDescending(x=>x.Absorbed&&x.Region.Id==previous.ActiveRegionId).ThenByDescending(x=>x.Area).ThenBy(x=>x.Region.Id).ToArray();
                if(matches.Length==0)continue;var chosen=matches[0].Region;
                result[i]=result[i] with {Id=used.Add(chosen.Id)?chosen.Id:result[i].Id,Color=chosen.Color};
            }
            var open=cuts.Where(c=>!c.IsClosed).SelectMany(c=>new[]{c.Nodes[0].Position,c.Nodes[^1].Position})
                .Where(p=>outgoing[Vertex(p)].Count<2).ToArray();
            // Include real cutter contacts in the silhouette as well as the faces.
            // Exact composite editing cannot infer collinearity of a rounded
            // double intersection on an otherwise unsplit oblique source edge.
            if (preservePolygonFaces) { outline=PolygonOutline(); attachments=null; }
            var fill=new StainedGlassFill(outline,cuts,result,previous?.ExpectedRegions??5,previous?.ActiveRegionId,open,attachments,previous?.RegionMemory);
            ValidatePartition(fill);return fill;
        }
        finally{foreach(var face in nativeFaces)face.Dispose();}
    }
    public static Point? Guide(StainedGlassFill fill,Point point,double pixelsPerMm,Guid? excludedBoundary=null)
    {
        if(!double.IsFinite(pixelsPerMm)||pixelsPerMm<=0)throw new ArgumentOutOfRangeException(nameof(pixelsPerMm));
        var tolerance=EditingInteractionMetrics.ScreenHitTolerancePx/pixelsPerMm;Point? best=null;
        foreach(var path in fill.Outline.Concat(fill.Boundaries.Where(b=>b.Id!=excludedBoundary)))
        {
            var nodes=path.Nodes.ToDictionary(n=>n.Id,n=>n.Position);
            foreach(var segment in path.Segments)
            {
                var a=nodes[segment.Start];var b=nodes[segment.End];Point p;
                if(segment.Kind==PathSegmentKind.CubicBezier)
                {
                    var t=CubicBezierGeometry.FindClosestParameter(a,segment.Control1,segment.Control2,b,point);
                    p=CubicBezierGeometry.Evaluate(a,segment.Control1,segment.Control2,b,t);
                    if(a.DistanceTo(point)<p.DistanceTo(point))p=a;if(b.DistanceTo(point)<p.DistanceTo(point))p=b;
                }
                else p=Lerp(a,b,Math.Clamp(Parameter(point,a,b),0,1));
                var d=p.DistanceTo(point);if(d<=tolerance){tolerance=d;best=p;}
            }
        }
        return best;
    }
    /// <summary>Validate coverage, containment and disjoint interiors before publication or load.</summary>
    public static void ValidatePartition(StainedGlassFill fill)
    {
        var source=fill.Outline.Count==1?fill.Outline[0].ToPath():new CompoundPathShape(fill.Outline.Select(c=>c.ToPath()));
        var b=source.GetWorldBounds();var origin=new Point(b.CenterX,b.CenterY);
        using var outline=Native(fill.Outline,origin);using var union=new SKPath();
        var tolerance=Math.Max(1e-7,b.Width*b.Height*1e-7);
        foreach(var region in fill.Regions)
        {
            using var path=Native(region.Contours,origin);using var overlap=new SKPath();using var next=new SKPath();
            if(!union.Op(path,SKPathOp.Intersect,overlap)||!union.Op(path,SKPathOp.Union,next)||Area(overlap,origin,source)>tolerance)
                throw new InvalidOperationException("Les régions se recouvrent. L’état précédent est conservé.");
            union.Reset();union.FillType=next.FillType;union.AddPath(next);
        }
        using var difference=new SKPath();
        if(!outline.Op(union,SKPathOp.Xor,difference)||Area(difference,origin,source)>tolerance)
            throw new InvalidOperationException("Les régions ne couvrent pas exactement la forme. L’état précédent est conservé.");
    }
    public static void ValidateAttachment(IShape shape)
    {
        if(shape.VisualStyle.StainedGlass is not { } fill)return;
        StainedGlassEditing.Validate(shape);
        var path=StainedGlassEditing.SourcePath(shape);
        var b=shape.GetWorldBounds();var origin=new Point(b.CenterX,b.CenterY);
        using var actual=BooleanGeometry.BuildPath(ContourGeometry.Contours(path),origin);
        using var stored=Native(fill.Outline,origin);using var difference=new SKPath();
        if(!actual.Op(stored,SKPathOp.Xor,difference)||Area(difference,origin,shape)>Math.Max(1e-7,b.Width*b.Height*1e-7))
            throw new InvalidOperationException("Le contour Vitrail ne correspond plus à la forme source.");
    }
}
