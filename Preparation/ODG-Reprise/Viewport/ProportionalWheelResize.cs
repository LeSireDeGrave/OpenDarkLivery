// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Linq;
using OpenDarkLivery.Candidate.Core;
using WorldPoint = OpenDarkLivery.Candidate.Core.Point;

namespace OpenDarkLivery.Candidate.Viewport;

/// <summary>
/// Applies one platform-independent wheel scaling step to editable geometry.
/// The operation is deliberately independent from Avalonia pointer deltas.
/// </summary>
public static class ProportionalWheelResize
{
    public const double StepFactor = 1.01;
    public const double MinimumDimensionMm = ShapeResizeInteraction.MinimumDimensionMm;

    public static bool CanResize(IShape shape) => shape is not ILineShape && shape.Type is
        ShapeType.Rectangle or ShapeType.Circle or ShapeType.Ellipse or ShapeType.Triangle or ShapeType.Diamond or
        ShapeType.Star or ShapeType.Polygon or ShapeType.RegularPolygon or ShapeType.Spiral or ShapeType.Path;

    public static ProportionalWheelResizeResult Apply(
        IReadOnlyList<IShape> shapes,
        double wheelDelta,
        WorldPoint? collectivePivot = null)
    {
        ArgumentNullException.ThrowIfNull(shapes);
        if (!double.IsFinite(wheelDelta)) throw new ArgumentOutOfRangeException(nameof(wheelDelta));

        var targets = shapes.Where(CanResize).Distinct().ToArray();
        if (wheelDelta == 0 || targets.Length == 0)
            return ProportionalWheelResizeResult.NotApplied;

        var requestedFactor = wheelDelta > 0 ? StepFactor : 1 / StepFactor;
        var factor = ClampFactor(targets, requestedFactor);
        if (Math.Abs(factor - 1) <= GeometryConstants.Tolerance)
            return ProportionalWheelResizeResult.NotApplied;

        var pivot = collectivePivot ?? (targets.Length == 1
            ? new WorldPoint(targets[0].RotationPivotX, targets[0].RotationPivotY)
            : Center(SelectionBounds(targets)));

        foreach (var shape in targets)
            ScaleShape(shape, pivot, factor);

        return new ProportionalWheelResizeResult(true, factor, SelectionBounds(targets), pivot);
    }

    private static double ClampFactor(IReadOnlyList<IShape> shapes, double requested)
    {
        var minimum = 0d;
        var maximum = double.PositiveInfinity;
        foreach (var shape in shapes)
        {
            minimum = Math.Max(minimum, MinimumDimensionMm / Math.Max(GeometryConstants.Tolerance, shape.Width));
            minimum = Math.Max(minimum, MinimumDimensionMm / Math.Max(GeometryConstants.Tolerance, shape.Height));
            if (shape is ISpiralShape spiral && spiral.EndRadius > GeometryConstants.Tolerance)
                maximum = Math.Min(maximum, ISpiralShape.MaxRadius / spiral.EndRadius);
        }
        return Math.Clamp(requested, minimum, maximum);
    }

    private static void ScaleShape(IShape shape, WorldPoint pivot, double factor)
    {
        var center = new WorldPoint(shape.PositionX, shape.PositionY);
        var rotation = shape.RotationDegrees;
        var pivotMode = shape.RotationPivotMode;
        var customPivot = new WorldPoint(shape.RotationPivotX, shape.RotationPivotY);
        var pathRadii = shape is ITypedPathShape path
            ? path.Nodes.ToDictionary(node => node.Id, node => (node.CornerRadius, node.CornerProfile))
            : null;

        if (shape is ISpiralShape spiral)
        {
            var start = spiral.StartRadius * factor;
            var end = spiral.EndRadius * factor;
            if (end >= spiral.EndRadius) { spiral.EndRadius = end; spiral.StartRadius = start; }
            else { spiral.StartRadius = start; spiral.EndRadius = end; }
        }
        else
        {
            shape.Resize(
                Math.Max(MinimumDimensionMm * (1 + 1e-9), shape.Width * factor),
                Math.Max(MinimumDimensionMm * (1 + 1e-9), shape.Height * factor));
        }

        var movedCenter = Transform(center, pivot, factor);
        shape.MoveTo(movedCenter.X, movedCenter.Y);
        shape.RotationDegrees = rotation;

        if (pathRadii != null && shape is ITypedPathShape scaledPath)
            foreach (var (nodeId, corner) in pathRadii)
                scaledPath.SetCorner(new[] { nodeId }, corner.CornerProfile, corner.CornerRadius * factor);

        if (pivotMode == RotationPivotMode.Custom)
            shape.SetRotationPivot(Transform(customPivot, pivot, factor));
    }

    private static WorldPoint Transform(WorldPoint point, WorldPoint pivot, double factor) =>
        new(pivot.X + (point.X - pivot.X) * factor, pivot.Y + (point.Y - pivot.Y) * factor);

    private static ShapeBounds SelectionBounds(IEnumerable<IShape> shapes) => new(
        shapes.Min(shape => shape.GetWorldBounds().MinX), shapes.Min(shape => shape.GetWorldBounds().MinY),
        shapes.Max(shape => shape.GetWorldBounds().MaxX), shapes.Max(shape => shape.GetWorldBounds().MaxY));

    private static WorldPoint Center(ShapeBounds bounds) => new(bounds.CenterX, bounds.CenterY);
}

public readonly record struct ProportionalWheelResizeResult(
    bool Applied,
    double Factor,
    ShapeBounds Bounds,
    WorldPoint Pivot)
{
    public static ProportionalWheelResizeResult NotApplied => default;
}
