// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Viewport;

namespace OpenDarkLivery.Candidate.ViewModels;

public sealed partial class ShapePropertiesViewModel
{
    private readonly GroupTransformationState _propertyGroupTransformation;
    private PropertyRotationState? _propertyRotation;

    // Groups deliberately have no stored angle. Keep the absolute preset reference
    // in the editing session, together with the canvas pivot, never in GroupShape.
    private sealed record PropertyRotationState(IGroupShape Shape, Point Pivot, Action<double> Apply,
        double BaseAngle, double Angle, double FirstLeafAngle, IShapeStateSnapshot Expected);

    private PropertyRotationState? GetPropertyRotation(IGroupShape shape)
    {
        var leaves = GroupHierarchy.LogicalLeaves(shape).Distinct().ToArray();
        if (leaves.Length == 0) return null;
        _propertyGroupTransformation.UpdateSelection(new IShape[] { shape }, leaves);
        var pivot = shape is DynamicArrayShape ? AffineShear.Pivot(new[] { (IShape)shape }, null)
            : _propertyGroupTransformation.RotationPivot ?? new Point(leaves[0].RotationPivotX, leaves[0].RotationPivotY);
        var current = ShapeStateCapture.Capture(shape);
        var previous = _propertyRotation;
        // A one-leaf group's automatic pivot follows the leaf's current bounds.
        // A sequence of absolute presets retains its initial pivot instead.
        if (previous != null && ReferenceEquals(previous.Shape, shape) && previous.Expected.StateEquals(current) &&
            (leaves.Length == 1 && leaves[0].RotationPivotMode != RotationPivotMode.Custom || previous.Pivot.Equals(pivot))) return previous;

        // Rebase after another edit so a subsequent preset cannot restore stale
        // paint, locks, hierarchy or geometry from an earlier rotation snapshot.
        var angle = previous != null && ReferenceEquals(previous.Shape, shape)
            ? NormalizePropertyAngle(previous.Angle + RotationSnap.ShortestDelta(previous.FirstLeafAngle, leaves[0].RotationDegrees)) : 0;
        Action<double> apply = GroupRotationInteraction.BeginForAngle(leaves, pivot).ApplyDegrees;
        return _propertyRotation = new(shape, pivot, apply, angle, angle, leaves[0].RotationDegrees, current);
    }

    private void ApplyPropertyRotation(IGroupShape shape, double degrees)
    {
        if (!_canEditOperation(shape, ShapeEditingLocks.Rotation | ShapeEditingLocks.Position)) return;
        var before = GetPropertyRotation(shape);
        if (before == null) return;
        var angle = NormalizePropertyAngle(degrees);
        if (angle == before.Angle)
        {
            ErrorMessage = "";
            NotifyShapeProperties();
            return;
        }
        before.Apply(angle - before.BaseAngle);
        var after = before with { Angle = angle, FirstLeafAngle = GroupHierarchy.Leaves(shape).First().RotationDegrees,
            Expected = ShapeStateCapture.Capture(shape) };
        _propertyRotation = after;
        if (!before.Expected.StateEquals(after.Expected))
            _recordHistory?.Invoke(nameof(RotationDegrees),
                new IShapeStateSnapshot[] { new PropertyRotationSnapshot(this, before) },
                new IShapeStateSnapshot[] { new PropertyRotationSnapshot(this, after) });
        ErrorMessage = "";
        NotifyShapeProperties();
        _shapeChanged?.Invoke(shape);
    }

    private static double NormalizePropertyAngle(double degrees) => (degrees % 360 + 360) % 360;

    // The regular shape command already restores selection. Include the transient
    // angle/pivot in its snapshots so undo also restores the next preset's reference.
    private sealed record PropertyRotationSnapshot(ShapePropertiesViewModel Owner,
        PropertyRotationState State) : IShapeStateSnapshot
    {
        public IShape Shape => State.Shape;
        public void Restore()
        {
            State.Expected.Restore();
            Owner._propertyRotation = State;
            var leaves = GroupHierarchy.Leaves(Shape).Distinct().ToArray();
            Owner._propertyGroupTransformation.UpdateSelection(new[] { Shape }, leaves);
            if (Owner._propertyGroupTransformation.RotationPivot != null)
                Owner._propertyGroupTransformation.MovePivot(State.Pivot);
        }
        public bool StateEquals(IShapeStateSnapshot other) => other is PropertyRotationSnapshot snapshot &&
            State.Angle == snapshot.State.Angle && State.Pivot.Equals(snapshot.State.Pivot) &&
            State.Expected.StateEquals(snapshot.State.Expected);
    }
}
