// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia.Controls;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.ViewModels;
using OpenDarkLivery.Candidate.Viewport;
using Xunit;
using WorldPoint = OpenDarkLivery.Candidate.Core.Point;

namespace OpenDarkLivery.Candidate.Tests;

public sealed partial class UiCommandSmokeTests
{
    private static ShapePropertiesViewModel Properties(UiSmokeWindow f) =>
        (ShapePropertiesViewModel)typeof(MainWindow).GetField("_shapeProperties", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(f.Window)!;

    [Theory] [InlineData("menu")] [InlineData("context")] [InlineData("properties")] [InlineData("navigator")]
    public Task GlobalLockUsesOneStateAcrossAllUiAccesses(string access) => Run(f =>
    {
        f.Create(ShapeType.Rectangle, "toolbar"); var shape = Assert.Single(f.Model.GetAllShapes()); f.Click(f.Ink(shape));
        var command = f.Window.UiCommands.FindCommand("object.lock")!;
        var main = f.Window.FindControl<MenuItem>("LockSelectionMenu")!;
        var context = f.Viewport.FindControl<MenuItem>("LockSelectionContextMenu")!;
        Assert.Same(command, main.Command); Assert.Same(command, context.Command); Assert.Same(command, Properties(f).LockSelectionCommand);
        var browser = (ObjectBrowserViewModel)typeof(MainWindow).GetField("_objectBrowser", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(f.Window)!;
        if (access == "menu") f.MenuClick(main);
        else if (access == "context") f.MenuClick(context);
        else if (access == "properties") Properties(f).LockSelectionCommand!.Execute(null);
        else browser.ToggleLocked(shape);
        f.Flush(); Assert.True(shape.IsLocked); Assert.Equal("Sélection verrouillée", Properties(f).LockStateText);
        Assert.True(Assert.Single(browser.Rows.OfType<ObjectBrowserShapeRowViewModel>()).LockedState);
        var before = ShapeStateCapture.Capture(shape);
        f.Command("selection.clear"); f.Click(f.Ink(shape)); Assert.Contains(shape, f.Selection.GetSelectedShapes());
        var hit = f.Ink(shape); f.Drag(hit, new WorldPoint(hit.X + 20, hit.Y + 10));
        Properties(f).Width = "140"; Properties(f).PositionX = "25"; Properties(f).RotationDegrees = "45";
        f.Window.UiCommands.DeleteSelection.Execute(null);
        Assert.Same(shape, Assert.Single(f.Model.GetAllShapes())); Assert.True(before.StateEquals(ShapeStateCapture.Capture(shape)));
        f.AssertRendered(shape); f.Command("object.unlock"); Assert.False(shape.IsLocked);
        f.Command("edit.undo"); Assert.True(shape.IsLocked); f.Command("edit.redo"); Assert.False(shape.IsLocked);
    });

    [Theory]
    [InlineData(ShapeEditingLocks.Position)] [InlineData(ShapeEditingLocks.Dimensions)]
    [InlineData(ShapeEditingLocks.Rotation)] [InlineData(ShapeEditingLocks.Pivot)] [InlineData(ShapeEditingLocks.Geometry)]
    public Task PartialLocksBlockTheirPropertyAndKeepOtherActionsAvailable(ShapeEditingLocks part) => Run(f =>
    {
        f.Create(ShapeType.Rectangle, "toolbar"); var shape = Assert.Single(f.Model.GetAllShapes()); f.Click(f.Ink(shape));
        var props = Properties(f);
        switch (part) { case ShapeEditingLocks.Position: props.PositionLocked = true; break; case ShapeEditingLocks.Dimensions: props.DimensionsLocked = true; break;
            case ShapeEditingLocks.Rotation: props.RotationLocked = true; break; case ShapeEditingLocks.Pivot: props.PivotLocked = true; break; default: props.GeometryLocked = true; break; }
        Assert.Equal(part, shape.EditingLocks); var before = ShapeStateCapture.Capture(shape);
        if (part == ShapeEditingLocks.Position) props.PositionX = "20";
        if (part == ShapeEditingLocks.Dimensions) props.Width = "150";
        if (part == ShapeEditingLocks.Rotation) props.RotationDegrees = "45";
        if (part == ShapeEditingLocks.Pivot) props.SetRotationPivotAnchor(RotationPivotAnchor.TopLeft);
        if (part == ShapeEditingLocks.Geometry) Assert.False(f.Window.UiCommands.TryExecute("path.convert"));
        Assert.True(before.StateEquals(ShapeStateCapture.Capture(shape)));
        if (part != ShapeEditingLocks.Position) props.PositionX = (shape.PositionX + 10).ToString(System.Globalization.CultureInfo.InvariantCulture);
        else props.Width = "100";
        Assert.False(before.StateEquals(ShapeStateCapture.Capture(shape)));
        f.ExactUndoRedo(shape, before);
        f.Command("object.lock"); f.Command("object.unlock"); Assert.Equal(part, shape.EditingLocks);
    });

    [Fact]
    public Task PositionLockedResizeKeepsCenterWhileDimensionsChange() => Run(f =>
    {
        f.Create(ShapeType.Rectangle, "toolbar"); var shape = Assert.Single(f.Model.GetAllShapes()); f.Click(f.Ink(shape));
        Properties(f).PositionLocked = true; var before = ShapeStateCapture.Capture(shape);
        var center = new WorldPoint(shape.PositionX, shape.PositionY); var width = shape.Width;
        var handle = TransformationOverlayLayoutCalculator.Calculate(shape, f.Viewport.ViewportState).Handles.Single(h => h.Kind == TransformationHandleKind.SouthEast).Center;
        var start = f.Viewport.ViewportState.ScreenToWorld(handle);
        f.Drag(new WorldPoint(start.X, start.Y), new WorldPoint(start.X + 20, start.Y + 15));
        Assert.Equal(center, new WorldPoint(shape.PositionX, shape.PositionY)); Assert.NotEqual(width, shape.Width);
        f.ExactUndoRedo(shape, before);
    });

    [Theory]
    [InlineData(ShapeEditingLocks.Dimensions, TransformationHandleKind.SouthEast)]
    [InlineData(ShapeEditingLocks.Rotation, TransformationHandleKind.Rotation)]
    [InlineData(ShapeEditingLocks.Pivot, TransformationHandleKind.RotationPivot)]
    public Task PartialLocksRejectPointerMutationWithoutHistory(ShapeEditingLocks part, TransformationHandleKind kind) => Run(f =>
    {
        f.Create(ShapeType.Rectangle, "toolbar"); var shape = Assert.Single(f.Model.GetAllShapes()); f.Click(f.Ink(shape));
        new ShapeLockService(f.Model.Document).Set(new[] { shape }, true, part); f.Flush();
        var state = ShapeStateCapture.Capture(shape); var count = f.Model.Document.History.UndoCount;
        var screen = TransformationOverlayLayoutCalculator.Calculate(shape, f.Viewport.ViewportState).Handles.Single(h => h.Kind == kind).Center;
        var start = f.Viewport.ViewportState.ScreenToWorld(screen);
        f.Drag(new WorldPoint(start.X, start.Y), new WorldPoint(start.X + 30, start.Y + 20));
        Assert.True(state.StateEquals(ShapeStateCapture.Capture(shape))); Assert.Equal(count, f.Model.Document.History.UndoCount);
        if (part == ShapeEditingLocks.Dimensions)
        {
            Properties(f).RotationDegrees = "35"; Assert.Equal(35, shape.RotationDegrees);
            f.ExactUndoRedo(shape, state);
        }
    });

    [Theory] [InlineData(false)] [InlineData(true)]
    public Task PathGlobalAndGeometryLocksBlockNodesAndControlPoints(bool global) => Run(f =>
    {
        f.Create(ShapeType.Path, "toolbar"); f.Click(new WorldPoint(100, 100)); f.Drag(new WorldPoint(150, 130), new WorldPoint(165, 145)); f.Key(Avalonia.Input.Key.Enter);
        var path = Assert.IsAssignableFrom<ITypedPathShape>(Assert.Single(f.Model.GetAllShapes()));
        f.Selection.Select(path); f.Command("path.nodes.edit");
        new ShapeLockService(f.Model.Document).Set(new[] { path }, true, global ? ShapeEditingLocks.None : ShapeEditingLocks.Geometry); f.Flush();
        var state = ShapeStateCapture.Capture(path); var history = f.Model.Document.History.UndoCount;
        Assert.False(f.Window.UiCommands.TryExecute("path.nodes.edit"));
        Assert.False(f.Window.UiCommands.TryExecute("path.node.Smooth"));
        Assert.False(f.Window.UiCommands.TryExecute("path.segment.cubic"));
        Assert.False(f.Window.UiCommands.TryExecute("path.closed.toggle"));
        var cubic = Assert.IsType<PathCubicBezierSegment>(Assert.Single(path.Segments));
        if (global)
            foreach (var point in new[] { path.Nodes[0].Position, cubic.Control1, cubic.Control2 })
                f.Drag(point, new WorldPoint(point.X + 8, point.Y + 6));
        Assert.True(state.StateEquals(ShapeStateCapture.Capture(path))); Assert.Equal(history, f.Model.Document.History.UndoCount);
    });

    [Fact]
    public Task GroupAndMultipleLayersShowMixedStateWithoutChangingLayerLocks() => Run(f =>
    {
        var doc = f.Model.Document; var second = new Layer("Second"); doc.AddLayer(second);
        var a = ShapeCatalog.CreateDefault(ShapeType.Rectangle, new WorldPoint(80, 80));
        var b = ShapeCatalog.CreateDefault(ShapeType.Circle, new WorldPoint(140, 140));
        var group = new GroupShape(new[] { a }); doc.Layers[0].AddShape(group); second.AddShape(b);
        a.IsLocked = true; f.Selection.Select(a); f.Selection.AddToSelection(b); doc.NotifyModified(); f.Flush();
        Assert.Contains("MIXTE", Properties(f).LockStateText);
        f.Command("object.lock"); Assert.True(a.IsLocked); Assert.True(b.IsLocked); Assert.False(group.IsLocked);
        Assert.All(doc.Layers, layer => Assert.False(layer.IsLocked));
        f.Command("edit.undo"); Assert.True(a.IsLocked); Assert.False(b.IsLocked);
        f.Command("edit.redo"); Assert.True(a.IsLocked); Assert.True(b.IsLocked);
        f.Command("object.unlock");
        new ShapeLockService(doc).Set(new[] { group }, true); f.Selection.Select(a); f.Flush();
        Assert.Contains("hérité", Properties(f).LockStateText); Assert.False(Properties(f).CanChangePosition);
    });

    [Theory]
    [InlineData(ShapeType.Line)] [InlineData(ShapeType.RegularPolygon)] [InlineData(ShapeType.Star)]
    [InlineData(ShapeType.Spiral)] [InlineData(ShapeType.Ellipse)] [InlineData(ShapeType.Rectangle)]
    public Task PositionLockKeepsDimensionPropertiesAvailable(ShapeType type) => Run(f =>
    {
        f.Create(type, "palette"); var shape = Assert.Single(f.Model.GetAllShapes()); f.Click(f.Ink(shape));
        var props = Properties(f); props.PositionLocked = true;
        var center = new WorldPoint(shape.PositionX, shape.PositionY); var state = ShapeStateCapture.Capture(shape);
        switch (type)
        {
            case ShapeType.Line: props.Length = "120"; break;
            case ShapeType.RegularPolygon: props.PolygonOuterWidth = "120"; break;
            case ShapeType.Star: props.StarOuterWidth = "120"; break;
            case ShapeType.Spiral: props.EndRadius = "65"; break;
            default: props.Width = "120"; break;
        }
        Assert.True(props.CanChangeDimensions); Assert.False(state.StateEquals(ShapeStateCapture.Capture(shape)));
        Assert.Equal(center.X, shape.PositionX, 8); Assert.Equal(center.Y, shape.PositionY, 8); f.ExactUndoRedo(shape, state);
    });
}
