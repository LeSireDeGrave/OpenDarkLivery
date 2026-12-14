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
    private readonly Button _addWorkshopTab = new() { Name = "AddWorkshopTab", Content = "+", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0) };

    private void PlaceDocumentTabs(ContentControl host)
    {
        if (host.Content == DocumentTabStrip) return;
        if (DocumentTabStrip.Parent is ContentControl previous) previous.Content = null;
        host.Content = DocumentTabStrip;
    }

    private void PlaceEditorDocumentTabs() => PlaceDocumentTabs(CanvasViewport.IsVisible
        ? CanvasViewport.FindControl<ContentControl>("ViewportDocumentTabs")! : _editorTabHost);

    private void ScheduleTabThumbnail()
    {
        if (_workshopEditorOpened && !_thumbnailTimer.IsEnabled) _thumbnailTimer.Start();
    }

    private void UpdateTabThumbnail(object? sender, EventArgs e)
    {
        _thumbnailTimer.Stop();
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
            var title = _workshopEditorOpened ? document?.Title : "Accueil";
            if (_workshopEditorOpened && (string.IsNullOrWhiteSpace(title) || title == Document.DefaultTitle))
                title = System.IO.Path.GetFileNameWithoutExtension(document?.FilePath) ?? Document.DefaultTitle;
            return (document?.IsModified == true ? "● " : "") + title +
                (game == null ? "" : " · " + (LiveryGames.Profiles.FirstOrDefault(p => p.Id == game)?.Name ?? game));
        }
    }

    private void InitializeWorkshopTabs()
    {
        _thumbnailTimer.Tick += UpdateTabThumbnail;
        CanvasViewport.PropertyChanged += (_, change) =>
        {
            if (change.Property == IsVisibleProperty && !WorkshopStart.IsVisible) PlaceEditorDocumentTabs();
        };
        _workshops.Pages.Add(this);
        _workshops.Active ??= this;
        UiCommands.IsCurrentDocument = () => _workshops.Active == this;
        Register("new", "Nouvel atelier", BeginQuickWorkshop, Key.T, KeyModifiers.Control);
        Register("close", "Fermer cet atelier", Close, Key.W, KeyModifiers.Control);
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
        _addWorkshopTab.Flyout = choices;
        AutomationProperties.SetName(_addWorkshopTab, "Ajouter un atelier");
        RefreshWorkshopTabs();

        void Register(string id, string label, Action run, Key key, KeyModifiers modifiers)
        {
            var command = new UiCommand(run, () => _workshops.Active == this && !_closeConfirmationActive && IsEnabled);
            UiCommands.Register("workshop." + id, command, label, "Ateliers");
            var gesture = new KeyGesture(key, modifiers);
            KeyBindings.Add(new KeyBinding { Gesture = gesture, Command = command });
            WorkshopTabMenu.Items.Add(new MenuItem { Header = label, Command = command, InputGesture = gesture });
        }
    }

    private MainWindow NewWorkshopTab(bool skipHome = false)
    {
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
                        { Patterns = [.. OdlFiles.Patterns!, .. LayeredFiles.Patterns!, .. ReceivedLiveryFileType.Patterns!] }]
                });
                path = files.Count == 1 ? files[0].TryGetLocalPath() : null;
            }
            if (path == null || _workshops.Active != this) return;
            var tab = NewWorkshopTab(skipHome: true);
            tab.SetWorkshopScreen(new Panel());
            try
            {
                if (System.IO.Path.GetExtension(path).Equals(".odl", StringComparison.OrdinalIgnoreCase) || LayeredArtwork.Supports(path))
                    await tab.OpenProjectAsync(suppliedPath: path);
                else
                    await tab.OpenReceivedLivery(path);
            }
            finally
            {
                if (!tab._workshopEditorOpened && tab._workshopDraft == null && _workshops.Pages.Contains(tab)) tab.Close();
            }
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            await OdlMessage("Ouverture de livrée", error.Message);
        }
    }

    private void CycleTab(int delta)
    {
        var pages = _workshops.Pages;
        SelectTab(pages[(pages.IndexOf(this) + delta + pages.Count) % pages.Count]);
    }

    private void MoveTab(int delta)
    {
        var pages = _workshops.Pages;
        var from = pages.IndexOf(this);
        var to = Math.Clamp(from + delta, 0, pages.Count - 1);
        if (from == to) return;
        pages.RemoveAt(from);
        pages.Insert(to, this);
        RefreshWorkshopTabs();
    }

    private void SelectTab(MainWindow page)
    {
        var old = _workshops.Active;
        if (old == page) return;
        _workshops.Active = page;
        if (old != null)
        {
            old.CanvasViewport.SuspendTabCamera();
            foreach (var tool in old.OwnedWindows.Where(tool => tool.IsVisible).ToArray())
            {
                old._hiddenWorkshopTools.Add(tool);
                tool.Hide();
            }
            page.WindowStartupLocation = WindowStartupLocation.Manual;
            page.Position = old.Position;
            if (old.WindowState == WindowState.Normal) { page.Width = old.Bounds.Width; page.Height = old.Bounds.Height; }
            page.WindowState = old.WindowState;
        }
        page.RefreshWorkshopTabs();
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = page;
        page.Show();
        page.UpdateLayout();
        page.CanvasViewport.ResumeTabCamera();
        foreach (var tool in page._hiddenWorkshopTools.Where(page.OwnedWindows.Contains)) tool.Show(page);
        page._hiddenWorkshopTools.Clear();
        old?.Hide();
        old?.WorkshopTabs.Children.Clear();
        page.Activate();
    }

    private void RemoveWorkshopTab()
    {
        _thumbnailTimer.Stop();
        _thumbnailTimer.Tick -= UpdateTabThumbnail;
        if (_displayedThumbnail != null) _displayedThumbnail.Source = null;
        _tabThumbnail?.Dispose();
        var pages = _workshops.Pages;
        var index = pages.IndexOf(this);
        if (index < 0) return;
        pages.RemoveAt(index);
        if (_workshops.Active == this)
        {
            _workshops.Active = null;
            if (pages.Count > 0 && !_workshops.ClosingAll)
                SelectTab(!_workshopEditorOpened && _previousWorkshop is { } previous && pages.Contains(previous)
                    ? previous : pages[Math.Min(index, pages.Count - 1)]);
        }
        else _workshops.Active?.RefreshWorkshopTabs();
    }

    private void RefreshTabLabel()
    {
        var label = TabLabel;
        if (_lastTabLabel == label) return;
        _lastTabLabel = label;
        _workshops.Active?.RefreshWorkshopTabs();
    }

    private void RefreshWorkshopTabs()
    {
        WorkshopTabs.Children.Clear();
        foreach (var page in _workshops.Pages)
        {
            var active = page == this;
            var label = page.TabLabel;
            var path = page._odlSession?.CurrentPath;
            var name = page._workshopEditorOpened
                ? (path != null ? System.IO.Path.GetFileNameWithoutExtension(path) : page._viewModel?.Document.Title)
                : "Accueil";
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
            ToolTip.SetTip(select, path == null ? label : label + Environment.NewLine + path);
            select.Click += (_, _) => SelectTab(page);
            var close = new Button { Content = "×", Padding = new Thickness(3, 0), MinWidth = 18, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(close, "Fermer " + page.TabLabel);
            close.Click += (_, _) => { SelectTab(page); page.Close(); };
            var strip = new StackPanel { Orientation = Orientation.Horizontal, Children = { select, close } };
            var frame = new Border { Child = strip, BorderThickness = new Thickness(0, 0, 0, active ? 3 : 0) };
            frame.Bind(Border.BorderBrushProperty, new DynamicResourceExtension("AccentBrush"));
            WorkshopTabs.Children.Add(frame);
            if (active) Avalonia.Threading.Dispatcher.UIThread.Post(() => frame.BringIntoView());
        }
        WorkshopTabs.Children.Add(_addWorkshopTab);
    }
}
