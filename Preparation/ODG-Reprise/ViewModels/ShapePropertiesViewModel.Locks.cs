// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using ICommand = System.Windows.Input.ICommand;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.ViewModels;

public sealed partial class ShapePropertiesViewModel
{
    private Action<ShapeEditingLocks, bool>? _changeLocks;
    public ICommand? LockSelectionCommand { get; private set; }
    public ICommand? UnlockSelectionCommand { get; private set; }
    public bool ShowsLocks => SelectionCount > 0;
    public ICommand? ObjectLockCommand => ObjectLockIcon=="locked"?UnlockSelectionCommand:LockSelectionCommand;
    public string ObjectLockIcon => ShapeEditPolicy.State(_selectionService.GetSelectedShapes())==true?"locked":"unlocked";
    public string PositionLockLabel => CanChangePosition ? "Déverrouillée" : "Verrouillée";
    public string ObjectVisibilityIcon => System.Linq.Enumerable.All(_selectionService.GetSelectedShapes(),s=>s.IsVisible)?"visible":"hidden";
    public string LockStateText
    {
        get
        {
            using var hierarchy = new DocumentHierarchyReadScope();
            if (!ShowsLocks) return "";
            var selected = _selectionService.GetSelectedShapes();
            var inherited = System.Linq.Enumerable.Any(selected, s => !s.IsLocked && _isEffectivelyLocked(s));
            return ShapeEditPolicy.State(selected) switch
            {
                true => "Sélection verrouillée",
                false when inherited => "Verrouillage hérité du groupe/calque",
                false => "Sélection déverrouillée",
                _ => "Verrouillage : MIXTE"
            };
        }
    }
    public bool CanChangePartialLocks
    {
        get { using var hierarchy = new DocumentHierarchyReadScope(); return ShowsLocks && System.Linq.Enumerable.All(_selectionService.GetSelectedShapes(), s => !_isEffectivelyLocked(s)); }
    }
    public bool? PositionLocked { get => LockState(ShapeEditingLocks.Position); set => SetLock(ShapeEditingLocks.Position, value); }
    public bool? DimensionsLocked { get => LockState(ShapeEditingLocks.Dimensions); set => SetLock(ShapeEditingLocks.Dimensions, value); }
    public bool? RotationLocked { get => LockState(ShapeEditingLocks.Rotation); set => SetLock(ShapeEditingLocks.Rotation, value); }
    public bool? PivotLocked { get => LockState(ShapeEditingLocks.Pivot); set => SetLock(ShapeEditingLocks.Pivot, value); }
    public bool? GeometryLocked { get => LockState(ShapeEditingLocks.Geometry); set => SetLock(ShapeEditingLocks.Geometry, value); }
    public bool CanChangePosition => CanChange(ShapeEditingLocks.Position);
    public bool CanChangeDimensions => CanChange(ShapeEditingLocks.Dimensions);
    public bool CanChangeRadialDimensions => CanChange(ShapeEditingLocks.Dimensions | ShapeEditingLocks.Geometry);
    public bool CanChangeRotation => CanChange(ShapeEditingLocks.Rotation);
    public bool CanChangePivot => CanChange(ShapeEditingLocks.Pivot);
    public bool CanChangeGeometry => CanChange(ShapeEditingLocks.Geometry | ShapeEditingLocks.Dimensions | ShapeEditingLocks.Position);
    public bool CanChangeAppearance => CanChange(ShapeEditingLocks.None);
    private bool CanChange(ShapeEditingLocks operation)
    {
        using var hierarchy = new DocumentHierarchyReadScope();
        return ShowsLocks && System.Linq.Enumerable.All(_selectionService.GetSelectedShapes(), s => _canEditOperation(s, operation));
    }
    private bool? LockState(ShapeEditingLocks part) => ShapeEditPolicy.State(_selectionService.GetSelectedShapes(), part);
    private void SetLock(ShapeEditingLocks part, bool? locked) { if (locked.HasValue && CanChangePartialLocks) _changeLocks?.Invoke(part, locked.Value); }
    public void ConfigureLocks(ICommand lockCommand, ICommand unlockCommand, Action<ShapeEditingLocks, bool> change)
    { LockSelectionCommand = lockCommand; UnlockSelectionCommand = unlockCommand; _changeLocks = change; NotifyLockProperties(); }
    private void NotifyLockProperties()
    {
        RaisePropertyChanged(nameof(PositionLockLabel));RaisePropertyChanged(nameof(ObjectVisibilityIcon));
        RaisePropertyChanged(nameof(ObjectLockIcon));RaisePropertyChanged(nameof(ObjectLockCommand));
        foreach (var name in new[] { nameof(ShowsLocks), nameof(LockStateText), nameof(CanChangePartialLocks), nameof(PositionLocked), nameof(DimensionsLocked),
            nameof(RotationLocked), nameof(PivotLocked), nameof(GeometryLocked), nameof(CanChangePosition), nameof(CanChangeDimensions), nameof(CanChangeRotation),
            nameof(CanChangePivot), nameof(CanChangeGeometry), nameof(CanChangeAppearance), nameof(CanChangeRadialDimensions), nameof(LockSelectionCommand), nameof(UnlockSelectionCommand) }) RaisePropertyChanged(name);
    }
    private static ShapeEditingLocks PropertyOperation(string name) => name switch
    {
        nameof(Name) or nameof(StrokeWidth) or nameof(MarkerSize) or nameof(StrokeCapLabel) or nameof(StrokeDashLabel) or nameof(StartMarkerLabel) or nameof(EndMarkerLabel) => ShapeEditingLocks.None,
        nameof(PositionX) or nameof(PositionY) => ShapeEditingLocks.Position,
        nameof(Width) or nameof(Height) or nameof(Diameter) or nameof(PolygonOuterWidth) or nameof(PolygonOuterHeight) or nameof(StarOuterWidth) or nameof(StarOuterHeight) or nameof(Length) => ShapeEditingLocks.Dimensions,
        nameof(StartRadius) or nameof(EndRadius) => ShapeEditingLocks.Dimensions | ShapeEditingLocks.Geometry,
        nameof(RotationDegrees) or nameof(Angle) => ShapeEditingLocks.Rotation,
        "RotationPivotX" or "RotationPivotY" or nameof(RotationPivotStatus) => ShapeEditingLocks.Pivot,
        _ => ShapeEditingLocks.Geometry | ShapeEditingLocks.Dimensions | ShapeEditingLocks.Position
    };
}
