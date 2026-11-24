// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private bool _fileOperationActive;
    private string[]? _dragPaths;
    private FileDropPlan? _dragPlan;

    private void InitializeFileDrop()
    {
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragEnterEvent, OnFileDragOver, RoutingStrategies.Bubble, true);
        AddHandler(DragDrop.DragOverEvent, OnFileDragOver, RoutingStrategies.Bubble, true);
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => ClearFileDrag(), RoutingStrategies.Bubble, true);
        AddHandler(DragDrop.DropEvent, OnFileDrop, RoutingStrategies.Bubble, true);
        Deactivated += (_, _) => ClearFileDrag();
    }

    private FileDropPlan InspectFileDrag(DragEventArgs e, bool refresh, out string[] paths)
    {
        paths = Array.Empty<string>();
        if (_fileOperationActive || OwnedWindows.Count > 0)
            return new(FileDropAction.Reject, "Terminez l'opération en cours avant de déposer des fichiers.");
        var items = e.DataTransfer.TryGetFiles();
        if (items == null || items.Length == 0) return new(FileDropAction.Reject, "Déposez un fichier local.");
        if (items.Any(item => item is IStorageFolder))
            return new(FileDropAction.Reject, "Le glisser-déposer de dossiers n'est pas encore pris en charge.");
        if (items.Any(item => !item.Path.IsAbsoluteUri || !item.Path.IsFile || item.Path.IsUnc ||
            !string.IsNullOrEmpty(item.Path.Host) && item.Path.Host != "localhost" || item.TryGetLocalPath() == null))
            return new(FileDropAction.Reject, "Seuls les fichiers locaux sont pris en charge.");
        paths = items.Select(item => item.TryGetLocalPath()!).ToArray();
        if (refresh || _dragPaths == null || !_dragPaths.SequenceEqual(paths))
        {
            _dragPaths = paths;
            _dragPlan = ImportExportService.CreateDefault().PlanFileDrop(paths);
        }
        return _dragPlan!;
    }

    private void OnFileDragOver(object? sender, DragEventArgs e)
    {
        if (!e.DataTransfer.Formats.Contains(DataFormat.File)) return;
        try
        {
            var plan = InspectFileDrag(e, false, out _);
            e.DragEffects = plan.Action == FileDropAction.Reject ? DragDropEffects.None : DragDropEffects.Copy;
            FileDropMessage.Text = plan.Message;
            FileDropFeedback.IsVisible = true;
        }
        catch (Exception) { e.DragEffects = DragDropEffects.None; ClearFileDrag(); }
        e.Handled = true;
    }

    private void ClearFileDrag()
    {
        FileDropFeedback.IsVisible = false;
        _dragPaths = null;
        _dragPlan = null;
    }

    private async void OnFileDrop(object? sender, DragEventArgs e)
    {
        if (!e.DataTransfer.Formats.Contains(DataFormat.File)) return;
        e.Handled = true;
        if (_fileOperationActive || OwnedWindows.Count > 0) { e.DragEffects = DragDropEffects.None; ClearFileDrag(); return; }
        try
        {
            var plan = InspectFileDrag(e, true, out var paths);
            ClearFileDrag();
            e.DragEffects = DragDropEffects.None;
            if (_fileOperationActive || OwnedWindows.Count > 0) return;
            if (plan.Action == FileDropAction.Reject) { await ShowMessage("Dépôt refusé", plan.Message); return; }
            _fileOperationActive = true;
            e.DragEffects = DragDropEffects.Copy;
            if (plan.Action == FileDropAction.Open) await OpenProjectAsync(suppliedPath: paths[0]);
            else
            {
                var at=e.GetPosition(CanvasViewport.InteractionSurface);
                var explicitCanvas=at.X>=0&&at.Y>=0&&at.X<=CanvasViewport.InteractionSurface.Bounds.Width&&at.Y<=CanvasViewport.InteractionSurface.Bounds.Height;
                var world=CanvasViewport.ViewportState.ScreenToWorld(at);
                await ImportFilesAsync(paths,atomicBatch:true,dropCenter:explicitCanvas?new Core.Point(world.X,world.Y):null);
            }
        }
        catch (Exception) { await ShowMessage("Dépôt refusé", "Impossible de lire les fichiers déposés."); }
        finally { _fileOperationActive = false; ClearFileDrag(); }
    }
}
