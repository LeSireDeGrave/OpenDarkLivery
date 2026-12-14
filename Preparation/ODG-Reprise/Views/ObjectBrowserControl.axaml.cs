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
    private ObjectBrowserRowViewModel? _draggedRow;
    private Avalonia.Point _dragStart;
    private bool _dragStarted;
    private PointerPressedEventArgs? _dragPress;
    private static readonly DataFormat<IShape> ShapeFormat = DataFormat.CreateInProcessFormat<IShape>("odg-shape");
    private static readonly DataFormat<ILayer> LayerFormat = DataFormat.CreateInProcessFormat<ILayer>("odl-layer");
    private ObjectBrowserLayerRowViewModel? _dropTargetRow;
    private Control? _dropTargetFolder;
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
        DragDrop.AddDragOverHandler(_objectBrowserList, OnBrowserDragOver);
        DragDrop.AddDragLeaveHandler(_objectBrowserList, OnBrowserDragLeave);
        DragDrop.AddDropHandler(_objectBrowserList, OnBrowserDrop);
        _objectBrowserList.AddHandler(PointerPressedEvent, OnLayerNamePointerPressed, RoutingStrategies.Tunnel);
        _objectBrowserList.AddHandler(PointerPressedEvent, OnLayerContextPointerPressed, RoutingStrategies.Tunnel);
        _objectBrowserList.AddHandler(PointerPressedEvent, OnBrowserPointerPressed, RoutingStrategies.Tunnel);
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
        _layersBeforeRebuild = (SelectedItems ?? Array.Empty<object>())
            .OfType<ObjectBrowserLayerRowViewModel>().Select(row => row.Layer.Id).ToArray();
        _foldersBeforeRebuild = (SelectedItems ?? Array.Empty<object>())
            .OfType<ObjectBrowserLayerGroup>().Select(row => row.Key).ToArray();
        _restoringSelection = true;
    }

    private void RestoreBrowserSelection()
    {
        try
        {
            if (_browser == null || SelectedItems == null) return;
            var layers = _browser.Rows.OfType<ObjectBrowserLayerRowViewModel>().ToDictionary(row => row.Layer.Id);
            // Object selection remains owned by the existing selection service via these row states.
            RestoreSelection(_layersBeforeRebuild.Where(layers.ContainsKey).Select(id => (object)layers[id])
                .Concat(_browser.Rows.OfType<ObjectBrowserShapeRowViewModel>().Where(row => row.IsSelected))
                .Concat(_browser.Rows.OfType<ObjectBrowserLayerGroup>().Where(row => _foldersBeforeRebuild.Contains(row.Key))));
        }
        finally
        {
            _layersBeforeRebuild = Array.Empty<Guid>();
            _foldersBeforeRebuild = [];
            _restoringSelection = false;
            UpdateLayerActions();
        }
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

    private void OnBrowserPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        _draggedRow = null;
        if (!e.GetCurrentPoint(_objectBrowserList).Properties.IsLeftButtonPressed) return;
        if (e.Source is Visual source && source.GetSelfAndVisualAncestors().TakeWhile(item => item != _objectBrowserList).Any(item => item is Button or TextBox))
            return;
        _draggedRow = FindRow<ObjectBrowserRowViewModel>(e.Source);
        if (_draggedRow is ObjectBrowserShapeRowViewModel { IsVehicleResource: true } ||
            _draggedRow is ObjectBrowserLayerRowViewModel layer && _browser?.IsVehicleLayer(layer.Layer) == true)
            _draggedRow = null;
        _dragPress = e;
        _dragStart = e.GetPosition(_objectBrowserList); _dragStarted = false;
    }

    private async void OnBrowserPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_draggedRow == null || _dragStarted || !e.GetCurrentPoint(_objectBrowserList).Properties.IsLeftButtonPressed) return;
        var point = e.GetPosition(_objectBrowserList);
        if (Math.Abs(point.X - _dragStart.X) < 5 && Math.Abs(point.Y - _dragStart.Y) < 5) return;
        _dragStarted = true;
        if (_dragPress == null) return;
        var item = new DataTransferItem();
        if (_draggedRow.Shape is { } shape) item.Set(ShapeFormat, shape);
        else item.Set(LayerFormat, _draggedRow.Layer);
        var data = new DataTransfer(); data.Add(item);
        await DragDrop.DoDragDropAsync(_dragPress, data, DragDropEffects.Move);
        _draggedRow = null; _dragPress = null; _dragStarted = false;
    }

    private void OnBrowserDragOver(object? sender, DragEventArgs e)
    {
        var shape = e.DataTransfer.TryGetValue(ShapeFormat);
        var source = e.DataTransfer.TryGetValue(LayerFormat);
        var row = FindRow<ObjectBrowserLayerRowViewModel>(e.Source);
        var layer = row?.Layer;
        var group = FindRow<ObjectBrowserLayerGroup>(e.Source);
        var allowed = _browser is { } vm && (source != null &&
            (layer != null && vm.CanReorder(source, layer) || group != null && vm.CanMoveIntoFolder(source, group))
            || shape != null && layer != null && new LayerTransferService().CanMove(vm.Document, shape, layer));
        SetDropTarget(allowed ? row : null);
        SetFolderDropTarget(allowed && group != null ? _objectBrowserList.ContainerFromItem(group) as Control : null);
        e.DragEffects = allowed ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnBrowserDragLeave(object? sender, DragEventArgs e)
    {
        SetDropTarget(null);
        SetFolderDropTarget(null);
    }

    private void OnBrowserDrop(object? sender, DragEventArgs e)
    {
        var shape = e.DataTransfer.TryGetValue(ShapeFormat);
        var row = FindRow<ObjectBrowserLayerRowViewModel>(e.Source);
        var layer = row?.Layer;
        if (_browser is { } browser && e.DataTransfer.TryGetValue(LayerFormat) is { } source)
        {
            if (row != null && _objectBrowserList.ContainerFromItem(row) is Control container)
            {
                var below = e.GetPosition(container).Y >= container.Bounds.Height / 2;
                browser.ReorderLayer(source, row.Layer, below == (row.UpDirection < 0));
            }
            else if (FindRow<ObjectBrowserLayerGroup>(e.Source) is { } group) browser.MoveIntoFolder(source, group);
        }
        if (shape != null && layer != null && DataContext is ObjectBrowserViewModel vm) vm.MoveShapeToLayer(shape, layer);
        SetDropTarget(null);
        SetFolderDropTarget(null);
        e.Handled = true;
    }

    private void SetDropTarget(ObjectBrowserLayerRowViewModel? row)
    {
        if (ReferenceEquals(_dropTargetRow, row)) return;
        _dropTargetRow?.SetDropTarget(false); _dropTargetRow = row; _dropTargetRow?.SetDropTarget(true);
    }

    private void SetFolderDropTarget(Control? control)
    {
        if (ReferenceEquals(_dropTargetFolder, control)) return;
        _dropTargetFolder?.Classes.Remove("layer-folder-target");
        _dropTargetFolder = control;
        _dropTargetFolder?.Classes.Add("layer-folder-target");
    }

    private static T? FindRow<T>(object? source) where T : class
    {
        for (var control = source as Control; control != null; control = control.Parent as Control)
            if (control.DataContext is T row) return row;
        return null;
    }

    private void OnHideClick(object? sender, RoutedEventArgs e) =>
        HideRequested?.Invoke(this, e);

    private void OnNewLayerClick(object? sender, RoutedEventArgs e)
    {
        SelectPersonalLayers();
        _browser?.CreateLayer();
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
