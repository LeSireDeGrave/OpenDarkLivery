// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using OpenDarkLivery.Candidate.Core;
using WorldPoint = OpenDarkLivery.Candidate.Core.Point;

namespace OpenDarkLivery.Candidate.Viewport;

public interface ITransformationDragInteraction
{
    IShape Shape { get; }
    void Apply(WorldPoint currentPointerWorld);
}

public static class TransformationDragInteraction
{
    public static bool CanBegin(IShape shape, TransformationHandleKind handle) =>
        shape is DynamicArrayShape && (GroupResizeInteraction.IsResizeHandle(handle) || handle is TransformationHandleKind.Rotation or
            TransformationHandleKind.ArrayColumns or TransformationHandleKind.ArrayRows or TransformationHandleKind.ArrayGapX or TransformationHandleKind.ArrayGapY or
            TransformationHandleKind.RepeatCentre or TransformationHandleKind.RepeatRadius or TransformationHandleKind.RepeatAngle or TransformationHandleKind.RepeatStart) ||
        RotationPivotDragInteraction.CanMove(shape, handle) ||
        ShapeRotationInteraction.CanRotate(shape, handle) ||
        ShapeResizeInteraction.CanResize(shape, handle) ||
        shape is ILineShape && handle is TransformationHandleKind.LineStart or TransformationHandleKind.LineEnd ||
        shape is ISpiralShape && handle is TransformationHandleKind.SpiralStartRadius or TransformationHandleKind.SpiralEndRadius;

    public static ITransformationDragInteraction Begin(
        IShape shape,
        TransformationHandleKind handle,
        WorldPoint pointerWorld,
        LineAngularConstraintPreferences? lineAngularPreferences = null,
        bool preserveAspectRatio = true,
        Action<ITextShape>? measureText = null)
    {
        if (shape is DynamicArrayShape array) return new DynamicArrayDragInteraction(array,handle,pointerWorld,preserveAspectRatio);
        if (RotationPivotDragInteraction.CanMove(shape, handle))
            return new RotationPivotDragInteraction(shape);
        if (ShapeRotationInteraction.CanRotate(shape, handle))
            return ShapeRotationInteraction.Begin(shape, pointerWorld);
        if (ShapeResizeInteraction.CanResize(shape, handle))
            return ShapeResizeInteraction.Begin(shape, handle, pointerWorld, preserveAspectRatio,measureText);
        if (shape is ILineShape line && handle is TransformationHandleKind.LineStart or TransformationHandleKind.LineEnd)
            return new LineEndpointDragInteraction(line, handle, lineAngularPreferences);
        if (shape is ISpiralShape spiral && handle is TransformationHandleKind.SpiralStartRadius or TransformationHandleKind.SpiralEndRadius)
            return new SpiralRadiusDragInteraction(spiral, handle);
        throw new NotSupportedException("Cette poignée n'est pas interactive.");
    }
}

public sealed class RotationPivotDragInteraction : ITransformationDragInteraction
{
    private readonly IShape _shape;
    public RotationPivotDragInteraction(IShape shape) => _shape = shape;
    public IShape Shape => _shape;
    public static bool CanMove(IShape shape, TransformationHandleKind handle) =>
        handle == TransformationHandleKind.RotationPivot && shape is not ILineShape;
    public void Apply(WorldPoint currentPointerWorld) { if (ShapeEditPolicy.CanEdit(null, _shape, ShapeEditingLocks.Pivot)) _shape.SetRotationPivot(currentPointerWorld); }
}

public sealed class ShapeRotationInteraction : ITransformationDragInteraction
{
    private readonly IShape _shape;
    private readonly IShapeStateSnapshot _initialState;

    private ShapeRotationInteraction(IShape shape, WorldPoint initialPointerWorld)
    {
        _shape = shape;
        _initialState = ShapeStateCapture.Capture(shape);
        InitialCenter = new WorldPoint(shape.PositionX, shape.PositionY);
        RotationPivot = new WorldPoint(shape.RotationPivotX, shape.RotationPivotY);
        InitialRotationDegrees = shape.RotationDegrees;
        InitialPointerWorld = initialPointerWorld;
        InitialPointerAngleDegrees = AngleDegrees(RotationPivot, initialPointerWorld);
    }

    public IShape Shape => _shape;
    public WorldPoint InitialCenter { get; }
    public double InitialRotationDegrees { get; }
    public WorldPoint InitialPointerWorld { get; }
    public double InitialPointerAngleDegrees { get; }
    public WorldPoint RotationPivot { get; }
    public double AppliedDeltaDegrees { get; private set; }
    public bool HasChanged => AppliedDeltaDegrees != 0;

    public static bool CanRotate(IShape shape, TransformationHandleKind handle) =>
        handle == TransformationHandleKind.Rotation &&
        (shape is LinkedCloneShape { IsGuideClone: true } ||
         shape.Type is ShapeType.Rectangle or ShapeType.Circle or ShapeType.Ellipse or
            ShapeType.Triangle or ShapeType.Diamond or ShapeType.RegularPolygon or ShapeType.Star or ShapeType.Spiral or ShapeType.Path or ShapeType.VectorMaster or ShapeType.Text or ShapeType.Image);

    public static ShapeRotationInteraction Begin(IShape shape, WorldPoint initialPointerWorld)
    {
        ArgumentNullException.ThrowIfNull(shape);
        if (!CanRotate(shape, TransformationHandleKind.Rotation))
            throw new NotSupportedException("Cette forme ne prend pas en charge la rotation directe.");
        if (new WorldPoint(shape.RotationPivotX, shape.RotationPivotY).DistanceTo(initialPointerWorld) <= GeometryConstants.Tolerance)
            throw new ArgumentException("Le pointeur de rotation doit etre distinct du centre.", nameof(initialPointerWorld));
        return new ShapeRotationInteraction(shape, initialPointerWorld);
    }

    public void Apply(WorldPoint currentPointerWorld) => Apply(currentPointerWorld, snapToIncrement: false);

    public bool IsAngleSnapped { get; private set; }
    public bool PreservePosition { get; set; }
    public void Apply(WorldPoint currentPointerWorld, bool snapToIncrement, LineAngularConstraintPreferences? preferences = null)
    {
        if (!ShapeEditPolicy.CanEdit(null, _shape, ShapeEditingLocks.Rotation)) return;
        var currentAngle = AngleDegrees(RotationPivot, currentPointerWorld);
        var rawDelta = RotationSnap.ShortestDelta(InitialPointerAngleDegrees, currentAngle);
        var targetAngle = InitialRotationDegrees + rawDelta;
        var resolved = preferences == null ? (Angle: snapToIncrement ? RotationSnap.SnapAngle(targetAngle) : targetAngle, Snapped: snapToIncrement)
            : RotationSnap.Resolve(targetAngle, snapToIncrement, preferences);
        IsAngleSnapped = resolved.Snapped;
        var delta = resolved.Angle - InitialRotationDegrees;
        AppliedDeltaDegrees = delta;
        var pivot = PreservePosition || (_shape.EditingLocks & ShapeEditingLocks.Position) != 0
            ? InitialCenter : RotationPivot;
        _initialState.Restore();
        RotationGeometry.RotateAround(_shape, pivot, delta);
    }

    internal static double SnapAngle(double angle, double step)
        => RotationSnap.SnapAngle(angle, step);

    private static double AngleDegrees(WorldPoint center, WorldPoint point) =>
        Math.Atan2(point.Y - center.Y, point.X - center.X) * 180 / Math.PI;
}

internal sealed class LineEndpointDragInteraction : ITransformationDragInteraction
{
    private readonly ILineShape _line;
    private readonly TransformationHandleKind _handle;
    private readonly WorldPoint _initialStart;
    private readonly WorldPoint _initialEnd;
    private readonly LineAngularConstraintPreferences _preferences;

    public LineEndpointDragInteraction(ILineShape line, TransformationHandleKind handle,
        LineAngularConstraintPreferences? preferences = null)
    {
        _line = line;
        _handle = handle;
        _initialStart = line.Points[0];
        _initialEnd = line.Points[1];
        _preferences = preferences ?? new LineAngularConstraintPreferences();
    }

    public IShape Shape => _line;
    public bool IsAngleConstrained { get; private set; }
    public TransformationFeedback? AngleFeedback { get; private set; }

    public void Apply(WorldPoint currentPointerWorld) => Apply(currentPointerWorld, constrainToFifteenDegrees: false);

    public void Apply(WorldPoint currentPointerWorld, bool constrainToFifteenDegrees, WorldPoint? snapTarget = null)
    {
        if (!ShapeEditPolicy.CanEdit(null, _line, ShapeEditingLocks.Position | ShapeEditingLocks.Dimensions | ShapeEditingLocks.Rotation | ShapeEditingLocks.Geometry)) return;
        var fixedPoint = _handle == TransformationHandleKind.LineStart ? _initialEnd : _initialStart;
        var initialMovingPoint = _handle == TransformationHandleKind.LineStart ? _initialStart : _initialEnd;
        var constrained = LineAngularConstraint.Apply(fixedPoint, currentPointerWorld,
            constrainToFifteenDegrees, _preferences);
        IsAngleConstrained = snapTarget.HasValue || constrained.IsConstrained;
        var target = ClampToMinimumLength(snapTarget ?? constrained.Target, fixedPoint, initialMovingPoint);
        AngleFeedback = TransformationFeedback.Direction(fixedPoint, target,
            !snapTarget.HasValue && constrained.IsConstrained,
            constrainToFifteenDegrees ? _preferences.ShiftIncrementDegrees : _preferences.IncrementDegrees);
        if (_handle == TransformationHandleKind.LineStart)
        {
            _line.SetEndPoint(_initialEnd);
            _line.SetStartPoint(target);
        }
        else
        {
            _line.SetStartPoint(_initialStart);
            _line.SetEndPoint(target);
        }
    }

    private static WorldPoint ClampToMinimumLength(
        WorldPoint target,
        WorldPoint fixedPoint,
        WorldPoint initialMovingPoint)
    {
        var dx = target.X - fixedPoint.X;
        var dy = target.Y - fixedPoint.Y;
        var length = Math.Sqrt(dx * dx + dy * dy);
        if (length >= ILineShape.MinLength)
            return target;
        if (length == 0)
        {
            dx = initialMovingPoint.X - fixedPoint.X;
            dy = initialMovingPoint.Y - fixedPoint.Y;
            length = Math.Sqrt(dx * dx + dy * dy);
        }
        return new WorldPoint(
            fixedPoint.X + dx / length * ILineShape.MinLength * (1 + 1e-9),
            fixedPoint.Y + dy / length * ILineShape.MinLength * (1 + 1e-9));
    }
}

public readonly record struct LineAngularConstraintResult(WorldPoint Target, double AngleDegrees, double Length, bool IsConstrained);

/// <summary>Final angular constraint for a Line endpoint. It always starts from the fixed anchor and raw candidate.</summary>
public static class LineAngularConstraint
{
    public static LineAngularConstraintResult Apply(WorldPoint fixedAnchor, WorldPoint candidate, bool shift,
        LineAngularConstraintPreferences? preferences = null)
    {
        preferences ??= new LineAngularConstraintPreferences();
        var dx = candidate.X - fixedAnchor.X;
        var dy = candidate.Y - fixedAnchor.Y;
        var length = Math.Sqrt(dx * dx + dy * dy);
        if (!double.IsFinite(length) || length <= GeometryConstants.Tolerance)
            return new(candidate, 0, length, false);
        var rawAngle = Normalize(Math.Atan2(dy, dx) * 180 / Math.PI);
        var resolved = RotationSnap.Resolve(rawAngle, shift, preferences);
        var targetAngle = Normalize(resolved.Angle);
        var constrained = resolved.Snapped;
        if (!constrained) return new(candidate, rawAngle, length, false);
        // Preserve an already exact diagonal instead of round-tripping its
        // coordinates through a different (wrapped) trigonometric angle.
        if (rawAngle == targetAngle && targetAngle % 90 != 0)
            return new(candidate, targetAngle, length, true);
        var radians = targetAngle * Math.PI / 180;
        var unitX = Math.Cos(radians);
        var unitY = Math.Sin(radians);
        if (Math.Abs(unitX) < 1e-12) unitX = 0;
        if (Math.Abs(unitY) < 1e-12) unitY = 0;
        return new(new WorldPoint(fixedAnchor.X + unitX * length,
            fixedAnchor.Y + unitY * length), targetAngle, length, true);
    }

    private static double AngularDistance(double first, double second)
    {
        var delta = Math.Abs(Normalize(first) - Normalize(second));
        return Math.Min(delta, 360 - delta);
    }

    private static double Normalize(double angle)
    {
        var normalized = angle % 360;
        return normalized < 0 ? normalized + 360 : normalized;
    }
}

internal sealed class SpiralRadiusDragInteraction : ITransformationDragInteraction
{
    public const double MinimumRadiusGapMm = 0.1;
    private readonly ISpiralShape _spiral;
    private readonly TransformationHandleKind _handle;
    private readonly WorldPoint _center;
    private readonly double _initialStartRadius;
    private readonly double _initialEndRadius;

    public SpiralRadiusDragInteraction(ISpiralShape spiral, TransformationHandleKind handle)
    {
        _spiral = spiral;
        _handle = handle;
        _center = new WorldPoint(spiral.PositionX, spiral.PositionY);
        _initialStartRadius = spiral.StartRadius;
        _initialEndRadius = spiral.EndRadius;
    }

    public IShape Shape => _spiral;
    public TransformationHandleKind HandleKind => _handle;
    public bool HasChanged => _spiral.StartRadius != _initialStartRadius || _spiral.EndRadius != _initialEndRadius;

    public void Apply(WorldPoint currentPointerWorld)
    {
        if (!ShapeEditPolicy.CanEdit(null, _spiral, ShapeEditingLocks.Dimensions | ShapeEditingLocks.Geometry)) return;
        var radius = _center.DistanceTo(currentPointerWorld);
        if (_handle == TransformationHandleKind.SpiralStartRadius)
        {
            _spiral.EndRadius = _initialEndRadius;
            _spiral.StartRadius = Math.Clamp(radius, 0, _initialEndRadius - MinimumRadiusGapMm);
        }
        else
        {
            _spiral.StartRadius = _initialStartRadius;
            _spiral.EndRadius = Math.Clamp(
                radius,
                _initialStartRadius + MinimumRadiusGapMm,
                ISpiralShape.MaxRadius);
        }
    }
}
