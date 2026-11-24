// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using Avalonia.Controls;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.ViewModels;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private const string MergeLayerContentLabel = "Fusionner le contenu du calque";
    private UiCommand? _mergeLayerContentCommand;

    private string LayerContentText(string key, string fallback) =>
        this.TryFindResource("Layer.MergeContent." + key, out var value) && value is string text ? text : fallback;

    private ILayer? SelectedContentLayer() => _viewModel != null && SelectedBrowserLayerIds() is [var id]
        ? _viewModel.Document.Layers.FirstOrDefault(layer => layer.Id == id) : null;

    private string? LayerContentMergeUnavailableReason()
    {
        if (SelectedContentLayer() is not { } layer)
            return LayerContentText("SelectOne", "Sélectionnez exactement un calque.");
        if (layer.Shapes.Count < 2)
            return LayerContentText("TooFew", "Le calque doit contenir au moins deux objets de premier niveau.");
        // GroupingService is the authority for layer, object and recursive locks.
        // Never group only the editable subset of a layer.
        if (!_groupingService.CanGroup(layer, layer.Shapes))
            return LayerContentText("Protected", "Groupement interdit : le calque, un objet ou un descendant est verrouillé.");
        // GroupShape enforces this limit in its constructor. Check it before
        // GroupingService removes roots from the layer.
        if (layer.Shapes.Any(shape => GroupHierarchy.Depth(shape) + 1 > IGroupShape.MaxNestingDepth))
            return LayerContentText("TooDeep", "Le groupement dépasserait la profondeur maximale des groupes.");
        return null;
    }

    private bool CanMergeLayerContent() => EditingCommandContext() && LayerContentMergeUnavailableReason() == null;

    private void InitializeLayerContentMerge()
    {
        _mergeLayerContentCommand = new UiCommand(MergeLayerContent, CanMergeLayerContent);
        _mergeLayerContentCommand.SetContext(() => { EndMeasurement(); EndColorTool(); }, null);
        MergeLayerContentMenuItem.Command = _mergeLayerContentCommand;
        UiCommands.Register("layer.merge-content", _mergeLayerContentCommand,
            LayerContentText("Command", "Regrouper le contenu du calque"), "layer");
        App.LanguageChanged += RefreshLayerMerge;
        Closed += (_, _) => App.LanguageChanged -= RefreshLayerMerge;
    }

    private void MergeLayerContent()
    {
        if (!CanMergeLayerContent()) return;
        var document = _viewModel!.Document;
        var layer = SelectedContentLayer()!;
        var ids = SelectedBrowserLayerIds();
        var selectionBefore = _selectionService.GetSelectedShapes().ToArray();
        var locations = layer.Shapes.Select(shape =>
            (Shape: shape, Location: DocumentHierarchyLocator.Find(document, shape)!)).ToArray();
        ExitPathEditing();
        var group = _groupingService.Group(layer, layer.Shapes.ToArray(),
            LayerContentText("Name", "Contenu groupé"));
        var grouping = new GroupingHistoryCommand(document, group, locations,
            DocumentHierarchyLocator.Find(document, group)!, true);
        // GroupingService has performed the mutation; record exactly one entry.
        document.History.Record(new UndoableAction(MergeLayerContentLabel,
            () => { grouping.Undo(); RestoreMergeSelection(ids, selectionBefore); },
            () => { grouping.Execute(); RestoreMergeSelection(ids, new IShape[] { group }); }));
        RestoreMergeSelection(ids, new IShape[] { group });
        _shapeProperties?.Refresh(); RefreshLayerMerge();
    }
}
