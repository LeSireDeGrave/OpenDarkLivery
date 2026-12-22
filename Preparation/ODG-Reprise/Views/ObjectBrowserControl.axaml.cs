using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using Avalonia.VisualTree;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.ViewModels;

namespace OpenDarkLivery.Candidate.Views;

public partial class ObjectBrowserControl : UserControl
{
    protected override Avalonia.Size MeasureOverride(Avalonia.Size availableSize)
    {
        using var performance = InteractionPerformance.Measure("ObjectBrowser.Measure");
        return base.MeasureOverride(availableSize);
    }
    protected override Avalonia.Size ArrangeOverride(Avalonia.Size finalSize)
    {
        using var performance = InteractionPerformance.Measure("ObjectBrowser.Arrange");
        return base.ArrangeOverride(finalSize);
    }
    private readonly ListBox _objectBrowserList;
    private readonly Grid _creationTabs;
    private readonly Grid _compactCreationPanel;
    private readonly Grid _fullObjectBrowser;
    private readonly Expander _compactProperties;
    private readonly Button _creationLayersTab;
    private readonly Button _technicalLayersTab;
    private ObjectBrowserViewModel? _browser;
    private Guid[] _layersBeforeRebuild = Array.Empty<Guid>();
    private string[] _foldersBeforeRebuild = [];
    private bool _restoringSelection;

    public ObjectBrowserControl()
    {
        InitializeComponent();
        _objectBrowserList = this.FindControl<ListBox>("ObjectBrowserList")
            ?? throw new InvalidOperationException("ObjectBrowserList est introuvable dans le contrôle.");
        _creationTabs = this.FindControl<Grid>("CreationTabs")!;
        _compactCreationPanel = this.FindControl<Grid>("CompactCreationPanel")!;
        _fullObjectBrowser = this.FindControl<Grid>("FullObjectBrowser")!;
        _compactProperties = this.FindControl<Expander>("CompactProperties")!;
        _creationLayersTab = this.FindControl<Button>("CreationLayersTab")!;
        _technicalLayersTab = this.FindControl<Button>("TechnicalLayersTab")!;
        InitializeTreeDrag();
        _objectBrowserList.AddHandler(PointerPressedEvent, OnLayerNamePointerPressed, RoutingStrategies.Tunnel);
        _objectBrowserList.AddHandler(PointerPressedEvent, OnLayerContextPointerPressed, RoutingStrategies.Tunnel);
        DataContextChanged += OnBrowserDataContextChanged;
        UpdateLayerActions();
    }

    public IList? SelectedItems => _objectBrowserList.SelectedItems;

    internal void ConfigureCreationPanel(bool enabled, ShapePropertiesViewModel? properties)
    {
        _creationTabs.IsVisible = enabled;
        _compactProperties.DataContext = properties;
        if (enabled) SelectLayerTab(technical: false);
    }

    private void OnCreationLayersTab(object? sender, RoutedEventArgs e) => SelectLayerTab(technical: false);
    private void OnTechnicalLayersTab(object? sender, RoutedEventArgs e) => SelectLayerTab(technical: true);

    private void SelectLayerTab(bool technical)
    {
        _compactCreationPanel.IsVisible = _creationTabs.IsVisible && !technical;
        _fullObjectBrowser.IsVisible = !_compactCreationPanel.IsVisible;
        _creationLayersTab.Classes.Set("accent", !technical);
        _technicalLayersTab.Classes.Set("accent", technical);
        _browser?.SetTechnicalOnly(technical);
    }

    private void OnCompactLayerActivate(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: ObjectBrowserLayerRowViewModel row } && _browser?.SetActiveLayer(row.Layer) == false)
            ToolTip.SetTip((Button)sender, "Ce calque doit être visible et déverrouillé pour dessiner.");
    }

    private void OnTechnicalSectionClick(object? sender, RoutedEventArgs e) => _browser?.ToggleTechnicalSection();
    private void OnLayerGroupClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: ObjectBrowserLayerGroup group }) _browser?.ToggleLayerGroup(group.Key);
        e.Handled = true;
    }

    internal void RestoreSelection(IEnumerable<object> rows)
    {
        using var performance = InteractionPerformance.Measure("ObjectBrowserControl.RestoreSelection");
        var selected = rows.ToArray();
        _objectBrowserList.Selection.Clear();
        // Layer click order is persistent UI state. Avalonia sorts indexes in a
        // batch, so retain that order before batching the documentary object rows.
        foreach (var row in selected.OfType<ObjectBrowserLayerRowViewModel>())
        {
            var index = _objectBrowserList.Items.IndexOf(row);
            if (index >= 0) _objectBrowserList.Selection.Select(index);
        }
        using var update = Avalonia.Controls.Selection.SelectionModelExtensions.BatchUpdate(_objectBrowserList.Selection);
        foreach (var row in selected.OfType<ObjectBrowserShapeRowViewModel>())
        {
            var index = _objectBrowserList.Items.IndexOf(row);
            if (index >= 0) _objectBrowserList.Selection.Select(index);
        }
        foreach (var row in selected.OfType<ObjectBrowserLayerGroup>())
        {
            var index = _objectBrowserList.Items.IndexOf(row);
            if (index >= 0) _objectBrowserList.Selection.Select(index);
        }
    }

    public IEnumerable Items => _objectBrowserList.Items;

    public event EventHandler<SelectionChangedEventArgs>? BrowserSelectionChanged;

    public event EventHandler<RoutedEventArgs>? HideRequested;
    public event EventHandler<LayerRequestedEventArgs>? DeleteLayerRequested;
    public event EventHandler<LayerRequestedEventArgs>? DuplicateLayerRequested;
    public event Action<IShape>? SelectCloneSourceRequested;
    internal event Action<LinkedCloneShape>? ResetCloneSymmetryRequested;

    private System.Windows.Input.ICommand? _mergeLayersCommand;
    private string _mergeLayersHeader = "Fusionner les calques sélectionnés";
    private string? _mergeLayersReason;
    internal ContextMenu? LayerContextMenu { get; private set; }
    internal Action<ILayer, bool>? EditRasterMask { get; set; }
    internal Action<bool>? EditSelectedObjects { get; set; }

    public void SetMergeLayersCommand(System.Windows.Input.ICommand command,
        string header = "Fusionner les calques sélectionnés", string? reason = null)
    {
        _mergeLayersCommand = command;
        _mergeLayersHeader = header; _mergeLayersReason = reason;
        var button = this.FindControl<Button>("MergeLayersButton")!;
        button.Command = command;
        ToolTip.SetTip(button, reason ?? header);
        Avalonia.Automation.AutomationProperties.SetName(button, header);
    }

    private void OnLayerContextPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(_objectBrowserList).Properties.IsRightButtonPressed || e.Source is not Visual source ||
            source.GetSelfAndVisualAncestors().OfType<ListBoxItem>().FirstOrDefault() is not { DataContext: { } row }) return;
        OpenLayerMenu(row);
        e.Handled = true;
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        // Rehydrating rows must not activate a layer or replay an object-selection gesture.
        if (_restoringSelection) return;
        UpdateLayerActions();
        BrowserSelectionChanged?.Invoke(this, e);
    }

    private void OnBrowserDataContextChanged(object? sender, EventArgs e)
    {
        if (_browser != null)
        {
            _browser.RowsRebuilding -= RememberLayerSelection;
            _browser.RowsRebuilt -= RestoreBrowserSelection;
        }
        _layersBeforeRebuild = Array.Empty<Guid>();
        _restoringSelection = false;
        _browser = DataContext as ObjectBrowserViewModel;
        if (_browser != null)
        {
            _browser.RowsRebuilding += RememberLayerSelection;
            _browser.RowsRebuilt += RestoreBrowserSelection;
            _browser.SetTechnicalOnly(this.FindControl<TabStrip>("LayerTabs")?.SelectedIndex == 1);
        }
        UpdateLayerActions();
    }

    private void RememberLayerSelection()
    {
        if (_browser?.RestoringMovedLayerSelection is { } moved)
        {
            _layersBeforeRebuild = moved.Layers;
            _foldersBeforeRebuild = moved.Folders;
            _restoringSelection = true;
            return;
        }
        _layersBeforeRebuild = (SelectedItems ?? Array.Empty<object>())
            .OfType<ObjectBrowserLayerRowViewModel>().Select(row => row.Layer.Id).ToArray();
        _foldersBeforeRebuild = (SelectedItems ?? Array.Empty<object>())
            .OfType<ObjectBrowserLayerGroup>().Select(row => _browser?.RestoringFolderPaths?.GetValueOrDefault(row.Key) ?? row.Key).ToArray();
        _restoringSelection = true;
    }

    private void RestoreBrowserSelection()
    {
        var movedLayers = _browser?.RestoringMovedLayerSelection != null;
        try
        {
            if (_browser == null || SelectedItems == null) return;
            var layers = _browser.Rows.OfType<ObjectBrowserLayerRowViewModel>().ToDictionary(row => row.Layer.Id);
            // Object selection remains owned by the existing selection service via these row states.
            RestoreSelection(_layersBeforeRebuild.Where(layers.ContainsKey).Select(id => (object)layers[id])
                .Concat(_browser.Rows.OfType<ObjectBrowserShapeRowViewModel>().Where(row => !movedLayers && row.IsSelected))
                .Concat(_browser.Rows.OfType<ObjectBrowserLayerGroup>().Where(row => _foldersBeforeRebuild.Contains(row.Key))));
        }
        finally
        {
            _layersBeforeRebuild = Array.Empty<Guid>();
            _foldersBeforeRebuild = [];
            _restoringSelection = false;
            UpdateLayerActions();
        }
        if (movedLayers)
            Avalonia.Threading.Dispatcher.UIThread.Post(() => BrowserSelectionChanged?.Invoke(this,
                new SelectionChangedEventArgs(SelectingItemsControl.SelectionChangedEvent,
                    Array.Empty<object>(), SelectedItems ?? Array.Empty<object>())));
    }

    private void OnLayerNamePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        var editor = (e.Source as Avalonia.Visual)?.GetSelfAndVisualAncestors().OfType<TextBox>().FirstOrDefault();
        if (e.Handled || editor?.DataContext is not ObjectBrowserLayerRowViewModel row ||
            !e.GetCurrentPoint(_objectBrowserList).Properties.IsLeftButtonPressed ||
            _objectBrowserList.ContainerFromItem(row) is not { } container) return;

        // The name editor consumes the press before ListBoxItem can select its row.
        // Reuse Avalonia's selection rules, then let the TextBox retain normal editing.
        if (_objectBrowserList.UpdateSelectionFromEvent(container, e)) e.Handled = false;
    }

    private void OnHideClick(object? sender, RoutedEventArgs e) =>
        HideRequested?.Invoke(this, e);

    internal Action<GraphicKind>? AddAdjustment {get;set;}
    private void OnNewLayerClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control anchor || _browser == null) return;
        var menu = new ContextMenu();
        void Add(string key, Action action)
        {
            var item = new MenuItem { Header = WindowUx.Text(key) };
            ToolTip.SetTip(item, WindowUx.Text(key + ".Help"));
            item.Click += (_, _) => { SelectPersonalLayers(); action(); };
            menu.Items.Add(item);
        }
        Add("LayerTree.Drawing", () => _browser.CreateLayer());
        Add("LayerTree.Solid", () => CreateFillLayerRequested?.Invoke(false));
        Add("LayerTree.Gradient", () => CreateFillLayerRequested?.Invoke(true));
        Add("LayerTree.Paint", () => CreateRasterLayerRequested?.Invoke());
        var adjustments=new MenuItem{Header="Calque de réglage"};
        foreach(var kind in Enum.GetValues<GraphicKind>().Where(k=>k<=GraphicKind.Map))
        {
            var item=new MenuItem{Header=GraphicOperation.Labels[(int)kind]};
            item.Click+=(_,_)=>{SelectPersonalLayers();AddAdjustment?.Invoke(kind);};
            adjustments.Items.Add(item);
        }
        menu.Items.Add(adjustments);
        Add("LayerTree.Image", () => CreateImageLayerRequested?.Invoke());
        Add("LayerTree.Text", () => CreateTextLayerRequested?.Invoke());
        Add("LayerTree.Group", GroupSelectedRows);
        Add("LayerTree.Body", () => CreateBasePaintRequested?.Invoke());
        menu.Open(anchor);
        e.Handled = true;
    }
    private void OnActivateLayerClick(object? sender, RoutedEventArgs e) { if (Layer(sender) is { } layer) (DataContext as ObjectBrowserViewModel)?.SetActiveLayer(layer); e.Handled = true; }
    private void OnLayerVisibilityClick(object? sender, RoutedEventArgs e) { if (Layer(sender) is { } layer) (DataContext as ObjectBrowserViewModel)?.ToggleLayerVisibility(layer); e.Handled = true; }
    private void OnLayerLockClick(object? sender, RoutedEventArgs e) { if (Layer(sender) is { } layer) (DataContext as ObjectBrowserViewModel)?.ToggleLayerLocked(layer); e.Handled = true; }
    private void OnLayerExpandClick(object? sender, RoutedEventArgs e)
    {
        if (Layer(sender) is { } layer) _browser?.ToggleLayerContents(layer);
        e.Handled = true;
    }
    private void OnLayerUpClick(object? sender, RoutedEventArgs e) => MoveBrowserLayer(sender, e, 1);
    private void OnLayerDownClick(object? sender, RoutedEventArgs e) => MoveBrowserLayer(sender, e, -1);
    private void MoveBrowserLayer(object? sender, RoutedEventArgs e, int direction)
    {
        _browser?.MoveLayers(ExplicitLayerSelection(), direction > 0);
        e.Handled = true;
    }
    private void OnDuplicateLayerClick(object? sender, RoutedEventArgs e)
    {
        if (SelectedLayerRow is { } row) Duplicate(row.Layer);
        e.Handled = true;
    }
    private void OnDeleteLayerClick(object? sender, RoutedEventArgs e) { if (SelectedLayerRow is { } row) DeleteLayerRequested?.Invoke(this, new LayerRequestedEventArgs(row.Layer)); e.Handled = true; }
    private static ILayer? Layer(object? sender) => (sender as Control)?.DataContext is ObjectBrowserLayerRowViewModel row ? row.Layer : null;

    private void OnGroupToggleClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: ObjectBrowserShapeRowViewModel { Shape: LinkedCloneShape clone } })
        { SelectCloneSourceRequested?.Invoke(clone.Source); e.Handled = true; return; }
        if (sender is Button { DataContext: ObjectBrowserShapeRowViewModel { Shape: IGroupShape group } } &&
            DataContext is ObjectBrowserViewModel viewModel)
        {
            viewModel.ToggleGroup(group);
            e.Handled = true;
        }
    }

    private void OnVisibilityClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: ObjectBrowserShapeRowViewModel row } && DataContext is ObjectBrowserViewModel vm)
            vm.ToggleVisibility(row.Shape);
        e.Handled = true;
    }

    private void OnLockClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: ObjectBrowserShapeRowViewModel { CanChangeLock: true } row } && DataContext is ObjectBrowserViewModel vm)
            vm.ToggleLocked(row.Shape);
        e.Handled = true;
    }

    private void OnMoveToPreviousLayerClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: ObjectBrowserShapeRowViewModel row } && DataContext is ObjectBrowserViewModel vm)
            vm.MoveShapeToAdjacentLayer(row.Shape, -1);
        e.Handled = true;
    }

    private void OnMoveToNextLayerClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: ObjectBrowserShapeRowViewModel row } && DataContext is ObjectBrowserViewModel vm)
            vm.MoveShapeToAdjacentLayer(row.Shape, 1);
        e.Handled = true;
    }
}

public sealed class LayerRequestedEventArgs : EventArgs
{
    public LayerRequestedEventArgs(ILayer layer) => Layer = layer;
    public ILayer Layer { get; }
}
