// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Viewport;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private IPointer? _nodeSelectionPointer;
    private Guid[] _nodeSelectionBefore = Array.Empty<Guid>();
    private bool _nodeSelectionAdditive;
    private IShape? _nodeSelectionClickTarget;

    private void BeginNodeSelection(PointerPressedEventArgs e, Avalonia.Point world, IShape? target)
    {
        _nodeSelectionBefore = _pathNodeEditing!.SelectedNodeIds.ToArray();
        _nodeSelectionAdditive = (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta | KeyModifiers.Shift)) != 0;
        _nodeSelectionClickTarget = target;
        _selectionStart = world;
        _selectionStartScreen = e.GetPosition(CanvasViewport.InteractionSurface);
        _nodeSelectionPointer = e.Pointer;
        e.Pointer.Capture(CanvasViewport.InteractionSurface);
        e.Handled = true;
    }

    private void UpdateNodeSelection(PointerEventArgs e)
    {
        if (_pathNodeEditing == null) return;
        var screen = e.GetPosition(CanvasViewport.InteractionSurface);
        if (_selectionRect == null && !EditingInteractionMetrics.IsSelectionDrag(
            screen.X - _selectionStartScreen.X, screen.Y - _selectionStartScreen.Y)) return;
        if (_selectionRect == null) CreateSelectionRectangle();
        var bounds = SelectionDragCoordinates.Calculate(CanvasViewport.ViewportState, _selectionStartScreen, screen).WorldBounds;
        Canvas.SetLeft(_selectionRect!, bounds.X); Canvas.SetTop(_selectionRect!, bounds.Y);
        _selectionRect!.Width = bounds.Width; _selectionRect.Height = bounds.Height;
        var ids = _nodeSelectionAdditive ? _nodeSelectionBefore.ToHashSet() : new HashSet<Guid>();
        var path = _pathNodeEditing.Path;
        var matrix = AffineGeometry.EffectiveTransform(path);
        foreach (var node in path.Nodes)
        {
            var point = matrix.Apply(node.Position);
            if (bounds.Contains(new Avalonia.Point(point.X, point.Y))) ids.Add(node.Id);
        }
        _pathNodeEditing.ReplaceSelection(ids);
        _pathSegmentEditing?.Select(null);
        ClearPathInsertionPreview();
        RefreshPathInteractionVisuals();
        e.Handled = true;
    }

    private void EndNodeSelection(bool cancel)
    {
        var pointer = _nodeSelectionPointer;
        if (pointer == null) return;
        _nodeSelectionPointer = null;
        var dragged = _selectionRect != null;
        if (_selectionRect != null) DrawingCanvas.Children.Remove(_selectionRect);
        _selectionRect = null;
        if (cancel) _pathNodeEditing?.ReplaceSelection(_nodeSelectionBefore);
        else if (!dragged && !_nodeSelectionAdditive) _pathNodeEditing?.ClearSelection();
        pointer.Capture(null);
        if (!cancel && !dragged && _pathNodeEditing != null &&
            !ReferenceEquals(_nodeSelectionClickTarget, PathEditOwner(_pathNodeEditing.Path)))
        {
            ExitPathEditing();
            if (_nodeSelectionClickTarget != null)
            {
                if (_nodeSelectionAdditive) _selectionService.Toggle(_nodeSelectionClickTarget);
                else _selectionService.ReplaceSelection(new[] { _nodeSelectionClickTarget });
            }
            else if (!_nodeSelectionAdditive) _selectionService.DeselectAll();
            UpdateSelectionUI();
        }
        else
        {
            UpdatePathNodeContextMode();
            RefreshEditedPathVisual();
        }
        _nodeSelectionBefore = Array.Empty<Guid>();
        _nodeSelectionClickTarget = null;
    }
}
