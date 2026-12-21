using System;
using System.Collections.Generic;
using System.Linq;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Services;

namespace OpenDarkLivery.Candidate.ViewModels;

public sealed class GroupDragController
{
    private IShape[] _dragShapes = Array.Empty<IShape>();
    private double _initialPointerX;
    private double _initialPointerY;
    private double _appliedDeltaX;
    private double _appliedDeltaY;
    private ShapeBounds _initialBounds;
    private bool _deferTranslation;
    private bool _linkedAffine;

    public bool IsActive => _dragShapes.Length > 0;
    public IReadOnlyList<IShape> DragShapes => _dragShapes;
    public bool HasChanged => _appliedDeltaX != 0 || _appliedDeltaY != 0;
    public ShapeBounds CurrentBounds => TranslateBounds(_initialBounds,_appliedDeltaX,_appliedDeltaY);

    // Enabled only after the canvas has retained the complete moving selection.
    // The ordinary controller contract remains immediate for other callers.
    internal void DeferTranslation() => _deferTranslation = IsActive && !HasChanged;
    internal void CommitTranslation()
    {
        if (!_deferTranslation) return;
        if (HasChanged)
        {
            if(!ShapeEditPolicy.CanEdit(null,_dragShapes,ShapeEditingLocks.Position))
            {_appliedDeltaX=_appliedDeltaY=0;_deferTranslation=false;return;}
            using var performance = InteractionPerformance.Measure("Drag.CommitModel");
            AffineGeometry.ApplyWorld(_dragShapes, DocumentAffine.Translation(_appliedDeltaX, _appliedDeltaY));
        }
        _deferTranslation = false;
    }

    public void Begin(
        IShape clickedShape,
        ISelectionService selectionService,
        double pointerX,
        double pointerY)
    {
        if (clickedShape == null)
            throw new ArgumentNullException(nameof(clickedShape));
        if (selectionService == null)
            throw new ArgumentNullException(nameof(selectionService));

        if (!selectionService.IsSelected(clickedShape))
            selectionService.Select(clickedShape);

        Begin(selectionService.GetSelectedShapes(), pointerX, pointerY);
    }

    internal void Begin(IReadOnlyList<IShape> shapes, double pointerX, double pointerY, bool linkedAffine = false)
    {
        _dragShapes = shapes.ToArray();
        _linkedAffine = linkedAffine;
        if (!ShapeEditPolicy.CanEdit(null, _dragShapes, ShapeEditingLocks.Position)) { Clear(); return; }
        _initialPointerX = pointerX;
        _initialPointerY = pointerY;
        _appliedDeltaX = 0;
        _appliedDeltaY = 0;
        _deferTranslation = false;
        _initialBounds = SelectionBounds(_dragShapes);
    }

    public ShapeBounds CandidateBounds(double pointerX, double pointerY)
    {
        if (!IsActive) return default;
        return TranslateBounds(_initialBounds, pointerX - _initialPointerX, pointerY - _initialPointerY);
    }

    public bool MoveTo(double pointerX, double pointerY, double correctionX = 0, double correctionY = 0)
    {
        using var performance=InteractionPerformance.Measure("Drag.MoveModel");
        if (!IsActive || !_deferTranslation && !ShapeEditPolicy.CanEdit(null, _dragShapes, ShapeEditingLocks.Position))
            return false;
        if (!double.IsFinite(pointerX) || !double.IsFinite(pointerY))
            throw new ArgumentOutOfRangeException(nameof(pointerX), "La position du pointeur doit être finie.");

        var desiredX = pointerX - _initialPointerX + correctionX;
        var desiredY = pointerY - _initialPointerY + correctionY;
        var deltaX = desiredX - _appliedDeltaX;
        var deltaY = desiredY - _appliedDeltaY;
        if (deltaX == 0 && deltaY == 0)
            return false;

        if (!_deferTranslation)
        {
            if (_linkedAffine || _dragShapes.Any(s=>!AffineGeometry.EffectiveTransform(s).IsIdentity || GroupHierarchy.Leaves(s).Any(leaf => leaf is ITypedPathShape)))
                AffineGeometry.ApplyWorld(_dragShapes,DocumentAffine.Translation(deltaX,deltaY));
            else foreach (var shape in _dragShapes) shape.Translate(deltaX, deltaY);
        }
        _appliedDeltaX = desiredX;
        _appliedDeltaY = desiredY;
        return true;
    }

    public void End() => Clear();

    public void Cancel() => Clear();

    private void Clear()
    {
        _dragShapes = Array.Empty<IShape>();
        _initialPointerX = _initialPointerY = _appliedDeltaX = _appliedDeltaY = 0;
        _initialBounds = default;
        _deferTranslation = false;
        _linkedAffine = false;
    }

    private static ShapeBounds SelectionBounds(IEnumerable<IShape> shapes)
    {
        var bounds = shapes.Select(shape => shape.GetWorldBounds()).ToArray();
        return new ShapeBounds(bounds.Min(b => b.MinX), bounds.Min(b => b.MinY), bounds.Max(b => b.MaxX), bounds.Max(b => b.MaxY));
    }

    private static ShapeBounds TranslateBounds(ShapeBounds bounds, double x, double y) =>
        new(bounds.MinX + x, bounds.MinY + y, bounds.MaxX + x, bounds.MaxY + y);
}
