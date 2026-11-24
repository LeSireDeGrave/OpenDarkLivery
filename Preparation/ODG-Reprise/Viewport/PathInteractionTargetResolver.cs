using System;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Avalonia;
using OpenDarkLivery.Candidate.Core;
using WorldPoint = OpenDarkLivery.Candidate.Core.Point;

namespace OpenDarkLivery.Candidate.Viewport;

public readonly record struct PathInteractionTarget(Guid? NodeId = null,
    IPathSegment? Segment = null, BezierControlKind? Control = null)
{
    public bool CanInsert => NodeId == null && Segment != null && Control == null;
    public bool ShouldInsert(int clickCount) => CanInsert && PathDirectInsertionPolicy.ShouldInsert(Segment!, clickCount);
}

public static class PathInteractionTargetResolver
{
    private static readonly ConditionalWeakTable<ITypedPathShape, Targets> Cache = new();
    internal static void Release(ITypedPathShape path) => Cache.Remove(path);
    private sealed record NodeTarget(PathNode Node, ShapeBounds Bounds, int Order);
    private sealed record SegmentTarget(IPathSegment Segment, WorldPoint Start, WorldPoint End, ShapeBounds Bounds, int Order);
    private sealed class Targets
    {
        internal long Revision = long.MinValue;
        internal BoundsIndex<NodeTarget> Nodes = null!;
        internal BoundsIndex<SegmentTarget> Segments = null!;
        internal void Ensure(ITypedPathShape path)
        {
            var revision = path switch { PathShape p => p.GeometryRevision, CompoundPathShape p => p.GeometryRevision, _ => -1 };
            if (revision >= 0 && Revision == revision) return;
            using var timing = InteractionPerformance.Measure("PathEditing.HitIndex.Build");
            var nodes = path.Nodes.Select((n, i) => new NodeTarget(n, new(n.Position.X,n.Position.Y,n.Position.X,n.Position.Y), i)).ToArray();
            var positions = nodes.ToDictionary(n => n.Node.Id, n => n.Node.Position);
            Nodes = new(nodes, n => n.Bounds);
            Segments = new(path.Segments.Select((s, i) =>
            {
                var start = positions[s.StartNodeId]; var end = positions[s.EndNodeId];
                var bounds = ShapeBoundsIndex.Union(new(start.X,start.Y,start.X,start.Y),new(end.X,end.Y,end.X,end.Y));
                if (s is PathCubicBezierSegment cubic)
                {
                    bounds = ShapeBoundsIndex.Union(bounds,new(cubic.Control1.X,cubic.Control1.Y,cubic.Control1.X,cubic.Control1.Y));
                    bounds = ShapeBoundsIndex.Union(bounds,new(cubic.Control2.X,cubic.Control2.Y,cubic.Control2.X,cubic.Control2.Y));
                }
                return new SegmentTarget(s,start,end,bounds,i);
            }), s => s.Bounds);
            Revision = revision;
        }
    }

    public static PathInteractionTarget Resolve(ITypedPathShape path, IPathSegment? selectedSegment,
        ViewportState viewport, Avalonia.Point pointer)
    {
        using var timing = InteractionPerformance.Measure("PathEditing.HitTargets");
        var matrix = AffineGeometry.EffectiveTransform(path);
        double Distance(WorldPoint p) { var w=matrix.Apply(p); return Avalonia.Point.Distance(viewport.WorldToScreen(new Avalonia.Point(w.X,w.Y)),pointer); }
        var world = viewport.ScreenToWorld(pointer);
        var inverse = matrix.Inverse();
        var candidate = inverse.Apply(new(world.X,world.Y));
        var radius = EditingInteractionMetrics.ScreenHitTolerancePx / viewport.EffectivePixelsPerMillimeter * inverse.MaxScale;
        var area = new ShapeBounds(candidate.X-radius,candidate.Y-radius,candidate.X+radius,candidate.Y+radius);
        var targets = Cache.GetOrCreateValue(path); targets.Ensure(path);
        NodeTarget? node = null; var best = EditingInteractionMetrics.ScreenHitTolerancePx;
        foreach (var item in targets.Nodes.Query(area))
        {
            var distance = Distance(item.Node.Position);
            if (distance <= best && (node == null || distance < best || item.Order < node.Order)) { node = item; best = distance; }
        }
        if (node != null) return new(NodeId: node.Node.Id);

        if (selectedSegment is PathCubicBezierSegment cubic)
        {
            var control = new[] { (Kind: BezierControlKind.Control1, Point: cubic.Control1),
                    (Kind: BezierControlKind.Control2, Point: cubic.Control2) }
                .Select(c => (c.Kind, Distance: Distance(c.Point)))
                .Where(c => c.Distance <= BezierControlVisualMetrics.ScreenHitRadius)
                .OrderBy(c => c.Distance).Select(c => (BezierControlKind?)c.Kind).FirstOrDefault();
            if (control.HasValue) return new(Segment: cubic, Control: control);
        }

        SegmentTarget? segment = null; best = EditingInteractionMetrics.ScreenHitTolerancePx;
        foreach (var item in targets.Segments.Query(area))
        {
            var distance = Distance(PathSegmentInteractionGeometry.ClosestPoint(item.Segment,item.Start,item.End,candidate));
            if (distance <= best && (segment == null || distance < best || item.Order < segment.Order)) { segment = item; best = distance; }
        }
        return new(Segment: segment?.Segment);
    }
}
