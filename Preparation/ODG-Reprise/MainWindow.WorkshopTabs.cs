// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Avalonia.Platform.Storage;
using Avalonia.Markup.Xaml.MarkupExtensions;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.ViewModels;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    // Keep the editor, native dialog owner and command closures together for their entire lifetime.
    private sealed class WorkshopGroup
    {
        internal readonly List<MainWindow> Pages = new();
        internal MainWindow? Active;
        internal WorkshopFrame? Frame;
        internal bool ClosingAll;
    }

    private readonly WorkshopGroup _workshops;
    private string? _lastTabLabel;
    private string? _pendingSavePath;
    private bool _workshopShown;
    private readonly List<Window> _hiddenWorkshopTools = new();
    private readonly ContentControl _editorTabHost = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private readonly DispatcherTimer _thumbnailTimer = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private Bitmap? _tabThumbnail;
    private Image? _displayedThumbnail;
    private bool _skipWorkshopHome;
    private MainWindow? _previousWorkshop;
    private bool IsHomePage => !_workshopEditorOpened && _workshopDraft == null && !_skipWorkshopHome;
    private string? TabPath => _odlSession?.CurrentPath ?? _viewModel?.Document.FilePath;
    private string TabName => !_workshopEditorOpened ? "Nouvel atelier" :
        TabPath is string path ? System.IO.Path.GetFileNameWithoutExtension(path) : _viewModel?.Document.Title ?? Document.DefaultTitle;
    private string TabHint => string.Join(Environment.NewLine, new[] { TabName, TabLabel, TabPath }
        .Where(value => !string.IsNullOrWhiteSpace(value)).Distinct());

    private void ActivateHome()
    {
        if (_workshops.Active != this || _odlIoBusy || _workshops.ClosingAll) return;
        var home = _workshops.Pages.FirstOrDefault(p => p.IsHomePage);
        if (home == null) NewWorkshopTab();
        else
        {
            SelectTab(home);
            home.ShowWorkshopHome();
        }
    }

    private void PlaceDocumentTabs(ContentControl host)
    {
        if (host.Content == DocumentTabStrip) return;
        if (DocumentTabStrip.Parent is ContentControl previous) previous.Content = null;
        host.Content = DocumentTabStrip;
    }

    private void PlaceEditorDocumentTabs()
    {
        PlaceDocumentTabs(CanvasViewport.IsVisible
            ? CanvasViewport.FindControl<ContentControl>("ViewportDocumentTabs")! : _editorTabHost);
        ArrangeCanvasHeader();
    }

    private void ArrangeCanvasHeader()
    {
        // Keep space for a complete tab, navigation and four unscaled orientation buttons.
        var host = CanvasViewport.FindControl<ContentControl>("CanvasHeaderHost")!;
        var narrow = CanvasViewport.IsVisible && CanvasViewport.Bounds.Width < 550;
        var target = narrow ? NarrowTabHost : host;
        var source = narrow ? host : NarrowTabHost;
        if (source.Content is not Control header) return;
        source.Content = null;
        target.Content = header;
    }

    private void ScheduleTabThumbnail()
    {
        if (_workshops.Active == this && _workshopEditorOpened && !_thumbnailTimer.IsEnabled) _thumbnailTimer.Start();
    }

    private void UpdateTabThumbnail(object? sender, EventArgs e)
    {
        _thumbnailTimer.Stop();
        if (_workshops.Active != this) return;
        Bitmap? next = null;
        if (_workshopEditorOpened && _viewModel?.Document is Document document)
        {
            try
            {
                var shapes = document.Layers.Where(layer => layer.IsVisible).SelectMany(layer => layer.Shapes).ToArray();
                var scene = RasterExportScene.Capture(document, shapes.Length == 0 ? RasterExportScope.Document : RasterExportScope.Selection, shapes, null, CreateShapeControl,
                    includeLayer: layer => layer.IsVisible, respectLayerVisibility: false);
                using var stream = new System.IO.MemoryStream(scene.Thumbnail(80, 72), false);
                next = new Bitmap(stream);
            }
            catch (Exception error) when (error is InvalidOperationException or NotSupportedException or ArgumentException or System.IO.IOException)
            {
                System.Diagnostics.Trace.TraceWarning("Miniature d’atelier : {0}", error.Message);
            }
        }
        if (_displayedThumbnail != null) _displayedThumbnail.Source = next;
        _tabThumbnail?.Dispose();
        _tabThumbnail = next;
    }

    private string TabLabel
    {
        get
        {
            var document = _viewModel?.Document as Document;
            var game = document?.Livery?.Game;
            var title = _workshopEditorOpened ? document?.Title : TabName;
            if (_workshopEditorOpened && (string.IsNullOrWhiteSpace(title) || title == Document.DefaultTitle))
                title = System.IO.Path.GetFileNameWithoutExtension(document?.FilePath) ?? Document.DefaultTitle;
            return (document?.IsModified == true ? "● " : "") + title +
                (game == null ? "" : " · " + (LiveryGames.Profiles.FirstOrDefault(p => p.Id == game)?.Name ?? game));
        }
    }

    private void InitializeWorkshopTabs()
    {
        _thumbnailTimer.Tick += UpdateTabThumbnail;
        CanvasViewport.SizeChanged += (_, _) => ArrangeCanvasHeader();
        CanvasViewport.PropertyChanged += (_, change) =>
        {
            if (change.Property == IsVisibleProperty && !WorkshopStart.IsVisible) PlaceEditorDocumentTabs();
        };
        _workshops.Pages.Add(this);
        _workshops.Active ??= this;
        UiCommands.IsCurrentDocument = () => _workshops.Active == this;
        Register("new", "Nouvel atelier", BeginQuickWorkshop, Key.T, KeyModifiers.Control);
        Register("close", "Fermer cet atelier", () => OdlLastOperation = CloseCurrentDocumentAsync(), Key.W, KeyModifiers.Control);
        Register("next", "Atelier suivant", () => CycleTab(1), Key.Tab, KeyModifiers.Control);
        Register("previous", "Atelier précédent", () => CycleTab(-1), Key.Tab, KeyModifiers.Control | KeyModifiers.Shift);
        Register("moveLeft", "Déplacer vers la gauche", () => MoveTab(-1), Key.PageUp, KeyModifiers.Control | KeyModifiers.Shift);
        Register("moveRight", "Déplacer vers la droite", () => MoveTab(1), Key.PageDown, KeyModifiers.Control | KeyModifiers.Shift);
        foreach (var intent in Enum.GetValues<LiveryDeliveryIntent>())
        {
            UiCommands.Register("livery." + intent.ToString().ToLowerInvariant(), new UiCommand(() => OpenLiveryDelivery(intent), () =>
                _workshops.Active == this && IsEnabled && !_odlIoBusy && _viewModel?.Document is Document { Livery: { } project }
                && intent switch {
                    LiveryDeliveryIntent.Install => LiveryGames.Get(project).CanInstall,
                    LiveryDeliveryIntent.Export => LiveryGames.Get(project).CanExport,
                    _ => true
                }), intent.ToString(), "Livrée");
        }
        var choices = new MenuFlyout();
        choices.Items.Add(new MenuItem { Header = "Nouvel atelier", Command = UiCommands.FindCommand("workshop.new") });
        var open = new MenuItem { Header = "Ouvrir une livrée" };
        open.Click += (_, _) => OdlLastOperation = OpenWorkshopLiveryAsync();
        choices.Items.Add(open);
        AddWorkshopTab.Flyout = choices;
        InitializeTabNavigation();
        RefreshWorkshopTabs();

        void Register(string id, string label, Action run, Key key, KeyModifiers modifiers)
        {
            var command = new UiCommand(run, () => _workshops.Active == this && !_closeConfirmationActive && IsEnabled && (id != "close" || CanCloseCurrentDocument()));
            UiCommands.Register("workshop." + id, command, label, "Ateliers");
            var gesture = new KeyGesture(key, modifiers);
            KeyBindings.Add(new KeyBinding { Gesture = gesture, Command = command });
            WorkshopTabMenu.Items.Add(new MenuItem { Header = label, Command = command, InputGesture = gesture });
        }
    }

    private MainWindow NewWorkshopTab(bool skipHome = false)
    {
        if (!skipHome && _workshops.Pages.FirstOrDefault(p => p != this && p.IsHomePage && !p._odlIoBusy) is { } home)
        {
            SelectTab(home);
            return home;
        }
        var page = new MainWindow(_workshops) { _skipWorkshopHome = skipHome, _previousWorkshop = skipHome ? this : null };
        SelectTab(page);
        return page;
    }

    private void BeginQuickWorkshop()
    {
        var page = NewWorkshopTab(skipHome: true);
        page._workshopDraft = new(false) { Quick = true };
        page.RenderWorkshopCreation();
    }

    private async Task OpenWorkshopLiveryAsync()
    {
        if (_workshops.Active != this || _odlIoBusy) return;
        try
        {
            string? path;
            if (OdlPathPickerForTests != null) path = await OdlPathPickerForTests(false, null);
            else
            {
                var files = await StorageProvider.OpenFilePickerAsync(new()
                {
                    Title = "Ouvrir une livrée",
                    FileTypeFilter = [new("Livrées et projets compatibles")
                        { Patterns = ["*.dds", .. OdlFiles.Patterns!, .. LayeredFiles.Patterns!, .. ReceivedLiveryFileType.Patterns!] }]
                });
                path = files.Count == 1 ? files[0].TryGetLocalPath() : null;
            }
            if (path == null || _workshops.Active != this) return;
            var tab = NewWorkshopTab(skipHome: true);
            tab.SetWorkshopScreen(new Panel());
            try
            {
                if (System.IO.Path.GetExtension(path).Equals(".odl", StringComparison.OrdinalIgnoreCase) || DdsPath(path) || LayeredArtwork.Supports(path))
                    await tab.OpenProjectAsync(suppliedPath: path);
                else
                    await tab.OpenReceivedLivery(path);
            }
            finally
            {
                if (!tab._workshopEditorOpened && tab._workshopDraft == null && _workshops.Pages.Contains(tab))
                    await tab.CloseCurrentDocumentAsync();
            }
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            await OdlMessage("Ouverture de livrée", error.Message);
        }
    }

    private void CycleTab(int delta)
    {
        var pages = _workshops.Pages.Where(p => !p.IsHomePage).ToList();
        if (pages.Count == 0) return;
        var index = IsHomePage && delta < 0 ? 0 : pages.IndexOf(this);
        SelectTab(pages[(index + delta + pages.Count) % pages.Count]);
    }

    private void MoveTab(int delta)
    {
        var pages = _workshops.Pages;
        if (IsHomePage) return;
        var from = pages.IndexOf(this);
        var to = from + delta;
        while (to >= 0 && to < pages.Count && pages[to].IsHomePage) to += delta;
        if (to < 0 || to >= pages.Count) return;
        if (from == to) return;
        pages.RemoveAt(from);
        pages.Insert(to, this);
        RefreshWorkshopTabs();
    }

    private void SelectTab(MainWindow page,bool keepBehind=false)
    {
        var old = _workshops.Active;
        if (old == page) { page.RevealTab(); return; }
        if (!_workshops.Pages.Contains(page) || page._closingDocument) return;
        _workshops.Active = page;
        if (old != null)
        {
            old.CanvasViewport.SuspendTabCamera();
            old._thumbnailTimer.Stop();
            if (page._workshopShown) page.InheritWorkspace(old);
            foreach (var tool in old.OwnedWindows.Where(tool => tool.IsVisible).ToArray())
            {
                old._hiddenWorkshopTools.Add(tool);
                tool.Hide();
            }
            if (_workshops.Frame == null)
            {
                page.WindowStartupLocation = WindowStartupLocation.Manual;
                page.Position = old.Position;
                if (old.WindowState == WindowState.Normal) { page.Width = old.Bounds.Width; page.Height = old.Bounds.Height; }
                page.WindowState = old.WindowState;
            }
        }
        page.RefreshWorkshopTabs();
        if (_workshops.Frame is { } frame) frame.Display(page);
        else
        {
            if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
                desktop.MainWindow = page;
            page.Show();
        }
        page.UpdateLayout();
        page.CanvasViewport.ResumeTabCamera();
        if (page._tabThumbnail == null) page.ScheduleTabThumbnail();
        foreach (var tool in page._hiddenWorkshopTools.Where(page.OwnedWindows.Contains)) tool.Show(page);
        page._hiddenWorkshopTools.Clear();
        if(!keepBehind)
        {
            old?.Hide();
            old?.ReleaseCanvasCaches();
            old?.WorkshopTabs.Children.Clear();
            if (old != null) old._activeTabFrame = null;
        }
        page.DesktopFrame.Activate();
    }

    private void ReleaseCanvasCaches()
    {
        _uvPaintCache = null;
        if (!_workshopEditorOpened) return;
        foreach (var visual in DrawingCanvas.GetVisualDescendants())
        {
            if (visual is Views.DocumentImageControl image) image.ReleaseBitmapCache();
            if (visual is Views.RasterPaintLayerControl raster) raster.ReleaseBitmapCache();
        }
    }

    private void RemoveWorkshopTab()
    {
        WorkshopTabs.Children.Clear();
        _activeTabFrame = null;
        ReleaseCanvasCaches();
        _thumbnailTimer.Stop();
        _thumbnailTimer.Tick -= UpdateTabThumbnail;
        if (_displayedThumbnail != null) _displayedThumbnail.Source = null;
        _tabThumbnail?.Dispose();
        var pages = _workshops.Pages;
        var index = pages.IndexOf(this);
        if (index < 0) return;
        pages.RemoveAt(index);
        foreach (var other in pages)
            if (other._previousWorkshop == this) other._previousWorkshop = null;
        if (_workshops.Active == this)
        {
            _workshops.Active = null;
            if (pages.Count > 0 && !_workshops.ClosingAll &&
                (_workshops.Frame == null || _workshops.Frame.TryGetPlatformHandle() != null))
            {
                var next = !_workshopEditorOpened && _previousWorkshop is { } previous && pages.Contains(previous)
                    ? previous : pages.Skip(index).Concat(pages.Take(index).Reverse()).FirstOrDefault(p => !p.IsHomePage) ?? pages[0];
                if (_workshops.Frame == null)
                {
                    next.WindowStartupLocation = WindowStartupLocation.Manual;
                    next.Position = Position;
                    if (WindowState == WindowState.Normal) { next.Width = Bounds.Width; next.Height = Bounds.Height; }
                    next.WindowState = WindowState;
                }
                SelectTab(next);
            }
        }
        else _workshops.Active?.RefreshWorkshopTabs();
        if (pages.Count == 0 && _workshops.Frame is { } frame && frame.TryGetPlatformHandle() != null)
            Dispatcher.UIThread.Post(frame.Close);
        _previousWorkshop = null;
        _displayedThumbnail = null;
    }

    private void RefreshTabLabel()
    {
        var label = TabHint;
        if (_lastTabLabel == label) return;
        _lastTabLabel = label;
        _workshops.Active?.RefreshWorkshopTabs();
    }

    private void RefreshWorkshopTabs()
    {
        if (_workshops.Active != this) return;
        WorkshopHomeTab.Classes.Set("accent", IsHomePage);
        (UiCommands.FindCommand("workshop.close") as UiCommand)?.RaiseCanExecuteChanged();
        _activeTabFrame = null;
        WorkshopTabs.Children.Clear();
        foreach (var page in _workshops.Pages)
        {
            if (page.IsHomePage) continue;
            var active = page == this;
            var label = page.TabLabel;
            var name = page.TabName;
            var thumbnail = new Image { Width = 38, Height = 34, Stretch = Stretch.Uniform, Source = page._workshopEditorOpened ? page._tabThumbnail : null };
            page._displayedThumbnail = thumbnail;
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
            if (page._workshopEditorOpened)
                content.Children.Add(new Border { Background = Brushes.DimGray, Child = thumbnail });
            content.Children.Add(new TextBlock { Text = (page._viewModel?.Document.IsModified == true ? "● " : "") + name,
                MaxWidth = 106, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 12, VerticalAlignment = VerticalAlignment.Center });
            var select = new Button { Content = content, Padding = new Thickness(3, 1), MinHeight = 36 };
            if (active) select.Classes.Add("accent");
            AutomationProperties.SetName(select, label);
            ToolTip.SetTip(select, page.TabHint);
            select.Click += (_, _) => SelectTab(page);
            var close = new Button { Content = "×", Padding = new Thickness(3, 0), MinWidth = 18, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(close, "Fermer " + page.TabLabel);
            close.Click += async (_, _) => await page.CloseCurrentDocumentAsync();
            var strip = new StackPanel { Orientation = Orientation.Horizontal, Children = { select, close } };
            var frame = new Border { Child = strip, BorderThickness = new Thickness(0, 0, 0, active ? 3 : 0) };
            frame.Bind(Border.BorderBrushProperty, new DynamicResourceExtension("AccentBrush"));
            WorkshopTabs.Children.Add(frame);
            if (active) _activeTabFrame = frame;
        }
        Dispatcher.UIThread.Post(RevealTab, DispatcherPriority.Loaded);
    }

    private Border? _activeTabFrame;

    private void RevealTab()
    {
        if (_activeTabFrame is not { } frame || _workshops.Active != this) return;
        var width = WorkshopTabScroll.Viewport.Width;
        var left = WorkshopTabScroll.Offset.X;
        if (width <= 0) return;
        var target = Math.Clamp(left, Math.Min(frame.Bounds.Left, frame.Bounds.Right - width), frame.Bounds.Left);
        if (frame.Bounds.Width > width) target = frame.Bounds.Left;
        WorkshopTabScroll.Offset = new Vector(target, 0);
    }

    private void InitializeTabNavigation()
    {
        var scroll = WorkshopTabScroll;
        void Shift(double amount) => scroll.Offset = new Vector(scroll.Offset.X + amount, 0);
        TabsBack.Click += (_, _) => Shift(-Math.Max(80, scroll.Viewport.Width * .8));
        TabsForward.Click += (_, _) => Shift(Math.Max(80, scroll.Viewport.Width * .8));
        scroll.AddHandler(PointerWheelChangedEvent, (_, e) =>
        {
            if (scroll.Extent.Width <= scroll.Viewport.Width) return;
            Shift(-100 * (e.Delta.Y != 0 ? e.Delta.Y : e.Delta.X));
            e.Handled = true;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        scroll.ScrollChanged += (_, e) =>
        {
            var available = scroll.Bounds.Width;
            if (TabsBack.IsVisible)
                available += TabsBack.DesiredSize.Width + TabsForward.DesiredSize.Width;
            var overflow = scroll.Extent.Width > available + .5;
            TabsBack.IsVisible = TabsForward.IsVisible = overflow;
            TabsBack.IsEnabled = scroll.Offset.X > .5;
            TabsForward.IsEnabled = scroll.Offset.X + scroll.Viewport.Width < scroll.Extent.Width - .5;
            if (e.ViewportDelta.X != 0 || e.ExtentDelta.X != 0)
                Dispatcher.UIThread.Post(RevealTab, DispatcherPriority.Loaded);
        };

        var search = new TextBox { Name = "WorkshopSearch", PlaceholderText = "Rechercher un atelier" };
        var results = new StackPanel { Spacing = 2 };
        var list = new ScrollViewer { Content = results, MaxHeight = 320 };
        var menu = new Flyout { Content = new StackPanel { Width = 310, Spacing = 6, Children = { search, list } } };
        WorkshopIndex.Flyout = menu;
        void Populate()
        {
            results.Children.Clear();
            list.Offset = default;
            foreach (var page in _workshops.Pages.Where(p => !p.IsHomePage &&
                         p.TabHint.Contains(search.Text?.Trim() ?? "", StringComparison.CurrentCultureIgnoreCase)))
            {
                var item = new Button
                {
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    Content = new TextBlock { Text = (page._viewModel?.Document.IsModified == true ? "● " : "") + page.TabName,
                        TextTrimming = TextTrimming.CharacterEllipsis }
                };
                if (page == this) item.Classes.Add("accent");
                ToolTip.SetTip(item, page.TabHint);
                item.Click += (_, _) => { menu.Hide(); SelectTab(page); };
                results.Children.Add(item);
            }
            if (results.Children.Count == 0) results.Children.Add(new TextBlock { Text = "Aucun atelier" });
        }
        search.TextChanged += (_, _) => { if (menu.IsOpen) Populate(); };
        menu.Opened += (_, _) => { search.Text = ""; Populate(); search.Focus(); };
        menu.Closed += (_, _) => results.Children.Clear();
    }
}
