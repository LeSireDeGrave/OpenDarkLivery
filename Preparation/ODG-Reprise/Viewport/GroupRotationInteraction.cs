// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Linq;
using OpenDarkLivery.Candidate.Core;
using WorldPoint = OpenDarkLivery.Candidate.Core.Point;

namespace OpenDarkLivery.Candidate.Viewport;

public sealed class GroupTransformationState
{
    private IShape[] _selection = Array.Empty<IShape>();
    public WorldPoint? RotationPivot { get; private set; }

    public void UpdateSelection(IReadOnlyList<IShape> shapes, IReadOnlyList<IShape>? boundsShapes = null, ShapeBounds? aggregateBounds = null)
    {
        using var performance = OpenDarkLivery.Candidate.Core.InteractionPerformance.Measure("GroupRotationInteraction.UpdateSelection");
        if (shapes.Count == _selection.Length && _selection.ToHashSet(ReferenceEqualityComparer.Instance).SetEquals(shapes))
            return;
        _selection = shapes.ToArray();
        var geometry = boundsShapes ?? shapes;
        RotationPivot = geometry.Count >= 2 ? Center(aggregateBounds ?? SelectionBounds(geometry)) : null;
    }

    public void MovePivot(WorldPoint pivot)
    {
        if (RotationPivot == null) throw new InvalidOperationException("Aucune sélection multiple active.");
        if (!double.IsFinite(pivot.X) || !double.IsFinite(pivot.Y)) throw new ArgumentOutOfRangeException(nameof(pivot));
        RotationPivot = pivot;
    }

    public void ResetPivot(IReadOnlyList<IShape> shapes)
    {
        if (shapes.Count < 2) { RotationPivot = null; return; }
        RotationPivot = Center(SelectionBounds(shapes));
    }

    private static WorldPoint Center(ShapeBounds bounds) => new(bounds.CenterX, bounds.CenterY);
    private static ShapeBounds SelectionBounds(IEnumerable<IShape> shapes)
    {
        var bounds = shapes.Select(shape => shape.GetWorldBounds()).ToArray();
        return new(bounds.Min(b => b.MinX), bounds.Min(b => b.MinY), bounds.Max(b => b.MaxX), bounds.Max(b => b.MaxY));
    }
}

public sealed class GroupPivotDragInteraction
{
    private readonly GroupTransformationState _state;
    public GroupPivotDragInteraction(GroupTransformationState state) => _state = state ?? throw new ArgumentNullException(nameof(state));
    public void Apply(WorldPoint pointer) => _state.MovePivot(pointer);
}

public sealed class GroupRotationInteraction
{
    private readonly Snapshot[] _snapshots;
    private readonly double _initialPointerAngle;
    private readonly bool _linkedAffine;

    private GroupRotationInteraction(IReadOnlyList<IShape> shapes, WorldPoint pivot, WorldPoint pointer, bool linkedAffine = false)
    {
        Pivot = pivot;
        _linkedAffine = linkedAffine;
        _initialPointerAngle = Angle(pivot, pointer);
        _snapshots = shapes.Select(shape => new Snapshot(shape, ShapeStateCapture.Capture(shape),
            shape.RotationPivotMode, new WorldPoint(shape.RotationPivotX, shape.RotationPivotY))).ToArray();
    }

    public WorldPoint Pivot { get; }
    public IReadOnlyList<IShape> Shapes => _snapshots.Select(snapshot => snapshot.Shape).ToArray();
    public double AppliedDeltaDegrees { get; private set; }
    public bool HasChanged => AppliedDeltaDegrees != 0;

    public static GroupRotationInteraction Begin(IReadOnlyList<IShape> shapes, WorldPoint pivot, WorldPoint pointer, bool linkedAffine = false)
    {
        ArgumentNullException.ThrowIfNull(shapes);
        if (shapes.Count < 2) throw new ArgumentException("Au moins deux objets sont requis.", nameof(shapes));
        if (pivot.DistanceTo(pointer) <= GeometryConstants.Tolerance)
            throw new ArgumentException("Le pointeur doit être distinct du pivot.", nameof(pointer));
        return new GroupRotationInteraction(shapes, pivot, pointer, linkedAffine);
    }

    public void Apply(WorldPoint pointer) => Apply(pointer, snapToIncrement: false);

    // Numeric commands share the same snapshot-based rigid transform as pointer gestures.
    // A group may contain only one leaf; the pointer entry point retains its selection guard.
    public static GroupRotationInteraction BeginForAngle(IReadOnlyList<IShape> shapes, WorldPoint pivot)
    {
        ArgumentNullException.ThrowIfNull(shapes);
        if (shapes.Count == 0) throw new ArgumentException("Au moins un objet est requis.", nameof(shapes));
        return new GroupRotationInteraction(shapes, pivot, pivot);
    }

    public void ApplyDegrees(double delta)
    {
        if (!double.IsFinite(delta)) throw new ArgumentOutOfRangeException(nameof(delta));
        if (!ShapeEditPolicy.CanEdit(null, _snapshots.Select(s => s.Shape), ShapeEditingLocks.Rotation | ShapeEditingLocks.Position)) return;
        IsAngleSnapped = false;
        ApplyDelta(delta);
    }

    public bool IsAngleSnapped { get; private set; }
    public void Apply(WorldPoint pointer, bool snapToIncrement, LineAngularConstraintPreferences? preferences = null)
    {
        if (!ShapeEditPolicy.CanEdit(null, _snapshots.Select(s => s.Shape), ShapeEditingLocks.Rotation | ShapeEditingLocks.Position)) return;
        var delta = RotationSnap.ShortestDelta(_initialPointerAngle, Angle(Pivot, pointer));
        var resolved = preferences == null ? (Angle: snapToIncrement ? RotationSnap.SnapAngle(delta) : delta, Snapped: snapToIncrement)
            : RotationSnap.Resolve(delta, snapToIncrement, preferences);
        delta = resolved.Angle;
        IsAngleSnapped = resolved.Snapped;
        ApplyDelta(delta);
    }

    private void ApplyDelta(double delta)
    {
        AppliedDeltaDegrees = delta;
        if (_linkedAffine)
        {
            foreach (var snapshot in _snapshots) snapshot.State.Restore();
            AffineGeometry.ApplyWorld(_snapshots.Select(snapshot => snapshot.Shape),
                DocumentAffine.Around(Pivot, DocumentAffine.Rotation(delta)));
            return;
        }
        foreach (var snapshot in _snapshots) ApplySnapshot(snapshot, delta);
    }

    public static double SnapAngle(double angle, double step)
    {
        return RotationSnap.SnapAngle(angle, step);
    }

    private void ApplySnapshot(Snapshot snapshot, double delta)
    {
        snapshot.State.Restore();
        if (delta == 0) return;
        if (snapshot.Shape is DynamicArrayShape)
        {
            AffineGeometry.ApplyWorld(new[] { snapshot.Shape }, DocumentAffine.Around(Pivot,DocumentAffine.Rotation(delta))); return;
        }
        var pivot = RotationGeometry.RotatePoint(snapshot.CustomPivot, Pivot, delta);
        RotationGeometry.RotateAround(snapshot.Shape, Pivot, delta);
        if (snapshot.PivotMode == RotationPivotMode.Custom) snapshot.Shape.SetRotationPivot(pivot);
    }

    private static double Angle(WorldPoint center, WorldPoint point) =>
        Math.Atan2(point.Y - center.Y, point.X - center.X) * 180 / Math.PI;
    private sealed record Snapshot(IShape Shape, IShapeStateSnapshot State,
        RotationPivotMode PivotMode, WorldPoint CustomPivot);
}
