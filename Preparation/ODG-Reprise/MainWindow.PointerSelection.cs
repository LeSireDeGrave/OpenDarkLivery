// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia.Input;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Viewport;
using System;
using System.Linq;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private ShapeSnapService.FrozenAnchors? _snapAnchorTargets;
    private SmartGuideService.PreparedBounds? _dragGuideReferences;
    private SmartGuideService.PreparedBounds? _dragDisplayGuideReferences;
    private void ClearDragGuideReferences(){_dragGuideReferences=null;_dragDisplayGuideReferences=null;}
    private IShape? _pendingDragShape;
    private bool _pendingSingleSelection;
    private Avalonia.Point _pendingDragWorld;
    private Avalonia.Point _pendingDragScreen;

    private void RefreshPointerSelectionVisuals()
    {
        // Only an active text editor needs its document-canvas editing decoration rebuilt.
        if (_inlineTextEditor != null)
        {
            RedrawShapes();
            return;
        }
        UpdatePreviewVisuals();
        RefreshTransformationSelection();
        DrawTextPathHandle();
    }

    private bool TryBeginPendingShapeDrag(PointerEventArgs e)
    {
        using var performance=InteractionPerformance.Measure("Drag.Begin");
        var delta = e.GetPosition(CanvasViewport.InteractionSurface) - _pendingDragScreen;
        if (!EditingInteractionMetrics.IsSelectionDrag(delta.X, delta.Y)) return false;
        _pendingTransformToggle = false;
        _pendingSingleSelection = false;
        var clickedShape = _pendingDragShape!;
        var position = _pendingDragWorld;
        _pendingDragShape = null;
        var selected = _selectionService.GetSelectedShapes();
        if (!_selectionService.IsSelected(clickedShape) || !CanTransformLinked(selected, ShapeEditingLocks.Position, explain: true))
        {
            _dragPointer = null;
            e.Pointer.Capture(null);
            return false;
        }
        _groupDrag.Begin(LinkedTransformRoots(selected), position.X, position.Y, HasLinkedCompanions(selected));
        BeginInteractionHistory("Déplacer", _groupDrag.DragShapes);
        using var hierarchy = new DocumentHierarchyReadScope();
        var dragged = _groupDrag.DragShapes.ToHashSet();
        var draggedLeaves = dragged.SelectMany(GroupHierarchy.Leaves).ToHashSet();
        _smartGuideTargetBounds = ShapeMoveSmartGuides.ReferenceBounds(_viewModel!.Document, dragged, IsArtworkNodeInteractive);
        _snapTargetBounds = _viewModel!.Document.Layers
            .Where(layer => layer.IsVisible)
            .SelectMany(layer => layer.Shapes)
            .Where(shape => IsArtworkNodeInteractive(shape) && !dragged.Contains(shape) &&
                (shape is not IGroupShape group || !dragged.Any(draggedShape => GroupHierarchy.Contains(group, draggedShape))))
            .Select(shape => shape.GetWorldBounds())
            .ToArray();
        _dragGuideReferences = new SmartGuideService.PreparedBounds(_snapTargetBounds);
        _dragDisplayGuideReferences = _snapTargetBounds.SequenceEqual(_smartGuideTargetBounds)?_dragGuideReferences:
            new SmartGuideService.PreparedBounds(_smartGuideTargetBounds);
        _snapTargetAnchors = _viewModel.Document.Layers
            .Where(layer => layer.IsVisible)
            .SelectMany(layer => layer.Shapes)
            .SelectMany(shape => shape is IGroupShape group ? GroupHierarchy.VisibleLeaves(group) : new[] { shape })
            .Where(shape => IsArtworkNodeInteractive(shape) && !draggedLeaves.Contains(shape))
            .SelectMany(ShapeSnapAnchorProvider.GetAnchors)
            .ToArray();
        _snapAnchorTargets=_isSnapEnabled?new ShapeSnapService.FrozenAnchors(_snapTargetAnchors):null;
        BeginDenseDrag();
        BeginTranslationVisuals();
        return _groupDrag.IsActive;
    }
}
