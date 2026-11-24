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
    // Flattened compositions are final in ODG. Their standard children remain
    // owned geometry, but no internal path-editing workflow is exposed.
    private static bool IsFinalizedVectorComposition(IShape shape)
    {
        for (IShape? current = shape; current != null; current = AffineGeometry.Parent(current))
            if (current is GroupShape { IsFlattened: true } and not DynamicArrayShape) return true;
        return false;
    }

    private bool CanConvertSelectionToPath()
    {
        var shapes = _selectionService.GetSelectedShapes();
        if (shapes.Any(IsFinalizedVectorComposition)) return false;
        return shapes.Any(shape => shape is not ITypedPathShape and not VectorMasterShape) &&
            shapes.All(shape => shape is ITypedPathShape or VectorMasterShape or ITextShape || ShapeToPathConverter.CanConvert(shape));
    }
    private static bool HasEditablePath(IShape shape) => !IsFinalizedVectorComposition(shape) &&
        (shape is ITypedPathShape ||
        shape is VectorMasterShape master && (!master.IsComposed || CompositePathEditing.CanEdit(master)));

    private void BeginObjectPathEditing(IShape shape)
    {
        if (!HasEditablePath(shape) || !CanEditShape(shape, ShapeEditingLocks.Geometry | ShapeEditingLocks.Dimensions | ShapeEditingLocks.Position)) return;
        if (shape is VectorMasterShape && (!CanEditShape(shape, ShapeEditingLocks.All) ||
            LinkedCloneService.HasClones(_viewModel!.Document, shape))) return;
        if (shape is VectorMasterShape { IsComposed: true } composed)
        {
            BeginCompositePathEditing(composed); return;
        }
        if (shape is VectorMasterShape)
        {
            // A master already owns final native geometry. Publish an editable copy
            // through the existing replacement/history contract, without a second
            // approximation or reviving any construction data.
            ExitPathEditing();
            var document = _viewModel!.Document;
            var converted = ShapeConversionService.ConvertSelection(document, new[] { shape },
                _ => throw new NotSupportedException());
            if (!converted.Mutated) return;
            foreach(var path in converted.Shapes)path.IsFlattened=shape.IsFlattened;
            document.History.Record(new ShapeConversionHistoryCommand(document, converted.Mutations!, SelectHistoryShapes));
            SelectHistoryShapes(converted.Shapes); document.NotifyModified();
            _objectBrowser?.RefreshTree(); _shapeProperties?.Refresh(); UpdateSelectionUI(); RedrawShapes();
            shape = converted.Shapes.Single();
        }
        BeginPathNodeEditing((ITypedPathShape)shape);
    }
    private void BeginPathNodeEditing(ITypedPathShape path)
    {
        using var timing = InteractionPerformance.Measure("PathEditing.Enter");
        using var overlayUpdate = CanvasViewport.DeferTransformationOverlay();
        if (IsFinalizedVectorComposition(path) || !CanEditShape(path, ShapeEditingLocks.Geometry | ShapeEditingLocks.Dimensions | ShapeEditingLocks.Position)) return;
        if (_pathNodeEditing?.Path is { } previous && !ReferenceEquals(previous,path)) PathInteractionTargetResolver.Release(previous);
        _selectionService.Select(path); _selectedShapes = new() { path };
        _pathNodeEditing = new PathNodeEditingInteraction(path, _editingPreferences.LineAngularConstraint);
        _pathSegmentEditing = new PathSegmentEditingInteraction(path, _editingPreferences.LineAngularConstraint);
        UpdatePathNodeContextMode(); CanvasViewport.SetTransformationSelection(Array.Empty<IShape>(), null); RefreshEditedPathVisual(); UpdateShellContext();
    }
    private bool EditingCommandContext() => _viewModel != null && !HasWorkOperation && !_clipboardBusy && !_symmetryActive && !_booleanActive && !_contourActive && !_smartCutActive &&
        _inlineTextEditor?.IsFocused != true && _pathCreation == null;
    private void InitializeEditingCommands()
    {
        UiCommands.UngroupSelection.SetContext(() => { EndMeasurement(); EndColorTool(); },
            () => !_selectionService.GetSelectedShapes().Any(IsFinalizedVectorComposition));
        ((UiCommand)UiCommands.DeleteSelection).SetContext(null, () => EditingCommandContext() &&
            (_pathNodeEditing != null ? CanDeletePathNodes && _pathNodeEditing.SelectedNodeIds.Count > 0 && CanEditSelection(ShapeEditingLocks.Geometry | ShapeEditingLocks.Dimensions | ShapeEditingLocks.Position) :
                _selectionService.GetSelectedShapes().Any(s => CanEditShape(s, ShapeEditingLocks.None))));
        ((UiCommand)UiCommands.DuplicateSelection).SetContext(null, () => EditingCommandContext() && _selectionService.GetSelectedShapes().Any(s =>
            AffineGeometry.Parent(s) is not DynamicArrayShape && DocumentHierarchyLocator.Find(_viewModel!.Document, s) is { IsEffectivelyLocked: false }));
        void Add(string id, string label, Action run, Func<bool>? available = null)
        {
            var command = new UiCommand(run, () => EditingCommandContext() && (available?.Invoke() ?? true));
            UiCommands.Register(id, command, label, id.Split('.')[0]);
        }
        Add("edit.copy", "Copier", () => StartClipboardCommand(ClipboardOperation.Copy), () => _selectionService.HasSelection && ObjectSystemClipboard != null);
        Add("edit.cut", "Couper", () => StartClipboardCommand(ClipboardOperation.Cut), CanCutClipboardSelection);
        Add("edit.paste", "Coller", () => StartClipboardCommand(ClipboardOperation.Paste),
            CanPasteClipboard);
        Add("create.spiral", "Spirale", () => UiCommands.CreateShape.Execute(ShapeType.Spiral));
        Add("guides.angles", "Afficher les angles", () => { ShowAnglesMenuItem.IsChecked = !ShowAnglesMenuItem.IsChecked; ApplyAngleOptions(); });
        Add("guides.angularSnap", "Snap angulaire", () => { SnapAnglesMenuItem.IsChecked = !SnapAnglesMenuItem.IsChecked; ApplyAngleOptions(); });
        foreach (var step in new[] { 15, 30, 45 }) Add("guides.step." + step, "Pas " + step + "°", () => SetAngleStep(step));
        Add("path.nodes.edit", "Éditer les nœuds", () => BeginObjectPathEditing(_selectionService.GetSelectedShapes()[0]),
            () => _selectionService.GetSelectedShapes() is [var shape] && HasEditablePath(shape) &&
                (shape is not VectorMasterShape || CanEditShape(shape, ShapeEditingLocks.All) && !LinkedCloneService.HasClones(_viewModel!.Document, shape)) &&
                CanEditSelection(ShapeEditingLocks.Geometry | ShapeEditingLocks.Dimensions | ShapeEditingLocks.Position));
        foreach (var (name, id) in new[] { ("CopyMenuItem", "edit.copy"), ("CutMenuItem", "edit.cut"), ("PasteMenuItem", "edit.paste") })
            this.FindControl<MenuItem>(name)!.Command = UiCommands.FindCommand(id);
        foreach (var (id, gesture) in CommandShortcuts.EditDefaults(OperatingSystem.IsMacOS()))
            foreach (var item in EditMenu.Items.OfType<MenuItem>())
                if (ReferenceEquals(item.Command, UiCommands.FindCommand(id))) item.InputGesture = gesture;
        InitializeClipboardAccess();
        SelectAllMenuItem.InputGesture = new Avalonia.Input.KeyGesture(Avalonia.Input.Key.A,
            OperatingSystem.IsMacOS() ? Avalonia.Input.KeyModifiers.Meta : Avalonia.Input.KeyModifiers.Control);
        DeleteMenuItem.InputGesture = new Avalonia.Input.KeyGesture(Avalonia.Input.Key.Delete);
    }
}
