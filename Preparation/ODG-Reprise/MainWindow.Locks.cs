// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using Avalonia.Controls;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.ViewModels;
using OpenDarkLivery.Candidate.Viewport;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private bool CanEditSelection(ShapeEditingLocks operation) => !IsFinalArtworkPreview && _viewModel != null &&
        ShapeEditPolicy.CanEdit(_viewModel.Document, _selectionService.GetSelectedShapes(), operation);
    private bool CanEditShape(IShape shape, ShapeEditingLocks operation) => !IsFinalArtworkPreview && _viewModel != null && ShapeEditPolicy.CanEdit(_viewModel.Document, PathEditOwner(shape), operation);
    private static ShapeEditingLocks HandleOperation(TransformationHandleKind handle) => handle switch
    {
        TransformationHandleKind.Rotation => ShapeEditingLocks.Rotation,
        TransformationHandleKind.RotationPivot or TransformationHandleKind.GroupRotationPivot => ShapeEditingLocks.Pivot,
        TransformationHandleKind.LineStart or TransformationHandleKind.LineEnd => ShapeEditingLocks.Position | ShapeEditingLocks.Dimensions | ShapeEditingLocks.Rotation | ShapeEditingLocks.Geometry,
        TransformationHandleKind.SpiralStartRadius or TransformationHandleKind.SpiralEndRadius => ShapeEditingLocks.Dimensions | ShapeEditingLocks.Geometry,
        _ => ShapeEditingLocks.Dimensions
    };
    private void SetSelectionLocked(bool locked, ShapeEditingLocks part = ShapeEditingLocks.None)
    {
        if (_viewModel == null) return;
        var selected = _selectionService.GetSelectedShapes().ToArray();
        EndInlineTextEditing(); EndMeasurement(); EndColorTool();
        RestoreAndCancelInteractionHistory(); EndResizeInteraction();
        _groupDrag.Cancel(); _dragPointer?.Capture(null); _dragPointer = null;
        if (_pathNodeEditing != null) ExitPathEditing();
        new ShapeLockService(_viewModel.Document, () => { _objectBrowser?.RefreshTree(); _shapeProperties?.Refresh(); RedrawShapes(); })
            .Set(selected, locked, part);
        RefreshLockCommands();
    }
    private void InitializeLockCommands()
    {
        foreach (var (id, locked, label, mainName, contextName) in new[] {
            ("object.lock", true, "Verrouiller la sélection", "LockSelectionMenu", "LockSelectionContextMenu"),
            ("object.unlock", false, "Déverrouiller la sélection", "UnlockSelectionMenu", "UnlockSelectionContextMenu") })
        {
            var command = new UiCommand(() => SetSelectionLocked(locked), () => _selectionService.GetSelectedShapes().Any(s => s.IsLocked != locked));
            UiCommands.Register(id, command, label, "object");
            BindFlattenMenus(command, this.FindControl<MenuItem>(mainName)!, CanvasViewport.FindControl<MenuItem>(contextName)!);
        }
        ConfigureLockProperties();
    }
    private void ConfigureLockProperties()
    {
        if (UiCommands.FindCommand("object.lock") is { } lockCommand && UiCommands.FindCommand("object.unlock") is { } unlockCommand)
            _shapeProperties?.ConfigureLocks(lockCommand, unlockCommand, (part, locked) => SetSelectionLocked(locked, part));
    }
    private void RefreshLockCommands(bool refreshProperties = true)
    {
        using var performance = InteractionPerformance.Measure("MainWindow.RefreshLockCommands");
        using var hierarchy = new DocumentHierarchyReadScope();
        foreach (var entry in UiCommands.Commands)
            (entry.Command as UiCommand)?.RaiseCanExecuteChanged();
        if (refreshProperties) _shapeProperties?.Refresh();
    }
}
