// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using static OpenDarkLivery.Candidate.Core.PathArrangementGeometry;

namespace OpenDarkLivery.Candidate.Core;

internal sealed record PathSeparateHereRequest(PathSplitRequest Request,int Contour,int First,int Second,IReadOnlySet<Guid> Nodes);

/// <summary>Explicit node-to-node separation. Walk the native contour twice,
/// preserving its segments, then add the two user-requested closing lines.
/// This is independent of the external-blade PathDivision tool.</summary>
internal static class PathSeparateHere
{
    internal static bool CanApply(IDocument document,ITypedPathShape path,IReadOnlyCollection<Guid> selected)
    {
        if(selected.Count!=2||selected.Distinct().Count()!=2)return false;
        if(path.Segments.Count>12000||path.Segments.Any(s=>s is not PathLineSegment and not PathCubicBezierSegment))return false;
        if(!ContourGeometry.Contours(path).Any(c=>c.IsClosed&&selected.All(id=>c.Nodes.Any(n=>n.Id==id&&n.CornerRadius==0))))return false;
        if(path is CompoundPathShape compound&&compound.Contours.Any(c=>!c.DocumentTransform.IsIdentity))return false;
        try {ContourGeometry.ValidateSource(document,path);return true;}
        catch(ContourToolException){return false;}
    }
    internal static PathSeparateHereRequest Capture(IDocument document,ITypedPathShape path,IReadOnlyCollection<Guid> selected)
    {
        if(!CanApply(document,path,selected))throw new PathSplitRefusal("HereSelection","Sélectionnez deux points du même contour fermé en édition des nœuds.");
        var contours=ContourGeometry.Contours(path).ToArray();
        var contour=Array.FindIndex(contours,c=>c.IsClosed&&selected.All(id=>c.Nodes.Any(n=>n.Id==id)));
        var indices=contours[contour].Nodes.Select((n,i)=>(n,i)).Where(x=>selected.Contains(x.n.Id)).Select(x=>x.i).Order().ToArray();
        var paint=path.Clone();ContourGeometry.CopyStyle(path,paint);paint.VisualStyle.Shadow=path.VisualStyle.Shadow;
        var source=new PathSplitSource(path,paint,DocumentHierarchyLocator.Find(document,path)!,AffineGeometry.EffectiveTransform(path),path.DocumentTransform,
            Array.AsReadOnly(contours.Select(c=>new PathSplitContour(c.Id,Array.AsReadOnly(c.Segments.Select(s=>s.Id).ToArray()),c.IsClosed)).ToArray()));
        var request=new PathSplitRequest(document,PathSplitOperation.Here,new IShape[]{path},ShapeStateCapture.CaptureMany(new IShape[]{path}),
            new[]{source},new PathSplitInput(Array.Empty<PathSplitSegment>(),new PathSplitBudgets()));
        return new(request,contour,indices[0],indices[1],selected.ToHashSet());
    }
    internal static PathSplitPlan Calculate(PathSeparateHereRequest captured,CancellationToken token=default)
    {
        token.ThrowIfCancellationRequested();var request=captured.Request;var source=request.Sources.Single();
        var original=ContourGeometry.Contours((ITypedPathShape)source.Paint).ToArray();var contour=original[captured.Contour];
        if(contour.Nodes[captured.First].Position.DistanceTo(contour.Nodes[captured.Second].Position)<=Epsilon)
            throw new PathSplitRefusal("HereDegenerate","Choisissez deux points distincts pour obtenir deux formes fermées. Aucun changement n'a été appliqué.");
        var pieces=new[]{Walk(contour,captured.First,captured.Second),Walk(contour,captured.Second,captured.First)};
        var holesByPiece=new[]{new List<ITypedPathShape>(),new List<ITypedPathShape>()};
        if(pieces.Any(p=>Math.Abs(Area(p))<=1e-10))
            throw new PathSplitRefusal("HereDegenerate","Ces deux points ne permettent pas de créer deux formes fermées avec une surface. Choisissez d'autres points.");
        if(original.Length>1)
        {
            try {AttachHoles(original,captured.Contour,pieces,source.Paint is CompoundPathShape compound?compound.FillRule:PathFillRule.NonZero,token);}
            catch(ArgumentException)
            {throw new PathSplitRefusal("HereHoleAmbiguous","Les zones creuses de cet objet ne peuvent pas être vérifiées sans ambiguïté. Aucun changement n'a été appliqué.");}
        }
        var shapes=new IShape[2];
        for(var i=0;i<2;i++)
        {
            token.ThrowIfCancellationRequested();IShape shape=pieces[i];
            if(holesByPiece[i].Count>0)shape=new CompoundPathShape(new ITypedPathShape[]{pieces[i]}.Concat(holesByPiece[i]));
            else if(source.Paint is CompoundPathShape)shape=new CompoundPathShape(new[]{pieces[i]});
            PathSplitEditing.CopyAppearance(source,shape);shapes[i]=shape;
        }
        return new(request,new[]{new PathSplitReplacement(source,shapes)},Array.Empty<PathSplitDiagnostic>());

        // Per-request ownership, with no shared state between asynchronous operations.
        void AttachHoles(ITypedPathShape[] contours,int selected,PathShape[] outputs,PathFillRule rule,CancellationToken cancellation)
        {
            var native=new CompoundPathShape(contours){FillRule=rule};var topology=Topology(native,cancellation);
            var cycles=PathSplitCore.ExtractClosedCycles(topology,cancellation);
            var selectedId=native.Contours[selected].Id;
            var selectedCycles=cycles.Where(c=>c.Fragments.Any(f=>f.Source.ContourId==selectedId)).ToArray();
            if(selectedCycles.Length!=1||selectedCycles[0].Depth!=0)
                throw new PathSplitRefusal("HereHole","Les points choisis sont sur une zone creuse ou ambiguë. Aucun changement n'a été appliqué.");
            for(var j=0;j<contours.Length;j++)
            {
                if(j==selected)continue;cancellation.ThrowIfCancellationRequested();
                var contourId=native.Contours[j].Id;var holes=cycles.Where(c=>c.Fragments.Any(f=>f.Source.ContourId==contourId)).ToArray();
                if(holes.Length!=1||holes[0].Role!=PathCycleRole.Hole||holes[0].Depth!=1)
                    throw new PathSplitRefusal("HereHoleAmbiguous","Les zones creuses ou les autres formes de cet objet ne peuvent pas être rattachées sans ambiguïté. Aucun changement n'a été appliqué.");
                var owners=new List<int>();
                for(var i=0;i<2;i++)
                {
                    var candidate=new CompoundPathShape(new[]{(ITypedPathShape)outputs[i],contours[j]}){FillRule=rule};
                    var input=PathSplitCore.Prepare(new[]{(IShape)candidate},token:cancellation);
                    var hits=PathSplitCore.CollectIntersections(input,cancellation);
                    if(hits.Diagnostics.Any(d=>d.Code=="IntersectionAmbiguous")||hits.Intersections.Any(h=>h.A.ContourId!=h.B.ContourId))
                        throw new PathSplitRefusal("HereHoleCrossed","La coupe traverse ou touche une zone creuse. Choisissez d'autres points ; l'objet a été conservé.");
                    var candidateCycles=PathSplitCore.ExtractClosedCycles(PathSplitCore.BuildTopology(PathSplitCore.SplitAtIntersections(input,hits,cancellation),cancellation),cancellation);
                    var holeId=candidate.Contours[1].Id;var hole= candidateCycles.Where(c=>c.Fragments.Any(f=>f.Source.ContourId==holeId)).ToArray();
                    if(hole.Length==1&&hole[0].Depth==1&&hole[0].Role==PathCycleRole.Hole)owners.Add(i);
                }
                if(owners.Count!=1)throw new PathSplitRefusal("HereHoleAmbiguous","Une zone creuse ne peut pas être rattachée à une seule pièce. Aucun changement n'a été appliqué.");
                holesByPiece[owners[0]].Add(contours[j]);
            }
        }
    }
    private static PathSplitTopology Topology(IShape source,CancellationToken token)
    {var input=PathSplitCore.Prepare(new[]{source},token:token);var hits=PathSplitCore.CollectIntersections(input,token);
        if(hits.Intersections.Any(h=>h.Kind==PathIntersectionKind.Overlap)||hits.Diagnostics.Any(d=>d.Code=="IntersectionAmbiguous"))
            throw new PathSplitRefusal("HereHoleAmbiguous","Les zones creuses de cet objet sont ambiguës. Aucun changement n'a été appliqué.");
        return PathSplitCore.BuildTopology(PathSplitCore.SplitAtIntersections(input,hits,token),token);}
    private static PathShape Walk(ITypedPathShape contour,int start,int end)
    {
        var indices=new List<int>{start};for(var i=(start+1)%contour.Nodes.Count;;i=(i+1)%contour.Nodes.Count){indices.Add(i);if(i==end)break;}
        var nodes=indices.Select(i=>contour.Nodes[i]).Select(n=>new PathNode(n.Position,cornerRadius:n.CornerRadius,cornerProfile:n.CornerProfile,nodeType:n.NodeType)).ToArray();
        var segments=new List<IPathSegment>();
        for(var i=0;i<indices.Count-1;i++)
            segments.Add(contour.Segments[indices[i]] is PathCubicBezierSegment c
                ?new PathCubicBezierSegment(Guid.NewGuid(),nodes[i].Id,nodes[i+1].Id,c.Control1,c.Control2)
                :new PathLineSegment(Guid.NewGuid(),nodes[i].Id,nodes[i+1].Id));
        return new PathShape(nodes,segments,true,new StrokeStyle());
    }
    private static double Area(ITypedPathShape path)
    {
        var points=path.Nodes.Select(n=>n.Position).ToArray();var edges=path.Segments.Select((s,i)=>
        {
            var curve=s is PathCubicBezierSegment c?new Curve(points[i],points[(i+1)%points.Length],c.Control1,c.Control2,""):
                new Curve(points[i],points[(i+1)%points.Length],null,null,"");return new PathArrangementGeometry.Half(i,(i+1)%points.Length,0,curve,0,1);
        }).ToArray();return CurvedArea(edges,points);
    }
}
