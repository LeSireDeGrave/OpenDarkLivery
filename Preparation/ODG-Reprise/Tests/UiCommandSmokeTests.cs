// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.ViewModels;
using OpenDarkLivery.Candidate.Views;
using Xunit;
using WorldPoint = OpenDarkLivery.Candidate.Core.Point;

[assembly: AvaloniaTestApplication(typeof(OpenDarkLivery.Candidate.Tests.UiSmokeApplication))]
[assembly: AvaloniaTestIsolation(AvaloniaTestIsolationLevel.PerTest)]

namespace OpenDarkLivery.Candidate.Tests;

public sealed class UiSmokeApplication : App
{
    private static readonly AsyncLocal<bool> LoadPreferences = new();

    internal static async Task DispatchWithPreferences(Action test, CancellationToken cancellationToken)
    {
        LoadPreferences.Value = true;
        await HeadlessUnitTestSession.GetOrStartForAssembly(typeof(UiSmokeApplication).Assembly).Dispatch(test, cancellationToken);
    }

    public override void Initialize()
    {
        if (LoadPreferences.Value)
        {
            base.Initialize();
            return;
        }

        var resources = typeof(App).GetMethod("!XamlIlPopulateTrampoline",
            BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
            ?? throw new InvalidOperationException("The production Avalonia resources could not be loaded.");
        resources.Invoke(null, [this]);
        // UI assertions use the French product captions. Previously hard-coded
        // dialogs hid App.axaml's English resource default from these tests.
        SetLanguage("fr");
        RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Light;
    }
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<UiSmokeApplication>()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
        .UseSkia().WithInterFont();
}

public sealed class UiSmokeSession
{
    // Keep platform dispatch on one thread while creating a fresh application for each dispatch.
    internal HeadlessUnitTestSession Session => HeadlessUnitTestSession.GetOrStartForAssembly(typeof(UiSmokeSession).Assembly);
}

[Collection("Avalonia controls")]
public sealed partial class UiCommandSmokeTests : IClassFixture<UiSmokeSession>
{
    private readonly UiSmokeSession _runtime;
    public UiCommandSmokeTests(UiSmokeSession runtime) => _runtime = runtime;
    private async Task Run(Action<UiSmokeWindow> test, [System.Runtime.CompilerServices.CallerMemberName] string testName = "")
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var parameters = TestOutput.Parameters(test);
        await _runtime.Session.Dispatch(() => { using var output = TestOutput.Enter(typeof(UiCommandSmokeTests).FullName + "." + testName, parameters); using var fixture = new UiSmokeWindow(); test(fixture); }, timeout.Token);
    }

    [Theory]
    [InlineData("toolbar")] [InlineData("palette")] [InlineData("menu")]
    public Task LineCommandCreatesVisibleLineImmediately(string access) => Run(f =>
    {
        f.Create(ShapeType.Line, access);
        var line = Assert.IsAssignableFrom<ILineShape>(Assert.Single(f.Model.GetAllShapes()));
        f.AssertRendered(line);
    });
    [Theory]
    [InlineData("toolbar")] [InlineData("palette")] [InlineData("menu")]
    public Task EllipseCommandCreatesVisibleEllipseWithSelectionAndHistory(string access) => Run(f =>
    {
        f.Create(ShapeType.Ellipse, access);
        var ellipse = Assert.IsType<EllipseShape>(Assert.Single(f.Model.GetAllShapes()));
        Assert.Equal(ShapeType.Ellipse, ellipse.Type);
        Assert.Equal(80d, ellipse.Width);
        Assert.Equal(60d, ellipse.Height);
        Assert.Contains(ellipse, f.Model.Document.ActiveLayer.Shapes);
        f.Click(f.Ink(ellipse));
        Assert.Same(ellipse, Assert.Single(f.Selection.GetSelectedShapes()));
        f.AssertRendered(ellipse);
        f.Command("edit.undo"); Assert.Empty(f.Model.GetAllShapes());
        f.Command("edit.redo"); Assert.Same(ellipse, Assert.Single(f.Model.GetAllShapes()));
        f.AssertRendered(ellipse);
    });
    public static System.Collections.Generic.IEnumerable<object[]> LineCases()
    {
        foreach (var access in new[] { "toolbar", "palette", "menu" })
        foreach (var show in new[] { false, true })
        foreach (var snap in new[] { false, true })
        foreach (var angle in new[] { 0d, 45, 90, 44.6, 89.6, 37.4 })
            yield return new object[] { access, show, snap, angle };
    }
    [Theory] [MemberData(nameof(LineCases))]
    public Task LineEndpointPointerGesture(string access, bool show, bool snap, double angle) => Run(f =>
    {
        f.Options(show, snap);
        f.Create(ShapeType.Line, access);
        var line = Assert.IsAssignableFrom<ILineShape>(Assert.Single(f.Model.GetAllShapes()));
        f.Click(new WorldPoint(line.PositionX, line.PositionY));
        Assert.Contains(line, f.Selection.GetSelectedShapes());
        var anchor = line.Points[0];
        var target = new WorldPoint(anchor.X + 70 * Math.Cos(angle * Math.PI / 180), anchor.Y + 70 * Math.Sin(angle * Math.PI / 180));
        f.Drag(line.Points[1], target);
        Assert.Equal(anchor, line.Points[0]);
        var expected = OpenDarkLivery.Candidate.Viewport.LineAngularConstraint.Apply(anchor, target, false, f.Preferences.LineAngularConstraint).Target;
        Assert.Equal(expected.X, line.Points[1].X, 6); Assert.Equal(expected.Y, line.Points[1].Y, 6);
        Assert.Single(f.Model.GetAllShapes()); f.AssertRendered(line);
        var after = ShapeStateCapture.Capture(line);
        f.Command("edit.undo"); f.Command("edit.redo");
        Assert.True(after.StateEquals(ShapeStateCapture.Capture(line)));
    });
    public static System.Collections.Generic.IEnumerable<object[]> CreationCases()
    {
        foreach (var type in new[] { ShapeType.Line, ShapeType.Rectangle, ShapeType.Circle, ShapeType.Ellipse,
            ShapeType.Triangle, ShapeType.Diamond, ShapeType.RegularPolygon, ShapeType.Star, ShapeType.Spiral, ShapeType.Text, ShapeType.Path })
        foreach (var access in new[] { "toolbar", "palette", "menu" })
        {
            if (type == ShapeType.Path && access == "menu") continue;
            if (type == ShapeType.Text && access == "menu") continue;
            yield return new object[] { type, access };
        }
    }
    [Theory] [MemberData(nameof(CreationCases))]
    public Task CreationSelectionMoveResizeRotationHistory(ShapeType type, string access) => Run(f =>
    {
        f.Create(type, access);
        if (type == ShapeType.Text) { f.Click(new WorldPoint(120, 120)); f.Key(Key.Escape); }
        if (type == ShapeType.Path)
        {
            f.Click(new WorldPoint(100, 100)); f.Drag(new WorldPoint(160, 130), new WorldPoint(170, 155));
            f.Key(Key.Enter);
        }
        var shape = Assert.Single(f.Model.GetAllShapes()); Assert.Equal(type, shape.Type);
        Assert.Contains(shape, f.Model.Document.ActiveLayer.Shapes);
        if (shape is ITypedPathShape path) Assert.Contains(path.Segments, segment => segment is PathCubicBezierSegment);
        f.AssertRendered(shape);
        var hit = f.Ink(shape); f.Click(hit); Assert.Contains(shape, f.Selection.GetSelectedShapes());
        var before = ShapeStateCapture.Capture(shape);
        if (type is ShapeType.Path or ShapeType.Text) Thread.Sleep(550); // Separate a drag from the preceding selection click.
        f.Drag(hit, new WorldPoint(hit.X + 11, hit.Y + 7));
        Assert.False(before.StateEquals(ShapeStateCapture.Capture(shape)));
        f.Command("edit.undo"); Assert.True(before.StateEquals(ShapeStateCapture.Capture(shape)));
        foreach (var rotate in new[] { false, true })
        {
            var layout = OpenDarkLivery.Candidate.Viewport.TransformationOverlayLayoutCalculator.Calculate(shape, f.Viewport.ViewportState);
            var kind = type == ShapeType.Line ? OpenDarkLivery.Candidate.Viewport.TransformationHandleKind.LineEnd :
                rotate ? OpenDarkLivery.Candidate.Viewport.TransformationHandleKind.Rotation :
                type == ShapeType.Spiral ? OpenDarkLivery.Candidate.Viewport.TransformationHandleKind.SpiralEndRadius :
                OpenDarkLivery.Candidate.Viewport.TransformationHandleKind.SouthEast;
            var screen = layout.Handles.Single(h => h.Kind == kind).Center;
            var start = f.Viewport.ViewportState.ScreenToWorld(screen);
            var initial = ShapeStateCapture.Capture(shape);
            f.Drag(new WorldPoint(start.X, start.Y), new WorldPoint(start.X + 22, start.Y + 17));
            Assert.False(initial.StateEquals(ShapeStateCapture.Capture(shape)), $"{type}: {(rotate ? "rotation" : "resize")}");
            f.ExactUndoRedo(shape, initial); f.AssertRendered(shape);
            f.Command("edit.undo"); Assert.True(initial.StateEquals(ShapeStateCapture.Capture(shape)));
        }
        f.Command("edit.undo"); Assert.Empty(f.Model.GetAllShapes());
        f.Command("edit.redo"); Assert.Same(shape, Assert.Single(f.Model.GetAllShapes())); f.AssertRendered(shape);
    });

    [Theory] [InlineData(ShapeType.Line)] [InlineData(ShapeType.Rectangle)] [InlineData(ShapeType.Circle)]
    public Task ConversionPointerResizeNodesHistory(ShapeType type) => Run(f =>
    {
        f.Create(type, "toolbar"); var original = Assert.Single(f.Model.GetAllShapes());
        f.Click(f.Ink(original)); f.Command("path.convert"); Assert.Empty(f.Window.OwnedWindows);
        var path = Assert.IsAssignableFrom<ITypedPathShape>(Assert.Single(f.Model.GetAllShapes()));
        f.AssertRendered(path);
        var hit = f.Ink(path); Thread.Sleep(550);
        var before = ShapeStateCapture.Capture(path);
        f.Drag(hit, new WorldPoint(hit.X + 13, hit.Y + 9));
        Assert.False(before.StateEquals(ShapeStateCapture.Capture(path)));
        f.ExactUndoRedo(path, before);
        before = ShapeStateCapture.Capture(path);
        var handle = OpenDarkLivery.Candidate.Viewport.TransformationOverlayLayoutCalculator.Calculate(path, f.Viewport.ViewportState)
            .Handles.Single(h => h.Kind == OpenDarkLivery.Candidate.Viewport.TransformationHandleKind.SouthEast).Center;
        var world = f.Viewport.ViewportState.ScreenToWorld(handle);
        f.Drag(new WorldPoint(world.X, world.Y), new WorldPoint(world.X + 20, world.Y + 12));
        Assert.False(before.StateEquals(ShapeStateCapture.Capture(path)));
        f.ExactUndoRedo(path, before); f.AssertRendered(path);
        hit = f.Ink(path); Thread.Sleep(550); f.Click(hit); f.Click(hit);
        Assert.NotNull(typeof(MainWindow).GetField("_pathNodeEditing", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(f.Window));
        // Pointer input is world-space; rigid Path drags retain native node coordinates.
        var node = AffineGeometry.ToWorld(path, path.Nodes[0].Position); before = ShapeStateCapture.Capture(path);
        f.Drag(node, new WorldPoint(node.X + 9, node.Y + 7));
        Assert.False(before.StateEquals(ShapeStateCapture.Capture(path)));
        f.ExactUndoRedo(path, before); f.AssertRendered(path);
    });
    [Fact]
    public Task TextOnPathCommandDetachHistory() => Run(f =>
    {
        f.Create(ShapeType.Circle, "toolbar"); var support = Assert.Single(f.Model.GetAllShapes());
        f.Create(ShapeType.Text, "toolbar"); f.Click(new WorldPoint(90, 90)); f.Key(Key.Escape);
        var text = Assert.IsAssignableFrom<ITextShape>(f.Model.GetAllShapes().Single(s => s.Type == ShapeType.Text));
        f.Command("selection.selectAll"); f.Command("text.path.Place");
        Assert.NotNull(((TextShape)text).PathBinding); f.AssertRendered(text);
        f.Key(Key.Escape); f.Click(f.Ink(support));
        var beforeSupport = ShapeStateCapture.Capture(support);
        var hit = f.Ink(support); f.Drag(hit, new WorldPoint(hit.X + 17, hit.Y + 13));
        Assert.False(beforeSupport.StateEquals(ShapeStateCapture.Capture(support)));
        f.ExactUndoRedo(support, beforeSupport);
        f.Click(f.Ink(text)); f.Command("text.path.Remove");
        Assert.NotNull(((TextShape)text).PathBinding!.InternalPath); f.AssertRendered(text);
        var detached = ShapeStateCapture.Capture(text);
        f.Command("edit.undo"); Assert.Equal(support.Id, ((TextShape)text).PathBinding!.SupportId);
        f.Command("edit.redo"); Assert.True(detached.StateEquals(ShapeStateCapture.Capture(text))); f.AssertRendered(text);
    });
    [Theory] [InlineData(15d, false)] [InlineData(30d, false)] [InlineData(45d, false)]
    [InlineData(15d, true)] [InlineData(30d, true)] [InlineData(45d, true)]
    public Task AngleStepMenuAndShift(double step, bool shift) => Run(f =>
    {
        var item = f.Window.GetLogicalDescendants().OfType<MenuItem>().Single(m => Equals(m.Tag, step.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        f.MenuClick(item); Assert.Equal(step, f.Preferences.LineAngularConstraint.IncrementDegrees);
        f.Create(ShapeType.Line, "toolbar"); var line = Assert.IsAssignableFrom<ILineShape>(Assert.Single(f.Model.GetAllShapes()));
        f.Click(f.Ink(line)); var anchor = line.Points[0]; var raw = shift ? 22 : step - .4;
        var target = new WorldPoint(anchor.X + 70 * Math.Cos(raw * Math.PI / 180), anchor.Y + 70 * Math.Sin(raw * Math.PI / 180));
        if (shift) f.Window.KeyPress(Key.LeftShift, RawInputModifiers.Shift, PhysicalKey.ShiftLeft, null);
        f.Drag(line.Points[1], target, shift ? RawInputModifiers.Shift : RawInputModifiers.None);
        if (shift) f.Window.KeyRelease(Key.LeftShift, RawInputModifiers.None, PhysicalKey.ShiftLeft, null);
        Assert.Equal(shift ? 15 : step, line.AngleDegrees, 6); f.AssertRendered(line);
    });
    [Fact]
    public Task LineProducesPixelsInActualWindow() => Run(f =>
    {
        f.Create(ShapeType.Line, "toolbar"); var line = Assert.Single(f.Model.GetAllShapes());
        f.AssertRendered(line);
        using var visible = f.Window.CaptureRenderedFrame(); Assert.NotNull(visible);
        var visual = f.Viewport.FindControl<Canvas>("DrawingSurface")!.Children.Single(c => ReferenceEquals(c.Tag, line));
        visual.IsVisible = false; f.Flush();
        using var hidden = f.Window.CaptureRenderedFrame(); Assert.NotNull(hidden);
        using var a = new MemoryStream(); using var b = new MemoryStream(); visible.Save(a, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default); hidden.Save(b, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        Assert.False(a.ToArray().SequenceEqual(b.ToArray()), "Removing the line visual must remove rendered pixels.");
    });

}

internal sealed class UiSmokeWindow : IDisposable
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly string _layout = Path.Combine(CandidatePaths.DataDirectory, "smoke-layout-" + Guid.NewGuid() + ".json");
    public MainWindow Window { get; }
    private object Workshops => typeof(MainWindow).GetField("_workshops", Private)!.GetValue(Window)!;
    internal MainWindow ActiveWorkshop => (MainWindow)Workshops.GetType().GetField("Active", Private)!.GetValue(Workshops)!;
    public MainWindowViewModel Model => (MainWindowViewModel)Window.DataContext!;
    public CanvasViewportControl Viewport => Window.FindControl<CanvasViewportControl>("CanvasViewport")!;
    public UiSmokeWindow()
    {
        Window = new MainWindow { WindowState = WindowState.Normal, Width = 1400, Height = 1000 };
        typeof(MainWindow).GetField("_workspaceLayoutStore", Private)!.SetValue(Window, new WorkspaceLayoutStore(_layout));
        // Native bridge and close confirmation are OS shell concerns. Input,
        // commands, layout, selection and rendering remain the production code.
        Window.Opened -= (EventHandler)typeof(MainWindow).GetMethod("OnWindowOpened", Private)!.CreateDelegate(typeof(EventHandler), Window);
        Window.Closing -= (EventHandler<WindowClosingEventArgs>)typeof(MainWindow).GetMethod("OnWindowClosing", Private)!.CreateDelegate(typeof(EventHandler<WindowClosingEventArgs>), Window);
        Window.UiCommands.TryExecute("workspace.layout.reset");
        // Existing scenarios exercise the reversible "do not ask" route. The 014A
        // editor scenarios explicitly enable the automatic settings dialog.
        Window.FindControl<DockWorkspace>("DockShell")!.Layout.ShowImageImportDialog=false;
        Window.Show(); Flush(); Viewport.FitWorkspace(); Flush();
    }
    private bool _choosingOpenBrowser;
    internal Action? OpenBrowserOpened { get; set; }
    public void Flush()
    {
        using(var phase=InteractionPerformance.Measure("Headless.DispatcherJobs")) Dispatcher.UIThread.RunJobs();
        using(var phase=InteractionPerformance.Measure("Headless.WindowLayout")) Window.UpdateLayout();
        using(var phase=InteractionPerformance.Measure("Headless.RenderTick")) AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        if (!_choosingOpenBrowser && OpenBrowserOpened != null &&
            Window.OwnedWindows.OfType<ImportBrowserWindow>().Any(b => b.Purpose == FileBrowserPurpose.Open))
        {
            _choosingOpenBrowser = true;
            try { OpenBrowserOpened(); } finally { _choosingOpenBrowser = false; }
        }
    }
    public void Create(ShapeType type, string access)
    {
        if (access == "toolbar")
        {
            var command = Window.UiCommands.FindCommand("create." + type.ToString().ToLowerInvariant());
            Assert.NotNull(command);
            var toolbar = Window.FindControl<ResponsiveToolBar>("MainToolBar")!;
            var button = toolbar.GetVisualDescendants().OfType<Button>().Single(b => ReferenceEquals(b.Command, command));
            var point = button.TranslatePoint(new Avalonia.Point(button.Bounds.Width / 2, button.Bounds.Height / 2), Window)!.Value;
            Window.MouseDown(point, MouseButton.Left); Window.MouseUp(point, MouseButton.Left);
        }
        else if (access == "palette")
        {
            var palette = Window.FindControl<ToolPaletteControl>("CreationToolPalette")!;
            var button = palette.GetLogicalDescendants().OfType<Button>().Single(b => Equals(b.CommandParameter, type));
            Assert.Same(Window.UiCommands.CreateShape, button.Command);
            typeof(Button).GetMethod("OnClick", Private)!.Invoke(button, null);
        }
        else
        {
            var menu = access == "context"
                ? Viewport.FindControl<MenuItem>("Create" + type + "ContextMenuItem")!
                : Window.GetLogicalDescendants().OfType<MenuItem>().Single(m => Equals(m.CommandParameter, type));
            Assert.Same(Window.UiCommands.CreateShape, menu.Command);
            if (access == "context")
            {
                var point = Screen(new WorldPoint(50, 50));
                Window.MouseDown(point, MouseButton.Right); Window.MouseUp(point, MouseButton.Right); Flush();
                Assert.True(Viewport.InteractionSurface.ContextMenu!.IsOpen);
            }
            ClickMenu(menu);
        }
        Flush();
    }
    public void AssertRendered(IShape shape)
    {
        Flush();
        var drawing = Viewport.FindControl<Canvas>("DrawingSurface")!;
        var visual = Assert.Single(drawing.Children, c => ReferenceEquals(c.Tag, shape));
        Assert.True(shape.IsVisible);
        Assert.All(new[] { shape.PositionX, shape.PositionY, shape.Width, shape.Height }, n => Assert.True(double.IsFinite(n)));
        Assert.True(visual.IsVisible); Assert.True(visual.Opacity > 0);
        Assert.True(double.IsFinite(visual.Bounds.Width + visual.Bounds.Height));
        Assert.True(visual.Bounds.Width > 0 || visual.Bounds.Height > 0);
        var geometry = visual is VectorTextControl text ? text.GlyphGeometry
            : visual is Avalonia.Controls.Shapes.Shape native ? native.RenderedGeometry : null;
        Assert.NotNull(geometry);
        Assert.True(double.IsFinite(geometry.Bounds.Width + geometry.Bounds.Height));
        Assert.True(geometry.Bounds.Width > 0 || geometry.Bounds.Height > 0, "The visual must contain nonempty geometry.");

    }

    public void ExactUndoRedo(IShape shape, IShapeStateSnapshot before)
    {
        var after = ShapeStateCapture.Capture(shape); Command("edit.undo");
        Assert.True(before.StateEquals(ShapeStateCapture.Capture(shape)), $"Before: {before}\nRestored: {ShapeStateCapture.Capture(shape)}"); Command("edit.redo");
        Assert.True(after.StateEquals(ShapeStateCapture.Capture(shape)));
    }
    public UserEditingPreferences Preferences => (UserEditingPreferences)typeof(MainWindow).GetField("_editingPreferences", Private)!.GetValue(Window)!;
    public OpenDarkLivery.Candidate.Core.Services.ISelectionService Selection => (OpenDarkLivery.Candidate.Core.Services.ISelectionService)typeof(MainWindow).GetField("_selectionService", Private)!.GetValue(Window)!;
    public Avalonia.Point Screen(WorldPoint world) => Viewport.InteractionSurface.TranslatePoint(Viewport.ViewportState.WorldToScreen(new Avalonia.Point(world.X, world.Y)), Window)!.Value;
    public void Click(WorldPoint world) { Window.MouseDown(Screen(world), MouseButton.Left); Window.MouseUp(Screen(world), MouseButton.Left); Flush(); }
    public void Drag(WorldPoint start, WorldPoint end, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        Window.MouseDown(Screen(start), MouseButton.Left, modifiers); Window.MouseMove(Screen(end), RawInputModifiers.LeftMouseButton | modifiers);
        Window.MouseUp(Screen(end), MouseButton.Left, modifiers); Flush();
    }
    public void Key(Key key) { Window.KeyPress(key, RawInputModifiers.None, PhysicalKey.None, null); Window.KeyRelease(key, RawInputModifiers.None, PhysicalKey.None, null); Flush(); }
    public void MenuClick(MenuItem item) { typeof(MenuItem).GetMethod("Avalonia.Controls.IMenuItem.RaiseClick", Private)!.Invoke(item, null); Flush(); }
    internal Action? ImportBrowserOpened { get; set; }
    public void ClickMenu(MenuItem item)
    {
        foreach (var parent in item.GetLogicalAncestors().OfType<MenuItem>().Reverse()) { parent.IsSubMenuOpen = true; Flush(); }
        var top = TopLevel.GetTopLevel(item)!; Assert.NotNull(top);
        var point = item.TranslatePoint(new Avalonia.Point(item.Bounds.Width / 2, item.Bounds.Height / 2), top)!.Value;
        top.MouseMove(point); top.MouseDown(point, MouseButton.Left); top.MouseUp(point, MouseButton.Left); Flush();
        if(item.Name=="ImportFileMenu")ImportBrowserOpened?.Invoke();
    }
    public void Options(bool show, bool snap)
    {
        var display = Window.FindControl<MenuItem>("ShowAnglesMenuItem")!;
        var constraint = Window.FindControl<MenuItem>("SnapAnglesMenuItem")!;
        if (display.IsChecked != show) ClickMenu(display);
        if (constraint.IsChecked != snap) ClickMenu(constraint);
        Assert.Equal(show, Preferences.EditingGuides.ShowAngles);
        Assert.Equal(snap, Preferences.LineAngularConstraint.IsEnabled);
        Assert.Equal(show, Viewport.ShowsAngles);
    }
    public void Confirm(string label)
    {
        var dialog = Assert.Single(Window.OwnedWindows);
        var button = dialog.GetLogicalDescendants().OfType<Button>().Single(b => Equals(b.Content, label));
        typeof(Button).GetMethod("OnClick", Private)!.Invoke(button, null); Flush();
    }
    public void Command(string id) { Assert.True(Window.UiCommands.TryExecute(id), id); Flush(); }
    public WorldPoint Ink(IShape shape)
    {
        var bounds = shape is TextShape { PathVisualState: { } path } ? path.Bounds : shape.GetWorldBounds();
        for (int y = 1; y < 100; y++) for (int x = 1; x < 100; x++)
        {
            var p = new WorldPoint(bounds.MinX + bounds.Width * x / 100d, bounds.MinY + bounds.Height * y / 100d);
            if (ShapeHitTester.HitTest(shape, p, .1) &&
                Viewport.HitTestTransformationHandle(Viewport.ViewportState.WorldToScreen(new Avalonia.Point(p.X, p.Y))) == OpenDarkLivery.Candidate.Viewport.TransformationHandleKind.None) return p;
        }
        return shape.Points[0];
    }
    public void Dispose()
    {
        var group = Workshops;
        var pages = (System.Collections.Generic.List<MainWindow>)group.GetType().GetField("Pages", Private)!.GetValue(group)!;
        group.GetType().GetField("ClosingAll", Private)!.SetValue(group, true);
        foreach (var page in pages.ToArray())
        {
            typeof(MainWindow).GetField("_allowWindowClose", Private)!.SetValue(page, true);
            page.Close();
        }
        Dispatcher.UIThread.RunJobs();
        // Layout evidence retained in the isolated candidate state directory.
    }
}
