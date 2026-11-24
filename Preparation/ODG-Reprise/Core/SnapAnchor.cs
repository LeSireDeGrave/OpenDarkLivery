// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

public enum SnapAnchorKind { Center, Vertex, EdgeMidpoint, Endpoint, CardinalPoint, PathNode, BoundsEdge }

public readonly record struct SnapAnchor(Point Position, SnapAnchorKind Kind, Guid ShapeId, Guid? ElementId = null);

/// <summary>Canonical world-space snap anchors shared by every interaction.</summary>
public static class ShapeSnapAnchorProvider
{
    private sealed class PathAnchors
    {
        internal long Version = -1;
        internal DocumentAffine Matrix;
        internal IReadOnlyList<SnapAnchor>? Anchors;
    }
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ITypedPathShape, PathAnchors> Paths = new();
    public static IReadOnlyList<SnapAnchor> GetAnchors(IShape shape)
    {
        if (shape is PathShape or CompoundPathShape)
        {
            var path=(ITypedPathShape)shape;
            var cached = Paths.GetOrCreateValue(path);
            var version = path is PathShape simple?PathGeometryCache.For(simple).GeometryVersion:((CompoundPathShape)path).GeometryRevision;
            var transform = AffineGeometry.EffectiveTransform(path);
            if (cached.Version == version && cached.Matrix == transform && cached.Anchors != null) return cached.Anchors;
            using var timing = InteractionPerformance.Measure("SnapAnchors.Build");
            InteractionPerformance.Count("SnapAnchors.VerticesRead", path.Nodes.Count);
            cached.Anchors = path.Nodes.Select(node => new SnapAnchor(transform.Apply(node.Position), SnapAnchorKind.PathNode, path.Id, node.Id)).ToArray();
            cached.Version = version; cached.Matrix = transform;
            return cached.Anchors;
        }
        var native=GetNativeAnchors(shape);var matrix=AffineGeometry.EffectiveTransform(shape);
        return matrix.IsIdentity?native:native.Select(a=>a with { Position=matrix.Apply(a.Position) }).ToArray();
    }
    private static IReadOnlyList<SnapAnchor> GetNativeAnchors(IShape shape)
    {
        ArgumentNullException.ThrowIfNull(shape);
        var result = new List<SnapAnchor>();
        var framePoints=shape is ImageShape image?image.SelectionPoints:shape.Points;
        if (shape is ITypedPathShape path)
        {
            result.AddRange(path.Nodes.Select(node => new SnapAnchor(node.Position, SnapAnchorKind.PathNode, shape.Id, node.Id)));
            return result;
        }
        if (shape is ILineShape)
        {
            result.Add(new SnapAnchor(shape.Points[0], SnapAnchorKind.Endpoint, shape.Id));
            result.Add(new SnapAnchor(shape.Points[1], SnapAnchorKind.Endpoint, shape.Id));
            return result;
        }
        if (shape is ISpiralShape)
        {
            result.Add(new SnapAnchor(shape.Points[0], SnapAnchorKind.Endpoint, shape.Id));
            result.Add(new SnapAnchor(shape.Points[^1], SnapAnchorKind.Endpoint, shape.Id));
            AddCenter(result, shape); return result;
        }
        if (shape.Type is ShapeType.Circle or ShapeType.Ellipse)
        {
            result.AddRange(shape.Points.Select(point => new SnapAnchor(point, SnapAnchorKind.CardinalPoint, shape.Id)));
            AddCenter(result, shape); return result;
        }

        var kind = SnapAnchorKind.Vertex;
        result.AddRange(framePoints.Select(point => new SnapAnchor(point, kind, shape.Id)));
        if (shape is IRectangleShape or ITriangleShape or IDiamondShape or ImageShape)
            for (var index = 0; index < framePoints.Count; index++)
            {
                var next = framePoints[(index + 1) % framePoints.Count]; var current = framePoints[index];
                result.Add(new SnapAnchor(new Point((current.X + next.X) / 2, (current.Y + next.Y) / 2),
                    SnapAnchorKind.EdgeMidpoint, shape.Id));
            }
        AddCenter(result, shape);
        return result;
    }

    public static IReadOnlyList<SnapAnchor> GetAnchors(IEnumerable<IShape> shapes) =>
        shapes.SelectMany(GetAnchors).ToArray();

    private static void AddCenter(List<SnapAnchor> result, IShape shape) =>
        result.Add(new SnapAnchor(new Point(shape.PositionX, shape.PositionY), SnapAnchorKind.Center, shape.Id));
}
