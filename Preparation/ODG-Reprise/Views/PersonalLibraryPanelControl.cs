// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate.Views;

/// <summary>Virtualized rows of small cached thumbnails; no documentary geometry is loaded by the grid.</summary>
public sealed class PersonalLibraryPanelControl : UserControl
{
    private readonly TextBox _search = new() { Name = "LibrarySearch" };
    private readonly ComboBox _category = new() { Name = "LibraryCategory", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ListBox _items = new() { Name = "LibraryItems" };
    private readonly CheckBox _favorites = new() { Name = "LibraryFavorites" };
    private readonly TextBlock _status = new() { Name = "LibraryStatus", TextWrapping = TextWrapping.NoWrap, MaxLines = 1, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _errors = new() { TextWrapping = TextWrapping.Wrap };
    private readonly ToggleButton _details = new() { Name = "LibraryDetails", IsVisible = false };
    private readonly ProgressBar _progress = new() { IsIndeterminate = true, IsVisible = false, Height = 3 };
    private readonly HashSet<Tile> _tiles = new();
    private readonly List<Control> _mutations = new();
    private readonly Button _addSelection;
    private Func<PersonalLibraryStore>? _store;
    private Func<bool>? _canInsert;
    private PersonalLibraryListing _listing = new([], [], []);
    private CancellationTokenSource? _load;
    private int _generation, _columns = 2;
    private bool _busy, _settingCategories, _reloadAfterWork, _compactTiles, _saving;
    private string? _saveStatus;
    internal int ListingRevision { get; private set; }
    internal PersonalLibraryEntry? Selected { get; private set; }
    internal Task Completion { get; private set; } = Task.CompletedTask;
    internal event Action<Guid>? InsertRequested;
    internal event Action<Guid, PointerEventArgs>? DragStarted;
    internal event Action<PointerEventArgs>? DragMoved;
    internal event Action<PointerEventArgs>? DragReleased;
    internal event Action? DragCancelled;
    internal Func<Task>? ImportGraphic { get; set; }
    internal Action<string>? OpenFamily { get; set; }
    public PersonalLibraryPanelControl()
    {
        var grid = new Grid { RowDefinitions = new("Auto,Auto,*,Auto,Auto"), Margin = new Thickness(8), RowSpacing = 6 };
        var header = new DockPanel { LastChildFill = true };
        var commands = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Margin = new Thickness(0, 0, 4, 0) };
        DockPanel.SetDock(commands, Dock.Left); header.Children.Add(commands);
        _addSelection = OpenDarkIcons.Button("plus", WindowUx.Text("Library.Add")); _addSelection.Name = "LibraryAdd"; _addSelection.Classes.Add("od-small"); commands.Children.Add(_addSelection);
        var refresh = OpenDarkIcons.Button("refresh", WindowUx.Text("Library.Refresh")); refresh.Name = "LibraryRefresh"; refresh.Classes.Add("od-small");
        refresh.Click += (_, _) => Start(ReloadAsync); commands.Children.Add(refresh);
        foreach (var (button, key) in new[] { (_addSelection, "Library.Add"), (refresh, "Library.Refresh") })
        {
            button.Bind(ToolTip.TipProperty, new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension(key));
            button.Bind(Avalonia.Automation.AutomationProperties.NameProperty, new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension(key));
        }
        var more = new MenuItem { Header = new OpenDarkIcon { Key = "more", Width = 16, Height = 16 } }; // Actions stay reachable when the panel is narrow.
        var menu = new Menu(); menu.Items.Add(more); commands.Children.Add(menu);
        void MenuAction(string key, Func<Task> action)
        { var item = new MenuItem(); item.Bind(MenuItem.HeaderProperty, new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("Library." + key)); item.Click += (_, _) => Start(action); more.Items.Add(item); }
        MenuAction("ImportGraphic", () => ImportGraphic?.Invoke() ?? Task.CompletedTask);
        foreach(var (id,title) in new[]{("colors","Palettes et dégradés"),("patterns","Motifs"),
            ("tools","Pinceaux, styles et effets"),("finishes","Matériaux et finitions")})
        {
            var item=new MenuItem{Header=title};
            item.Click+=(_,_)=>OpenFamily?.Invoke(id);
            more.Items.Add(item);
        }
        MenuAction("NewCategory", AddCategoryAsync);
        MenuAction("Backup", () => ArchiveAsync(false));
        MenuAction("ExportCategory", ExportCategoryAsync);
        MenuAction("Restore", () => ArchiveAsync(true));
        grid.Children.Add(header);
        _search.PlaceholderText = WindowUx.Text("Library.Search"); header.Children.Add(_search);
        var clearSearch = LibraryFilterActions.AttachClear(_search, "LibraryClearSearch", WindowUx.Text("Library.ClearSearch"));
        var clearLabel = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("Library.ClearSearch");
        clearSearch.Bind(ToolTip.TipProperty, clearLabel);
        clearSearch.Bind(Avalonia.Automation.AutomationProperties.NameProperty,
            new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("Library.ClearSearch"));
        var filters = new DockPanel();
        var reset = LibraryFilterActions.Reset("LibraryResetFilters", () =>
        {
            _search.Clear(); _category.SelectedIndex = 0; _favorites.IsChecked = false; Filter();
        });
        DockPanel.SetDock(reset, Dock.Right);
        filters.Children.Add(reset);
        _favorites.Content = WindowUx.Text("Library.Favorites");
        DockPanel.SetDock(_favorites, Dock.Right);
        filters.Children.Add(_favorites);
        filters.Children.Add(_category);
        Grid.SetRow(filters, 1); grid.Children.Add(filters);
        _items.ItemTemplate = new FuncDataTemplate<PersonalLibraryEntry[]>((entries, _) =>
        {
            if (entries == null) return null; // Avalonia clears recycled containers with null data.
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions(string.Join(',', Enumerable.Repeat("*", entries.Length))), ColumnSpacing = 4 };
            foreach (var (entry, index) in entries.Select((e, i) => (e, i)))
            { var tile = new Tile(this, entry); Grid.SetColumn(tile, index); row.Children.Add(tile); }
            return row;
        });
        ScrollViewer.SetHorizontalScrollBarVisibility(_items, ScrollBarVisibility.Disabled);
        var results = new Grid(); results.Children.Add(_items);
        var errors = new ScrollViewer { Name = "LibraryErrors", Content = _errors, IsVisible = false, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        results.Children.Add(errors);
        _details.Content = new OpenDarkIcon { Key = "warning", Width = 16, Height = 16 };
        _details.MinWidth = 0; _details.Padding = new Thickness(4);
        _details.Bind(WidthProperty, new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("OdButtonCompact"));
        _details.Bind(HeightProperty, new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("OdButtonCompact"));
        _details.Bind(ForegroundProperty, new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("WarningBrush"));
        _details.Bind(ToolTip.TipProperty, new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("Library.Unreadable"));
        _details.Bind(Avalonia.Automation.AutomationProperties.NameProperty, new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("Library.Details"));
        _details.IsCheckedChanged += (_, _) => { errors.IsVisible = _details.IsChecked == true; _items.IsVisible = !errors.IsVisible; };
        Grid.SetRow(results, 2); grid.Children.Add(results);
        var actions = new WrapPanel();
        var entryActions = new MenuItem { Header = new OpenDarkIcon { Key = "more", Width = 16, Height = 16 }, Name = "LibraryEntryActions" }; var entryMenu = new Menu(); entryMenu.Items.Add(entryActions);
        foreach (var (key, action) in new (string, Func<Task>)[]
        {
            ("Insert", () => { if (Selected is { } item && _canInsert?.Invoke() == true) InsertRequested?.Invoke(item.Id); return Task.CompletedTask; }),
            ("Edit", EditAsync), ("Properties", PropertiesAsync), ("RefreshThumbnail", RefreshThumbnailAsync), ("Delete", DeleteAsync)
        })
        {
            if (key == "Insert")
            {
                var button = WindowUx.Action("Library." + key, "Library" + key); button.Margin = new Thickness(0, 0, 4, 4);
                button.Tag = key; button.Click += (_, _) => Start(action); actions.Children.Add(button); _mutations.Add(button);
            }
            else
            {
                var item = new MenuItem { Name = "Library" + key, Tag = key };
                item.Bind(MenuItem.HeaderProperty, new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("Library." + key));
                item.Click += (_, _) => Start(action); entryActions.Items.Add(item); _mutations.Add(item);
            }
        }
        actions.Children.Add(entryMenu); actions.Children.Add(_details);
        ToolTip.SetTip(entryActions, WindowUx.Text("Library.Properties"));
        Grid.SetRow(actions, 3); grid.Children.Add(actions);
        var footer = new StackPanel { Spacing = 4 }; footer.Children.Add(_progress); footer.Children.Add(_status);
        _status.Bind(ToolTip.TipProperty, new Avalonia.Data.Binding(nameof(TextBlock.Text)) { Source = _status });
        Grid.SetRow(footer, 4); grid.Children.Add(footer); Content = grid;
        _search.TextChanged += (_, _) =>
        {
            reset.IsEnabled = !string.IsNullOrEmpty(_search.Text) || _category.SelectedIndex > 0 || _favorites.IsChecked == true;
            Filter();
        };
        _favorites.IsCheckedChanged += (_, _) => { reset.IsEnabled = !string.IsNullOrEmpty(_search.Text) || _category.SelectedIndex > 0 || _favorites.IsChecked == true; Filter(); };
        _category.SelectionChanged += (_, _) => { reset.IsEnabled = !string.IsNullOrEmpty(_search.Text) || _category.SelectedIndex > 0 || _favorites.IsChecked == true; if (!_settingCategories) Filter(); };
        reset.IsEnabled = false;
        SizeChanged += (_, _) => { var columns = Bounds.Width < 240 ? 1 : 2; var compact = Bounds.Height < 300; if (columns != _columns || compact != _compactTiles) { _columns = columns; _compactTiles = compact; Filter(); } };
        UpdateActions();
    }
    internal void Configure(Func<PersonalLibraryStore> store, Func<bool> canInsert) { _store = store; _canInsert = canInsert; }
    internal void Start(Func<Task> work)
    { if (!_busy) Completion = SafeAsync(work); }
    private async Task SafeAsync(Func<Task> work)
    {
        var previousStatus = _status.Text;
        _busy = true; _progress.IsVisible = true; _status.Text = WindowUx.Text("Library.Working"); UpdateActions();
        try { await work(); }
        catch (OperationCanceledException) { }
        catch (Exception e) when (PersonalLibraryStore.Recoverable(e)) { ShowError(e.Message); }
        finally
        {
            _busy = false; _progress.IsVisible = _saving;
            if (_status.Text == WindowUx.Text("Library.Working")) _status.Text = previousStatus;
            UpdateActions();
            if (_reloadAfterWork && TopLevel.GetTopLevel(this) != null) { _reloadAfterWork = false; Start(ReloadAsync); }
        }
    }
    internal async Task ReloadAsync()
    {
        if (_store == null) return;
        _load?.Cancel(); _load?.Dispose(); _load = new(); var generation = ++_generation;
        var listing = await _store().ListAsync(_load.Token);
        if (generation != _generation || _load.IsCancellationRequested) return;
        ApplyListing(listing);
    }
    private void ApplyListing(PersonalLibraryListing listing)
    {
        using var timing = OpenDarkLivery.Candidate.Core.InteractionPerformance.Measure("Library.Palette");
        ListingRevision++;
        _listing = listing; var selectedCategory = _category.SelectedIndex > 0 ? _category.SelectedItem as string : null;
        _settingCategories = true;
        try { _category.ItemsSource = new[] { WindowUx.Text("Library.AllCategories") }.Concat(listing.Categories).ToArray(); _category.SelectedItem = selectedCategory ?? WindowUx.Text("Library.AllCategories"); if (_category.SelectedIndex < 0) _category.SelectedIndex = 0; }
        finally { _settingCategories = false; }
        if (Selected is { } old) Selected = listing.Entries.FirstOrDefault(e => e.Id == old.Id);
        _errors.Text = string.Join("\n", listing.Errors); _details.IsVisible = listing.Errors.Length > 0; if (!_details.IsVisible) _details.IsChecked = false;
        Filter();
    }
    internal void SetSaving(bool saving)
    {
        if (saving) { _saveStatus = _status.Text; _status.Text = WindowUx.Text("Library.Working"); }
        else if (_status.Text == WindowUx.Text("Library.Working")) _status.Text = _saveStatus;
        _saving = saving; _progress.IsVisible = saving || _busy;
    }
    internal void PublishAdded(PersonalLibraryEntry entry, PersonalLibraryListing seed, int seedRevision)
    {
        // Invalidate any attach/dock reload which started before publication.
        // Keep newer palette edits if the user acted while the metadata dialog was open.
        _load?.Cancel(); ++_generation; _reloadAfterWork = false;
        var basis = ListingRevision == seedRevision ? seed : _listing;
        ApplyListing(new(basis.Entries.Where(e => e.Id != entry.Id).Append(entry)
            .OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToArray(),
            basis.Categories.Concat(PersonalLibraryStore.CategoryPaths(entry.Category)).Where(c => c.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase).Order().ToArray(), basis.Errors));
        Reveal(entry.Id);
    }
    internal void Select(Guid id)
    {
        Selected = _listing.Entries.FirstOrDefault(e => e.Id == id);
        foreach (var tile in _tiles) tile.IsChecked = tile.Entry.Id == Selected?.Id;
        UpdateStatus(_items.Items.Cast<PersonalLibraryEntry[]>().Sum(row => row.Length)); UpdateActions();
    }
    private void Filter()
    {
        _status.MaxLines = 1;
        var query = _search.Text?.Trim() ?? ""; var category = _category.SelectedIndex > 0 ? _category.SelectedItem as string : null;
        var entries = _listing.Entries.Where(e => e.InCategory(category) && e.Matches(query) &&
            (_favorites.IsChecked != true || e.Favorite)).ToArray();
        if (Selected != null && entries.All(e => e.Id != Selected.Id)) Selected = null;
        _items.ItemsSource = entries.Chunk(_columns).ToArray();
        UpdateStatus(entries.Length); UpdateActions();
    }
    private void UpdateStatus(int count)
    {
        _status.TextWrapping = TextWrapping.NoWrap; _status.MaxLines = 1;
        _status.Text = count == 0 ? WindowUx.Text("Library.Empty") : count + " · " + (Selected?.Name ?? WindowUx.Text("Library.Select"));
        if (_listing.Errors.Length > 0) _status.Text += " · " + WindowUx.Text("Library.Unreadable") + " : " + _listing.Errors.Length;
    }
    private void UpdateActions()
    {
        foreach (var control in _mutations) control.IsEnabled = !_busy && Selected != null && (control.Tag as string != "Insert" || _canInsert?.Invoke() == true);
    }
    internal void Reveal(Guid id)
    {
        _search.Text = ""; _category.SelectedIndex = 0; _favorites.IsChecked = false; Filter(); Select(id);
        var row = _items.ItemsSource?.Cast<PersonalLibraryEntry[]>().FirstOrDefault(r => r.Any(e => e.Id == id));
        if (row != null) _items.ScrollIntoView(row);
    }
    private void RefreshLanguage()
    {
        _search.PlaceholderText = WindowUx.Text("Library.Search");
        _favorites.Content = WindowUx.Text("Library.Favorites");
        var category = _category.SelectedIndex > 0 ? _category.SelectedItem as string : null;
        _settingCategories = true;
        try { _category.ItemsSource = new[] { WindowUx.Text("Library.AllCategories") }.Concat(_listing.Categories).ToArray(); _category.SelectedItem = category ?? WindowUx.Text("Library.AllCategories"); }
        finally { _settingCategories = false; }
        Filter();
    }
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e); App.LanguageChanged -= RefreshLanguage; App.LanguageChanged += RefreshLanguage;
        if (_store != null) { _reloadAfterWork = _busy; if (!_busy) Start(ReloadAsync); }
    }
    internal void SetAddCommand(System.Windows.Input.ICommand command) => _addSelection.Command = command;
    internal void RefreshAvailability() => UpdateActions();
    internal void ShowError(string message) { _status.MaxLines = 0; _status.TextWrapping = TextWrapping.Wrap; _status.Text = WindowUx.Text("Library.Error") + " " + message; }
    private Window Owner => TopLevel.GetTopLevel(this) as Window ?? throw new InvalidOperationException("Fenêtre de bibliothèque absente.");
    private async Task EditAsync()
    {
        if (Selected is not { } entry) return;
        var edit = await PersonalLibraryEntryDialog.Edit(Owner, entry.Name, entry.Category, entry.Description, _listing.Categories,
            updating: true, tags: entry.Tags, favorite: entry.Favorite);
        if (edit == null) return;
        await _store!().UpdateAsync(entry.Id, edit.Name, edit.Category, edit.Description, tags: edit.Tags, favorite: edit.Favorite);
        await ReloadAsync();
    }
    private Task PropertiesAsync()
    {
        if (Selected is not { } entry) return Task.CompletedTask;
        return PersonalLibraryEntryDialog.Message(Owner, entry.Name,
            $"{entry.WidthMm:0.###} × {entry.HeightMm:0.###} mm · {entry.ObjectCount}\n{entry.Category}\n{entry.Description}\n" +
            WindowUx.Text("Library.Fonts") + " " + (entry.Fonts.Length == 0 ? "—" : string.Join(", ", entry.Fonts)) + "\n" +
            WindowUx.Text("Library.Storage") + " " + _store!().Root);
    }
    private async Task RefreshThumbnailAsync()
    {
        if (Selected is not { } item) return;
        await _store!().UpdateAsync(item.Id, item.Name, item.Category, item.Description, true); await ReloadAsync(); Select(item.Id);
    }
    private async Task AddCategoryAsync()
    {
        var value = await PersonalLibraryEntryDialog.Edit(Owner, "", "", "", [], categoryOnly: true);
        if (value == null) return; await _store!().AddCategoryAsync(PersonalLibraryStore.NormalizeCategory(value.Name)); await ReloadAsync();
    }
    private async Task DeleteAsync()
    {
        if (Selected is not { } entry) return;
        if (!await PersonalLibraryEntryDialog.Confirm(Owner, WindowUx.Text("Library.DeleteQuestion") + "\n" + entry.Name)) return;
        await _store!().DeleteAsync(entry.Id); Selected = null; await ReloadAsync();
    }
    private Task ExportCategoryAsync() => _category.SelectedIndex > 0 && _category.SelectedItem is string category
        ? ArchiveAsync(false, category)
        : PersonalLibraryEntryDialog.Message(Owner, WindowUx.Text("Library.ExportCategory"), WindowUx.Text("Library.ChooseCategory"));

    private async Task ArchiveAsync(bool restore, string? category = null)
    {
        if (restore)
        {
            var files = await Owner.StorageProvider.OpenFilePickerAsync(new() { Title = WindowUx.Text("Library.Restore"), AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType("ODG library") { Patterns = ["*.odglibrary.zip"] }] });
            if (files.Count == 0) return; var path = files[0].TryGetLocalPath() ?? throw new IOException("Choisissez un fichier local.");
            await _store!().RestoreAsync(path); await ReloadAsync();
        }
        else
        {
            var file = await Owner.StorageProvider.SaveFilePickerAsync(new() { Title = WindowUx.Text(category == null ? "Library.Backup" : "Library.ExportCategory"),
                SuggestedFileName = "ODL.odglibrary.zip" });
            if (file == null) return;
            var destination=file.TryGetLocalPath() ?? throw new IOException("Choisissez un fichier local.");
            await _store!().BackupAsync(destination, category: category);
            _status.Text = WindowUx.Text("Library.BackupWritten");
        }
    }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    { App.LanguageChanged -= RefreshLanguage; _load?.Cancel(); ++_generation; base.OnDetachedFromVisualTree(e); }
    private sealed class Tile : ToggleButton
    {
        private readonly PersonalLibraryPanelControl _owner;
        internal readonly PersonalLibraryEntry Entry;
        private readonly Image _image = new() { Height = 96, Stretch = Stretch.Uniform };
        private Bitmap? _bitmap; private CancellationTokenSource? _request;
        private IPointer? _pointer;
        private Avalonia.Point _start;
        private bool _dragged, _doubleClick;
        internal Tile(PersonalLibraryPanelControl owner, PersonalLibraryEntry entry)
        {
            _owner = owner; Entry = entry; IsChecked = owner.Selected?.Id == entry.Id; Tag = entry.Id;
            HorizontalAlignment = HorizontalAlignment.Stretch; HorizontalContentAlignment = HorizontalAlignment.Stretch; Margin = new Thickness(0, 0, 0, 4);
            var compact = owner._compactTiles;
            _image.Height = compact ? 32 : 96; if (compact) _image.Width = 40;
            var card = new StackPanel { Spacing = 6, Orientation = compact ? Orientation.Horizontal : Orientation.Vertical }; card.Children.Add(new Border { Background = Brushes.White, Padding = new Thickness(3), Child = _image }); card.Children.Add(new TextBlock { Text = entry.Name, TextWrapping = TextWrapping.Wrap, MaxLines = 2, MaxWidth = compact ? Math.Max(40, owner.Bounds.Width / owner._columns - 80) : double.PositiveInfinity, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis }); Content = card;
            Avalonia.Automation.AutomationProperties.SetName(this, entry.Name); ToolTip.SetTip(this, entry.Name + "\n" + entry.Description + "\n" + entry.Tags);
            Click += (_, _) => owner.Select(entry.Id);
            ContextMenu = new ContextMenu();
            var insert = new MenuItem { Header = WindowUx.Text("Library.Insert") }; insert.Click += (_, _) => { if (owner._canInsert?.Invoke() == true) owner.InsertRequested?.Invoke(entry.Id); }; ContextMenu.Items.Add(insert);
            ContextMenu.Opening += (_, _) => { owner.Select(entry.Id); insert.IsEnabled = owner._canInsert?.Invoke() == true; };
            AddHandler(PointerPressedEvent, (_, e) =>
            {
                if (_pointer != null || e.GetCurrentPoint(this).Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed ||
                    owner._canInsert?.Invoke() != true) return;
                Focus();
                owner.Select(entry.Id);
                _pointer = e.Pointer;
                _start = e.GetPosition(this);
                _dragged = false;
                _doubleClick = e.ClickCount == 2;
                e.Pointer.Capture(this);
                e.Handled = true;
            }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
            AddHandler(PointerMovedEvent, (_, e) =>
            {
                if (!ReferenceEquals(_pointer, e.Pointer)) return;
                e.Handled = true;
                if (_dragged) { owner.DragMoved?.Invoke(e); return; }
                if (Avalonia.Point.Distance(e.GetPosition(this), _start) < 8) return;
                _dragged = true;
                owner.DragStarted?.Invoke(entry.Id, e);
            }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
            AddHandler(PointerReleasedEvent, (_, e) =>
            {
                if (!ReferenceEquals(_pointer, e.Pointer) || e.InitialPressMouseButton != MouseButton.Left) return;
                e.Handled = true;
                _pointer = null;
                try
                {
                    if (_dragged) owner.DragReleased?.Invoke(e);
                    else if (_doubleClick && owner._canInsert?.Invoke() == true) owner.InsertRequested?.Invoke(entry.Id);
                }
                finally { e.Pointer.Capture(null); }
            }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
            PointerCaptureLost += (_, e) =>
            {
                if (!ReferenceEquals(_pointer, e.Pointer)) return;
                _pointer = null;
                if (_dragged) owner.DragCancelled?.Invoke();
            };
        }
        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        { base.OnAttachedToVisualTree(e); _owner._tiles.Add(this); _request = new(); _ = Load(_request.Token); }
        private async Task Load(CancellationToken token)
        {
            try
            {
                if (_owner._store == null) return; var bytes = await _owner._store().ThumbnailAsync(Entry, token);
                if (token.IsCancellationRequested) return;
                using var stream = new MemoryStream(bytes); _bitmap = new Bitmap(stream); _image.Source = _bitmap;
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) when (PersonalLibraryStore.Recoverable(ex)) { if (!token.IsCancellationRequested) { ToolTip.SetTip(this, ex.Message); _owner.ShowError(ex.Message); } }
        }
        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        { _request?.Cancel(); _request?.Dispose(); _request = null; _image.Source = null; _bitmap?.Dispose(); _bitmap = null; _owner._tiles.Remove(this); base.OnDetachedFromVisualTree(e); }
    }
}
