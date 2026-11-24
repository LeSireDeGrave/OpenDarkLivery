// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.ViewModels;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private PersonalLibraryStore? _personalLibrary;
    private bool _personalLibraryBusy;
    private readonly CancellationTokenSource _personalLibraryLifetime = new();
    internal string? PersonalLibraryRootOverride { get; set; }
    internal Task PersonalLibraryCompletion { get; private set; } = Task.CompletedTask;
    private PersonalLibraryStore PersonalLibrary
    {
        get
        {
            var root = Path.GetFullPath(PersonalLibraryRootOverride ?? PersonalLibraryStore.DefaultRoot);
            return _personalLibrary?.Root == root ? _personalLibrary : _personalLibrary = new(root, RenderPersonalLibraryFallback);
        }
    }
    private byte[] RenderPersonalLibraryFallback(IShape[] shapes, CancellationToken token) =>
        Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() =>
        {
            using var timing = InteractionPerformance.Measure("Library.FallbackUI");
            token.ThrowIfCancellationRequested();
            var document = new Document();
            // RasterExportScene.Capture already clones every render leaf.
            foreach (var shape in shapes) document.ActiveLayer.Shapes.Add(shape);
            return RasterExportScene.Capture(document, RasterExportScope.Selection, document.ActiveLayer.Shapes.ToArray(), null, CreateShapeControl).Thumbnail(192, 160);
        }, Avalonia.Threading.DispatcherPriority.Background, token).GetAwaiter().GetResult();

    private CreationCatalog CreatePersonalLibraryCatalog() => new(new[]
    {
        new CreationEntry("library.open", "Dock.Library", "Library.Introduction", CreationCategory.Library,
            "library", new UiCommand(OpenPersonalLibrary), CreationAvailability.Available)
    });
    private void OpenPersonalLibrary()
    {
        DockShell.ShowPanel("library");
        LibraryPanel.Start(LibraryPanel.ReloadAsync);
    }
    private bool CanInsertPersonalLibrary() => !_personalLibraryBusy && !_fileOperationActive && !OperationPaletteDecisionPending &&
        _viewModel != null && ActiveLayerNavigation.IsValidCreationDestination(_viewModel.Document.ActiveLayer) && EditingCommandContext();
    private void InitializePersonalLibrary()
    {
        LibraryPanel.Configure(() => PersonalLibrary, CanInsertPersonalLibrary);
        var add = new UiCommand(() => PersonalLibraryCompletion = AddPersonalLibraryAsync(),
            () => CanInsertPersonalLibrary() && _selectionService.HasSelection);
        UiCommands.Register("library.add", add, WindowUx.Text("Library.Add"), WindowUx.Text("Dock.Library"));
        this.FindControl<MenuItem>("AddPersonalLibraryMenu")!.Command = add;
        CanvasViewport.FindControl<MenuItem>("AddPersonalLibraryContextMenu")!.Command = add;
        LibraryPanel.SetAddCommand(add);
        LibraryPanel.InsertRequested += id => PersonalLibraryCompletion = InsertPersonalLibraryAsync(id, null);
        void SelectionChanged(OpenDarkLivery.Candidate.Core.Services.SelectionChangedEventArgs _) { add.RaiseCanExecuteChanged(); LibraryPanel.RefreshAvailability(); }
        _selectionService.SelectionChanged += SelectionChanged;
        DockShell.PanelActivated += id => { if (id == "library") LibraryPanel.Start(LibraryPanel.ReloadAsync); };
        var surface = CanvasViewport.InteractionSurface; DragDrop.SetAllowDrop(surface, true);
        DragDrop.AddDragOverHandler(surface, (_, e) =>
        {
            if (!e.DataTransfer.Formats.Contains(PersonalLibraryPanelControl.DragFormat)) return;
            e.DragEffects = CanInsertPersonalLibrary() ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true;
        });
        DragDrop.AddDropHandler(surface, (_, e) =>
        {
            if (!e.DataTransfer.Formats.Contains(PersonalLibraryPanelControl.DragFormat)) return;
            e.Handled = true; e.DragEffects = DragDropEffects.None;
            if (!CanInsertPersonalLibrary() || e.DataTransfer.TryGetValue(PersonalLibraryPanelControl.DragFormat) is not { } entry) return;
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (!string.Equals(Path.GetFullPath(entry.Root), PersonalLibrary.Root, comparison)) return;
            var at = e.GetPosition(surface);
            if (at.X < 0 || at.Y < 0 || at.X > surface.Bounds.Width || at.Y > surface.Bounds.Height) return;
            var world = CanvasViewport.ViewportState.ScreenToWorld(at);
            e.DragEffects = DragDropEffects.Copy;
            PersonalLibraryCompletion = InsertPersonalLibraryAsync(entry.Id, new Core.Point(world.X, world.Y));
        });
        Closed += (_, _) => { _personalLibraryLifetime.Cancel(); _selectionService.SelectionChanged -= SelectionChanged; };
    }
    private static void PreparePersonalLibraryText(IShape[] shapes)
    {
        using var timing = InteractionPerformance.Measure("Library.TextMetricsUI");
        foreach (var text in shapes.SelectMany(ObjectClipboard.Nodes).OfType<ITextShape>())
            MeasureTextRenderBounds(text);
    }
    private void RefreshPersonalLibraryCommands()
    {
        (UiCommands.FindCommand("library.add") as UiCommand)?.RaiseCanExecuteChanged();
        LibraryPanel.RefreshAvailability();
    }
    private async Task AddPersonalLibraryAsync()
    {
        if (_personalLibraryBusy || _viewModel == null) return;
        using var diagnostics = PersonalLibraryDiagnostics.Begin("add-ui", _selectionService.GetSelectedShapes().Count);
        using var timing = InteractionPerformance.Measure("Library.Command");
        _personalLibraryBusy = true; RefreshPersonalLibraryCommands();
        LibraryPanel.SetSaving(true);
        try
        {
            var shapes = PersonalLibraryContent.Capture(_viewModel.Document, _selectionService.GetSelectedShapes());
            PreparePersonalLibraryText(shapes);
            var listingRevision = LibraryPanel.ListingRevision;
            PersonalLibraryListing listing;
            using (InteractionPerformance.Measure("Library.IndexAwait")) listing = await PersonalLibrary.ListAsync(_personalLibraryLifetime.Token);
            if (_personalLibraryLifetime.IsCancellationRequested) return;
            PersonalLibraryEdit? edit;
            using (InteractionPerformance.Measure("Library.MetadataDialog"))
                edit = await PersonalLibraryEntryDialog.Edit(this, shapes.Length == 1 ? shapes[0].Name : "Création", "", "", listing.Categories);
            if (edit == null) return;
            PersonalLibraryEntry entry;
            using (InteractionPerformance.Measure("Library.SaveAwait"))
                entry = await PersonalLibrary.AddAsync(shapes, edit.Name, edit.Category, edit.Description, _personalLibraryLifetime.Token);
            if (_personalLibraryLifetime.IsCancellationRequested) return;
            using (InteractionPerformance.Measure("Library.ShowPanel"))
                if (!DockShell.IsPanelPresented("library")) DockShell.ShowPanel("library");
            using (InteractionPerformance.Measure("Library.Publish")) LibraryPanel.PublishAdded(entry, listing, listingRevision);
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (PersonalLibraryStore.Recoverable(e))
        { if (!_personalLibraryLifetime.IsCancellationRequested) await ShowMessage(WindowUx.Text("Dock.Library"), e.Message); }
        finally
        {
            LibraryPanel.SetSaving(false); _personalLibraryBusy = false; RefreshPersonalLibraryCommands();
            PersonalLibraryDiagnostics.ObserveUiCompletion(this);
        }
    }
    internal async Task InsertPersonalLibraryAsync(Guid id, Core.Point? dropCenter)
    {
        using var diagnostics = PersonalLibraryDiagnostics.Begin("library-insert-ui");
        InteractionPerformance.Mark("T1.LibraryInsert");
        if (!CanInsertPersonalLibrary() || _viewModel == null) return;
        _personalLibraryBusy = true; RefreshPersonalLibraryCommands();
        var document = _viewModel.Document; var layer = document.ActiveLayer;
        try
        {
            var content = await PersonalLibrary.LoadAsync(id, _personalLibraryLifetime.Token);
            InteractionPerformance.Mark("Library.ContentReady", content.Length);
            if (_personalLibraryLifetime.IsCancellationRequested) return;
            if (!ReferenceEquals(_viewModel.Document, document) || !ReferenceEquals(layer, document.ActiveLayer) || !ActiveLayerNavigation.IsValidCreationDestination(layer))
                throw new IOException("Le document ou le calque actif a changé. Relancez l’insertion dans la destination souhaitée.");
            var page = document.PageBounds;
            var at = dropCenter ?? new Core.Point(page.CenterX, page.CenterY);
            PersonalLibraryContent.Insert(document, content, at, _selectionService.GetSelectedShapes(), SelectHistoryShapes, PreparePersonalLibraryText);
            InteractionPerformance.Mark("Library.InsertAndHistory.End");
            RefreshAfterHistory();
            InteractionPerformance.Mark("T10.LibraryInsertRefresh.End");
            PersonalLibraryDiagnostics.ObserveUiCompletion(this);
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (PersonalLibraryStore.Recoverable(e))
        { if (!_personalLibraryLifetime.IsCancellationRequested) LibraryPanel.ShowError(e.Message); }
        finally { _personalLibraryBusy = false; RefreshPersonalLibraryCommands(); }
    }
}
