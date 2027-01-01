// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.ViewModels;
using Point = Avalonia.Point;

namespace OpenDarkLivery.Candidate.Views;

public partial class ObjectBrowserControl
{
    private sealed record TreeDrag(ObjectBrowserViewModel Browser, object[] Rows, IShape[] Objects, string Caption);
    private static readonly DataFormat<TreeDrag> TreeDragFormat = DataFormat.CreateInProcessFormat<TreeDrag>("odl-tree-nodes");
    private PointerPressedEventArgs? _treePress;
    private Point _treeStart;
    private TreeDrag? _pendingDrag;
    private TreeDrag? _hoverDrag;
    private Point _hoverPoint;
    private ListBoxItem? _dropItem;
    private object? _dropRow;
    private TreeDropPosition _dropPosition;
    private string? _dropRefusal;
    private DateTime _hoverSince;
    private readonly DispatcherTimer _dragHoverTimer = new() { Interval = TimeSpan.FromMilliseconds(85) };
    private Canvas _dragOverlay = null!;
    private Border _dragCard = null!;
    private TextBlock _dragCaption = null!;
    private TextBlock _dragStatus = null!;

    private void InitializeTreeDrag()
    {
        _dragOverlay = this.FindControl<Canvas>("LayerDragOverlay")!;
        _dragCard = this.FindControl<Border>("LayerDragCard")!;
        _dragCaption = this.FindControl<TextBlock>("LayerDragCaption")!;
        _dragStatus = this.FindControl<TextBlock>("LayerDragStatus")!;
        _objectBrowserList.AddHandler(PointerPressedEvent, OnTreePress, RoutingStrategies.Tunnel);
        _objectBrowserList.AddHandler(PointerMovedEvent, OnTreeMove, RoutingStrategies.Tunnel, handledEventsToo: true);
        _objectBrowserList.AddHandler(PointerReleasedEvent, (_, _) => { _treePress = null; _pendingDrag = null; },
            RoutingStrategies.Tunnel, handledEventsToo: true);
        DragDrop.AddDragOverHandler(_objectBrowserList, OnTreeDragOver);
        DragDrop.AddDragLeaveHandler(_objectBrowserList, (_, _) => ClearTreeDrop());
        DragDrop.AddDropHandler(_objectBrowserList, OnTreeDrop);
        _dragHoverTimer.Tick += (_, _) => TickTreeDrag();
    }

    private void OnTreePress(object? sender, PointerPressedEventArgs e)
    {
        _treePress = null;
        _pendingDrag = null;
        if (_browser == null || !e.GetCurrentPoint(_objectBrowserList).Properties.IsLeftButtonPressed ||
            e.Source is not Visual source) return;
        var ancestors = source.GetSelfAndVisualAncestors().TakeWhile(item => item != _objectBrowserList).ToArray();
        if (ancestors.Any(item => item is Button or TextBox)) return;
        if (ancestors.OfType<ListBoxItem>().FirstOrDefault()?.DataContext is not { } row) return;
        var selected = (SelectedItems ?? Array.Empty<object>()).Cast<object>().ToArray();
        if (!selected.Contains(row)) selected = [row];
        var rows = row is ObjectBrowserShapeRowViewModel
            ? selected.OfType<ObjectBrowserShapeRowViewModel>().Cast<object>().ToArray()
            : selected.Where(item => item is ObjectBrowserLayerRowViewModel or ObjectBrowserLayerGroup).ToArray();
        if (rows.Length == 0) return;
        var shapes = rows.OfType<ObjectBrowserShapeRowViewModel>().Select(item => item.Shape).ToArray();
        var caption = rows.Length == 1 ? TreeCaption(rows[0]) : string.Join(", ", rows.Take(3).Select(TreeCaption)) +
            (rows.Length > 3 ? $" (+{rows.Length - 3})" : "");
        _pendingDrag = new(_browser, rows, shapes, caption);
        _treePress = e;
        _treeStart = e.GetPosition(_objectBrowserList);
    }

    private async void OnTreeMove(object? sender, PointerEventArgs e)
    {
        if (_treePress is not { } press || _pendingDrag is not { } drag ||
            !e.GetCurrentPoint(_objectBrowserList).Properties.IsLeftButtonPressed ||
            ((Vector)(e.GetPosition(_objectBrowserList) - _treeStart)).Length < 5) return;
        _treePress = null;
        _pendingDrag = null;
        var item = new DataTransferItem();
        item.Set(TreeDragFormat, drag);
        var data = new DataTransfer();
        data.Add(item);
        e.Handled = true;
        try { await DragDrop.DoDragDropAsync(press, data, DragDropEffects.Move); }
        finally { ClearTreeDrop(); }
    }

    private void OnTreeDragOver(object? sender, DragEventArgs e)
    {
        if (e.DataTransfer.TryGetValue(TreeDragFormat) is not { } drag || drag.Browser != _browser) return;
        _hoverDrag = drag;
        _hoverPoint = e.GetPosition(_objectBrowserList);
        UpdateTreeDrop();
        if (!_dragHoverTimer.IsEnabled) _dragHoverTimer.Start();
        e.DragEffects = _dropRefusal == null ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnTreeDrop(object? sender, DragEventArgs e)
    {
        if (e.DataTransfer.TryGetValue(TreeDragFormat) is not { } drag || drag.Browser != _browser) return;
        _hoverDrag = drag;
        _hoverPoint = e.GetPosition(_objectBrowserList);
        UpdateTreeDrop(force: true);
        var target = _dropRow;
        var position = _dropPosition;
        var refusal = _dropRefusal;
        ClearTreeDrop();
        bool moved = refusal == null && target != null && (drag.Objects.Length > 0
            ? drag.Browser.MoveObjects(drag.Objects, target, position)
            : drag.Browser.MoveLayerTree(drag.Rows, target, position));
        e.DragEffects = moved ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void TickTreeDrag()
    {
        if (_hoverDrag == null) { ClearTreeDrop(); return; }
        if (_objectBrowserList.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault() is { } scroller)
        {
            double y = _objectBrowserList.TranslatePoint(_hoverPoint, scroller)?.Y ?? _hoverPoint.Y;
            double step = y < 28 ? -22 : y > scroller.Bounds.Height - 28 ? 22 : 0;
            if (step != 0)
                scroller.Offset = new(scroller.Offset.X,
                    Math.Clamp(scroller.Offset.Y + step, 0, Math.Max(0, scroller.Extent.Height - scroller.Viewport.Height)));
        }
        UpdateTreeDrop();
        if (_dropRefusal != null || _dropPosition != TreeDropPosition.Inside ||
            DateTime.UtcNow - _hoverSince < TimeSpan.FromMilliseconds(500) || _browser == null) return;
        switch (_dropRow)
        {
            case ObjectBrowserLayerGroup { IsExpanded: false } folder: _browser.ToggleLayerGroup(folder.Key); break;
            case ObjectBrowserLayerRowViewModel layer when layer.CanExpand && !_browser.LayerIsExpanded(layer.Layer):
                _browser.ToggleLayerContents(layer.Layer); break;
            case ObjectBrowserShapeRowViewModel { IsExpanded: false, Shape: IGroupShape group }:
                _browser.ToggleGroup(group); break;
            default: return;
        }
        _hoverSince = DateTime.UtcNow;
    }

    private void UpdateTreeDrop(bool force = false)
    {
        if (_hoverDrag is not { } drag) return;
        ListBoxItem? Hit(Point point) => (_objectBrowserList.InputHitTest(point) as Visual)
            ?.GetSelfAndVisualAncestors().OfType<ListBoxItem>().FirstOrDefault();
        var item = Hit(_hoverPoint) ?? Hit(new Point(_hoverPoint.X, _hoverPoint.Y - 4))
            ?? Hit(new Point(_hoverPoint.X, _hoverPoint.Y + 4));
        var row = item?.DataContext;
        TreeDropPosition position = TreeDropPosition.Inside;
        double relative = item == null ? 0.5 :
            (_objectBrowserList.TranslatePoint(_hoverPoint, item)?.Y ?? 0) / Math.Max(1, item.Bounds.Height);
        bool objects = drag.Objects.Length > 0;
        if (row is ObjectBrowserLayerGroup && !objects || row is ObjectBrowserShapeRowViewModel { Shape: IGroupShape } && objects)
            position = relative < .27 ? TreeDropPosition.Above : relative > .73 ? TreeDropPosition.Below : TreeDropPosition.Inside;
        else if (row is ObjectBrowserLayerRowViewModel && !objects || row is ObjectBrowserShapeRowViewModel && objects)
            position = relative < .5 ? TreeDropPosition.Above : TreeDropPosition.Below;
        if (row == null && !objects && _hoverPoint.Y >= 0 && _hoverPoint.Y <= _objectBrowserList.Bounds.Height)
        {
            row = RootDropRow;
            position = TreeDropPosition.Below;
        }
        if (force || !Equals(_dropRow, row) || _dropPosition != position || _dropItem != item)
        {
            ClearDropIndicator();
            _dropItem = item;
            _dropRow = row;
            _dropPosition = position;
            _hoverSince = DateTime.UtcNow;
            _dropRefusal = row == null ? WindowUx.Text("LayerTree.ChooseLayer") : objects
                ? drag.Browser.ObjectDropRefusal(drag.Objects, row, position)
                : drag.Browser.LayerDropRefusal(drag.Rows, row, position);
            if (_dropRefusal == null && item != null)
                item.Classes.Add(position switch { TreeDropPosition.Above => "tree-drop-above",
                    TreeDropPosition.Below => "tree-drop-below", _ => "tree-drop-inside" });
        }
        _dragCaption.Text = drag.Caption;
        _dragStatus.Text = _dropRefusal ?? WindowUx.Format(position switch
        {
            TreeDropPosition.Above => "LayerTree.Above",
            TreeDropPosition.Below => "LayerTree.Below",
            _ => "LayerTree.Inside"
        }, row == null ? "" : TreeCaption(row));
        if (ReferenceEquals(row, RootDropRow) && _dropRefusal == null) _dragStatus.Text = WindowUx.Text("LayerTree.RootDrop");
        _dragCard.IsVisible = true;
        var point = _objectBrowserList.TranslatePoint(_hoverPoint, _dragOverlay) ?? _hoverPoint;
        Canvas.SetLeft(_dragCard, Math.Clamp(point.X + 12, 0, Math.Max(0, _dragOverlay.Bounds.Width - 220)));
        Canvas.SetTop(_dragCard, Math.Clamp(point.Y + 18, 0, Math.Max(0, _dragOverlay.Bounds.Height - 78)));
    }

    private static readonly ObjectBrowserLayerGroup RootDropRow = new("Racine", true) { Key = "\0decoration", IsSystem = true };
    private static string TreeCaption(object item) => item switch
    {
        ObjectBrowserShapeRowViewModel shape => shape.Shape.Name,
        ObjectBrowserLayerRowViewModel layer => layer.Layer.Name,
        ObjectBrowserLayerGroup group => group.Name,
        _ => ""
    };

    private void ClearDropIndicator()
    {
        _dropItem?.Classes.Remove("tree-drop-above");
        _dropItem?.Classes.Remove("tree-drop-below");
        _dropItem?.Classes.Remove("tree-drop-inside");
        _dropItem = null;
    }

    private void ClearTreeDrop()
    {
        _dragHoverTimer.Stop();
        ClearDropIndicator();
        _hoverDrag = null;
        _dropRow = null;
        _dropRefusal = null;
        _dragCard.IsVisible = false;
    }
}
