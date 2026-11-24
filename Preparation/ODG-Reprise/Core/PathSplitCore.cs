// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using static OpenDarkLivery.Candidate.Core.PathArrangementGeometry;
using Half = OpenDarkLivery.Candidate.Core.PathArrangementGeometry.Half;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Staged, managed arrangement of canonical Paths in document millimetres.
/// CandidateToleranceMm bounds adaptive search; CoincidenceMm confirms contacts.
/// Neither is a visual snap or an authorization to insert a closing edge.</summary>
internal static class PathSplitCore
{
    public const double CandidateToleranceMm=CurveToleranceMm;
    public const double CoincidenceMm=Epsilon;

    public static PathSplitInput Prepare(IEnumerable<IShape> sources,PathSplitBudgets? budgets=null,CancellationToken token=default)
    {
        ArgumentNullException.ThrowIfNull(sources);token.ThrowIfCancellationRequested();budgets??=new();budgets.Validate();
        var result=new List<PathSplitSegment>();var ids=new HashSet<Guid>();
        foreach(var source in sources)
        {
            token.ThrowIfCancellationRequested();
            if(!ids.Add(source.Id))throw new ArgumentException("Source dupliquée.",nameof(sources));
            if(source is not ITypedPathShape path)throw new ArgumentException("Le CORE requiert des Paths canoniques ligne/cubique.",nameof(sources));
            var matrix=AffineGeometry.EffectiveTransform(source);matrix.Validate();
            var fillRule=source is CompoundPathShape compound?compound.FillRule:PathFillRule.NonZero;
            foreach(var contour in ContourGeometry.Contours(path))
            {
                // CompoundPath stores its contours in its own native frame; their
                // historical rotation is already baked into the canonical nodes.
                if(contour.Nodes.Any(n=>n.CornerRadius>0))throw new ArgumentException("Arrondis non canoniques : convertir explicitement avant le CORE.");
                var nodes=contour.Nodes.ToDictionary(n=>n.Id,n=>matrix.Apply(n.Position));
                foreach(var segment in contour.Segments)
                {
                    token.ThrowIfCancellationRequested();Check(result.Count+1,budgets.Segments,"segments");
                    var a=nodes[segment.StartNodeId];var b=nodes[segment.EndNodeId];
                    Point? c1=null,c2=null;
                    if(segment is PathCubicBezierSegment c) { c1=matrix.Apply(c.Control1);c2=matrix.Apply(c.Control2); }
                    Validate(a);Validate(b);if(c1 is {} p)Validate(p);if(c2 is {} q)Validate(q);
                    var curve=new Curve(a,b,c1,c2,$"{source.Id:N}/{contour.Id:N}/{segment.Id:N}");
                    result.Add(new(source.Id,contour.Id,segment,segment.StartNodeId,segment.EndNodeId,curve,fillRule,contour.IsClosed,source.VisualStyle,matrix));
                }
            }
        }
        return new(result.OrderBy(s=>s.SourceId).ThenBy(s=>s.ContourId).ThenBy(s=>s.SegmentId),budgets);
    }

    private sealed record SearchEdge(PathSplitSegment Source,Edge Edge,ShapeBounds Bounds);

    public static PathIntersectionSet CollectIntersections(PathSplitInput input,CancellationToken token=default)
    {
        ArgumentNullException.ThrowIfNull(input);token.ThrowIfCancellationRequested();
        var edges=new List<SearchEdge>();
        foreach(var segment in input.Segments)
        {
            var curve=segment.Curve;
            IEnumerable<Edge> Leaves()
            {
                if(curve.C1 is not {} c){yield return new(curve,0,1);yield break;}
                // Split search intervals at analytic extrema before adaptive
                // chords: small-amplitude multiple crossings must not disappear
                // simply because their amplitude is below the candidate tolerance.
                var stops=new[]{0d,1d}.Concat(CubicBezierGeometry.Extrema(curve.A.X,c.X,curve.C2!.Value.X,curve.B.X,0))
                    .Concat(CubicBezierGeometry.Extrema(curve.A.Y,c.Y,curve.C2!.Value.Y,curve.B.Y,0)).Distinct().Order().ToArray();
                for(var i=1;i<stops.Length;i++)
                {
                    var part=Restrict(curve,stops[i-1],stops[i]);
                    foreach(var leaf in Subdivide(curve,part.A,part.C1!.Value,part.C2!.Value,part.B,stops[i-1],stops[i],0))yield return leaf;
                }
            }
            var leaves=Leaves();
            foreach(var edge in leaves)
            {
                token.ThrowIfCancellationRequested();Check(edges.Count+1,input.Budgets.SearchEdges,"candidats subdivisés");
                if(edge.A.DistanceTo(edge.B)<=Epsilon&&curve.C1==null)continue;
                var restricted=Restrict(curve,edge.Start,edge.End);
                var bounds=restricted.C1 is {} control?CubicBezierGeometry.Bounds(restricted.A,control,restricted.C2!.Value,restricted.B)
                    :new ShapeBounds(Math.Min(edge.A.X,edge.B.X),Math.Min(edge.A.Y,edge.B.Y),Math.Max(edge.A.X,edge.B.X),Math.Max(edge.A.Y,edge.B.Y));
                edges.Add(new(segment,edge,bounds));
            }
        }
        var sorted=edges.OrderBy(e=>e.Bounds.MinX).ThenBy(e=>e.Source.Curve.Owner,StringComparer.Ordinal).ThenBy(e=>e.Edge.Start).ToArray();
        var active=new List<SearchEdge>();var hits=new List<PathIntersection>();var diagnostics=new List<PathSplitDiagnostic>();
        var overlaps=new Dictionary<(string,string),PathIntersection?>();var candidates=0;
        var byPair=new Dictionary<(PathSplitSegment,PathSplitSegment),List<PathIntersection>>();
        // Deterministic sweep. Precise tests only receive overlapping canonical
        // leaf bounds. Worst case is quadratic, bounded by the candidate budget.
        foreach(var next in sorted)
        {
            token.ThrowIfCancellationRequested();active.RemoveAll(e=>e.Bounds.MaxX+CandidateToleranceMm*2<next.Bounds.MinX);
            foreach(var previous in active)
            {
                token.ThrowIfCancellationRequested();
                if(previous.Bounds.MaxY+CandidateToleranceMm*2<next.Bounds.MinY||next.Bounds.MaxY+CandidateToleranceMm*2<previous.Bounds.MinY)continue;
                var a=previous;var b=next;
                if(string.CompareOrdinal(a.Source.Curve.Owner,b.Source.Curve.Owner)>0)(a,b)=(b,a);
                if(ReferenceEquals(a.Source,b.Source)&&Math.Abs(a.Edge.End-b.Edge.Start)<1e-12)continue;
                if(ReferenceEquals(a.Source,b.Source)&&Math.Abs(b.Edge.End-a.Edge.Start)<1e-12)continue;
                Check(++candidates,input.Budgets.Candidates,"couples candidats");
                var pair=(a.Source.Curve.Owner,b.Source.Curve.Owner);
                if(!ReferenceEquals(a.Source,b.Source))
                {
                    if(!overlaps.TryGetValue(pair,out var overlap))
                    {
                        overlaps[pair]=overlap=Overlap(a.Source,b.Source);
                        if(overlap!=null)
                        {
                            Add(overlap);diagnostics.Add(new("Overlap","Chevauchement conservé ; matérialisation automatique indéterminée."));
                        }
                    }
                    if(overlap!=null)continue;
                }
                foreach(var contact in Contacts(a.Edge,b.Edge,token,()=>
                    diagnostics.Add(new("IntersectionAmbiguous",$"Contact canonique non résolu : {a.Source.Curve.Owner} / {b.Source.Curve.Owner}. Aucune coupure conjecturée."))))
                {
                    var ta=SnapParameter(a.Source,contact.A);var tb=SnapParameter(b.Source,contact.B);
                    if(ReferenceEquals(a.Source,b.Source)&&Math.Abs(ta-tb)<1e-10)continue;
                    var point=a.Source.Evaluate(ta);
                    if(point.DistanceTo(b.Source.Evaluate(tb))>Epsilon)continue;
                    var kind=ta==0||ta==1||tb==0||tb==1?PathIntersectionKind.Endpoint:
                        Parallel(a.Source.Curve.Derivative(ta),b.Source.Curve.Derivative(tb))?PathIntersectionKind.Tangent:PathIntersectionKind.Crossing;
                    Add(new(kind,a.Source,b.Source,ta,tb,point));
                }
            }
            active.Add(next);
        }
        void Add(PathIntersection hit)
        {
            // A leaf boundary can discover the same canonical contact repeatedly.
            // Pair identity, parameter neighbourhood and point must all agree.
            if(!byPair.TryGetValue((hit.A,hit.B),out var pairHits))byPair[(hit.A,hit.B)]=pairHits=new();
            if(pairHits.Any(h=>h.Kind==hit.Kind&&
                Math.Abs(h.TA-hit.TA)<=1e-8&&Math.Abs(h.TB-hit.TB)<=1e-8&&h.Point.DistanceTo(hit.Point)<=Epsilon))return;
            Check(hits.Count+1,input.Budgets.Intersections,"intersections");hits.Add(hit);pairHits.Add(hit);
        }
        return new(input,hits.OrderBy(h=>h.A.Curve.Owner,StringComparer.Ordinal).ThenBy(h=>h.B.Curve.Owner,StringComparer.Ordinal)
            .ThenBy(h=>h.TA).ThenBy(h=>h.TB),diagnostics,candidates);
    }

    private static bool Parallel(Point a,Point b)
    {
        var length=Math.Sqrt((a.X*a.X+a.Y*a.Y)*(b.X*b.X+b.Y*b.Y));
        return length<=1e-24||Math.Abs(Cross(a,b))<=length*1e-8;
    }
    private static double SnapParameter(PathSplitSegment segment,double t)
    {
        t=Math.Clamp(t,0,1);
        // Numeric coincidence plus parameter proximity, never the candidate tolerance.
        if(t<1e-8&&segment.Start.DistanceTo(segment.Evaluate(t))<=Epsilon)return 0;
        if(1-t<1e-8&&segment.End.DistanceTo(segment.Evaluate(t))<=Epsilon)return 1;
        return t;
    }
    private static PathIntersection? Overlap(PathSplitSegment a,PathSplitSegment b)
    {
        var ca=a.Curve;var cb=b.Curve;
        if(ca.C1==null&&cb.C1==null)
        {
            if(ca.A.DistanceTo(ca.B)<=Epsilon||cb.A.DistanceTo(cb.B)<=Epsilon)return null;
            var direction=Sub(ca.B,ca.A);var length=ca.A.DistanceTo(ca.B);
            if(Math.Abs(Cross(Sub(cb.A,ca.A),direction))/length>Epsilon||Math.Abs(Cross(Sub(cb.B,ca.A),direction))/length>Epsilon)return null;
            var t0=Parameter(cb.A,ca.A,ca.B);var t1=Parameter(cb.B,ca.A,ca.B);
            var lo=Math.Max(0,Math.Min(t0,t1));var hi=Math.Min(1,Math.Max(t0,t1));
            if(hi<=lo||ca.At(lo).DistanceTo(ca.At(hi))<=Epsilon)return null;
            return new(PathIntersectionKind.Overlap,a,b,lo,Parameter(ca.At(lo),cb.A,cb.B),ca.At(lo),
                hi,Parameter(ca.At(hi),cb.A,cb.B),ca.At(hi));
        }
        if(ca.C1==null||cb.C1==null)return CollinearCubicOverlap(a,b);
        double Closest(Curve curve,Point p)=>CubicBezierGeometry.FindClosestParameter(curve.A,curve.C1!.Value,curve.C2!.Value,curve.B,p);
        var matches=new List<(double A,double B)>();
        foreach(var t in new[]{0d,1d})
        {
            var s=Closest(cb,ca.At(t));if(ca.At(t).DistanceTo(cb.At(s))<=Epsilon)matches.Add((t,SnapParameter(b,s)));
            s=Closest(ca,cb.At(t));if(cb.At(t).DistanceTo(ca.At(s))<=Epsilon)matches.Add((SnapParameter(a,s),t));
        }
        if(matches.Count<2)return null;
        var first=matches.OrderBy(p=>p.A).First();var last=matches.OrderBy(p=>p.A).Last();
        if(last.A-first.A<1e-10)return null;
        var x=Restrict(ca,first.A,last.A);var y=Restrict(cb,first.B,last.B);
        if(x.A.DistanceTo(y.A)>Epsilon||x.B.DistanceTo(y.B)>Epsilon||x.C1!.Value.DistanceTo(y.C1!.Value)>Epsilon||x.C2!.Value.DistanceTo(y.C2!.Value)>Epsilon)return null;
        return new(PathIntersectionKind.Overlap,a,b,first.A,first.B,x.A,last.A,last.B,x.B);
    }
    private static PathIntersection? CollinearCubicOverlap(PathSplitSegment a,PathSplitSegment b)
    {
        var line=a.Curve.C1==null?a:b;var cubic=ReferenceEquals(line,a)?b:a;
        var direction=Sub(line.End,line.Start);var length=line.Start.DistanceTo(line.End);
        if(length<=Epsilon)return null;
        if(new[]{cubic.Start,cubic.Control1!.Value,cubic.Control2!.Value,cubic.End}
            .Any(p=>Math.Abs(Cross(Sub(p,line.Start),direction))/length>Epsilon))return null;
        // Only a monotone collinear cubic has one corresponding interval.
        var scalars=new[]{cubic.Start,cubic.Control1.Value,cubic.Control2.Value,cubic.End}.Select(p=>Parameter(p,line.Start,line.End)).ToArray();
        var increasing=scalars[3]>=scalars[0];
        if(Enumerable.Range(1,3).Any(i=>increasing?scalars[i]<scalars[i-1]:scalars[i]>scalars[i-1]))
            throw new InvalidOperationException("Chevauchement cubique colinéaire non monotone : correspondances ambiguës.");
        var lo=Math.Max(0,Math.Min(scalars[0],scalars[3]));var hi=Math.Min(1,Math.Max(scalars[0],scalars[3]));
        if(hi<=lo||(hi-lo)*length<=Epsilon)return null;
        double T(double value)
        {
            var left=0d;var right=1d;
            for(var i=0;i<60;i++){var mid=(left+right)/2;if((Parameter(cubic.Evaluate(mid),line.Start,line.End)<value)==increasing)left=mid;else right=mid;}
            return (left+right)/2;
        }
        var t0=SnapParameter(cubic,T(lo));var t1=SnapParameter(cubic,T(hi));
        return ReferenceEquals(line,a)?new(PathIntersectionKind.Overlap,a,b,lo,t0,line.Evaluate(lo),hi,t1,line.Evaluate(hi)):
            new(PathIntersectionKind.Overlap,a,b,Math.Min(t0,t1),t0<t1?lo:hi,cubic.Evaluate(Math.Min(t0,t1)),
                Math.Max(t0,t1),t0<t1?hi:lo,cubic.Evaluate(Math.Max(t0,t1)));
    }

    public static PathSplitPieces SplitAtIntersections(PathSplitInput input,PathIntersectionSet intersections,CancellationToken token=default)
    {
        ArgumentNullException.ThrowIfNull(input);ArgumentNullException.ThrowIfNull(intersections);
        if(!ReferenceEquals(input,intersections.Input))throw new ArgumentException("Intersections d'une autre préparation.");
        token.ThrowIfCancellationRequested();
        var cuts=input.Segments.ToDictionary(s=>s,_=>new List<double>{0,1});
        foreach(var hit in intersections.Intersections)
        {
            token.ThrowIfCancellationRequested();cuts[hit.A].Add(hit.TA);cuts[hit.B].Add(hit.TB);
            if(hit.EndTA is {} endA)cuts[hit.A].Add(endA);if(hit.EndTB is {} endB)cuts[hit.B].Add(endB);
        }
        var result=new List<PathSplitFragment>();var diagnostics=intersections.Diagnostics.ToList();
        foreach(var source in input.Segments)
        {
            token.ThrowIfCancellationRequested();var curve=source.Curve;
            // A returning cubic is not a null segment. Split it for the canonical
            // PathShape contract (at least two nodes) and the half-edge graph.
            if(curve.C1!=null&&curve.A.DistanceTo(curve.B)<=Epsilon)cuts[source].Add(.5);
            var ordered=new List<double>();
            foreach(var t in cuts[source].Select(t=>SnapParameter(source,t)).Order())
            {
                if(ordered.Count>0&&Math.Abs(t-ordered[^1])<=1e-8&&source.Evaluate(t).DistanceTo(source.Evaluate(ordered[^1]))<=Epsilon)continue;
                ordered.Add(t);
            }
            for(var i=1;i<ordered.Count;i++)
            {
                token.ThrowIfCancellationRequested();var start=ordered[i-1];var end=ordered[i];var part=Restrict(curve,start,end);
                if(part.A.DistanceTo(part.B)<=Epsilon&&
                    (part.C1==null||part.C1.Value.DistanceTo(part.A)<=Epsilon&&part.C2!.Value.DistanceTo(part.A)<=Epsilon))
                {diagnostics.Add(new("Degenerate","Segment numériquement nul ignoré."));continue;}
                Check(result.Count+1,input.Budgets.Fragments,"morceaux");
                result.Add(new(source,start,end,part.A,part.B,part.C1,part.C2));
            }
        }
        return new(input,result,diagnostics);
    }

    public static PathSplitTopology BuildTopology(PathSplitPieces pieces,CancellationToken token=default)
    {
        ArgumentNullException.ThrowIfNull(pieces);token.ThrowIfCancellationRequested();
        var edges=pieces.Fragments.Select(f=>new Edge(f.Source.Curve,f.StartParameter,f.EndParameter));
        var graph=Build(edges,Array.Empty<string>(),true,token,pieces.Input.Budgets.Cycles,!pieces.Diagnostics.Any(d=>d.Code=="Overlap"));
        var diagnostics=pieces.Diagnostics.ToList();
        if(graph.Outgoing.Any(o=>o.Count>2))diagnostics.Add(new("Branching","Embranchement : aucune continuité produit/style n'est choisie automatiquement."));
        return new(pieces,graph,diagnostics);
    }

    public static IReadOnlyList<PathSplitChain> ExtractOpenChains(PathSplitTopology topology,CancellationToken token=default)
    {
        ArgumentNullException.ThrowIfNull(topology);token.ThrowIfCancellationRequested();
        if(topology.Diagnostics.Any(d=>d.Code=="Overlap"))return Array.Empty<PathSplitChain>();
        var graph=topology.Graph;var visited=new HashSet<int>();var result=new List<PathSplitChain>();
        foreach(var vertex in Enumerable.Range(0,graph.Vertices.Count).Where(i=>graph.Outgoing[i].Count!=2))
            foreach(var start in graph.Outgoing[vertex])
            {
                token.ThrowIfCancellationRequested();if(visited.Contains(start/2))continue;
                var fragments=new List<PathSplitFragment>();var current=start;
                while(true)
                {
                    token.ThrowIfCancellationRequested();if(!visited.Add(current/2))break;
                    fragments.Add(Fragment(topology,graph.Halves[current]));var edge=graph.Halves[current];
                    if(graph.Outgoing[edge.B].Count!=2)break;
                    current=graph.Outgoing[edge.B].Single(h=>h!=edge.Twin);
                }
                // A chain that returns to its start is a real graph cycle, never
                // an open portion whose endpoints should be joined later.
                if(fragments.Count>0&&graph.Halves[current].B!=vertex)
                    result.Add(new(Array.AsReadOnly(fragments.ToArray()),StyleConflict(fragments)));
            }
        return Array.AsReadOnly(result.ToArray());
    }

    public static IReadOnlyList<PathSplitCycle> ExtractClosedCycles(PathSplitTopology topology,CancellationToken token=default)
    {
        ArgumentNullException.ThrowIfNull(topology);token.ThrowIfCancellationRequested();
        if(topology.Diagnostics.Any(d=>d.Code=="Overlap"))return Array.Empty<PathSplitCycle>();
        var graph=topology.Graph;var cycles=new List<PathSplitCycle>();
        foreach(var face in graph.Faces)
        {
            token.ThrowIfCancellationRequested();
            // A face walk can visit a dangling branch in both directions. That
            // bridge is not part of its boundary cycle.
            var directions=face.Edges.Select(e=>(e.Curve,e.A,e.B,e.Start,e.End)).ToHashSet();
            var ring=face.Edges.Where(e=>!directions.Contains((e.Curve,e.B,e.A,e.End,e.Start))).ToArray();
            if(ring.Length<2)continue;
            if(Enumerable.Range(0,ring.Length).Any(i=>ring[i].B!=ring[(i+1)%ring.Length].A))continue;
            // Touching loops can share a vertex in the same face walk. Emit its
            // elementary cycles rather than materializing a figure-eight contour.
            var walk=new List<Half>();var nodes=new List<int>{ring[0].A};var nodeIndex=new Dictionary<int,int>{{ring[0].A,0}};
            foreach(var edge in ring)
            {
                token.ThrowIfCancellationRequested();walk.Add(edge);
                if(!nodeIndex.TryGetValue(edge.B,out var repeat)){nodeIndex[edge.B]=nodes.Count;nodes.Add(edge.B);continue;}
                var loop=walk.Skip(repeat).ToArray();var area=CurvedArea(loop,graph.Vertices);
                if(area>1e-10)
                {
                    Check(cycles.Count+1,topology.Pieces.Input.Budgets.Cycles,"cycles");
                    var fragments=loop.Select(h=>Fragment(topology,h)).ToArray();
                    cycles.Add(new(Array.AsReadOnly(fragments),area,null,0,PathCycleRole.Unresolved,StyleConflict(fragments)));
                }
                walk.RemoveRange(repeat,walk.Count-repeat);
                for(var n=repeat+1;n<nodes.Count;n++)nodeIndex.Remove(nodes[n]);
                nodes.RemoveRange(repeat+1,nodes.Count-repeat-1);
            }
        }
        var parents=new int?[cycles.Count];
        var containmentCandidates=0;
        for(var i=0;i<cycles.Count;i++)
        {
            token.ThrowIfCancellationRequested();
            // Test a boundary point against a strictly larger disconnected cycle.
            // Shared vertices/edges denote contact, not strict containment.
            var point=cycles[i].Fragments[0].Start;
            bool Inside(int j)
            {
                token.ThrowIfCancellationRequested();
                if(cycles[j].Area<=cycles[i].Area)return false;
                Check(++containmentCandidates,topology.Pieces.Input.Budgets.Candidates,"imbrication");
                return
                !cycles[i].Fragments.Any(f=>cycles[j].Fragments.Any(g=>f.Start.DistanceTo(g.Start)<=Epsilon))&&
                Contains(cycles[j].Fragments,point,token);
            }
            var containing=Enumerable.Range(0,cycles.Count).Where(Inside).OrderBy(j=>cycles[j].Area).ToArray();
            if(containing.Length>0)parents[i]=containing[0];
        }
        for(var i=0;i<cycles.Count;i++)
        {
            token.ThrowIfCancellationRequested();var depth=0;var ancestor=parents[i];
            while(ancestor is {} a){depth++;ancestor=parents[a];}
            var role=Role(cycles,i,parents,depth);
            cycles[i]=cycles[i] with {Parent=parents[i],Depth=depth,Role=role};
        }
        return Array.AsReadOnly(cycles.ToArray());
    }

    private static PathCycleRole Role(IReadOnlyList<PathSplitCycle> cycles,int i,int?[] parents,int depth)
    {
        var sources=cycles[i].Fragments.Select(f=>f.Source.SourceId).Distinct().ToArray();
        if(sources.Length!=1||cycles[i].Fragments.Any(f=>!f.Source.SourceClosed))return PathCycleRole.Unresolved;
        var source=sources[0];var rule=cycles[i].Fragments[0].Source.FillRule;
        var ancestors=new List<int>();int? current=i;
        while(current is {} c)
        {
            if(cycles[c].Fragments.Any(f=>f.Source.SourceId!=source))return PathCycleRole.Unresolved;
            ancestors.Add(c);current=parents[c];
        }
        if(rule==PathFillRule.Legacy&&depth>0)return PathCycleRole.Unresolved;
        if(rule==PathFillRule.EvenOdd)return depth%2==1?PathCycleRole.Hole:depth==0?PathCycleRole.Exterior:PathCycleRole.Island;
        // Positive face walks may reverse the original contour. Preserve the
        // original orientation through each fragment's parameter direction.
        int Winding(int index)
        {
            var signs=cycles[index].Fragments.Select(f=>f.Orientation).Distinct().ToArray();
            return signs.Length==1?signs[0]:0;
        }
        var own=Winding(i);var outside=ancestors.Skip(1).Sum(Winding);
        if(own==0||ancestors.Any(a=>Winding(a)==0))return PathCycleRole.Unresolved;
        if(outside+own==0&&outside!=0)return PathCycleRole.Hole;
        if(outside==0&&outside+own!=0)return depth==0?PathCycleRole.Exterior:PathCycleRole.Island;
        // A nested same-winding contour does not bound a hole under nonzero.
        return PathCycleRole.Unresolved;
    }

    private static bool Contains(IReadOnlyList<PathSplitFragment> fragments,Point point,CancellationToken token)
    {
        var winding=0;
        foreach(var fragment in fragments)
        {
            token.ThrowIfCancellationRequested();var curve=fragment.Curve;
            var stops=curve.C1 is {} c?new[]{0d,1d}.Concat(CubicBezierGeometry.Extrema(curve.A.Y,c.Y,curve.C2!.Value.Y,curve.B.Y,0)).Order().ToArray():new[]{0d,1d};
            for(var i=1;i<stops.Length;i++)
            {
                var lo=stops[i-1];var hi=stops[i];var a=curve.At(lo);var b=curve.At(hi);
                var up=a.Y<=point.Y&&b.Y>point.Y;var down=b.Y<=point.Y&&a.Y>point.Y;if(!up&&!down)continue;
                for(var n=0;n<56;n++){var mid=(lo+hi)/2;if((curve.At(mid).Y<=point.Y)==up)lo=mid;else hi=mid;}
                if(curve.At((lo+hi)/2).X>point.X)winding+=up?1:-1;
            }
        }
        return winding!=0;
    }

    private static PathSplitFragment Fragment(PathSplitTopology topology,Half half)
    {
        var source=topology.Sources[half.Curve];
        var curve=Restrict(half.Curve,half.Start,half.End);
        return new(source,half.Start,half.End,curve.A,curve.B,curve.C1,curve.C2);
    }
    private static bool StyleConflict(IEnumerable<PathSplitFragment> fragments)
    {
        var sources=fragments.GroupBy(f=>f.Source.SourceId).Select(g=>g.First().Source).ToArray();
        return sources.Skip(1).Any(s=>!SameStyle(sources[0].Style,s.Style)||sources[0].SourceToDocument!=s.SourceToDocument);
    }
    private static bool SameStyle(ShapeVisualStyle a,ShapeVisualStyle b)
    {
        var x=a.Stroke;var y=b.Stroke;
        return a.FillEnabled==b.FillEnabled&&a.FillColor==b.FillColor&&Equals(a.FillGradient,b.FillGradient)&&
            Equals(a.StainedGlass,b.StainedGlass)&&a.Opacity==b.Opacity&&Equals(a.Shadow,b.Shadow)&&
            x.IsEnabled==y.IsEnabled&&x.Color==y.Color&&x.Width==y.Width&&x.Cap==y.Cap&&x.LineJoin==y.LineJoin&&
            x.MiterLimit==y.MiterLimit&&x.DashStyle==y.DashStyle&&x.DashOffset==y.DashOffset&&x.DashPattern.SequenceEqual(y.DashPattern)&&
            x.StartMarker==y.StartMarker&&x.EndMarker==y.EndMarker&&x.MarkerSize==y.MarkerSize;
    }
    private static void Validate(Point point)
    {
        if(!double.IsFinite(point.X)||!double.IsFinite(point.Y)||Math.Abs(point.X)>GeometryConstants.MaxCoordinate||Math.Abs(point.Y)>GeometryConstants.MaxCoordinate)
            throw new ArgumentOutOfRangeException(nameof(point),"Coordonnée document non finie ou hors limites.");
    }
    private static void Check(int count,int budget,string stage)
    { if(count>budget)throw new PathSplitBudgetException(stage); }
}
