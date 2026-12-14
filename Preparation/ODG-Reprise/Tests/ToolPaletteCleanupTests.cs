// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Views;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

[Collection("Avalonia controls")]
public class ToolPaletteCleanupTests(UiSmokeSession runtime) : IClassFixture<UiSmokeSession>
{
    [Fact]
    public async Task ToolsTabIsAbsentAndExistingObjectAndContextMenusKeepAllArrangements()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        await runtime.Session.Dispatch(() =>
        {
            using var fixture = new UiSmokeWindow();
            var dock = fixture.Window.FindControl<DockWorkspace>("DockShell")!;
            Assert.False(dock.Panels.ContainsKey("editing"));
            Assert.DoesNotContain(dock.Layout.Panels, p => p.Id == "editing");
            Assert.Null(fixture.Window.FindControl<ToolPaletteControl>("EditingToolPalette"));
            Assert.Null(fixture.Window.UiCommands.FindCommand("workspace.panel.editing"));
            fixture.Create(ShapeType.Rectangle, "palette"); fixture.Create(ShapeType.Ellipse, "palette"); fixture.Create(ShapeType.Triangle, "palette");
            var shapes = fixture.Model.Document.ActiveLayer.Shapes.ToArray();
            for (var i = 0; i < shapes.Length; i++) shapes[i].MoveTo(100 + i * i * 110 + i * 60, 100 + i * i * 80 + i * 40);
            fixture.Model.Document.NotifyModified(); fixture.Command("selection.selectAll");
            foreach (var pair in new[] { ("ObjectAlignMenu", "AlignContextMenu", 6), ("ObjectDistributeMenu", "DistributeContextMenu", 4) })
            {
                var main = fixture.Window.FindControl<MenuItem>(pair.Item1)!.Items.OfType<MenuItem>().ToArray();
                var context = fixture.Viewport.FindControl<MenuItem>(pair.Item2)!.Items.OfType<MenuItem>().ToArray();
                Assert.Equal(pair.Item3, main.Length); Assert.Equal(main.Length, context.Length);
                for (var i = 0; i < main.Length; i++)
                {
                    Assert.Same(main[i].Command, context[i].Command);
                    foreach (var item in new[] { main[i], context[i] })
                    {
                        Assert.True(item.Command!.CanExecute(null));
                        var before = shapes.Select(s => s.GetWorldBounds()).ToArray();
                        item.Command.Execute(null); fixture.Flush();
                        if (!before.SequenceEqual(shapes.Select(s => s.GetWorldBounds()))) fixture.Command("edit.undo");
                        Assert.Equal(before, shapes.Select(s => s.GetWorldBounds()).ToArray());
                    }
                }
            }
            Assert.NotNull(fixture.Window.UiCommands.DeleteSelection);
            Assert.NotNull(fixture.Window.UiCommands.DuplicateSelection);
            fixture.Command("edit.duplicate");
            Assert.Equal(6, fixture.Model.Document.ActiveLayer.Shapes.Count);
            fixture.Command("edit.undo");
            Assert.Equal(3, fixture.Model.Document.ActiveLayer.Shapes.Count);
            fixture.Command("selection.selectAll"); fixture.Command("edit.delete");
            Assert.Empty(fixture.Model.Document.ActiveLayer.Shapes);
            fixture.Command("edit.undo");
            Assert.Equal(3, fixture.Model.Document.ActiveLayer.Shapes.Count);
            var zoom = fixture.Viewport.ViewportState.Zoom;
            fixture.Window.UiCommands.ZoomIn.Execute(null); Assert.True(fixture.Viewport.ViewportState.Zoom > zoom);
            fixture.Window.UiCommands.ZoomOut.Execute(null); Assert.Equal(zoom, fixture.Viewport.ViewportState.Zoom, 8);
        }, timeout.Token);
    }

    [Fact]
    public async Task LegacySavedToolsPanelIsDiscardedWithoutChangingOtherPanels()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        await runtime.Session.Dispatch(() =>
        {
            using var fixture = new UiSmokeWindow();
            var layout = OpenDarkLivery.Candidate.Services.WorkspaceLayout.Default();
            layout.Panels.Add(new("editing", OpenDarkLivery.Candidate.Services.DockSide.Left, 2, true));
            layout.Active[OpenDarkLivery.Candidate.Services.DockSide.Left] = "editing";
            var restored = System.Text.Json.JsonSerializer.Deserialize<OpenDarkLivery.Candidate.Services.WorkspaceLayout>(System.Text.Json.JsonSerializer.Serialize(layout))!;
            var dock = fixture.Window.FindControl<DockWorkspace>("DockShell")!;
            dock.Restore(restored);
            Assert.DoesNotContain(dock.Layout.Panels, p => p.Id == "editing");
            Assert.Equal("objects", dock.Layout.Active[OpenDarkLivery.Candidate.Services.DockSide.Left]);
            foreach (var id in new[] { "objects", "shapes", "properties", "colors", "creations", "library" })
            {
                dock.ShowPanel(id); fixture.Flush(); Assert.True(dock.IsPanelPresented(id));
            }
            Assert.Null(fixture.Window.UiCommands.FindCommand("workspace.panel.editing"));
        }, timeout.Token);
    }

    [Fact]
    public async Task CreationPaletteAndCreationsMenuRemainAvailable()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        await runtime.Session.Dispatch(() =>
        {
            using var fixture = new UiSmokeWindow();
            var creation = fixture.Window.FindControl<ToolPaletteControl>("CreationToolPalette")!;
            Assert.True(creation.FindControl<StackPanel>("CreationTools")!.IsVisible);
            Assert.Same(fixture.Window.UiCommands.CreateShape, creation.CreateShapeCommand);
            fixture.Create(ShapeType.Rectangle, "palette"); fixture.Create(ShapeType.Ellipse, "menu");
            Assert.Equal(2, fixture.Model.Document.ActiveLayer.Shapes.Count);
            Assert.True(fixture.Window.UiCommands.FindCommand("creations.open")!.CanExecute(null));
            fixture.Command("creations.open");
            Assert.NotNull(fixture.Window.FindControl<MenuItem>("CreationsMenu"));
        }, timeout.Token);
    }
}
