// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Avalonia.Threading;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate.Views;

/// <summary>Shared Open/Import selection UI. The owner retains all document and format workflows.</summary>
public sealed class ImportBrowserWindow : Window
{
    private readonly SemaphoreSlim _directoryWorker = new(1), _selectionWorker = new(1);
    private CancellationTokenSource? _navigation, _selection;
    private bool _closed, _updatingList, _truncated, _reading;
    private FileBrowserEntry[] _entries = Array.Empty<FileBrowserEntry>();
    private readonly Stack<string> _back = new();
    private readonly TextBox _path = new() { Name = "ImportDirectory", PlaceholderText = "Chemin du dossier", MinHeight = 36 };
    private readonly TextBox _search = new() { Name = "ImportSearch", PlaceholderText = "Rechercher dans ce dossier", MinHeight = 36 };
    private readonly TextBlock _status = new() { Name = "ImportStatus", TextWrapping = TextWrapping.Wrap, Opacity = .8 };
    private readonly TextBlock _name = new() { Name = "ImportFileName", TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Button _parent = new() { Name = "ImportParent", Content = "↑", IsEnabled = false, MinWidth = 40 };
    private readonly Button _backButton = new() { Name = "ImportBack", Content = "←", IsEnabled = false, MinWidth = 40 };
    private readonly Button _confirm = new() { Name = "ImportConfirm", IsEnabled = false, MinWidth = 110, IsDefault = true };
    private readonly ComboBox _filter = new() { Name = "ImportFilter", MinWidth = 230 };
    private readonly ComboBox _sort = new() { Name = "ImportSort", ItemsSource = new[] { "Nom", "Date — plus récents", "Type" }, SelectedIndex = 0, MinWidth = 150 };
    private readonly CheckBox _hidden = new() { Name = "ImportShowHidden", Content = "Afficher les fichiers cachés", IsChecked = false };
    private readonly StackPanel _breadcrumbs = new() { Name = "ImportBreadcrumbs", Orientation = Orientation.Horizontal, Spacing = 2 };
    private readonly Grid _pathRow;
    internal ListBox Files { get; } = new() { Name = "ImportFiles", SelectionMode = SelectionMode.Single };
    internal FilePreviewControl Preview { get; }
    internal Task NavigationPending { get; private set; } = Task.CompletedTask;
    internal Task SelectionPending { get; private set; } = Task.CompletedTask;
    internal string CurrentDirectory { get; private set; } = "";
    internal FileBrowserPurpose Purpose { get; }
    internal IReadOnlyList<FileBrowserFilter> Formats { get; }

    public ImportBrowserWindow(string? initialDirectory = null, PreviewService? previews = null,
        FileBrowserPurpose purpose = FileBrowserPurpose.Import)
    {
        Purpose = purpose; Formats = FileBrowserListing.Filters(purpose);
        Title = purpose == FileBrowserPurpose.Open ? "Ouvrir" : "Importer";
        _confirm.Content = Title;
        Width = 1180; Height = 720; MinWidth = 960; MinHeight = 540;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        previews ??= FilePreviewControl.SharedService;
        Preview = new FilePreviewControl(previews) { Name = "ImportSelectedPreview", AutoSize = true,
            PreviewWidth = 640, PreviewHeight = 480, Priority = PreviewPriority.Selected };
        _filter.ItemsSource = Formats; _filter.SelectedIndex = 0;
        Files.ItemsPanel = new FuncTemplate<Panel?>(() => new VirtualizingStackPanel());
        Files.ItemTemplate = new FuncDataTemplate<FileBrowserEntry>((entry, _) =>
        {
            if (entry == null) return null;
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("44,*,80,70,112"),
                ColumnSpacing = 8, Height = 52, Margin = new Thickness(4, 0) };
            var thumbnail = entry.IsDirectory ? null : new FilePreviewControl(previews) { SourcePath = entry.Path,
                PreviewWidth = 40, PreviewHeight = 40, AutoSize = true, ShowStatus = false, Margin = new Thickness(2) };
            row.Children.Add(thumbnail == null
                ? new TextBlock { Text = "▸", FontSize = 24, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center }
                : thumbnail);
            TextBlock Label(string value, int column, double opacity = 1)
            {
                var label = new TextBlock { Text = value, VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis, FontSize = column == 1 ? 14 : 12, Opacity = opacity };
                ToolTip.SetTip(label, value); Grid.SetColumn(label, column); row.Children.Add(label);
                return label;
            }
            var name = Label(entry.Name, 1); Label(entry.Type, 2, .8); Label(entry.Size, 3, .8); Label(entry.Date, 4, .8);
            if (thumbnail != null && Path.GetExtension(entry.Path).Equals(".ai", StringComparison.OrdinalIgnoreCase))
            {
                const string message = "AI ancien (PostScript) — non pris en charge";
                var status = new TextBlock { Name = "ImportAiStatus", Text = message, FontSize = 11, Opacity = .75,
                    IsVisible = false, TextTrimming = TextTrimming.CharacterEllipsis };
                ToolTip.SetTip(status, message);
                row.Children.Remove(name);
                var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { name, status } };
                Grid.SetColumn(names, 1); row.Children.Add(names);
                // The thumbnail already obtained this result; do not probe/import again for the label.
                thumbnail.PreviewResultChanged += result => status.IsVisible = result is
                    { Format: DocumentFormat.AiProbable, Status: PreviewStatus.Unavailable,
                        Diagnostic: { Kind: ImportDiagnosticKind.Unsupported } };
            }
            return row;
        }, supportsRecycling: false);
        var editPath = new Button { Name = "ImportEditPath", MinHeight = 36 };
        editPath.Bind(Button.ContentProperty, new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("FileBrowser.GoToFolder"));
        var go = new Button { Name = "ImportGo", Content = "Aller", MinWidth = 72 };
        var clear = new Button { Name = "ImportClearSearch", Content = "Effacer", MinHeight = 36 };
        var cancel = new Button { Name = "ImportCancel", Content = "Annuler", MinWidth = 100, IsCancel = true };
        AutomationProperties.SetName(_search, "Rechercher dans le dossier courant");
        AutomationProperties.SetName(_path, "Chemin du dossier");
        AutomationProperties.SetName(_parent, "Dossier parent");
        AutomationProperties.SetName(_backButton, "Retour au dossier précédent");
        ToolTip.SetTip(_parent, "Dossier parent"); ToolTip.SetTip(_backButton, "Retour");
        _pathRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8, IsVisible = false };
        _pathRow.Children.Add(_path); Grid.SetColumn(go, 1); _pathRow.Children.Add(go);
        var navigation = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto,280,Auto"), ColumnSpacing = 6 };
        navigation.Children.Add(_backButton); Grid.SetColumn(_parent, 1); navigation.Children.Add(_parent);
        var crumbs = new ScrollViewer { Content = _breadcrumbs, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, MaxHeight = 52 };
        Grid.SetColumn(crumbs, 2); navigation.Children.Add(crumbs);
        Grid.SetColumn(editPath, 3); navigation.Children.Add(editPath);
        Grid.SetColumn(_search, 4); navigation.Children.Add(_search); Grid.SetColumn(clear, 5); navigation.Children.Add(clear);

        var shortcuts = new StackPanel { Name = "ImportQuickAccess", Spacing = 6 };
        shortcuts.Children.Add(new TextBlock { Text = "Accès rapide", FontWeight = FontWeight.SemiBold, Margin = new Thickness(4, 0, 0, 12) });
        foreach (var location in FileBrowserListing.QuickAccess())
        {
            var button = new Button { Content = location.Name, Tag = location.Path, HorizontalAlignment = HorizontalAlignment.Stretch,
                MinHeight = 40, Name = "ImportQuick" + shortcuts.Children.Count };
            button.Click += (_, _) => Navigate(location.Path); ToolTip.SetTip(button, location.Path);
            shortcuts.Children.Add(button);
        }
        var headings = new Grid { ColumnDefinitions = new ColumnDefinitions("44,*,80,70,112"), ColumnSpacing = 8, Margin = new Thickness(8, 0) };
        foreach (var (label, column) in new[] { ("Nom", 1), ("Type", 2), ("Taille", 3), ("Modifié le", 4) })
        {
            var heading = new TextBlock { Text = label, FontSize = 12, FontWeight = FontWeight.SemiBold };
            Grid.SetColumn(heading, column); headings.Children.Add(heading);
        }
        var listHeader = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
        listHeader.Children.Add(new TextBlock { Text = "Fichiers et dossiers", FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(_sort, 1); listHeader.Children.Add(_sort); AutomationProperties.SetName(_sort, "Trier les fichiers");
        var listPane = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*"), RowSpacing = 10 };
        listPane.Children.Add(listHeader); Grid.SetRow(headings, 1); listPane.Children.Add(headings);
        Grid.SetRow(Files, 2); listPane.Children.Add(Files);
        var previewPane = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 12 };
        previewPane.Children.Add(new TextBlock { Text = "Aperçu", FontWeight = FontWeight.SemiBold });
        Grid.SetRow(Preview, 1); previewPane.Children.Add(Preview);
        var columns = new Grid { ColumnDefinitions = new ColumnDefinitions("170,*,280"), ColumnSpacing = 16 };
        columns.Children.Add(shortcuts); Grid.SetColumn(listPane, 1); columns.Children.Add(listPane);
        Grid.SetColumn(previewPane, 2); columns.Children.Add(previewPane);
        var options = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12 };
        options.Children.Add(_status); Grid.SetColumn(_hidden, 1); options.Children.Add(_hidden);
        var footer = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto,Auto"), ColumnSpacing = 10 };
        footer.Children.Add(new TextBlock { Text = "Type :", VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(_filter, 1); footer.Children.Add(_filter); Grid.SetColumn(_name, 2); footer.Children.Add(_name);
        Grid.SetColumn(cancel, 3); footer.Children.Add(cancel); Grid.SetColumn(_confirm, 4); footer.Children.Add(_confirm);
        var layout = new Grid { Margin = new Thickness(20), RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto,Auto"), RowSpacing = 16 };
        layout.Children.Add(navigation); Grid.SetRow(_pathRow, 1); layout.Children.Add(_pathRow);
        Grid.SetRow(columns, 2); layout.Children.Add(columns); Grid.SetRow(options, 3); layout.Children.Add(options);
        Grid.SetRow(footer, 4); layout.Children.Add(footer); Content = layout;
        editPath.Click += (_, _) => EditPath();
        go.Click += (_, _) => Navigate(_path.Text ?? "");
        _parent.Click += (_, _) => NavigateParent(); _backButton.Click += (_, _) => Back();
        _filter.SelectionChanged += (_, _) => ApplyView(); _sort.SelectionChanged += (_, _) => ApplyView();
        _search.TextChanged += (_, _) => ApplyView(); clear.Click += (_, _) => { _search.Text = ""; _search.Focus(); };
        _hidden.IsCheckedChanged += (_, _) => ApplyView();
        Files.SelectionChanged += (_, _) => { if (!_updatingList) SelectFile(); };
        Files.DoubleTapped += async (_, e) => { if (IsRowTap(e.Source)) await ActivateSelection(); };
        _confirm.Click += (_, _) => Confirm(); cancel.Click += (_, _) => Close();
        AddHandler(KeyDownEvent, async (_, e) =>
        {
            if (e.Key == Key.Escape) { Close(); e.Handled = true; }
            else if (e.Key == Key.L && (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0)
            { EditPath(toggle: false); e.Handled = true; }
            else if (e.Key == Key.Left && e.KeyModifiers.HasFlag(KeyModifiers.Alt)) { Back(); e.Handled = true; }
            else if (e.Key == Key.Up && e.KeyModifiers.HasFlag(KeyModifiers.Alt)) { NavigateParent(); e.Handled = true; }
            else if (e.Key == Key.A && (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0 && Files.IsKeyboardFocusWithin)
            { e.Handled = true; } // This context selects one file; search retains normal text selection.
            else if (e.Key == Key.Enter)
            {
                if (_path.IsKeyboardFocusWithin) { Navigate(_path.Text ?? ""); e.Handled = true; }
                else if (Files.IsKeyboardFocusWithin || _search.IsKeyboardFocusWithin)
                { e.Handled = true; await ActivateSelection(); }
            }
        }, RoutingStrategies.Tunnel);
        Opened += (_, _) => { Navigate(initialDirectory ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)); _search.Focus(); };
        Closed += (_, _) =>
        {
            _closed = true; _navigation?.Cancel(); _selection?.Cancel();
            Files.ItemsSource = null; Preview.SourcePath = null;
            _navigation?.Dispose(); _selection?.Dispose();
        };
    }

    private void EditPath(bool toggle = true) { _pathRow.IsVisible = !toggle || !_pathRow.IsVisible; if (_pathRow.IsVisible) { _path.Focus(); _path.SelectAll(); } }
    private void NavigateParent() { if (CurrentDirectory.Length > 0 && Directory.GetParent(CurrentDirectory) is { } parent) Navigate(parent.FullName); }
    private void Back() { if (_back.TryPop(out var path)) Navigate(path, remember: false); _backButton.IsEnabled = _back.Count > 0; }
    private void Confirm() { if (!_closed && _confirm.IsEnabled && Files.SelectedItem is FileBrowserEntry { IsDirectory: false } file) Close(file.Path); }
    private async Task ActivateSelection()
    {
        if (Files.SelectedItem is not FileBrowserEntry entry) return;
        if (entry.IsDirectory) { Navigate(entry.Path); return; }
        await SelectionPending; if (ReferenceEquals(entry, Files.SelectedItem)) Confirm();
    }
    private static bool IsRowTap(object? source) => source is Visual visual &&
        (visual is ListBoxItem || visual.FindAncestorOfType<ListBoxItem>() != null);

    internal void Navigate(string path) => Navigate(path, remember: true);
    private void Navigate(string path, bool remember)
    {
        if (_closed) return;
        _navigation?.Cancel(); _navigation?.Dispose(); _navigation = new();
        _reading = true; _path.Text = path; _entries = Array.Empty<FileBrowserEntry>(); _search.Text = ""; ApplyView();
        _parent.IsEnabled = false; _status.Text = "Lecture du dossier…";
        NavigationPending = LoadDirectory(path, remember, _navigation.Token);
    }
    private async Task LoadDirectory(string path, bool remember, CancellationToken token)
    {
        try
        {
            await _directoryWorker.WaitAsync(token);
            (string Path, FileBrowserEntry[] Entries, bool Truncated) listing;
            try { listing = await Task.Run(() => FileBrowserListing.Read(path, token), token); }
            finally { _directoryWorker.Release(); }
            if (token.IsCancellationRequested || _closed) return;
            if (remember && CurrentDirectory.Length > 0 && CurrentDirectory != listing.Path) _back.Push(CurrentDirectory);
            CurrentDirectory = listing.Path; _entries = listing.Entries; _truncated = listing.Truncated; _reading = false;
            if (_path.Text == path) _path.Text = listing.Path;
            _parent.IsEnabled = Directory.GetParent(CurrentDirectory) != null; _backButton.IsEnabled = _back.Count > 0;
            _breadcrumbs.Children.Clear();
            foreach (var location in FileBrowserListing.Breadcrumbs(CurrentDirectory))
            {
                var button = new Button { Content = location.Name, Tag = location.Path, MinHeight = 36 };
                button.Click += (_, _) => Navigate(location.Path); ToolTip.SetTip(button, location.Path); _breadcrumbs.Children.Add(button);
            }
            ApplyView();
            Dispatcher.UIThread.Post(() =>
            {
                if (_closed || token.IsCancellationRequested) return;
                _breadcrumbs.UpdateLayout();
                _breadcrumbs.Children.LastOrDefault()?.BringIntoView();
            }, DispatcherPriority.Loaded);
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { if (!token.IsCancellationRequested && !_closed) { _reading = false; _status.Text = "Impossible de lire ce dossier. Vérifiez le chemin et les autorisations."; } }
    }
    private void ApplyView()
    {
        if (_closed || _filter.SelectedItem is not FileBrowserFilter filter) return;
        var selected = Files.SelectedItem;
        var entries = FileBrowserListing.Visible(_entries, filter, _search.Text, _hidden.IsChecked == true, _sort.SelectedIndex);
        _updatingList = true;
        try { Files.ItemsSource = entries; Files.SelectedItem = selected is FileBrowserEntry entry && entries.Contains(entry) ? entry : null; }
        finally { _updatingList = false; }
        SelectFile();
        _status.Text = _reading ? "Lecture du dossier…" : _truncated ? "Dossier très volumineux : choisissez un sous-dossier."
            : entries.Length == 0 ? "Aucun résultat." : $"{entries.Count(e => e.IsDirectory)} dossier(s) · {entries.Count(e => !e.IsDirectory)} fichier(s)";
    }
    private void SelectFile()
    {
        if (_closed) return;
        _selection?.Cancel(); _selection?.Dispose(); _selection = new(); _confirm.IsEnabled = false;
        var file = Files.SelectedItem as FileBrowserEntry;
        if (file?.IsDirectory == true) file = null;
        var lightBurn = file != null && Path.GetExtension(file.Path).ToLowerInvariant() is ".lbrn" or ".lbrn2";
        _confirm.Content = Purpose == FileBrowserPurpose.Import && lightBurn ? "Importer un dessin LightBurn" : Title;
        _name.Text = file?.Name ?? ""; Preview.SourcePath = file?.Path;
        SelectionPending = file == null ? Task.CompletedTask : CheckSelection(file, _selection.Token);
    }
    private async Task CheckSelection(FileBrowserEntry file, CancellationToken token)
    {
        try
        {
            await _selectionWorker.WaitAsync(token);
            bool supported;
            try
            {
                supported = await Task.Run(() =>
                {
                    token.ThrowIfCancellationRequested();
                    if (!File.Exists(file.Path)) return false;
                    // Corrupt known extensions still reach the existing format router and its diagnostics.
                    if (Formats[0].Extensions.Contains(Path.GetExtension(file.Path), StringComparer.OrdinalIgnoreCase)) return true;
                    var detected = DocumentFormatDetector.Detect(file.Path);
                    // Open preserves the router's diagnostics for recognized, unsupported formats.
                    if (Purpose == FileBrowserPurpose.Open) return detected.Format != DocumentFormat.Unknown;
                    return !detected.IsInvalid && detected.Format != DocumentFormat.Odg && ImportExportService.CanOpen(detected.Format);
                }, token);
            }
            finally { _selectionWorker.Release(); }
            if (!token.IsCancellationRequested && !_closed) _confirm.IsEnabled = supported;
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        { if (!token.IsCancellationRequested && !_closed) _status.Text = "Impossible de lire ce fichier."; }
    }
}
