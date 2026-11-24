// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Input.Platform;
using Avalonia.Controls;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private enum ClipboardOperation { Copy, Cut, Paste }
    private readonly SystemObjectClipboard _systemObjectClipboard = new();
    private bool _clipboardBusy;
    private bool _clipboardHasSupportedFormat;
    private bool _clipboardAvailabilityRefreshing;
    internal Task ClipboardAvailabilityCompletion { get; private set; } = Task.CompletedTask;
    private readonly Avalonia.Threading.DispatcherTimer _clipboardAvailabilityTimer = new() { Interval = TimeSpan.FromSeconds(1) };

    private bool CanPasteClipboard()
    {
        RefreshClipboardAvailability();
        return ObjectSystemClipboard != null && _clipboardHasSupportedFormat &&
            ActiveLayerNavigation.IsValidCreationDestination(_viewModel!.Document.ActiveLayer);
    }

    internal void RefreshClipboardAvailability() => ClipboardAvailabilityCompletion = RefreshClipboardAvailabilityAsync();

    private async Task RefreshClipboardAvailabilityAsync()
    {
        if (_clipboardAvailabilityRefreshing || _clipboardBusy) return;
        _clipboardAvailabilityRefreshing = true;
        var supported = false;
        try
        {
            if (ObjectSystemClipboard is { } clipboard)
                supported = SystemObjectClipboard.HasSupportedFormat(await clipboard.GetFormatsAsync());
        }
        catch (Exception error) when (error is not OutOfMemoryException) { /* An unavailable clipboard disables Paste. */ }
        finally
        {
            if (supported != _clipboardHasSupportedFormat)
            {
                _clipboardHasSupportedFormat = supported;
                (UiCommands.FindCommand("edit.paste") as OpenDarkLivery.Candidate.ViewModels.UiCommand)?.RaiseCanExecuteChanged();
            }
            _clipboardAvailabilityRefreshing = false;
        }
    }

    private void RefreshClipboardLabels()
    {
        var primary = OperatingSystem.IsMacOS() ? "Cmd" : "Ctrl";
        foreach (var (name, key, shortcut) in new[] { ("CopySelectionButton", "Copy", "C"), ("PasteSelectionButton", "Paste", "V") })
        {
            var label = this.TryFindResource("Clipboard." + key, out var value) ? value as string : null;
            ToolTip.SetTip(WorkspaceStatusBar.FindControl<Button>(name)!, $"{label ?? key} · {primary}+{shortcut}");
        }
    }

    private void InitializeClipboardAccess()
    {
        RefreshClipboardLabels();
        App.LanguageChanged += RefreshClipboardLabels;
        Closed += (_, _) => App.LanguageChanged -= RefreshClipboardLabels;
        WorkspaceStatusBar.FindControl<Avalonia.Controls.Button>("CopySelectionButton")!.Command = UiCommands.FindCommand("edit.copy");
        WorkspaceStatusBar.FindControl<Avalonia.Controls.Button>("PasteSelectionButton")!.Command = UiCommands.FindCommand("edit.paste");
        foreach (var (name, id) in new[] { ("CutSelectionContextMenu", "edit.cut"), ("CopySelectionContextMenu", "edit.copy"), ("PasteSelectionContextMenu", "edit.paste") })
            CanvasViewport.FindControl<Avalonia.Controls.MenuItem>(name)!.Command = UiCommands.FindCommand(id);
        foreach (var (id, gesture) in OpenDarkLivery.Candidate.ViewModels.CommandShortcuts.EditDefaults(OperatingSystem.IsMacOS()))
        {
            foreach (var name in new[] { "CutSelectionContextMenu", "CopySelectionContextMenu", "PasteSelectionContextMenu" })
            {
                var item = CanvasViewport.FindControl<Avalonia.Controls.MenuItem>(name)!;
                if (ReferenceEquals(item.Command, UiCommands.FindCommand(id))) item.InputGesture = gesture;
            }
        }
        // IClipboard has no change event: poll metadata while active, and refresh on focus/menu open.
        _clipboardAvailabilityTimer.Tick += (_, _) => RefreshClipboardAvailability();
        Opened += (_, _) => { RefreshClipboardAvailability(); _clipboardAvailabilityTimer.Start(); };
        Activated += (_, _) => { RefreshClipboardAvailability(); _clipboardAvailabilityTimer.Start(); };
        Deactivated += (_, _) => _clipboardAvailabilityTimer.Stop();
        Closed += (_, _) => _clipboardAvailabilityTimer.Stop();
        CanvasViewport.FindControl<Avalonia.Controls.ContextMenu>("ViewportContextMenu")!.Opening += (_, _) => RefreshClipboardAvailability();
        EditMenu.SubmenuOpened += (_, _) => RefreshClipboardAvailability();
    }
    internal Task ClipboardCommandCompletion { get; private set; } = Task.CompletedTask;
    internal Func<IObjectClipboardTransport?>? ClipboardProviderOverride { get; set; }
    internal Action<string>? ClipboardErrorSink { get; set; }
    internal Func<Task<CloneSourceDeletion>>? ClipboardCloneDeletionChoice { get; set; }
    private IObjectClipboardTransport? ObjectSystemClipboard => ClipboardProviderOverride != null ? ClipboardProviderOverride() :
        Clipboard is { } clipboard ? new AvaloniaObjectClipboardTransport(clipboard) : null;

    private bool CanCutClipboardSelection() => ObjectSystemClipboard != null && CanEditSelection(ShapeEditingLocks.None);

    private void StartClipboardCommand(ClipboardOperation operation)
    {
        ClipboardCommandCompletion = ExecuteClipboardCommandAsync(operation);
    }

    private async Task ExecuteClipboardCommandAsync(ClipboardOperation operation)
    {
        if (_clipboardBusy || _viewModel == null || ObjectSystemClipboard is not { } clipboard) return;
        var document = _viewModel.Document;
        var layer = document.ActiveLayer;
        var selection = _selectionService.GetSelectedShapes().ToArray();
        var before = selection.Select(ShapeStateCapture.Capture).ToArray();
        var locations = selection.Select(s => DocumentHierarchyLocator.Find(document, s)).ToArray();
        var worldTransforms = selection.Select(AffineGeometry.EffectiveTransform).ToArray();
        var dependents = LinkedCloneService.ExternalDependents(document, selection).ToArray();
        _clipboardBusy = true; RefreshLockCommands();
        try
        {
            if (operation == ClipboardOperation.Paste)
            {
                using var data = await clipboard.TryGetDataAsync();
                if (data == null) return;
                var content = await SystemObjectClipboard.ReadAsync(data);
                if (!ReferenceEquals(_viewModel?.Document, document) || !ReferenceEquals(document.ActiveLayer, layer) ||
                    !_selectionService.GetSelectedShapes().SequenceEqual(selection)) return;
                if (content.Shapes.Length == 0) return;
                ExitPathEditing();
                _systemObjectClipboard.Paste(document, content, selection, SelectHistoryShapes);
                RefreshAfterHistory();
            }
            else
            {
                var content = ObjectClipboard.Capture(document, selection);
                var data = SystemObjectClipboard.CreateData(content);
                try { await clipboard.SetDataAsync(data); }
                catch { ((Avalonia.Input.IAsyncDataTransfer)data).Dispose(); throw; }
                // Clipboard ownership has transferred to Avalonia. Never dispose the accepted data.
                await clipboard.FlushAsync();
                if (operation == ClipboardOperation.Cut)
                {
                    var choice = dependents.Length > 0
                        ? await (ClipboardCloneDeletionChoice?.Invoke() ?? ChooseCloneDeletionAsync())
                        : CloneSourceDeletion.DeleteClones;
                    if (choice == CloneSourceDeletion.Cancel) return;
                    // Awaiting the OS must not delete a changed selection or a replacement document.
                    if (!ReferenceEquals(_viewModel?.Document, document) || !_selectionService.GetSelectedShapes().SequenceEqual(selection) ||
                        selection.Where((s, i) => !before[i].StateEquals(ShapeStateCapture.Capture(s))).Any() ||
                        selection.Where((s, i) => AffineGeometry.EffectiveTransform(s) != worldTransforms[i] ||
                            DocumentHierarchyLocator.Find(document, s) is not { } current || locations[i] is not { } original ||
                            !ReferenceEquals(current.Layer, original.Layer) || !ReferenceEquals(current.ParentGroup, original.ParentGroup) || current.Index != original.Index).Any() ||
                        selection.Any(s => DocumentHierarchyLocator.Find(document, s) == null || !CanEditShape(s, ShapeEditingLocks.None)) ||
                        !LinkedCloneService.ExternalDependents(document, selection).SequenceEqual(dependents)) return;
                    ExitPathEditing();
                    if (selection.SelectMany(GroupHierarchy.Nodes).Any(s => s is LinkedCloneShape || LinkedCloneService.HasClones(document, s)))
                    {
                        if (!LinkedCloneService.Delete(document, selection, choice, SelectHistoryShapes)) return;
                    }
                    else _viewModel.DeleteShapes(selection, SelectHistoryShapes);
                    SelectHistoryShapes(Array.Empty<IShape>());
                    TrimGroupEditPathToDocument(); RefreshAfterHistory();
                }
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            if (ClipboardErrorSink != null) ClipboardErrorSink(exception.Message);
            else await ShowMessage("Presse-papiers", "L’opération de presse-papiers a échoué : " + exception.Message);
        }
        finally { _clipboardBusy = false; RefreshClipboardAvailability(); RefreshLockCommands(); }
    }
}
