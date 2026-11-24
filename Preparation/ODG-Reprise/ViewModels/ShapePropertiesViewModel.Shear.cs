// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.ViewModels;

public sealed partial class ShapePropertiesViewModel
{
    private IShapeStateSnapshot? _shearEditBefore;
    private string? _shearEditProperty;
    internal void BeginShearPropertyEdit(string property)
    {
        EndShearPropertyEdit();
        if (GetSelectedShape() is { } shape) { _shearEditBefore = ShapeStateCapture.Capture(shape); _shearEditProperty = property; }
    }
    internal void EndShearPropertyEdit(bool cancel = false, bool continueEditing = false)
    {
        if (_shearEditBefore is not { } before) return;
        var property = _shearEditProperty!;
        _shearEditBefore = null; _shearEditProperty = null;
        if (cancel) { before.Restore(); _shapeChanged?.Invoke(before.Shape); NotifyShapeProperties(); }
        else
        {
            var after = ShapeStateCapture.Capture(before.Shape);
            if (!before.StateEquals(after)) _recordHistory?.Invoke(property, new[] { before }, new[] { after });
        }
        if (continueEditing) BeginShearPropertyEdit(property);
    }
    public bool CanChangeShear => GetSelectedShape() is { } shape &&
        _canEditOperation(shape, ShapeEditingLocks.Geometry | ShapeEditingLocks.Dimensions | ShapeEditingLocks.Position);
    public string InclinationX { get => Inclination(true); set => SetInclination(value, true); }
    public string InclinationY { get => Inclination(false); set => SetInclination(value, false); }
    internal void ReportAffineError(string message) => ErrorMessage = message;
    private string Inclination(bool horizontal) => GetSelectedShape() is { } shape
        ? AffineShear.Angle(AffineGeometry.EffectiveTransform(shape), horizontal).ToString("0.##########", _culture) : "";
    private void SetInclination(string value, bool horizontal)
    {
        if (GetSelectedShape() is not { } shape || !CanChangeShear) return;
        if (!TryParseNumber(value, out var degrees)) { ErrorMessage = "La valeur numérique est invalide."; return; }
        var before = ShapeStateCapture.Capture(shape);
        try
        {
            var pivot = AffineShear.Pivot(new[] { shape }, _propertyGroupTransformation.RotationPivot);
            var delta = AffineShear.ToAngle(AffineGeometry.EffectiveTransform(shape), horizontal, degrees, pivot);
            AffineGeometry.ApplyWorld(new[] { shape }, delta);
            var after = ShapeStateCapture.Capture(shape);
            if (!before.StateEquals(after))
            {
                var property = horizontal ? nameof(InclinationX) : nameof(InclinationY);
                if (_shearEditProperty != property) _recordHistory?.Invoke(property, new[] { before }, new[] { after });
                _shapeChanged?.Invoke(shape);
            }
            ErrorMessage = "";
        }
        catch (ArgumentException error) { before.Restore(); ErrorMessage = error.Message; }
        NotifyShapeProperties();
    }
    private void NotifyShearProperties()
    {
        RaisePropertyChanged(nameof(InclinationX)); RaisePropertyChanged(nameof(InclinationY)); RaisePropertyChanged(nameof(CanChangeShear));
    }
}
