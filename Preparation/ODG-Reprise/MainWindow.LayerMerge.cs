// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using Avalonia.Controls;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.ViewModels;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private UiCommand? _mergeLayersCommand;

    private Guid[] SelectedBrowserLayerIds() =>
        (ObjectBrowserView.SelectedItems ?? Array.Empty<object>())
        .OfType<ObjectBrowserLayerRowViewModel>().Select(row => row.Layer.Id).Distinct().ToArray();

    private bool CanMergeLayers() => EditingCommandContext() &&
        LayerMergeService.UnavailableReason(_viewModel!.Document, SelectedBrowserLayerIds()) == null;

    private void InitializeLayerMerge()
    {
        _mergeLayersCommand = new UiCommand(MergeLayers, CanMergeLayers);
        _mergeLayersCommand.SetContext(() => { EndMeasurement(); EndColorTool(); }, null);
        MergeLayersMenuItem.Command = _mergeLayersCommand;
        ObjectBrowserView.SetMergeLayersCommand(_mergeLayersCommand);
        InitializeLayerContentMerge();
        ObjectBrowserView.BrowserSelectionChanged += (_, _) => RefreshLayerMerge();
    }

    private void RefreshLayerMerge()
    {
        if (_mergeLayersCommand == null) return;
        _mergeLayersCommand.RaiseCanExecuteChanged();
        var enabled = _mergeLayersCommand.CanExecute(null);
        MergeLayersMenuItem.IsEnabled = enabled;
        ObjectBrowserView.FindControl<Button>("MergeLayersButton")!.IsEnabled = enabled;
        var reason = _viewModel == null ? null : LayerMergeService.UnavailableReason(_viewModel.Document, SelectedBrowserLayerIds());
        // The footer remains hoverable even when its button is disabled.
        ToolTip.SetTip(ObjectBrowserView.FindControl<Border>("MergeLayersFooter")!, reason ?? "Fusionner les calques sélectionnés en un seul");
        ToolTip.SetTip(MergeLayersMenuItem, reason);
        if (_mergeLayerContentCommand == null) return;
        _mergeLayerContentCommand.RaiseCanExecuteChanged();
        MergeLayerContentMenuItem.IsEnabled = _mergeLayerContentCommand.CanExecute(null);
        var contentLabel = LayerContentText("Command", "Regrouper le contenu du calque");
        var contentTooltip = LayerContentText("Tooltip", "Regrouper tous les objets du calque en un seul groupe");
        var contentReason = LayerContentMergeUnavailableReason();
        ToolTip.SetTip(MergeLayerContentMenuItem, contentReason ?? contentTooltip);
        if (SelectedBrowserLayerIds().Length == 1)
        {
            ObjectBrowserView.SetMergeLayersCommand(_mergeLayerContentCommand, contentLabel, contentReason ?? contentTooltip);
            ObjectBrowserView.FindControl<Button>("MergeLayersButton")!.IsEnabled = _mergeLayerContentCommand.CanExecute(null);
            ToolTip.SetTip(ObjectBrowserView.FindControl<Border>("MergeLayersFooter")!, contentReason ?? contentTooltip);
        }
        else ObjectBrowserView.SetMergeLayersCommand(_mergeLayersCommand);
    }

    private void RestoreMergeSelection(Guid[] ids, IShape[] shapes)
    {
        SelectHistoryShapes(shapes);
        _isSynchronizingObjectBrowserSelection = true;
        try
        {
            _objectBrowser?.RefreshTree();
            var selected = ObjectBrowserView.SelectedItems!;
            foreach (var row in selected.OfType<ObjectBrowserLayerRowViewModel>().ToArray()) selected.Remove(row);
            var rows = ObjectBrowserView.Items.OfType<ObjectBrowserLayerRowViewModel>().ToDictionary(row => row.Layer.Id);
            foreach (var id in ids)
                if (rows.TryGetValue(id, out var row)) selected.Add(row);
        }
        finally { _isSynchronizingObjectBrowserSelection = false; }
        UpdateSelectionUI(); RedrawShapes();
    }

    private void MergeLayers()
    {
        if (!CanMergeLayers()) return;
        var ids = SelectedBrowserLayerIds();
        var document = _viewModel!.Document;
        var objects = _selectionService.GetSelectedShapes().ToArray();
        var destination = document.Layers.First(layer => ids.Contains(layer.Id));
        var merge = LayerMergeService.Prepare(document, ids);
        var command = new UndoableAction(LayerMergeService.Label,
            () => { merge.Undo(); RestoreMergeSelection(ids, objects); },
            () => { merge.Execute(); RestoreMergeSelection(new[] { destination.Id }, objects); });
        ExitPathEditing();
        document.History.Push(command);
        _shapeProperties?.Refresh(); RefreshLayerMerge();
    }
}
