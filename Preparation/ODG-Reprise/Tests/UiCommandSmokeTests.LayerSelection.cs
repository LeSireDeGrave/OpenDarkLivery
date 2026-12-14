// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.ViewModels;
using OpenDarkLivery.Candidate.Views;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed partial class UiCommandSmokeTests
{
    private static ObjectBrowserViewModel LayerBrowser(UiSmokeWindow f) =>
        (ObjectBrowserViewModel)typeof(MainWindow).GetField("_objectBrowser", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(f.Window)!;

    private static ListBox LayerList(UiSmokeWindow f) =>
        f.Window.FindControl<ObjectBrowserControl>("ObjectBrowserView")!.FindControl<ListBox>("ObjectBrowserList")!;

    private static Guid[] SelectedLayerIds(UiSmokeWindow f) =>
        LayerList(f).SelectedItems!.OfType<ObjectBrowserLayerRowViewModel>().Select(r => r.Layer.Id).Order().ToArray();

    private static void ClickBrowserRow(UiSmokeWindow f, ObjectBrowserRowViewModel row, bool control = false, bool right = false)
    {
        var list = LayerList(f);
        list.ScrollIntoView(row);
        f.Flush();
        var container = list.ContainerFromItem(row)!;
        // The right edge can be covered by the scrollbar. Click the row label and
        // verify the pointer will reach the intended item before sending the gesture.
        var label = container.GetVisualDescendants().OfType<TextBlock>()
            .Single(t => t.Classes.Contains("layer-name") && t.IsVisible);
        var point = label.TranslatePoint(new Avalonia.Point(label.Bounds.Width / 2,label.Bounds.Height / 2),f.Window)!.Value;
        var hit = Assert.IsAssignableFrom<Visual>(f.Window.InputHitTest(point));
        Assert.Same(container,hit.GetSelfAndVisualAncestors().OfType<ListBoxItem>().FirstOrDefault());
        var modifiers = control ? RawInputModifiers.Control : RawInputModifiers.None;
        var button = right ? MouseButton.Right : MouseButton.Left;
        f.Window.MouseDown(point, button, modifiers);
        f.Window.MouseUp(point, button, modifiers);
        f.Flush();
    }

    private static ILayer[] SelectBrowserLayers(UiSmokeWindow f, int count)
    {
        var browser = LayerBrowser(f);
        while (f.Model.Document.Layers.Count < count) browser.CreateLayer();
        f.Flush();
        var rows = browser.Rows.OfType<ObjectBrowserLayerRowViewModel>().Take(count).ToArray();
        for (var i = 0; i < count; i++) ClickBrowserRow(f, rows[i], control: i > 0);
        Assert.Equal(count, SelectedLayerIds(f).Length);
        return rows.Select(r => r.Layer).ToArray();
    }

    private static void ClickBrowserLayerName(UiSmokeWindow f, ILayer layer, bool control = false, bool right = false)
    {
        var row = LayerBrowser(f).Rows.OfType<ObjectBrowserLayerRowViewModel>().Single(r => r.Layer == layer);
        var list = LayerList(f);
        list.ScrollIntoView(row); f.Flush();
        var label = list.ContainerFromItem(row)!.GetVisualDescendants().OfType<TextBlock>()
            .Single(text => text.Classes.Contains("layer-name"));
        var point = label.TranslatePoint(new Avalonia.Point(label.Bounds.Width / 2, label.Bounds.Height / 2), f.Window)!.Value;
        var modifiers = control ? RawInputModifiers.Control : RawInputModifiers.None;
        var button = right ? MouseButton.Right : MouseButton.Left;
        if (control) f.Window.KeyPress(Key.LeftCtrl, modifiers, PhysicalKey.ControlLeft, null);
        try
        {
            f.Window.MouseMove(point, modifiers);
            f.Window.MouseDown(point, button, modifiers);
            f.Window.MouseUp(point, button, modifiers);
        }
        finally
        {
            if (control) f.Window.KeyRelease(Key.LeftCtrl, RawInputModifiers.None, PhysicalKey.ControlLeft, null);
        }
        f.Flush();
    }

    private static void AssertLayerNameSelection(UiSmokeWindow f, params ILayer[] layers)
    {
        Assert.Equal(layers.Select(l => l.Id).Order(), SelectedLayerIds(f));
        foreach (var row in LayerBrowser(f).Rows.OfType<ObjectBrowserLayerRowViewModel>())
        {
            var container = Assert.IsType<ListBoxItem>(LayerList(f).ContainerFromItem(row));
            Assert.Equal(layers.Contains(row.Layer), container.IsSelected);
            Assert.Equal(layers.Contains(row.Layer), container.Classes.Contains(":selected"));
        }
    }

    private static ILayer[] CreateBrowserLayersWithPointer(UiSmokeWindow f, int count)
    {
        var button = f.Window.FindControl<ObjectBrowserControl>("ObjectBrowserView")!.GetVisualDescendants()
            .OfType<Button>().Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Nouveau calque");
        while (f.Model.Document.Layers.Count < count)
        {
            var point = button.TranslatePoint(new Avalonia.Point(button.Bounds.Width / 2, button.Bounds.Height / 2), f.Window)!.Value;
            f.Window.MouseDown(point, MouseButton.Left); f.Window.MouseUp(point, MouseButton.Left); f.Flush();
        }
        return f.Model.Document.Layers.ToArray();
    }

    [Fact]
    public Task BrowserLayerNamePointerControlClickTogglesAndPlainClickReplacesSelection() => Run(f =>
    {
        var layers = CreateBrowserLayersWithPointer(f, 3);
        var history = f.Model.Document.History.UndoCount;
        ClickBrowserLayerName(f, layers[0]);
        AssertLayerNameSelection(f, layers[0]);
        Assert.Same(layers[0], f.Model.Document.ActiveLayer);
        ClickBrowserLayerName(f, layers[1], control: true);
        AssertLayerNameSelection(f, layers[0], layers[1]);
        Assert.Same(layers[1], f.Model.Document.ActiveLayer);
        ClickBrowserLayerName(f, layers[1], control: true);
        AssertLayerNameSelection(f, layers[0]);
        Assert.Same(layers[0], f.Model.Document.ActiveLayer);
        ClickBrowserLayerName(f, layers[2]);
        AssertLayerNameSelection(f, layers[2]);
        Assert.Same(layers[2], f.Model.Document.ActiveLayer);
        Assert.Equal(history, f.Model.Document.History.UndoCount);
        Assert.Equal(layers, f.Model.Document.Layers);
        Assert.Empty(f.Model.GetAllShapes());
    });

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public Task BrowserLayerNamePointerSelectionSurvivesRefresh(int count) => Run(f =>
    {
        var layers = CreateBrowserLayersWithPointer(f, count);
        for (var i = 0; i < count; i++) ClickBrowserLayerName(f, layers[i], control: i > 0);
        var history = f.Model.Document.History.UndoCount;
        for (var i = 0; i < 3; i++)
        {
            LayerBrowser(f).RefreshTree(); f.Flush();
            AssertLayerNameSelection(f, layers);
            Assert.Same(layers[^1], f.Model.Document.ActiveLayer);
        }
        // The reconstructed editor must still forward Ctrl+click exactly once.
        ClickBrowserLayerName(f, layers[^1], control: true);
        AssertLayerNameSelection(f, layers[..^1]);
        Assert.Equal(history, f.Model.Document.History.UndoCount);
        Assert.Equal(layers, f.Model.Document.Layers);
    });

    [Fact]
    public Task BrowserLayerNamePointerRightClickPreservesMultipleSelection() => Run(f =>
    {
        var layers = CreateBrowserLayersWithPointer(f, 2);
        ClickBrowserLayerName(f, layers[0]);
        ClickBrowserLayerName(f, layers[1], control: true);
        var history = f.Model.Document.History.UndoCount;
        ClickBrowserLayerName(f, layers[0], right: true);
        AssertLayerNameSelection(f, layers);
        Assert.Same(layers[1], f.Model.Document.ActiveLayer);
        LayerBrowser(f).RefreshTree(); f.Flush();
        AssertLayerNameSelection(f, layers);
        Assert.Equal(history, f.Model.Document.History.UndoCount);
    });

    [Fact]
    public Task BrowserLayerNamePointerMixedSelectionPreservesObjectsRenderingAndHistory() => Run(f =>
    {
        f.Create(ShapeType.Rectangle, "toolbar");
        var shape = Assert.Single(f.Model.GetAllShapes());
        var state = ShapeStateCapture.Capture(shape);
        var layers = CreateBrowserLayersWithPointer(f, 2);
        var history = f.Model.Document.History.UndoCount;
        ClickBrowserLayerName(f, layers[0]);
        ClickBrowserLayerName(f, layers[1], control: true);
        ClickBrowserRow(f, LayerBrowser(f).Rows.OfType<ObjectBrowserShapeRowViewModel>().Single(r => r.Shape == shape), control: true);
        AssertLayerNameSelection(f, layers);
        Assert.Same(shape, Assert.Single(f.Selection.GetSelectedShapes()));
        LayerBrowser(f).RefreshTree(); f.Flush();
        ClickBrowserLayerName(f, layers[1], control: true);
        AssertLayerNameSelection(f, layers[0]);
        Assert.Same(shape, Assert.Single(LayerList(f).SelectedItems!.OfType<ObjectBrowserShapeRowViewModel>()).Shape);
        Assert.Same(shape, Assert.Single(f.Selection.GetSelectedShapes()));
        Assert.True(state.StateEquals(ShapeStateCapture.Capture(shape)));
        Assert.Same(shape, Assert.Single(layers[0].Shapes));
        Assert.Empty(layers[1].Shapes);
        Assert.Equal(history, f.Model.Document.History.UndoCount);
        f.AssertRendered(shape);
    });

    [Fact]
    public Task BrowserLayerNamePointerKeepsNameEditingAvailable() => Run(f =>
    {
        var layers = CreateBrowserLayersWithPointer(f, 2);
        ClickBrowserLayerName(f, layers[0]);
        f.Window.KeyPress(Key.F2, RawInputModifiers.None, PhysicalKey.F2, null);
        f.Window.KeyRelease(Key.F2, RawInputModifiers.None, PhysicalKey.F2, null);
        f.Flush();
        var row = LayerBrowser(f).Rows.OfType<ObjectBrowserLayerRowViewModel>().Single(r => r.Layer == layers[0]);
        var editor = LayerList(f).ContainerFromItem(row)!.GetVisualDescendants().OfType<TextBox>().Single();
        Assert.True(editor.IsFocused);
        f.Window.KeyPress(Key.A, RawInputModifiers.Control, PhysicalKey.A, null);
        f.Window.KeyRelease(Key.A, RawInputModifiers.None, PhysicalKey.A, null);
        f.Window.KeyTextInput("Calque renommé"); f.Flush();
        Assert.Equal("Calque renommé", editor.Text);
        f.Window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        f.Window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        f.Flush();
        Assert.Equal("Calque renommé", layers[0].Name);
        AssertLayerNameSelection(f, layers[0]);
        ClickBrowserLayerName(f, layers[1], control: true);
        AssertLayerNameSelection(f, layers);
    });

    [Fact]
    public Task BrowserLayerNamePointerDoesNotTurnLayerButtonsIntoSelectionGestures() => Run(f =>
    {
        var layers = CreateBrowserLayersWithPointer(f, 2);
        ClickBrowserLayerName(f, layers[0]);
        ClickBrowserLayerName(f, layers[1], control: true);
        var row = LayerBrowser(f).Rows.OfType<ObjectBrowserLayerRowViewModel>().Single(r => r.Layer == layers[0]);
        var button = LayerList(f).ContainerFromItem(row)!.GetVisualDescendants().OfType<Button>()
            .Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Visibilité dans l’atelier");
        var point = button.TranslatePoint(new Avalonia.Point(button.Bounds.Width / 2, button.Bounds.Height / 2), f.Window)!.Value;
        var history = f.Model.Document.History.UndoCount;
        f.Window.MouseDown(point, MouseButton.Left); f.Window.MouseUp(point, MouseButton.Left); f.Flush();
        Assert.False(layers[0].IsVisible);
        AssertLayerNameSelection(f, layers);
        Assert.Same(layers[1], f.Model.Document.ActiveLayer);
        Assert.Equal(history + 1, f.Model.Document.History.UndoCount);
        f.Command("edit.undo");
        Assert.True(layers[0].IsVisible);
        AssertLayerNameSelection(f, layers);
    });

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public Task BrowserLayerSelectionSurvivesRepeatedRebuilds(int count) => Run(f =>
    {
        var layers = SelectBrowserLayers(f, count);
        var expected = layers.Select(l => l.Id).Order().ToArray();
        var before = f.Model.Document.History.UndoCount;
        for (var i = 0; i < 3; i++)
        {
            LayerBrowser(f).RefreshTree(); f.Flush();
            Assert.Equal(expected, SelectedLayerIds(f));
            Assert.Same(layers[^1], f.Model.Document.ActiveLayer);
            Assert.All(LayerList(f).SelectedItems!.Cast<object>(), row => Assert.Contains(row, LayerList(f).Items));
        }
        Assert.Equal(before, f.Model.Document.History.UndoCount);
    });

    [Fact]
    public Task BrowserLayerSelectionRestoresMixedObjectsSeparately() => Run(f =>
    {
        f.Create(ShapeType.Rectangle, "toolbar");
        f.Create(ShapeType.Circle, "toolbar");
        var shapes = f.Model.GetAllShapes().ToArray();
        var layers = SelectBrowserLayers(f, 2);
        foreach (var shape in shapes)
            ClickBrowserRow(f, LayerBrowser(f).Rows.OfType<ObjectBrowserShapeRowViewModel>().Single(r => r.Shape == shape), control: true);
        Assert.Equal(shapes.ToHashSet(), f.Selection.GetSelectedShapes().ToHashSet());
        var active = f.Model.Document.ActiveLayer;
        var states = ShapeStateCapture.CaptureMany(shapes);
        LayerBrowser(f).RefreshTree(); f.Flush();
        Assert.Equal(layers.Select(l => l.Id).Order(), SelectedLayerIds(f));
        Assert.Equal(shapes.ToHashSet(), LayerList(f).SelectedItems!.OfType<ObjectBrowserShapeRowViewModel>().Select(r => r.Shape).ToHashSet());
        Assert.Equal(shapes.ToHashSet(), f.Selection.GetSelectedShapes().ToHashSet());
        Assert.Same(active, f.Model.Document.ActiveLayer);
        Assert.True(ShapeStateCapture.Equivalent(states, ShapeStateCapture.CaptureMany(shapes)));
        foreach (var shape in shapes) f.AssertRendered(shape);
    });

    [Fact]
    public Task BrowserLayerSelectionDoesNotReactivateLastSelectedLayerOnRefresh() => Run(f =>
    {
        var layers = SelectBrowserLayers(f, 3);
        LayerBrowser(f).SetActiveLayer(layers[0]);
        LayerBrowser(f).RefreshTree(); f.Flush();
        Assert.Equal(layers.Select(l => l.Id).Order(), SelectedLayerIds(f));
        Assert.Same(layers[0], f.Model.Document.ActiveLayer);
        Assert.Single(LayerBrowser(f).Rows.OfType<ObjectBrowserLayerRowViewModel>(), r => r.ActiveState);
    });

    [Fact]
    public Task BrowserLayerSelectionDropsDeletedIdsAndKeepsRemainingLayers() => Run(f =>
    {
        var layers = SelectBrowserLayers(f, 3);
        LayerBrowser(f).RemoveLayer(layers[1]); f.Flush();
        var remaining = new[] { layers[0].Id, layers[2].Id }.Order().ToArray();
        Assert.Equal(remaining, SelectedLayerIds(f));
        LayerBrowser(f).RefreshTree(); f.Flush();
        Assert.Equal(remaining, SelectedLayerIds(f));
        f.Command("edit.undo");
        Assert.Contains(layers[1], f.Model.Document.Layers);
        Assert.Equal(remaining, SelectedLayerIds(f));
        f.Command("edit.redo");
        Assert.DoesNotContain(layers[1], f.Model.Document.Layers);
        Assert.Equal(remaining, SelectedLayerIds(f));
    });

    [Fact]
    public Task BrowserLayerSelectionSurvivesLayerHistoryRefresh() => Run(f =>
    {
        var layers = SelectBrowserLayers(f, 2);
        var expected = layers.Select(l => l.Id).Order().ToArray();
        var before = f.Model.Document.History.UndoCount;
        f.Command("layer.locked");
        Assert.True(layers[1].IsLocked);
        Assert.Equal(expected, SelectedLayerIds(f));
        Assert.Equal(before + 1, f.Model.Document.History.UndoCount);
        f.Command("edit.undo");
        Assert.False(layers[1].IsLocked);
        Assert.Equal(expected, SelectedLayerIds(f));
        f.Command("edit.redo");
        Assert.True(layers[1].IsLocked);
        Assert.Equal(expected, SelectedLayerIds(f));
    });

    [Fact]
    public Task BrowserLayerSelectionSurvivesRightClick() => Run(f =>
    {
        var layers = SelectBrowserLayers(f, 2);
        ClickBrowserRow(f, LayerBrowser(f).Rows.OfType<ObjectBrowserLayerRowViewModel>().First(), right: true);
        Assert.Equal(layers.Select(l => l.Id).Order(), SelectedLayerIds(f));
        LayerBrowser(f).RefreshTree(); f.Flush();
        Assert.Equal(layers.Select(l => l.Id).Order(), SelectedLayerIds(f));
    });

    [Fact]
    public Task BrowserLayerSelectionPreservesClickOrderAcrossRefreshAndMixedSelection() => Run(f =>
    {
        f.Create(ShapeType.Rectangle, "toolbar");
        var shape = Assert.Single(f.Model.GetAllShapes());
        var layers = SelectBrowserLayers(f, 2);
        var rows = LayerBrowser(f).Rows.OfType<ObjectBrowserLayerRowViewModel>().ToArray();
        ClickBrowserRow(f, rows[1]);
        ClickBrowserRow(f, rows[0], control: true);
        Assert.Same(layers[0], f.Model.Document.ActiveLayer);
        LayerBrowser(f).RefreshTree(); f.Flush();
        Assert.Equal(new[] { layers[1].Id, layers[0].Id }, LayerList(f).SelectedItems!.OfType<ObjectBrowserLayerRowViewModel>().Select(r => r.Layer.Id));
        ClickBrowserRow(f, LayerBrowser(f).Rows.OfType<ObjectBrowserShapeRowViewModel>().Single(r => r.Shape == shape), control: true);
        Assert.Same(layers[0], f.Model.Document.ActiveLayer);
        Assert.Equal(2, SelectedLayerIds(f).Length);
    });

    [Fact]
    public Task BrowserLayerSelectionHonorsExplicitDeselectionBeforeRefresh() => Run(f =>
    {
        var layers = SelectBrowserLayers(f, 2);
        ClickBrowserRow(f, LayerBrowser(f).Rows.OfType<ObjectBrowserLayerRowViewModel>().First(), control: true);
        LayerBrowser(f).RefreshTree(); f.Flush();
        Assert.Equal(new[] { layers[1].Id }, SelectedLayerIds(f));
        ClickBrowserRow(f, LayerBrowser(f).Rows.OfType<ObjectBrowserLayerRowViewModel>().Last(), control: true);
        LayerBrowser(f).RefreshTree(); f.Flush();
        Assert.Empty(SelectedLayerIds(f));
    });

    [Fact]
    public Task BrowserLayerSelectionSurvivesGroupingAndGroupExpansion() => Run(f =>
    {
        f.Create(ShapeType.Rectangle, "toolbar");
        f.Create(ShapeType.Circle, "toolbar");
        var shapes = f.Model.GetAllShapes().ToArray();
        var before = ShapeStateCapture.CaptureMany(shapes);
        var layers = SelectBrowserLayers(f, 2);
        f.Command("selection.selectAll");
        f.Window.UiCommands.GroupSelection.Execute(null); f.Flush();
        var group = Assert.IsAssignableFrom<IGroupShape>(Assert.Single(layers[0].Shapes));
        Assert.Equal(layers.Select(l => l.Id).Order(), SelectedLayerIds(f));
        Assert.Equal(shapes, group.Children);
        LayerBrowser(f).ToggleGroup(group); f.Flush();
        LayerBrowser(f).ToggleGroup(group); f.Flush();
        Assert.Equal(layers.Select(l => l.Id).Order(), SelectedLayerIds(f));
        f.Command("edit.undo");
        Assert.True(ShapeStateCapture.Equivalent(before, ShapeStateCapture.CaptureMany(shapes)));
        Assert.Equal(layers.Select(l => l.Id).Order(), SelectedLayerIds(f));
        foreach (var shape in shapes) f.AssertRendered(shape);
        f.Command("edit.redo");
        Assert.Same(group, Assert.Single(layers[0].Shapes));
        Assert.Equal(layers.Select(l => l.Id).Order(), SelectedLayerIds(f));
    });

    [Fact]
    public Task BrowserLayerSelectionSurvivesObjectSelectionSynchronization() => Run(f =>
    {
        f.Create(ShapeType.Rectangle, "toolbar");
        var shape = Assert.Single(f.Model.GetAllShapes());
        var layers = SelectBrowserLayers(f, 2);
        f.Selection.DeselectAll(); f.Selection.Select(shape); f.Flush();
        Assert.Equal(layers.Select(l => l.Id).Order(), SelectedLayerIds(f));
        Assert.Same(shape, Assert.Single(LayerList(f).SelectedItems!.OfType<ObjectBrowserShapeRowViewModel>()).Shape);
        f.AssertRendered(shape);
    });
}
