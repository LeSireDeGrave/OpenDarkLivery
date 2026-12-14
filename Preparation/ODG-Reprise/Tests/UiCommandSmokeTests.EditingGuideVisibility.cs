// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Viewport;
using Xunit;
using WorldPoint = OpenDarkLivery.Candidate.Core.Point;
using LineVisual = Avalonia.Controls.Shapes.Line;
using EllipseVisual = Avalonia.Controls.Shapes.Ellipse;

namespace OpenDarkLivery.Candidate.Tests;

public sealed partial class UiCommandSmokeTests
{
    private static MenuItem GuideMenu(UiSmokeWindow f, string key, bool context = false) =>
        (context ? f.Viewport.FindControl<MenuItem>("EditingGuidesContextMenu")! : f.Window.FindControl<MenuItem>("EditingGuidesMenu")!)
        .Items.OfType<MenuItem>().Single(item => Equals(item.Tag, key));
    private static void GuideClick(UiSmokeWindow f, string key, bool context = false)
    {
        if (context)
        {
            var p = f.Screen(new WorldPoint(350, 300));
            f.Window.MouseDown(p, MouseButton.Right); f.Window.MouseUp(p, MouseButton.Right); f.Flush();
            Assert.True(f.Viewport.InteractionSurface.ContextMenu!.IsOpen);
        }
        f.MenuClick(GuideMenu(f, key, context));
        if (context) { f.Viewport.InteractionSurface.ContextMenu!.Close(); f.Flush(); }
    }
    private static byte[] GuideOverlayPixels(UiSmokeWindow f)
    {
        using var bitmap = new Avalonia.Media.Imaging.RenderTargetBitmap(new Avalonia.PixelSize(
            (int)f.Viewport.InteractionOverlayCanvas.Bounds.Width, (int)f.Viewport.InteractionOverlayCanvas.Bounds.Height));
        bitmap.Render(f.Viewport.InteractionOverlayCanvas);
        using var bytes = new MemoryStream(); bitmap.Save(bytes, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default); return bytes.ToArray();
    }

    [Theory]
    [InlineData("Frame")] [InlineData("Handles")] [InlineData("Pivot")] [InlineData("Distances")]
    public Task EditingGuideVisibilityIndependentSelectionVisualsAndMenus(string category) => Run(f =>
    {
        f.Create(ShapeType.Rectangle, "toolbar"); var shape = Assert.Single(f.Model.GetAllShapes()); f.Click(f.Ink(shape));
        var document = MergeDocumentState(f.Model.Document); var history = f.Model.Document.History.UndoCount;
        var baseline = GuideOverlayPixels(f); var count = f.Viewport.InteractionOverlayCanvas.Children.Count;
        var handle = TransformationOverlayLayoutCalculator.Calculate(shape, f.Viewport.ViewportState).Handles[0];
        var target = f.Viewport.HitTestTransformationHandle(handle.Center);
        GuideClick(f, category);
        Assert.False(GuideMenu(f, category).IsChecked); Assert.False(GuideMenu(f, category, true).IsChecked);
        Assert.True(f.Viewport.InteractionOverlayCanvas.Children.Count < count);
        Assert.False(baseline.SequenceEqual(GuideOverlayPixels(f)));
        Assert.Equal(target, f.Viewport.HitTestTransformationHandle(handle.Center));
        Assert.Equal(document, MergeDocumentState(f.Model.Document)); Assert.Equal(history, f.Model.Document.History.UndoCount);
        Assert.Same(shape, Assert.Single(f.Selection.GetSelectedShapes()));
        GuideClick(f, category, context: true);
        Assert.True(GuideMenu(f, category).IsChecked); Assert.True(GuideMenu(f, category, true).IsChecked);
        Assert.Equal(count, f.Viewport.InteractionOverlayCanvas.Children.Count);
        Assert.Equal(document, MergeDocumentState(f.Model.Document)); f.AssertRendered(shape);
    });

    [Theory]
    [InlineData("Nodes")] [InlineData("BezierHandles")] [InlineData("BezierLines")]
    public Task EditingGuideVisibilityBezierControlsIndependentAndRestoreWithoutStaleVisuals(string category) => Run(f =>
    {
        var path = new PathShape(new[] { new WorldPoint(80, 100), new WorldPoint(190, 100) }, false);
        path.SetSegmentCubicBezier(path.Segments[0].Id, new WorldPoint(100, 60), new WorldPoint(170, 150));
        f.Model.Document.ActiveLayer.AddShape(path); f.Flush(); f.Click(f.Ink(path)); f.Click(f.Ink(path));
        Assert.NotNull(typeof(MainWindow).GetField("_pathNodeEditing", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(f.Window));
        f.Click(new WorldPoint(135, 103.75)); // Cubic midpoint, away from nodes and controls.
        var canvas = f.Viewport.DrawingCanvas;
        var ellipseCount = canvas.Children.OfType<EllipseVisual>().Count(); var lineCount = canvas.Children.OfType<LineVisual>().Count();
        Assert.True(ellipseCount >= 4); Assert.True(lineCount >= 2);
        var document = MergeDocumentState(f.Model.Document); var history = f.Model.Document.History.UndoCount;
        for (var i = 0; i < 3; i++)
        {
            GuideClick(f, category);
            if (category == "BezierLines") { Assert.Equal(lineCount - 2, canvas.Children.OfType<LineVisual>().Count()); Assert.Equal(ellipseCount, canvas.Children.OfType<EllipseVisual>().Count()); }
            else { Assert.Equal(ellipseCount - 2, canvas.Children.OfType<EllipseVisual>().Count()); Assert.Equal(lineCount, canvas.Children.OfType<LineVisual>().Count()); }
            GuideClick(f, category);
            Assert.Equal(ellipseCount, canvas.Children.OfType<EllipseVisual>().Count()); Assert.Equal(lineCount, canvas.Children.OfType<LineVisual>().Count());
        }
        Assert.Equal(document, MergeDocumentState(f.Model.Document)); Assert.Equal(history, f.Model.Document.History.UndoCount);
    });

    [Theory]
    [InlineData("move")] [InlineData("resize")] [InlineData("rotate")] [InlineData("mirror.vertical")]
    public Task EditingGuideVisibilityHideAllKeepsGroupTransformsSelectionAndHistory(string operation) => Run(f =>
    {
        var layer = f.Model.Document.ActiveLayer;
        var a = MergeShape(layer, ShapeType.Rectangle, 80, 80); var b = MergeShape(layer, ShapeType.Circle, 180, 180); b.IsVisible = false;
        var group = new GroupingService().Group(layer, layer.Shapes.ToArray(), "Groupe");
        f.Flush(); f.Click(f.Ink(a)); var before = ShapeStateCapture.Capture(group);
        var history = f.Model.Document.History.UndoCount;
        GuideClick(f, "HideAll", context: true);
        Assert.Empty(f.Viewport.InteractionOverlayCanvas.Children); Assert.Equal(history, f.Model.Document.History.UndoCount);
        GroupInvariantGesture(f, group, a, operation);
        Assert.False(before.StateEquals(ShapeStateCapture.Capture(group)));
        f.ExactUndoRedo(group, before); Assert.False(f.Preferences.EditingGuides.ShowHandles);
        Assert.False(b.IsVisible); Assert.Empty(f.Viewport.InteractionOverlayCanvas.Children);
        GuideClick(f, "ShowAll"); Assert.NotEmpty(f.Viewport.InteractionOverlayCanvas.Children);
    });

    [Fact]
    public Task EditingGuideVisibilityAllSelectionToolZoomPanAndSnapSettingsRemainIndependent() => Run(f =>
    {
        f.Create(ShapeType.Rectangle, "toolbar"); var a = Assert.Single(f.Model.GetAllShapes());
        var b = MergeShape(f.Model.Document.ActiveLayer, ShapeType.Circle, 220, 220); f.Flush(); f.Click(f.Ink(a));
        f.Command("guides.angularSnap"); Assert.False(f.Preferences.LineAngularConstraint.IsEnabled);
        var history = f.Model.Document.History.UndoCount; GuideClick(f, "HideAll");
        f.Click(f.Ink(b)); Assert.Same(b, Assert.Single(f.Selection.GetSelectedShapes()));
        Assert.Empty(f.Viewport.InteractionOverlayCanvas.Children);
        f.Viewport.ZoomIn(); f.Flush(); f.Viewport.ZoomOut(); f.Flush();
        var p = f.Screen(new WorldPoint(300, 280));
        f.Window.MouseDown(p, MouseButton.Middle); f.Window.MouseMove(p + new Avalonia.Point(25, 15), RawInputModifiers.MiddleMouseButton);
        f.Window.MouseUp(p + new Avalonia.Point(25, 15), MouseButton.Middle); f.Flush();
        Assert.Empty(f.Viewport.InteractionOverlayCanvas.Children); Assert.Equal(history, f.Model.Document.History.UndoCount);
        f.Create(ShapeType.Line, "toolbar"); Assert.False(f.Preferences.EditingGuides.ShowNodes);
        GuideClick(f, "ShowAll", context: true); Assert.False(f.Preferences.LineAngularConstraint.IsEnabled);
        foreach (var key in new[] { "Frame", "Handles", "Nodes", "BezierHandles", "BezierLines", "Alignment", "Angles", "Distances", "Pivot" })
        { Assert.True(GuideMenu(f, key).IsChecked); Assert.True(GuideMenu(f, key, true).IsChecked); }
    });

    [Theory]
    [InlineData(false, false)] [InlineData(true, false)] [InlineData(false, true)] [InlineData(true, true)]
    public Task EditingGuideVisibilityHiddenAnglesKeepRealPointerSnap(bool hidden, bool distancesHidden) => Run(f =>
    {
        f.Create(ShapeType.Line, "toolbar"); var line = Assert.IsAssignableFrom<ILineShape>(Assert.Single(f.Model.GetAllShapes())); f.Click(f.Ink(line));
        if (hidden) GuideClick(f, "Angles");
        if (distancesHidden) GuideClick(f, "Distances");
        var anchor = line.Points[0]; var angle = 44.6 * Math.PI / 180;
        var target = new WorldPoint(anchor.X + 70 * Math.Cos(angle), anchor.Y + 70 * Math.Sin(angle));
        var p = f.Screen(line.Points[1]); f.Window.MouseDown(p, MouseButton.Left);
        f.Window.MouseMove(f.Screen(target), RawInputModifiers.LeftMouseButton); f.Flush();
        Assert.Equal(45, line.AngleDegrees, 6);
        var labels = f.Viewport.InteractionOverlayCanvas.Children.OfType<Border>().Select(b => b.Child).OfType<TextBlock>();
        Assert.True(hidden != labels.Any(label => label.Text?.Contains("°") == true),
            $"hidden={hidden}, show={f.Viewport.ShowsAngles}, children={string.Join(",", f.Viewport.InteractionOverlayCanvas.Children.Select(c => c.GetType().Name))}, labels={string.Join(";", labels.Select(l => l.Text))}");
        Assert.Equal(!distancesHidden, labels.Any(label => label.Text?.Contains("mm") == true));
        f.Window.MouseUp(f.Screen(target), MouseButton.Left); f.Flush();
        Assert.Equal(45, line.AngleDegrees, 6); Assert.Equal(!hidden, f.Preferences.EditingGuides.ShowAngles);
    });

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public Task EditingGuideVisibilityHiddenAlignmentKeepsPointerSnapping(bool hidden) => Run(f =>
    {
        var a = MergeShape(f.Model.Document.ActiveLayer, ShapeType.Rectangle, 80, 80);
        var b = MergeShape(f.Model.Document.ActiveLayer, ShapeType.Rectangle, 180, 180);
        f.Flush(); f.Click(f.Ink(a)); if (hidden) GuideClick(f, "Alignment");
        var ink = f.Ink(a); var target = new WorldPoint(ink.X + 99.8, ink.Y + 35);
        f.Window.MouseDown(f.Screen(ink), MouseButton.Left); f.Window.MouseMove(f.Screen(target), RawInputModifiers.LeftMouseButton); f.Flush();
        Assert.Equal(b.PositionX, a.PositionX, 6);
        var vertical = f.Viewport.InteractionOverlayCanvas.Children.OfType<LineVisual>().Where(l => l.StartPoint.X == l.EndPoint.X && l.StartPoint.Y == 0).ToArray();
        Assert.True(hidden != (vertical.Length > 0),
            $"hidden={hidden}, show={f.Preferences.EditingGuides.ShowAlignment}, lines={string.Join(";", f.Viewport.InteractionOverlayCanvas.Children.OfType<LineVisual>().Select(l => l.StartPoint + " -> " + l.EndPoint))}");
        f.Window.MouseUp(f.Screen(target), MouseButton.Left); f.Flush();
        Assert.Equal(b.PositionX, a.PositionX, 6);
        Assert.Equal(!hidden, f.Preferences.EditingGuides.ShowAlignment);
    });

    [Fact]
    public Task EditingGuideVisibilityHiddenBezierDragAndReloadKeepDocumentAndPreferences() => Run(f =>
    {
        var path = new PathShape(new[] { new WorldPoint(80, 100), new WorldPoint(190, 100) }, false);
        path.SetSegmentCubicBezier(path.Segments[0].Id, new WorldPoint(100, 60), new WorldPoint(170, 150));
        f.Model.Document.ActiveLayer.AddShape(path); f.Flush(); f.Click(f.Ink(path)); f.Click(f.Ink(path));
        f.Click(new WorldPoint(135, 103.75));
        var document = MergeDocumentState(f.Model.Document); var history = f.Model.Document.History.UndoCount;
        GuideClick(f, "HideAll"); Assert.Equal(document, MergeDocumentState(f.Model.Document));
        Assert.Equal(history, f.Model.Document.History.UndoCount);
        var before = ShapeStateCapture.Capture(path);
        f.Drag(new WorldPoint(100, 60), new WorldPoint(110, 50));
        Assert.False(before.StateEquals(ShapeStateCapture.Capture(path))); f.ExactUndoRedo(path, before);
        Assert.Empty(f.Viewport.DrawingCanvas.Children.OfType<EllipseVisual>());
        var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".odl");
        try
        {
            var store = new OdlFileStore();
            store.SaveAsync(file,OdlGraphMapper.Capture((Document)f.Model.Document),null).GetAwaiter().GetResult();
            var loaded = store.LoadAsync(file).GetAwaiter().GetResult().Project.Document;
            Assert.Equal(MergeDocumentState(f.Model.Document), MergeDocumentState(loaded));
            using var archive = ZipFile.OpenRead(file);
            foreach (var entry in archive.Entries.Where(e => e.FullName.EndsWith(".json",StringComparison.Ordinal)))
            {
                using var reader = new StreamReader(entry.Open());
                Assert.DoesNotContain("EditingGuides",reader.ReadToEnd(),StringComparison.OrdinalIgnoreCase);
            }
        }
        finally { File.Delete(file); }
        Assert.False(f.Preferences.EditingGuides.ShowBezierHandles);
        GuideClick(f, "ShowAll"); Assert.True(f.Viewport.DrawingCanvas.Children.OfType<EllipseVisual>().Count() >= 4);
    });

    [Fact]
    public Task EditingGuideVisibilityMeasurementRemainsActiveAndResumesWithoutStaleMarks() => Run(f =>
    {
        var original = MergeDocumentState(f.Model.Document); var history = f.Model.Document.History.UndoCount;
        f.Command("tool.measure"); f.Click(new WorldPoint(80, 80));
        f.Window.MouseMove(f.Screen(new WorldPoint(150, 140))); f.Flush();
        Assert.NotEmpty(f.Viewport.InteractionOverlayCanvas.Children);
        f.Command("guides.visibility.Angles");
        Assert.DoesNotContain(f.Viewport.InteractionOverlayCanvas.Children.OfType<Border>().Select(b => b.Child).OfType<TextBlock>(), t => t.Text?.Contains("°") == true);
        f.Command("guides.visibility.HideAll"); Assert.True(f.Viewport.IsMeasuring);
        Assert.Empty(f.Viewport.InteractionOverlayCanvas.Children);
        f.Window.MouseMove(f.Screen(new WorldPoint(160, 150))); f.Flush();
        Assert.Empty(f.Viewport.InteractionOverlayCanvas.Children);
        f.Command("guides.visibility.ShowAll"); Assert.True(f.Viewport.IsMeasuring);
        var count = f.Viewport.InteractionOverlayCanvas.Children.Count; Assert.True(count > 0);
        f.Command("guides.visibility.HideAll"); f.Command("guides.visibility.ShowAll");
        Assert.Equal(count, f.Viewport.InteractionOverlayCanvas.Children.Count);
        Assert.Equal(original, MergeDocumentState(f.Model.Document)); Assert.Equal(history, f.Model.Document.History.UndoCount);
        f.Key(Key.Escape);
    });
}
