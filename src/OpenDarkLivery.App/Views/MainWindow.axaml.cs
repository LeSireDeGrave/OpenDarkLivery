// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using OpenDarkLivery.Core.Persistence;
using System.Threading.Tasks;
using OpenDarkLivery.App.Controls;
using OpenDarkLivery.Core;

namespace OpenDarkLivery.App.Views;

public partial class MainWindow : Window
{
    public LiveryCanvas Canvas => this.FindControl<LiveryCanvas>("Editor")!;
    public LiveryDocument Document => Canvas.Document;
    public ProjectWorkspace Workspace { get; }
    public Task LastProjectOperation { get; private set; } = Task.CompletedTask;
    private bool _allowClose;
    private bool _imageImportBusy;
    private string? _imageImportError;
    private bool IsBusy => Workspace.IsBusy || _imageImportBusy;
    private TextBox ContentInput => this.FindControl<TextBox>("TextContentInput")!;
    public MainWindow() : this(null) { }
    public MainWindow(IProjectDialogs? dialogs)
    {
        InitializeComponent();
        Workspace = new ProjectWorkspace(Document, new ProjectFileStore(new ProjectArchive(bytes => ImageImport.Inspect(bytes).Asset)),
            dialogs ?? new NativeProjectDialogs(this));
        BindProject("NewButton", Workspace.NewAsync);
        BindProject("OpenButton", Workspace.OpenAsync);
        BindProject("SaveButton", () => Workspace.SaveAsync());
        BindProject("SaveAsButton", () => Workspace.SaveAsync(true));
        Bind("RectangleButton", () => Document.Add(ItemKind.Rectangle));
        Bind("EllipseButton", () => Document.Add(ItemKind.Ellipse));
        Bind("TextButton", () => Document.Add(ItemKind.Text, ContentInput.Text ?? "", width: 220, height: 70));
        Bind("UndoButton", Undo); Bind("RedoButton", Redo);
        Bind("RotateButton", () => Document.TransformAroundSelection(15, 1));
        Bind("ShrinkButton", () => Document.TransformAroundSelection(0, 1 / 1.1));
        Bind("GrowButton", () => Document.TransformAroundSelection(0, 1.1));
        Bind("DeleteButton", () => Document.DeleteSelection()); Bind("FitButton", Canvas.FitPage);
        Bind("ApplyTextButton", () => Document.SetText(ContentInput.Text ?? ""));
        this.FindControl<Button>("ImageButton")!.Click += async (_, _) => await ImportImage();
        Workspace.Changed += OnWorkspaceChanged;
        AddHandler(KeyDownEvent, OnEditorKey, RoutingStrategies.Bubble);
        Closing += (_, e) =>
        {
            if (_allowClose) return;
            e.Cancel = true;
            if (!IsBusy) LastProjectOperation = CloseConfirmedAsync();
        };
        Closed += (_, _) => { Workspace.Changed -= OnWorkspaceChanged; Canvas.Dispose(); };
        Refresh();
    }
    private void BindProject(string name, Func<Task<bool>> action) => this.FindControl<Button>(name)!.Click += (_, _) =>
    { if (IsBusy) return; _imageImportError = null; Canvas.CancelGesture(); LastProjectOperation = action(); };
    private void OnWorkspaceChanged(object? sender, EventArgs e)
    {
        if (!ReferenceEquals(Canvas.Document, Workspace.Document)) Canvas.ReplaceDocument(Workspace.Document);
        Refresh();
    }
    private async Task CloseConfirmedAsync()
    {
        await Task.Yield(); // Let the initial native Closing event return before a second Close.
        if (await Workspace.ConfirmCloseAsync()) { _allowClose = true; Close(); }
    }
    private void Bind(string name, Action action) => this.FindControl<Button>(name)!.Click += (_, _) =>
    {
        if (IsBusy) return;
        _imageImportError = null;
        Canvas.CancelGesture();
        try { action(); } catch (ArgumentException ex) { this.FindControl<TextBlock>("Status")!.Text = ex.Message; }
    };
    private void Undo() { if (Document.History.CanUndo) Document.History.Undo(); }
    private void Redo() { if (Document.History.CanRedo) Document.History.Redo(); }
    private void Refresh()
    {
        this.FindControl<WrapPanel>("CommandBar")!.IsEnabled = !IsBusy;
        Canvas.IsEnabled = !IsBusy;
        ContentInput.IsEnabled = !IsBusy;
        Title = Workspace.DisplayName + (Workspace.IsModified ? " *" : "") + " — OpenDarkLivery";
        this.FindControl<TextBlock>("ProjectLocation")!.Text = (Workspace.FilePath ?? "Emplacement : non enregistré") +
            (Workspace.IsModified ? " · Modifié" : Workspace.FilePath == null ? " · Nouveau projet non enregistré" : " · Enregistré");
        ToolTip.SetTip(this.FindControl<TextBlock>("ProjectLocation")!, Workspace.FilePath);
        this.FindControl<Button>("UndoButton")!.IsEnabled = Document.History.CanUndo;
        this.FindControl<Button>("RedoButton")!.IsEnabled = Document.History.CanRedo;
        foreach (var name in new[] { "RotateButton", "ShrinkButton", "GrowButton", "DeleteButton" })
            this.FindControl<Button>(name)!.IsEnabled = Document.Selection.Count > 0;
        this.FindControl<Button>("ApplyTextButton")!.IsEnabled = !IsBusy && Document.Items.Any(i => Document.Selection.Contains(i.Id) && i.Kind == ItemKind.Text);
        this.FindControl<TextBlock>("Status")!.Text = (_imageImportBusy ? "Import de l'image…" : _imageImportError ?? Workspace.Message) + $" · {Document.Items.Count} objet(s) · {Document.Selection.Count} sélectionné(s) · {Document.History.UndoCount} action(s) · Page {Document.PageWidth} × {Document.PageHeight} mm";
    }
    private void OnEditorKey(object? sender, KeyEventArgs e)
    {
        if (IsBusy) { e.Handled = true; return; }
        var modifier = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        if ((e.KeyModifiers & modifier) != 0 && e.Key is Key.S or Key.O or Key.N)
        {
            _imageImportError = null; Canvas.CancelGesture();
            LastProjectOperation = e.Key == Key.S ? Workspace.SaveAsync(e.KeyModifiers.HasFlag(KeyModifiers.Shift)) :
                e.Key == Key.O ? Workspace.OpenAsync() : Workspace.NewAsync();
            e.Handled = true; return;
        }
        if (e.Source is TextBox) return;
        if (e.Key == Key.Escape) { Canvas.CancelGesture(); e.Handled = true; return; }
        if ((e.KeyModifiers & modifier) != 0)
        {
            if (e.Key == Key.Z) { Canvas.CancelGesture(); if (e.KeyModifiers.HasFlag(KeyModifiers.Shift)) Redo(); else Undo(); e.Handled = true; }
            if (e.Key == Key.Y) { Canvas.CancelGesture(); Redo(); e.Handled = true; }
            if (e.Key == Key.A) { Document.Select(Document.Items.Select(i => i.Id)); e.Handled = true; }
            return;
        }
        if (e.Key == Key.Delete || e.Key == Key.Back) { Canvas.CancelGesture(); Document.DeleteSelection(); e.Handled = true; }
        var step = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 10 : 1;
        var delta = e.Key switch { Key.Left => (-step, 0), Key.Right => (step, 0), Key.Up => (0, -step), Key.Down => (0, step), _ => (0, 0) };
        if (delta != (0, 0)) { Canvas.CancelGesture(); Document.TransformSelection(DocumentAffine.Translation(delta.Item1, delta.Item2)); e.Handled = true; }
    }
    private async System.Threading.Tasks.Task ImportImage()
    {
        if (IsBusy) return;
        _imageImportError = null;
        var document = Document;
        Canvas.CancelGesture();
        _imageImportBusy = true; Refresh();
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Importer une image", AllowMultiple = false,
                FileTypeFilter = new[] { new FilePickerFileType("Images PNG / JPEG") { Patterns = new[] { "*.png", "*.jpg", "*.jpeg" } } }
            });
            if (files.Count == 0) return;
            using var file = files[0];
            await using var stream = await file.OpenReadAsync();
            using var bytes = new MemoryStream();
            var buffer = new byte[81920]; int count;
            while ((count = await stream.ReadAsync(buffer)) > 0)
            {
                if (bytes.Length + count > ImageImport.MaxEncodedBytes) throw new ArgumentException("Image limitée à 16 Mio.");
                bytes.Write(buffer, 0, count);
            }
            var encoded = bytes.ToArray();
            var image = await Task.Run(() => ImageImport.Inspect(encoded));
            if (!ReferenceEquals(document, Document)) throw new IOException("Le document a changé pendant l'import ; aucun objet ajouté.");
            document.Add(ItemKind.Image, image: image.Asset, width: 160, height: 160.0 * image.Height / image.Width);
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or NotSupportedException or UnauthorizedAccessException)
        { _imageImportError = "Import impossible : " + ex.Message; }
        finally { _imageImportBusy = false; Refresh(); }
    }
}
