// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

internal sealed partial class CompositePathEditing
{
    // Subdivide one logical edge and its two native occurrences. The second
    // occurrence copies the first split exactly, including reversed cubics.
    internal PathNode InsertNode(Guid segmentId,double parameter)
    {
        var group=_edges.Single(g=>g.Any(e=>e.Id==segmentId));
        var selected=group.Single(e=>e.Id==segmentId);var peer=group.Single(e=>e.Id!=segmentId);
        var before=PathCanonicalState.Capture(Path);
        try
        {
            var added=Path.InsertNode(segmentId,parameter);
            var state=PathCanonicalState.Capture(Path);
            var contour=state.Contours.Single(c=>c.Segments.Any(s=>s.Id==segmentId));
            var left=contour.Segments.Single(s=>s.Id==segmentId);
            var right=contour.Segments.Single(s=>s.Start==added.Id);
            var target=state.Contours.Single(c=>c.Segments.Any(s=>s.Id==peer.Id));
            var old=target.Segments.Single(s=>s.Id==peer.Id);var peerId=Guid.NewGuid();
            var reverse=selected.Reverse!=peer.Reverse;
            var first=Remap(reverse?right:left,old.Id,old.Start,peerId,reverse);
            var second=Remap(reverse?left:right,Guid.NewGuid(),peerId,old.End,reverse);
            var index=Array.FindIndex(target.Nodes,n=>n.Id==old.End);
            if(index==0)index=target.Nodes.Length;
            var nodes=target.Nodes.ToList();nodes.Insert(index,new(peerId,added.Position,0,CornerProfile.Sharp,added.NodeType));
            var segments=target.Segments.SelectMany(s=>s.Id==peer.Id?new[]{first,second}:new[]{s}).ToArray();
            PublishTopology(state with {Contours=state.Contours.Select(c=>ReferenceEquals(c,target)?c with {Nodes=nodes.ToArray(),Segments=segments}:c).ToArray()});
            return Path.Nodes.Single(n=>n.Id==added.Id);
        }
        catch { PathCanonicalState.Restore(Path,before);throw; }
    }

    internal bool CanRemoveNodes(IEnumerable<Guid> selection)
    {
        var ids=selection.ToArray();if(ids.Length!=1)return false;
        var group=_nodes.SingleOrDefault(g=>g.Contains(ids[0]));
        // A material junction joins three or more boundaries and cannot be
        // removed as an ordinary degree-two node without changing the regions.
        if(group?.Length!=2)return false;
        var state=PathCanonicalState.Capture(Path);
        foreach(var id in group)
        {
            var contour=state.Contours.Single(c=>c.Nodes.Any(n=>n.Id==id));
            if(contour.Nodes.Length<=3)return false;
            foreach(var segment in contour.Segments.Where(s=>s.Start==id||s.End==id))
            {
                var peers=_edges.Single(g=>g.Any(e=>e.Id==segment.Id));
                if(!peers.Any(e=>state.Contours.SelectMany(c=>c.Segments).Any(s=>s.Id==e.Id&&s.Id!=segment.Id&&(s.Start==group.Single(n=>n!=id)||s.End==group.Single(n=>n!=id)))))return false;
            }
        }
        var copy=(ITypedPathShape)Path.Clone();PathCanonicalState.Restore(copy,state);
        return copy.RemoveNodesWithResult(ids).Removed;
    }

    internal PathNodeRemovalResult RemoveNodes(IEnumerable<Guid> selection)
    {
        var ids=selection.ToArray();if(!CanRemoveNodes(ids))return new(false,PathNodeRemovalFailure.InvalidSelection);
        var before=PathCanonicalState.Capture(Path);
        try
        {
            var id=ids.Single();var group=_nodes.Single(g=>g.Contains(id));var peerId=group.Single(n=>n!=id);
            var original=before.Contours.Single(c=>c.Nodes.Any(n=>n.Id==id));
            var incoming=original.Segments.Single(s=>s.End==id);var outgoing=original.Segments.Single(s=>s.Start==id);
            var result=Path.RemoveNodesWithResult(ids);if(!result.Removed)return result;
            var state=PathCanonicalState.Capture(Path);
            var bridge=state.Contours.SelectMany(c=>c.Segments).Single(s=>s.Start==incoming.Start&&s.End==outgoing.End);
            var target=state.Contours.Single(c=>c.Nodes.Any(n=>n.Id==peerId));
            var peerIn=target.Segments.Single(s=>s.End==peerId);var peerOut=target.Segments.Single(s=>s.Start==peerId);
            var same=_nodes.Single(g=>g.Contains(incoming.Start)).Contains(peerIn.Start);
            var peerBridge=Remap(bridge,peerIn.Id,peerIn.Start,peerOut.End,!same);
            var nodes=target.Nodes.Where(n=>n.Id!=peerId).ToArray();
            var segments=nodes.Select((n,i)=>target.Segments.FirstOrDefault(s=>s.Start==n.Id&&s.End==nodes[(i+1)%nodes.Length].Id)??peerBridge).ToArray();
            PublishTopology(state with {Contours=state.Contours.Select(c=>ReferenceEquals(c,target)?c with {Nodes=nodes,Segments=segments}:c).ToArray()});
            return result;
        }
        catch {PathCanonicalState.Restore(Path,before);throw;}
    }

    private static PathSegmentState Remap(PathSegmentState segment,Guid id,Guid start,Guid end,bool reverse)=>
        segment with {Id=id,Start=start,End=end,Control1=reverse?segment.Control2:segment.Control1,Control2=reverse?segment.Control1:segment.Control2};

    private void PublishTopology(PathCanonicalState next)
    {
        if(!_sourceState.StateEquals(ShapeStateCapture.Capture(Master)))
            throw new InvalidOperationException("La forme a changé hors de cette édition. Réouvrez le mode Chemin.");
        void RestoreSources(VectorMasterShape master)
        {
            var offset=0;
            foreach(var source in master.Appearance.Prepend(master.Geometry))
            {
                var state=PathCanonicalState.Capture(source);var count=state.Contours.Length;
                PathCanonicalState.Restore(source,state with {Contours=next.Contours.Skip(offset).Take(count)
                    .Select((c,i)=>c with {Transform=state.Contours[i].Transform}).ToArray()});
                offset+=count;
            }
        }
        // Validate a detached candidate before any source mutation. Regions,
        // colors, winding and transforms retain their native ownership.
        var candidate=(VectorMasterShape)Master.Clone();RestoreSources(candidate);
        if(!TryCreate(candidate,out var validated))throw new InvalidOperationException("Les frontières partagées ne correspondent plus.");
        var before=ShapeStateCapture.Capture(Master);
        try {RestoreSources(Master);PathCanonicalState.Restore(Path,validated!._previous);}
        catch {before.Restore();throw;}
        _nodes=validated!._nodes;_edges=validated._edges;
        _sourceState=ShapeStateCapture.Capture(Master);_previous=PathCanonicalState.Capture(Path);
    }
}
