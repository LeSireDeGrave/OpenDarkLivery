// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Viewport;

public readonly record struct PathInsertionSnap(Point NativePosition, Point Position,
    SnapAnchor? Reference, Point Direction)
{
    public static PathInsertionSnap Resolve(ITypedPathShape path, IPathSegment segment,
        Point pointer, double pixelsPerMm, bool enabled, Guid ownerId)
    {
        var a=path.Nodes.First(n=>n.Id==segment.StartNodeId).Position;
        var b=path.Nodes.First(n=>n.Id==segment.EndNodeId).Position;
        var matrix=AffineGeometry.EffectiveTransform(path);
        var projected=PathSegmentInteractionGeometry.ClosestPoint(segment,a,b,matrix.Inverse().Apply(pointer));
        var midpoint=new Point(a.X+(b.X-a.X)*.5,a.Y+(b.Y-a.Y)*.5);
        var worldMidpoint=matrix.Apply(midpoint);
        var start=matrix.Apply(a); var end=matrix.Apply(b);
        var direction=new Point(end.X-start.X,end.Y-start.Y);
        if(enabled && segment is PathLineSegment &&
            pointer.DistanceTo(worldMidpoint)<=EditingInteractionMetrics.ScreenHitTolerancePx/pixelsPerMm)
            return new(midpoint,worldMidpoint,new SnapAnchor(worldMidpoint,SnapAnchorKind.EdgeMidpoint,ownerId,segment.Id),direction);
        return new(projected,matrix.Apply(projected),null,direction);
    }
}
