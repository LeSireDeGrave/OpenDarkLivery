// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Collections.Frozen;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;

namespace OpenDarkLivery.Candidate.Core;

// A detached editing surface. Neither this surface nor its correspondence tables
// is a document object or part of the v31 representation.
internal sealed partial class CompositePathEditing
{
    internal VectorMasterShape Master { get; }
    internal CompoundPathShape Path { get; }
    private readonly ITypedPathShape[] _sources;
    private readonly int[] _counts;
    private Guid[][] _nodes;
    private (Guid Id, bool Reverse)[][] _edges;
    private PathCanonicalState _previous;
    private IShapeStateSnapshot _sourceState;
    private readonly record struct Edge(Point Start, Point End, PathSegmentKind Kind, Point C1, Point C2);

    // Use the same validated logical correspondence as Synchronize. Coincident
    // nodes of independent contours/objects are not members of these groups.
    internal IReadOnlySet<Guid> MovingNodeIds(IReadOnlySet<Guid> selectedNodeIds) =>
        _nodes.Where(group => group.Any(selectedNodeIds.Contains)).SelectMany(group => group).ToFrozenSet();

    private CompositePathEditing(VectorMasterShape master, ITypedPathShape[] sources,
        PathCanonicalState[] states, Guid[][] nodes, (Guid, bool)[][] edges)
    {
        Master = master; _sources = sources; _counts = states.Select(s => s.Contours.Length).ToArray();
        _nodes = nodes; _edges = edges;
        var contours = states.SelectMany(s => s.Contours).Select(c =>
            new PathShape(c.Nodes.Select(n => new PathNode(n.Position,n.Id,n.CornerRadius,n.CornerProfile,n.NodeType)),
                c.Segments.Select(ToSegment), true, new StrokeStyle())).ToArray();
        Path = new CompoundPathShape(contours) { DocumentTransform = AffineGeometry.EffectiveTransform(master) };
        _previous = PathCanonicalState.Capture(Path);
        _sourceState=ShapeStateCapture.Capture(master);
    }
    private static IPathSegment ToSegment(PathSegmentState s) => s.Kind == PathSegmentKind.Line
        ? new PathLineSegment(s.Id,s.Start,s.End) : new PathCubicBezierSegment(s.Id,s.Start,s.End,s.Control1,s.Control2);

    internal static bool CanEdit(VectorMasterShape master) => TryCreate(master, out _);
    internal static bool TryCreate(VectorMasterShape master, out CompositePathEditing? editing)
    {
        editing = null;
        if (!master.IsComposed || master.VisualStyle.StainedGlass != null) return false;
        var sources = master.Appearance.Prepend(master.Geometry).ToArray();
        if (sources.Any(p => !p.IsClosed || p.Nodes.Any(n => n.CornerRadius != 0 || !double.IsFinite(n.Position.X) || !double.IsFinite(n.Position.Y)) ||
            !p.DocumentTransform.IsIdentity || p is CompoundPathShape c && c.Contours.Any(x => !x.DocumentTransform.IsIdentity))) return false;
        var states = sources.Select(PathCanonicalState.Capture).ToArray();
        if (states.SelectMany(s=>s.Contours).SelectMany(c=>c.Segments).Any(s=>
            !double.IsFinite(s.Control1.X) || !double.IsFinite(s.Control1.Y) || !double.IsFinite(s.Control2.X) || !double.IsFinite(s.Control2.Y))) return false;
        var vertices = states.SelectMany(s => s.Contours).SelectMany(c => c.Nodes).Select(n => n.Position).Distinct().ToArray();
        // Only straight edges can be subdivided from stored vertices without
        // recovering a curve parameter. Exact dyadic arithmetic avoids tolerance tests.
        states = states.Select(s => s with { Contours = s.Contours.Select(c => SplitLines(c,vertices)).ToArray() }).ToArray();
        var ids=states.SelectMany(s=>s.Contours).SelectMany(c=>c.Nodes.Select(n=>n.Id).Concat(c.Segments.Select(s=>s.Id))).ToArray();
        if(ids.Distinct().Count()!=ids.Length)return false;
        var occurrences = new Dictionary<Edge,List<(int Source, Guid Id, bool Reverse)>>();
        for (var i=0;i<states.Length;i++) foreach (var c in states[i].Contours)
        {
            var points = c.Nodes.ToDictionary(n=>n.Id,n=>n.Position);
            foreach(var s in c.Segments)
            {
                var a=points[s.Start]; var b=points[s.End];
                if (a.Equals(b)) return false;
                var reverse = a.X > b.X || a.X == b.X && a.Y > b.Y;
                var key = reverse ? new Edge(b,a,s.Kind,s.Control2,s.Control1) : new Edge(a,b,s.Kind,s.Control1,s.Control2);
                if(!occurrences.TryGetValue(key,out var list)) occurrences[key]=list=new();
                list.Add((i,s.Id,reverse));
            }
        }
        // Every exterior edge has one silhouette and one regional occurrence;
        // every interior edge has two opposite regional occurrences.
        if (occurrences.Values.Any(g => g.Count != 2 || g[0].Source == g[1].Source ||
            g.All(e=>e.Source!=0) && g[0].Reverse == g[1].Reverse)) return false;
        var nodes = states.SelectMany(s=>s.Contours).SelectMany(c=>c.Nodes)
            .GroupBy(n=>n.Position).Select(g=>g.Select(n=>n.Id).ToArray()).ToArray();
        var segmentNodes=states.SelectMany(s=>s.Contours).SelectMany(c=>c.Segments).ToDictionary(s=>s.Id);
        var neighbors=nodes.SelectMany(g=>g).ToDictionary(id=>id,_=>new HashSet<Guid>());
        foreach(var group in occurrences.Values)
        {
            var first=segmentNodes[group[0].Id]; var second=segmentNodes[group[1].Id];
            var same=group[0].Reverse==group[1].Reverse;
            void Link(Guid a,Guid b) { neighbors[a].Add(b); neighbors[b].Add(a); }
            Link(first.Start,same?second.Start:second.End); Link(first.End,same?second.End:second.Start);
        }
        // Coincidence alone does not weld two unrelated touching contours.
        foreach(var group in nodes)
        {
            var reached=new HashSet<Guid>(); var pending=new Stack<Guid>(); pending.Push(group[0]);
            while(pending.TryPop(out var id))if(reached.Add(id))foreach(var next in neighbors[id])pending.Push(next);
            if(group.Any(id=>!reached.Contains(id)))return false;
        }
        editing = new(master,sources,states,nodes,occurrences.Values.Select(g=>g.Select(e=>(e.Id,e.Reverse)).ToArray()).ToArray());
        return true;
    }

    // Integer units of 2^-1074 represent every finite double exactly.
    private static BigInteger Exact(double d)
    {
        var bits=BitConverter.DoubleToInt64Bits(d); var exponent=(int)((bits>>52)&2047);
        var fraction=bits&0xfffffffffffffL;
        var value=exponent==0 ? new BigInteger(fraction) : new BigInteger(fraction | (1L<<52)) << (exponent-1);
        return bits<0 ? -value : value;
    }
    private static bool Interior(Point p, Point a, Point b) => !p.Equals(a) && !p.Equals(b) &&
        p.X>=Math.Min(a.X,b.X) && p.X<=Math.Max(a.X,b.X) && p.Y>=Math.Min(a.Y,b.Y) && p.Y<=Math.Max(a.Y,b.Y) &&
        (Exact(p.X)-Exact(a.X))*(Exact(b.Y)-Exact(a.Y)) == (Exact(p.Y)-Exact(a.Y))*(Exact(b.X)-Exact(a.X));
    private static PathContourState SplitLines(PathContourState c, Point[] vertices)
    {
        var original=c.Nodes.ToDictionary(n=>n.Id);
        var nodes=new List<PathNodeState>(); var segments=new List<PathSegmentState>();
        foreach(var s in c.Segments)
        {
            var a=original[s.Start]; var b=original[s.End]; nodes.Add(a);
            var split=s.Kind==PathSegmentKind.Line ? vertices.Where(p=>Interior(p,a.Position,b.Position))
                .OrderBy(p=>a.Position.X!=b.Position.X ? (a.Position.X<b.Position.X ? p.X : -p.X) : (a.Position.Y<b.Position.Y ? p.Y : -p.Y)).ToArray() : Array.Empty<Point>();
            var start=a.Id;
            foreach(var p in split)
            {
                var node=new PathNodeState(SplitId(s.Id,p,0),p,0,CornerProfile.Sharp,BezierNodeType.Angle);
                nodes.Add(node); segments.Add(new(SplitId(s.Id,p,1),PathSegmentKind.Line,start,node.Id,default,default)); start=node.Id;
            }
            segments.Add(s with { Start=start });
        }
        return c with { Nodes=nodes.ToArray(), Segments=segments.ToArray() };
    }

    private static Guid SplitId(Guid segment,Point point,byte kind)
    {
        Span<byte> data=stackalloc byte[33]; segment.TryWriteBytes(data);
        System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(data[16..],BitConverter.DoubleToInt64Bits(point.X==0?0:point.X));
        System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(data[24..],BitConverter.DoubleToInt64Bits(point.Y==0?0:point.Y));
        data[32]=kind;
        return new Guid(SHA256.HashData(data).AsSpan(0,16));
    }

    internal void Synchronize()
    {
        try { SynchronizeCore(); }
        catch (Exception error) when(error is InvalidOperationException or ArgumentException)
        {
            PathCanonicalState.Restore(Path,_previous);
            throw;
        }
    }

    private void SynchronizeCore()
    {
        if (!_sourceState.StateEquals(ShapeStateCapture.Capture(Master)))
            throw new InvalidOperationException("La forme a changé hors de cette édition. Réouvrez le mode Chemin pour reconstruire ses frontières partagées.");
        var current=PathCanonicalState.Capture(Path);
        var oldNodes=_previous.Contours.SelectMany(c=>c.Nodes).ToDictionary(n=>n.Id);
        var nodes=current.Contours.SelectMany(c=>c.Nodes).ToDictionary(n=>n.Id);
        var oldSegments=_previous.Contours.SelectMany(c=>c.Segments).ToDictionary(s=>s.Id);
        var segments=current.Contours.SelectMany(c=>c.Segments).ToDictionary(s=>s.Id);
        if(!oldNodes.Keys.ToHashSet().SetEquals(nodes.Keys) || !oldSegments.Keys.ToHashSet().SetEquals(segments.Keys) ||
            current.Contours.Any(c=>!c.IsClosed) || nodes.Values.Any(n=>n.CornerRadius!=0 || n.CornerProfile!=oldNodes[n.Id].CornerProfile || !double.IsFinite(n.Position.X) || !double.IsFinite(n.Position.Y)) ||
            segments.Values.Any(s=>s.Kind!=oldSegments[s.Id].Kind || s.Start!=oldSegments[s.Id].Start || s.End!=oldSegments[s.Id].End))
            throw new InvalidOperationException("Cette opération topologique n'est pas disponible sur un master composé.");
        var changed=false;
        foreach(var group in _nodes)
        {
            var changes=group.Where(id=>nodes[id]!=oldNodes[id]).Select(id=>(nodes[id].Position,nodes[id].NodeType)).Distinct().ToArray();
            if(changes.Length>1) throw new InvalidOperationException("Modifications contradictoires d'un nœud partagé.");
            if(changes.Length==0)continue;
            changed=true;
            foreach(var id in group) nodes[id]=nodes[id] with { Position=changes[0].Position, NodeType=changes[0].NodeType };
        }
        foreach(var group in _edges)
        {
            var changes=group.Where(e=>segments[e.Id]!=oldSegments[e.Id]).Select(e=>
            {
                var s=segments[e.Id]; return (s.Kind,C1:e.Reverse?s.Control2:s.Control1,C2:e.Reverse?s.Control1:s.Control2);
            }).Distinct().ToArray();
            if(changes.Length>1)throw new InvalidOperationException("Modifications contradictoires d'une frontière partagée.");
            if(changes.Length==0)continue;
            changed=true; var value=changes[0];
            foreach(var e in group) segments[e.Id]=segments[e.Id] with { Kind=value.Kind,
                Control1=e.Reverse?value.C2:value.C1,Control2=e.Reverse?value.C1:value.C2 };
        }
        if(!changed)return;
        var next=current with { Contours=current.Contours.Select(c=>c with {
            Nodes=c.Nodes.Select(n=>nodes[n.Id]).ToArray(),Segments=c.Segments.Select(s=>segments[s.Id]).ToArray() }).ToArray() };
        // Preserve the active editor's node objects during a pointer gesture.
        foreach(var n in Path.Nodes) { n.Position=nodes[n.Id].Position; n.NodeType=nodes[n.Id].NodeType; }
        Path.Points.Clear(); Path.Points.AddRange(Path.Nodes.Select(n=>n.Position));
        foreach(var s in next.Contours.SelectMany(c=>c.Segments))
            if(s.Kind==PathSegmentKind.CubicBezier)Path.SetSegmentCubicBezier(s.Id,s.Control1,s.Control2);
            else Path.SetSegmentLine(s.Id);
        var offset=0;
        for(var i=0;i<_sources.Length;i++)
        {
            var state=PathCanonicalState.Capture(_sources[i]);
            PathCanonicalState.Restore(_sources[i],state with { Contours=next.Contours.Skip(offset).Take(_counts[i])
                .Select((c,index)=>c with { Transform=state.Contours[index].Transform }).ToArray() });
            offset+=_counts[i];
        }
        _sourceState=ShapeStateCapture.Capture(Master);
        _previous=PathCanonicalState.Capture(Path);
    }
}
