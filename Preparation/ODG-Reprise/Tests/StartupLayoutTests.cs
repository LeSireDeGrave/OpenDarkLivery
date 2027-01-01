// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

[Collection("Avalonia controls")]
public class StartupLayoutTests(UiSmokeSession runtime) : IClassFixture<UiSmokeSession>
{
    [Theory]
    [InlineData(640)]
    [InlineData(800)]
    [InlineData(1280)]
    [InlineData(1920)]
    [InlineData(2560)]
    public void ReferenceAllocationKeepsCanvasAndPropertiesWithinAvailableSpace(double width)
    {
        var layout = WorkspaceLayout.Startup(width);
        var allocation = WorkspaceAllocation.Calculate(width, 480, layout, DockSide.Right);
        Assert.True(allocation.Right > 0);
        Assert.True(allocation.CanvasWidth >= width * .62);
        Assert.InRange(allocation.Left + allocation.Right + allocation.CanvasWidth, width - .001, width + .001);
        Assert.Equal(0, allocation.Bottom);
        AssertReferenceToolbars(layout);
        Assert.DoesNotContain(layout.Panels, p => p.Id == "editing");
    }

    [Fact]
    public async Task FreshWindowsRestoreLayoutAndResetPreservesDocumentAndZoom()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        await runtime.Session.Dispatch(() =>
        {
            var path = Path.Combine(CandidatePaths.DataDirectory, "OpenDarkLivery.Candidate", "workspace-layout.json");
            var store = new WorkspaceLayoutStore(path);
            var old = WorkspaceLayout.Default();
            old.Show("properties", false); old.Move("objects", DockSide.Right);
            old.Toolbars = old.Toolbars.Select(t => t with { Dock = ToolbarDock.Left, Visible = false }).ToList();
            Assert.True(store.Save(old));
            // Inspect the actual constructor before the smoke fixture's reset.
            var first = new MainWindow();
            Assert.Equal(WindowState.Maximized, first.WindowState);
            var restored=first.FindControl<DockWorkspace>("DockShell")!.Layout;
            Assert.All(restored.Toolbars,t=>{Assert.Equal(ToolbarDock.Left,t.Dock);Assert.False(t.Visible);});
            Assert.Equal(DockSide.Right,restored.Panels.Single(p=>p.Id=="objects").Dock);
            Assert.False(restored.Panels.Single(p=>p.Id=="properties").Visible);
            first.Close();

            using (var fixture = new UiSmokeWindow())
            {
                var dock = fixture.Window.FindControl<DockWorkspace>("DockShell")!;
                AssertToolbarPositions(fixture);
                fixture.Create(ShapeType.Rectangle, "toolbar");
                var document = fixture.Model.Document;
                var shape = Assert.Single(document.ActiveLayer.Shapes);
                var history = document.History.UndoCount;
                var zoom = fixture.Viewport.ViewportState.Zoom;
                var origin = fixture.Viewport.ViewportState.ScreenOrigin;
                dock.MovePanel("properties", DockSide.Left);
                dock.Layout.LeftWidth = 310; dock.Layout.RightWidth = 350;
                dock.ShowPanel("library"); fixture.Flush();
                Assert.Equal(DockSide.Left, dock.Layout.Panels.Single(p => p.Id == "properties").Dock);
                Assert.Equal(310, dock.Layout.LeftWidth);
                Assert.True(store.Save(dock.Layout));
                fixture.Command("workspace.layout.reset");
                AssertReference(dock);
                // UiSmokeWindow redirects its store. Persist the reset to the constructor's test profile too.
                Assert.True(store.Save(dock.Layout));
                Assert.Same(document, fixture.Model.Document);
                Assert.Same(shape, Assert.Single(document.ActiveLayer.Shapes));
                Assert.Equal(history, document.History.UndoCount);
                Assert.Equal(zoom, fixture.Viewport.ViewportState.Zoom);
                Assert.Equal(origin, fixture.Viewport.ViewportState.ScreenOrigin);
                foreach (var width in new[] { 640, 800, 1280, 1920 })
                {
                    fixture.Window.Width = width; fixture.Window.Height = 600; fixture.Flush();
                    Assert.True(dock.Allocation.CanvasWidth > 0);
                    dock.ShowPanel("objects"); fixture.Flush(); Assert.True(dock.IsSidePresented(DockSide.Left));
                    dock.ShowPanel("properties"); fixture.Flush(); Assert.True(dock.IsSidePresented(DockSide.Right));
                    Assert.Null(fixture.Window.FindControl<ScrollViewer>("QuickPaletteScroll"));
                    var status = fixture.Window.FindControl<StatusBarControl>("WorkspaceStatusBar")!;
                    var canvasBottom = fixture.Viewport.TranslatePoint(new Avalonia.Point(0, fixture.Viewport.Bounds.Height), fixture.Window)!.Value.Y;
                    var statusTop = status.TranslatePoint(default(Avalonia.Point), fixture.Window)!.Value.Y;
                    // The canvas keeps its existing two-unit dock frame.
                    Assert.InRange(statusTop - canvasBottom, -.01, 2.01);
                    AssertToolbarPositions(fixture);
                }
            }
            var reopened = new MainWindow();
            AssertReference(reopened.FindControl<DockWorkspace>("DockShell")!);
            Assert.Equal(WindowState.Maximized, reopened.WindowState);
            reopened.Close();
        }, timeout.Token);
    }

    private static void AssertReference(DockWorkspace dock)
    {
        Assert.Empty(dock.HiddenSides);
        Assert.Equal("objects", dock.Layout.Active[DockSide.Left]);
        Assert.Equal("properties", dock.Layout.Active[DockSide.Right]);
        Assert.Contains(dock.Layout.Panels, p => p.Id == "properties" && p.Dock == DockSide.Right && p.Visible);
        Assert.DoesNotContain(dock.Layout.Panels, p => p.Id == "editing");
        AssertReferenceToolbars(dock.Layout);
    }

    private static void AssertReferenceToolbars(WorkspaceLayout layout)
    {
        Assert.Equal(ToolbarDock.Left, layout.Toolbars.Single(t => t.Id == "main").Dock);
        Assert.Equal(ToolbarDock.Right, layout.Toolbars.Single(t => t.Id == "context").Dock);
        Assert.All(layout.Toolbars, t => { Assert.True(t.Visible); Assert.True(t.InsidePanels); });
    }

    private static void AssertToolbarPositions(UiSmokeWindow fixture)
    {
        var main = fixture.Window.FindControl<ResponsiveToolBar>("MainToolBar")!.GetVisualAncestors().OfType<ToolbarFrame>().Single();
        var context = fixture.Window.FindControl<ResponsiveToolBar>("ContextToolBar")!.GetVisualAncestors().OfType<ToolbarFrame>().Single();
        Assert.True(main.IsVertical); Assert.True(context.IsVertical);
        var canvasStart = fixture.Viewport.TranslatePoint(default(Avalonia.Point), fixture.Window)!.Value;
        var canvasEnd = fixture.Viewport.TranslatePoint(new Avalonia.Point(fixture.Viewport.Bounds.Width, 0), fixture.Window)!.Value;
        var leftEnd = main.TranslatePoint(new Avalonia.Point(main.Bounds.Width, 0), fixture.Window)!.Value;
        var rightStart = context.TranslatePoint(default(Avalonia.Point), fixture.Window)!.Value;
        // Existing toolbar frames have a two-unit margin beside the canvas.
        Assert.InRange(leftEnd.X - canvasStart.X, -2.01, .01);
        Assert.InRange(rightStart.X - canvasEnd.X, -.01, 2.01);
    }
}
