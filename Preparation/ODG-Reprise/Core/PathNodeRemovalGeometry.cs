// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Deterministic single-node removal geometry. Curved joins preserve the two exterior tangents.</summary>
public static class PathNodeRemovalGeometry
{
    public const double MaximumAcceptedErrorMm = 0.5;
    public const int ErrorSampleCount = 65;

    public readonly record struct ReconstructionResult(IPathSegment? Segment, double? MaximumErrorMm)
    {
        public bool Accepted => Segment != null;
    }

    internal static ReconstructionResult ReconstructChain(IReadOnlyList<PathNode> nodes, IReadOnlyList<IPathSegment> segments)
    {
        if (segments.Count == 2)
            return ReconstructWithResult(nodes[0], nodes[1], nodes[2], segments[0], segments[1]);
        var first = nodes[0].Position; var last = nodes[^1].Position;
        if (segments.All(s => s is PathLineSegment))
            return new(new PathLineSegment(segments[0].Id, nodes[0].Id, nodes[^1].Id), 0);
        var firstControl = segments[0] is PathCubicBezierSegment a ? a.Control1 : nodes[1].Position;
        var lastControl = segments[^1] is PathCubicBezierSegment b ? b.Control2 : nodes[^2].Position;
        if (!TryUnit(first, firstControl, out var directionA) || !TryUnit(last, lastControl, out var directionB))
            return new(null, null);
        // Bound fitting work per bridge; keep the existing 0.5 mm acceptance limit.
        const int samples = ErrorSampleCount;
        var points = new Point[samples];
        double aa=0, ab=0, bb=0, ar=0, br=0;
        for (var i=0;i<samples;i++)
        {
            var t=i/(double)(samples-1); var u=1-t;
            var scaled=t*segments.Count; var edge=Math.Min(segments.Count-1,(int)scaled);
            points[i]=Evaluate(segments[edge],nodes[edge].Position,nodes[edge+1].Position,scaled-edge);
            var sa=3*u*u*t; var sb=3*u*t*t;
            var ax=sa*directionA.X; var ay=sa*directionA.Y; var bx=sb*directionB.X; var by=sb*directionB.Y;
            var rx=points[i].X-(u*u*u+sa)*first.X-(t*t*t+sb)*last.X;
            var ry=points[i].Y-(u*u*u+sa)*first.Y-(t*t*t+sb)*last.Y;
            aa+=ax*ax+ay*ay;ab+=ax*bx+ay*by;bb+=bx*bx+by*by;ar+=ax*rx+ay*ry;br+=bx*rx+by*ry;
        }
        var determinant=aa*bb-ab*ab;
        var la=Math.Abs(determinant)<=1e-12?0:Math.Max(0,(ar*bb-br*ab)/determinant);
        var lb=Math.Abs(determinant)<=1e-12?0:Math.Max(0,(br*aa-ar*ab)/determinant);
        var candidate=new PathCubicBezierSegment(segments[0].Id,nodes[0].Id,nodes[^1].Id,
            new(first.X+directionA.X*la,first.Y+directionA.Y*la),new(last.X+directionB.X*lb,last.Y+directionB.Y*lb));
        var error=0d;
        // Inspect each original edge too: a short detail must not fall between
        // the fixed fitting samples of a long chain.
        for(var edge=0;edge<segments.Count;edge++)
        for(var sample=0;sample<=8;sample++)
        {
            var u=sample/8d; var t=(edge+u)/segments.Count;
            error=Math.Max(error,Evaluate(segments[edge],nodes[edge].Position,nodes[edge+1].Position,u).DistanceTo(
                CubicBezierGeometry.Evaluate(first,candidate.Control1,candidate.Control2,last,t)));
        }
        return new(error<=MaximumAcceptedErrorMm?candidate:null,error);
    }

    public static IPathSegment? Reconstruct(PathNode previous, PathNode removed, PathNode next,
        IPathSegment incoming, IPathSegment outgoing)
        => ReconstructWithResult(previous, removed, next, incoming, outgoing).Segment;

    public static ReconstructionResult ReconstructWithResult(PathNode previous, PathNode removed, PathNode next,
        IPathSegment incoming, IPathSegment outgoing)
    {
        ArgumentNullException.ThrowIfNull(previous); ArgumentNullException.ThrowIfNull(removed); ArgumentNullException.ThrowIfNull(next);
        ArgumentNullException.ThrowIfNull(incoming); ArgumentNullException.ThrowIfNull(outgoing);
        if (incoming.EndNodeId != removed.Id || outgoing.StartNodeId != removed.Id ||
            incoming.StartNodeId != previous.Id || outgoing.EndNodeId != next.Id) throw new ArgumentException("Segments non adjacents au nœud supprimé.");
        if (incoming is PathLineSegment && outgoing is PathLineSegment)
            return new(new PathLineSegment(incoming.Id, previous.Id, next.Id), 0);

        var firstReference = incoming is PathCubicBezierSegment left ? left.Control1 : removed.Position;
        var secondReference = outgoing is PathCubicBezierSegment right ? right.Control2 : removed.Position;
        if (!TryUnit(previous.Position, firstReference, out var firstDirection) ||
            !TryUnit(next.Position, secondReference, out var secondDirection)) return new(null, null);
        var controls = FitControls(previous.Position, removed.Position, next.Position, incoming, outgoing,
            firstDirection, secondDirection);
        var c1 = controls.C1; var c2 = controls.C2;
        var candidate = new PathCubicBezierSegment(incoming.Id, previous.Id, next.Id, c1, c2);
        var error = MaximumError(previous.Position, removed.Position, next.Position, incoming, outgoing, candidate);
        return new(error <= MaximumAcceptedErrorMm ? candidate : null, error);
    }

    public static double MaximumError(Point previous, Point removed, Point next,
        IPathSegment incoming, IPathSegment outgoing, PathCubicBezierSegment candidate)
    {
        var maximum = 0d;
        for (var index = 0; index < ErrorSampleCount; index++)
        {
            var t = index / (double)(ErrorSampleCount - 1);
            var original = t <= .5 ? Evaluate(incoming, previous, removed, t * 2) : Evaluate(outgoing, removed, next, (t - .5) * 2);
            var rebuilt = CubicBezierGeometry.Evaluate(previous, candidate.Control1, candidate.Control2, next, t);
            maximum = Math.Max(maximum, original.DistanceTo(rebuilt));
        }
        return maximum;
    }

    private static Point Evaluate(IPathSegment segment, Point start, Point end, double t) => segment switch
    {
        PathCubicBezierSegment cubic => CubicBezierGeometry.Evaluate(start, cubic.Control1, cubic.Control2, end, t),
        PathLineSegment => Lerp(start, end, t),
        _ => throw new NotSupportedException("Type de segment Path non supporté.")
    };
    private static (Point C1, Point C2) FitControls(Point previous, Point removed, Point next,
        IPathSegment incoming, IPathSegment outgoing, Point firstDirection, Point secondDirection)
    {
        double aa = 0, ab = 0, bb = 0, ar = 0, br = 0;
        for (var index = 1; index < ErrorSampleCount - 1; index++)
        {
            var t = index / (double)(ErrorSampleCount - 1); var u = 1 - t;
            var original = t <= .5 ? Evaluate(incoming, previous, removed, t * 2) : Evaluate(outgoing, removed, next, (t - .5) * 2);
            var basePoint = new Point(u * u * u * previous.X + t * t * t * next.X,
                u * u * u * previous.Y + t * t * t * next.Y);
            var aScale = 3 * u * u * t; var bScale = 3 * u * t * t;
            var ax = aScale * firstDirection.X; var ay = aScale * firstDirection.Y;
            var bx = bScale * secondDirection.X; var by = bScale * secondDirection.Y;
            var residualX = original.X - basePoint.X - aScale * previous.X - bScale * next.X;
            var residualY = original.Y - basePoint.Y - aScale * previous.Y - bScale * next.Y;
            aa += ax * ax + ay * ay; ab += ax * bx + ay * by; bb += bx * bx + by * by;
            ar += ax * residualX + ay * residualY; br += bx * residualX + by * residualY;
        }
        var determinant = aa * bb - ab * ab;
        if (Math.Abs(determinant) <= 1e-12) return (previous, next);
        var firstLength = Math.Max(0, (ar * bb - br * ab) / determinant);
        var secondLength = Math.Max(0, (br * aa - ar * ab) / determinant);
        return (new Point(previous.X + firstDirection.X * firstLength, previous.Y + firstDirection.Y * firstLength),
            new Point(next.X + secondDirection.X * secondLength, next.Y + secondDirection.Y * secondLength));
    }
    private static bool TryUnit(Point origin, Point target, out Point unit)
    {
        var dx = target.X - origin.X; var dy = target.Y - origin.Y; var length = Math.Sqrt(dx * dx + dy * dy);
        if (!double.IsFinite(length) || length <= GeometryConstants.Tolerance) { unit = default; return false; }
        unit = new Point(dx / length, dy / length); return true;
    }
    private static Point Lerp(Point start, Point end, double t) =>
        new(start.X + (end.X - start.X) * t, start.Y + (end.Y - start.Y) * t);
}
