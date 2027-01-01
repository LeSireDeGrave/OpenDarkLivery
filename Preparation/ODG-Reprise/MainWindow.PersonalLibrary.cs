// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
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
        _viewModel != null && !IsFinalArtworkPreview && EditingCommandContext();
    private void InitializePersonalLibrary()
    {
        LibraryPanel.Configure(() => PersonalLibrary, CanInsertPersonalLibrary);
        LibraryPanel.OpenFamily=id=>{
            switch(id)
            {
                case "colors": DockShell.ShowPanel("colors");break;
                case "patterns": OpenPatterns();break;
                case "finishes":
                    OpenFinishes();
                    if(_materialShelf!=null)_materialShelf.IsExpanded=true;
                    break;
                case "tools":
                    var dialog=LiveryDialog("Bibliothèque personnelle",out var panel);
                    var targets=_selectionService.GetSelectedShapes().ToArray();
                    panel.Children.Add(PresetShelf(true));
                    panel.Children.Add(PresetShelf(false,()=>targets.Length==0?_styleClipboard??new([]):
                        (_viewModel?.Document as Document)?.Livery?.ObjectGraphics?.GetValueOrDefault(targets[0].Id)??new([]),
                        value=>{_styleClipboard=value;dialog.Close(true);}));
                    panel.Children.Add(WorkshopSecondary("Utiliser un style le copie pour les calques ou objets sélectionnés. Choisissez Coller les effets pour l’appliquer."));
                    dialog.ShowDialog<bool>(this);
                    break;
            }
        };
        LibraryPanel.ImportGraphic = () => AddPersonalLibraryAsync(importGraphic: true);
        var add = new UiCommand(() => PersonalLibraryCompletion = AddPersonalLibraryAsync(),
            () => CanInsertPersonalLibrary() && _selectionService.HasSelection);
        UiCommands.Register("library.add", add, WindowUx.Text("Library.Add"), WindowUx.Text("Dock.Library"));
        this.FindControl<MenuItem>("AddPersonalLibraryMenu")!.Command = add;
        CanvasViewport.FindControl<MenuItem>("AddPersonalLibraryContextMenu")!.Command = add;
        LibraryPanel.SetAddCommand(add);
        LibraryPanel.InsertRequested += id => PersonalLibraryCompletion = InsertPersonalLibraryAsync(id);
        void SelectionChanged(OpenDarkLivery.Candidate.Core.Services.SelectionChangedEventArgs _) { add.RaiseCanExecuteChanged(); LibraryPanel.RefreshAvailability(); }
        _selectionService.SelectionChanged += SelectionChanged;
        DockShell.PanelActivated += id => { if (id == "library") LibraryPanel.Start(LibraryPanel.ReloadAsync); };
        LibraryPanel.DragStarted += (id, e) => PersonalLibraryCompletion = BeginLibraryPlacementDragAsync(id, e);
        LibraryPanel.DragMoved += MoveLibraryPlacementDrag;
        LibraryPanel.DragReleased += FinishLibraryPlacementDrag;
        LibraryPanel.DragCancelled += CancelLibraryPlacementDrag;
        Deactivated += (_, _) => CancelLibraryPlacementDrag();
        Closed += (_, _) => CancelLibraryPlacementDrag();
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
    private async Task<(IShape[] Shapes, string Name)?> PickLibraryGraphicAsync()
    {
        var service = ImportExportService.CreateDefault();
        var title = WindowUx.Text("Library.ImportGraphic");
        var files = await StorageProvider.OpenFilePickerAsync(new()
        {
            Title = title,
            FileTypeFilter = [new FilePickerFileType(title)
            {
                Patterns = service.GetSupportedImportFormats().Concat([".psd", ".xcf"])
                    .Distinct(StringComparer.OrdinalIgnoreCase).Select(extension => "*" + extension).ToArray()
            }]
        });
        if (files.Count == 0) return null;
        var path = files[0].TryGetLocalPath() ?? throw new IOException("Choisissez un fichier local.");
        var document = LayeredArtwork.Supports(path)
            ? await Task.Run(() => LayeredArtwork.Read(path).ToDocument(path), _personalLibraryLifetime.Token)
            : await DecodeGraphicImportAsync(path, DocumentFormatDetector.Detect(path).Format, service);
        if (document == null) return null;
        if (service.ImportWarnings.Count > 0) await ShowMessage(title, string.Join("\n", service.ImportWarnings));
        var name = Path.GetFileNameWithoutExtension(path);
        var parts = document.Layers.SelectMany(layer =>
            ObjectClipboard.Capture(document, layer.Shapes).Select(shape =>
            {
                shape.IsVisible &= layer.IsVisible;
                shape.IsLocked |= layer.IsLocked;
                return shape;
            })).ToArray();
        IShape[] shapes = parts.Length > 1 ? [new GroupShape(parts, name: name)] : parts;
        PersonalLibraryContent.Validate(shapes);
        return (shapes, name);
    }

    private async Task AddPersonalLibraryAsync(bool importGraphic = false)
    {
        if (_personalLibraryBusy || _viewModel == null) return;
        using var diagnostics = PersonalLibraryDiagnostics.Begin("add-ui", _selectionService.GetSelectedShapes().Count);
        using var timing = InteractionPerformance.Measure("Library.Command");
        _personalLibraryBusy = true; RefreshPersonalLibraryCommands();
        LibraryPanel.SetSaving(true);
        try
        {
            IShape[] shapes;
            string name;
            if (importGraphic)
            {
                if (await PickLibraryGraphicAsync() is not { } graphic) return;
                (shapes, name) = graphic;
            }
            else
            {
                shapes = PersonalLibraryContent.Capture(_viewModel.Document, _selectionService.GetSelectedShapes());
                name = shapes.Length == 1 ? shapes[0].Name : "Création";
            }
            PreparePersonalLibraryText(shapes);
            var listingRevision = LibraryPanel.ListingRevision;
            PersonalLibraryListing listing;
            using (InteractionPerformance.Measure("Library.IndexAwait")) listing = await PersonalLibrary.ListAsync(_personalLibraryLifetime.Token);
            if (_personalLibraryLifetime.IsCancellationRequested) return;
            PersonalLibraryEdit? edit;
            using (InteractionPerformance.Measure("Library.MetadataDialog"))
                edit = await PersonalLibraryEntryDialog.Edit(this, name, "", "", listing.Categories);
            if (edit == null) return;
            PersonalLibraryEntry entry;
            using (InteractionPerformance.Measure("Library.SaveAwait"))
                entry = await PersonalLibrary.AddAsync(shapes, edit.Name, edit.Category, edit.Description, _personalLibraryLifetime.Token, edit.Tags, edit.Favorite);
            if (_personalLibraryLifetime.IsCancellationRequested) return;
            using (InteractionPerformance.Measure("Library.ShowPanel"))
                if (!DockShell.IsPanelPresented("library")) DockShell.ShowPanel("library");
            using (InteractionPerformance.Measure("Library.Publish")) LibraryPanel.PublishAdded(entry, listing, listingRevision);
            if (listing.Entries.Any(existing => existing.Id == entry.Id))
                await ShowMessage(WindowUx.Text("Dock.Library"), WindowUx.Text("Library.Duplicate") + " " + entry.Name);
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (importGraphic && e is not OutOfMemoryException)
        { if (!_personalLibraryLifetime.IsCancellationRequested) await ShowMessage(WindowUx.Text("Library.ImportGraphic"), ImportDiagnostics.Read(e).Message ?? e.Message); }
        catch (Exception e) when (PersonalLibraryStore.Recoverable(e))
        { if (!_personalLibraryLifetime.IsCancellationRequested) await ShowMessage(WindowUx.Text("Dock.Library"), e.Message); }
        finally
        {
            LibraryPanel.SetSaving(false); _personalLibraryBusy = false; RefreshPersonalLibraryCommands();
            PersonalLibraryDiagnostics.ObserveUiCompletion(this);
        }
    }
    private async Task InsertPersonalLibraryAsync(Guid id)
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
            if (!ReferenceEquals(_viewModel.Document, document) || !ReferenceEquals(layer, document.ActiveLayer))
                throw new IOException("Le document ou le calque actif a changé. Relancez l’insertion dans la destination souhaitée.");
            var page = document.PageBounds;
            var placement = PersonalLibraryContent.PreparePlacement(content, PreparePersonalLibraryText);
            CommitLibraryPlacement(document, placement, placement.TranslationTo(new Core.Point(page.CenterX, page.CenterY)));
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (PersonalLibraryStore.Recoverable(e))
        { if (!_personalLibraryLifetime.IsCancellationRequested) LibraryPanel.ShowError(e.Message); }
        finally { _personalLibraryBusy = false; RefreshPersonalLibraryCommands(); }
    }

    private void CommitLibraryPlacement(IDocument document, PersonalLibraryContent.Placement placement, DocumentAffine translation)
    {
        SelectCreationTool();
        placement.Insert(document, translation, _selectionService.GetSelectedShapes(), SelectHistoryShapes);
        InteractionPerformance.Mark("Library.InsertAndHistory.End");
        RefreshAfterHistory();
        InteractionPerformance.Mark("T10.LibraryInsertRefresh.End");
        PersonalLibraryDiagnostics.ObserveUiCompletion(this);
    }
}
