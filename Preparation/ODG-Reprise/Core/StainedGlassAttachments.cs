// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>A separator node follows a logical contour segment at its canonical parameter.</summary>
public sealed record StainedGlassAttachment(Guid BoundaryId, Guid NodeId, Guid ContourId, Guid SegmentId, double Parameter);

internal static class StainedGlassAttachments
{
    internal static double ParameterAt(StainedGlassPath contour,PathSegmentState segment,Point point)
    {
        var a=contour.Nodes.Single(n=>n.Id==segment.Start).Position;
        var b=contour.Nodes.Single(n=>n.Id==segment.End).Position;
        if(segment.Kind==PathSegmentKind.CubicBezier)
            return CubicBezierGeometry.FindClosestParameter(a,segment.Control1,segment.Control2,b,point);
        var dx=b.X-a.X;var dy=b.Y-a.Y;var squared=dx*dx+dy*dy;
        return squared==0?0:Math.Clamp(((point.X-a.X)*dx+(point.Y-a.Y)*dy)/squared,0,1);
    }
    internal static Point At(StainedGlassPath contour, PathSegmentState segment, double t)
    {
        var a = contour.Nodes.Single(n => n.Id == segment.Start).Position;
        var b = contour.Nodes.Single(n => n.Id == segment.End).Position;
        return segment.Kind == PathSegmentKind.CubicBezier
            ? CubicBezierGeometry.Evaluate(a, segment.Control1, segment.Control2, b, t)
            : new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);
    }

    internal static IEnumerable<StainedGlassAttachment> Capture(IReadOnlyList<StainedGlassPath> outline, IReadOnlyList<StainedGlassPath> boundaries)
    {
        foreach (var boundary in boundaries.Where(b => !b.IsClosed))
        // A polyline may touch the contour at intermediate vertices too. Those
        // contacts must follow their carriers just like its start/end; otherwise
        // RefreshOutline turns a shared junction into a free interior point.
        // Single segments and Bezier separators retain their existing contract.
        foreach (var node in boundary.Nodes.Count > 2 && boundary.Segments.All(s=>s.Kind==PathSegmentKind.Line)
            ? boundary.Nodes : new[] { boundary.Nodes[0], boundary.Nodes[^1] })
        {
            var found = false;
            foreach (var contour in outline.Concat(boundaries.Where(b=>b.Id!=boundary.Id)))
            {
                foreach (var segment in contour.Segments)
                {
                    var a = contour.Nodes.Single(n => n.Id == segment.Start).Position;
                    var b = contour.Nodes.Single(n => n.Id == segment.End).Position;
                    var dx = b.X - a.X; var dy = b.Y - a.Y;
                    var lengthSquared = dx * dx + dy * dy;
                    var t = segment.Kind == PathSegmentKind.CubicBezier
                        ? CubicBezierGeometry.FindClosestParameter(a, segment.Control1, segment.Control2, b, node.Position)
                        : lengthSquared == 0 ? 0 : Math.Clamp(((node.Position.X - a.X) * dx + (node.Position.Y - a.Y) * dy) / lengthSquared, 0, 1);
                    if (At(contour, segment, t).DistanceTo(node.Position) > 1e-8) continue;
                    // Shared separator endpoints already share a fixed junction.
                    // Only interior T-junctions need a dependent segment attachment.
                    if(!outline.Contains(contour) && (t<=1e-10||t>=1-1e-10))continue;
                    yield return new(boundary.Id, node.Id, contour.Id, segment.Id, t);
                    found = true; break;
                }
                if (found) break;
            }
        }
    }

    internal static (StainedGlassPath[] Boundaries, StainedGlassAttachment[] Attachments) Reattach(
        StainedGlassFill fill, IReadOnlyList<StainedGlassPath> outline)
    {
        var positions = new Dictionary<(Guid, Guid), Point>();
        var attachments = new List<StainedGlassAttachment>();
        // Older fills may have persisted only the two endpoint attachments.
        // Recover missing polyline links on the OLD outline, before rebinding
        // them to the changed contour. Existing parameters remain authoritative.
        var known = fill.Attachments.Select(a=>(a.BoundaryId,a.NodeId)).ToHashSet();
        var polylines = fill.Boundaries.Where(b=>!b.IsClosed && b.Nodes.Count>2 && b.Segments.All(s=>s.Kind==PathSegmentKind.Line))
            .Select(b=>b.Id).ToHashSet();
        var recovered = Capture(fill.Outline, fill.Boundaries)
            .Where(a=>polylines.Contains(a.BoundaryId) && !known.Contains((a.BoundaryId,a.NodeId)));
        foreach (var attachment in fill.Attachments.Concat(recovered))
        {
            var old = fill.Outline.Concat(fill.Boundaries).Single(c => c.Id == attachment.ContourId);
            var next = outline.Concat(fill.Boundaries).FirstOrDefault(c => c.Id == old.Id);
            if (next == null) continue;
            var segment = next.Segments.FirstOrDefault(s => s.Id == attachment.SegmentId);
            var oldSegment=old.Segments.Single(s=>s.Id==attachment.SegmentId);
            if(segment!=null&&(segment.Start!=oldSegment.Start||segment.End!=oldSegment.End))
                throw new InvalidOperationException("Le raccord Vitrail nécessite le remapping de la mutation du segment.");
            // Primitive conversion creates fresh canonical IDs. Only a complete ID
            // replacement with the same segment connectivity permits ordinal rebinding.
            if (segment == null && old.Nodes.Count == next.Nodes.Count && old.Segments.Count == next.Segments.Count &&
                !old.Nodes.Any(n => next.Nodes.Any(p => p.Id == n.Id)))
            {
                var index = old.Segments.ToList().FindIndex(s => s.Id == attachment.SegmentId);
                if (index >= 0) segment = next.Segments[index];
            }
            if (segment == null) continue;
            attachments.Add(attachment with { SegmentId = segment.Id });
        }
        var links=attachments.ToDictionary(a=>(a.BoundaryId,a.NodeId));
        var resolving=new HashSet<(Guid,Guid)>();
        Point Resolve(Guid boundaryId,Guid nodeId)
        {
            var key=(boundaryId,nodeId);
            if(positions.TryGetValue(key,out var ready))return ready;
            var source=fill.Boundaries.Single(b=>b.Id==boundaryId);
            var original=source.Nodes.Single(n=>n.Id==nodeId).Position;
            if(!links.TryGetValue(key,out var link))return original;
            if(!resolving.Add(key))throw new InvalidOperationException("Raccords Vitrail cycliques : la géométrie précédente est conservée.");
            var contour=outline.FirstOrDefault(c=>c.Id==link.ContourId);
            Point point;
            if(contour!=null)point=At(contour,contour.Segments.Single(s=>s.Id==link.SegmentId),link.Parameter);
            else
            {
                var target=fill.Boundaries.Single(b=>b.Id==link.ContourId);
                var segment=target.Segments.Single(s=>s.Id==link.SegmentId);
                var a=Resolve(target.Id,segment.Start);var b=Resolve(target.Id,segment.End);
                if(segment.Kind==PathSegmentKind.CubicBezier)
                {
                    var oldA=target.Nodes.Single(n=>n.Id==segment.Start).Position;var oldB=target.Nodes.Single(n=>n.Id==segment.End).Position;
                    point=CubicBezierGeometry.Evaluate(a,new(segment.Control1.X+a.X-oldA.X,segment.Control1.Y+a.Y-oldA.Y),
                        new(segment.Control2.X+b.X-oldB.X,segment.Control2.Y+b.Y-oldB.Y),b,link.Parameter);
                }
                else point=new(a.X+(b.X-a.X)*link.Parameter,a.Y+(b.Y-a.Y)*link.Parameter);
            }
            resolving.Remove(key);positions[key]=point;return point;
        }
        foreach(var link in attachments)Resolve(link.BoundaryId,link.NodeId);
        var boundaries = fill.Boundaries.Select(boundary =>
        {
            Point Delta(Guid id)
            {
                var old = boundary.Nodes.Single(n => n.Id == id).Position;
                return positions.TryGetValue((boundary.Id, id), out var p) ? new(p.X - old.X, p.Y - old.Y) : new(0, 0);
            }
            return new StainedGlassPath(boundary.Id,
                boundary.Nodes.Select(n => positions.TryGetValue((boundary.Id, n.Id), out var p) ? n with { Position = p } : n),
                boundary.Segments.Select(s =>
                {
                    if (s.Kind != PathSegmentKind.CubicBezier) return s;
                    var a = Delta(s.Start); var b = Delta(s.End);
                    return s with { Control1 = new(s.Control1.X + a.X, s.Control1.Y + a.Y), Control2 = new(s.Control2.X + b.X, s.Control2.Y + b.Y) };
                }), boundary.IsClosed);
        }).ToArray();
        return (boundaries, attachments.ToArray());
    }
}
