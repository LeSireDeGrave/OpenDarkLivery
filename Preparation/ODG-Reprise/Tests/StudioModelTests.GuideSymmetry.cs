// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Services;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.ViewModels;
using OpenDarkLivery.Candidate.Viewport;
using OpenDarkLivery.Candidate.Views;
using Xunit;
using Pointer = Avalonia.Input.Pointer;

namespace OpenDarkLivery.Candidate.Tests;

public sealed partial class StudioModelTests
{
    [Fact]
    [Trait("Qualification", "GuideSymmetryWindows")]
    public async Task OrecaGuideSymmetryOnWindows()
    {
        var source = Environment.GetEnvironmentVariable("ODL_SYMMETRY_ORECA");
        var output = Environment.GetEnvironmentVariable("ODL_SYMMETRY_OUTPUT");
        if (!OperatingSystem.IsWindows() || source == null || output == null) return;
        Directory.CreateDirectory(output);
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                var previous = CandidatePaths.DataDirectory;
                CandidatePaths.UseDataDirectory(Path.Combine(output, "etat-isole"));
                try
                {
                    Program.BuildAvaloniaApp().AfterSetup(_ => Dispatcher.UIThread.Post(async () =>
                    {
                        var desktop = (IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!;
                        try { await Recipe((MainWindow)desktop.MainWindow!); }
                        catch (Exception error) { completion.TrySetException(error); }
                        finally { desktop.Shutdown(); }
                    }, DispatcherPriority.ApplicationIdle)).StartWithClassicDesktopLifetime([], ShutdownMode.OnExplicitShutdown);
                    completion.TrySetResult();
                }
                finally { CandidatePaths.UseDataDirectory(previous); }
            }
            catch (Exception error) { completion.TrySetException(error); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await completion.Task.WaitAsync(TimeSpan.FromMinutes(3));

        async Task Recipe(MainWindow window)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            App.SetLanguage("fr");
            window.WindowState = WindowState.Normal;
            window.Width = 1650;
            window.Height = 1050;
            window.OdlConfirmForTests = (_, _) => Task.FromResult(true);
            window.OdlMessageForTests = (title, message) => throw new IOException(title + " · " + message);
            await (Task)Call(window, "OpenOdlProjectAsync", source)!;
            await Layout(window);
            var document = DocumentOf(window);
            Assert.Equal("oreca_07", document.Livery!.Vehicle);
            var viewport = window.FindControl<CanvasViewportControl>("CanvasViewport")!;
            var vertical = Assert.Single(document.Guides);
            Assert.Equal(GuideOrientation.Vertical, vertical.Orientation);
            var horizontal = new WorkspaceGuide(GuideOrientation.Horizontal, 460);
            document.Guides.Add(horizontal);

            var rename = Menu(viewport, vertical, "Renommer…");
            Click(rename);
            var renameDialog = Assert.Single(window.OwnedWindows, child => child.IsVisible && child.Title == "Renommer le guide");
            renameDialog.GetVisualDescendants().OfType<TextBox>().Single().Text = "Alignement des logos";
            await Layout(renameDialog);
            ClickButton(FindButton(renameDialog, "Renommer"));
            await Layout(window);
            Assert.Equal("Alignement des logos", vertical.Name);
            Click(Menu(viewport, horizontal, "Utiliser comme axe de symétrie"));
            Click(Menu(viewport, horizontal, "Verrouiller"));
            Assert.True(horizontal.IsLocked);
            Assert.Null(vertical.Symmetry);
            Assert.NotNull(horizontal.Symmetry);
            document.History.Undo();
            Assert.False(horizontal.IsLocked);
            document.History.Redo();
            Assert.True(horizontal.IsLocked);
            ClickButton(FindButton(window, "Cadrer l'UV"));
            await Layout(window);
            Capture(window, "01-oreca-axes");

            var logo = Assert.Single(LinkedCloneService.Leaves(document).OfType<ImageShape>(), image => image.Name == "PX nez");
            var original = logo.GetWorldBounds();
            var selection = (ISelectionService)typeof(MainWindow).GetField("_selectionService", flags)!.GetValue(window)!;
            selection.ReplaceSelection([logo]);
            Call(window, "RedrawShapes");
            var undoBeforePreview = document.History.UndoCount;
            Click(Menu(viewport, horizontal, "Duplication symétrique…"));
            var preview = PreviewDialog(window);
            await Layout(preview);
            await Layout(window);
            Assert.Equal(undoBeforePreview, document.History.UndoCount);
            Assert.DoesNotContain(LinkedCloneService.Leaves(document), shape => shape.Name.StartsWith("Copie symétrique"));
            Capture(window, "02-oreca-apercu");
            Capture(preview, "03-reglages-apercu");
            ClickButton(FindButton(preview, "Annuler"));
            await Layout(window);
            Assert.Equal(undoBeforePreview, document.History.UndoCount);
            viewport.ZoomIn();
            Click(Menu(viewport, horizontal, "Duplication symétrique…"));
            preview = PreviewDialog(window);
            await Layout(preview);
            preview.GetVisualDescendants().OfType<CheckBox>().Single().IsChecked = true;
            ClickButton(FindButton(preview, "Appliquer la duplication"));
            await Layout(window);
            var clone = Assert.Single(LinkedCloneService.ClonesOf(document, logo));
            Assert.Equal(original.CenterX, clone.GetWorldBounds().CenterX, 5);
            Assert.Equal(2 * horizontal.PositionMm - original.CenterY, clone.GetWorldBounds().CenterY, 5);
            Assert.Equal(original, logo.GetWorldBounds());
            var frame = TransformationOverlayLayoutCalculator.Calculate(clone, viewport.ViewportState).Frame!.Value;
            var cloneBounds = clone.GetWorldBounds();
            var center = viewport.ViewportState.WorldToScreen(new(cloneBounds.CenterX, cloneBounds.CenterY));
            Assert.InRange(Avalonia.Point.Distance(frame.Center, center), 0, .001);
            ClickButton(FindButton(window, "Cadrer l'UV"));
            await Layout(window);
            Capture(window, "04-oreca-lien");

            Assert.True(window.UiCommands.TryExecute("edit.undo"));
            Assert.Empty(LinkedCloneService.ClonesOf(document, logo));
            Assert.True(window.UiCommands.TryExecute("edit.redo"));
            Assert.Same(clone, Assert.Single(LinkedCloneService.ClonesOf(document, logo)));
            Assert.True(window.UiCommands.TryExecute("clone.unlink"));
            var independent = Assert.Single(LinkedCloneService.Leaves(document), shape => shape.Id == clone.Id);
            Assert.IsType<ImageShape>(independent);
            AffineGeometry.ApplyWorld([independent], DocumentAffine.Translation(12, -6));
            document.NotifyModified();
            Assert.Equal(original.CenterX + 12, independent.GetWorldBounds().CenterX, 5);
            Assert.Equal(original, logo.GetWorldBounds());
            Call(window, "SetRasterTool", RasterTool.Brush);
            await Layout(window);
            var beforePaint = document.History.UndoCount;
            var point = viewport.ViewportState.WorldToScreen(new(390, 350));
            var surface = viewport.InteractionSurface;
            var at = surface.TranslatePoint(point, window)!.Value;
            var pointer = new Pointer(1, PointerType.Mouse, true);
            surface.RaiseEvent(new PointerPressedEventArgs(surface, pointer, window, at, 1,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed), KeyModifiers.None));
            surface.RaiseEvent(new PointerReleasedEventArgs(surface, pointer, window, at, 2,
                new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased), KeyModifiers.None, MouseButton.Left));
            Assert.Equal(beforePaint + 1, document.History.UndoCount);
            var rasterLayer = Assert.Single(document.Layers, layer => document.Livery!.IsRasterLayer(layer.Id));
            var size = document.Livery!.Settings(rasterLayer).Raster!;
            var tiles = RasterPaintLayers.Read(document, rasterLayer.Shapes, size.Width, size.Height);
            var x = (int)Math.Floor(390 / document.PageBounds.Width * size.Width);
            var y = (int)Math.Floor(350 / document.PageBounds.Height * size.Height);
            var otherY = (int)Math.Floor((2 * horizontal.PositionMm - 350) / document.PageBounds.Height * size.Height);
            Assert.True(OpacityAt(x, y) > 0);
            Assert.Equal(OpacityAt(x, y), OpacityAt(x, otherY));
            byte OpacityAt(int column, int row)
            {
                var tile = PaintTile.At(column, row);
                var pixels = tiles[tile].Pixels;
                return pixels.CopyRgba()[((row - tile.Y) * pixels.Width + column - tile.X) * 4 + 3];
            }
            Assert.True(window.UiCommands.TryExecute("edit.undo"));
            Assert.DoesNotContain(rasterLayer, document.Layers);
            Assert.True(window.UiCommands.TryExecute("edit.redo"));
            Assert.Contains(rasterLayer, document.Layers);
            Call(window, "SetRasterTool", RasterTool.None);
            await Layout(window);
            Capture(window, "05-oreca-peinture");
            var saved = Path.Combine(output, "Oreca 07 PX - Symétrie.odl");
            window.OdlPathPickerForTests = (_, _) => Task.FromResult<string?>(saved);
            Assert.True(window.UiCommands.TryExecute("file.saveAs"));
            await window.OdlLastOperation;
            Assert.True(File.Exists(saved));

            var plus = Assert.Single(window.GetVisualDescendants().OfType<Button>(), button => button.Name == "AddWorkshopTab");
            var commands = Assert.IsType<MenuFlyout>(plus.Flyout).Items.OfType<MenuItem>().Select(item => item.Header).ToArray();
            Assert.Equal(new object[] { "Nouvel atelier", "Ouvrir une livrée" }, commands);
            var second = (MainWindow)Call(window, "NewWorkshopTab", true)!;
            await Layout(second);
            Assert.Empty(DocumentOf(second).Guides);
            Call(second, "CycleTab", -1);
            Assert.Same(horizontal, DocumentOf(window).Guides.Single(g => g.Symmetry != null));
            Assert.True(window.UiCommands.TryExecute("workshop.next"));
            await (Task)Call(second, "OpenOdlProjectAsync", saved)!;
            await Layout(second);
            var reopened = DocumentOf(second);
            Assert.Equal(2, reopened.Guides.Count);
            Assert.Equal("Alignement des logos", reopened.Guides.Single(g => g.Orientation == GuideOrientation.Vertical).Name);
            Assert.True(reopened.Guides.Single(g => g.Orientation == GuideOrientation.Horizontal).Symmetry!.IsLive);
            Assert.Equal(original.CenterX + 12, LinkedCloneService.Leaves(reopened).Single(shape => shape.Id == clone.Id).GetWorldBounds().CenterX, 5);
            var reopenedViewport = second.FindControl<CanvasViewportControl>("CanvasViewport")!;
            ClickButton(FindButton(second, "Cadrer l'UV"));
            await Layout(second);
            Capture(second, "06-oreca-rouvert");
            var reopenedVertical = reopened.Guides.Single(g => g.Orientation == GuideOrientation.Vertical);
            Click(Menu(reopenedViewport, reopenedVertical, "Utiliser comme axe de symétrie"));
            Assert.Null(reopened.Guides.Single(g => g.Orientation == GuideOrientation.Horizontal).Symmetry);
            Assert.NotNull(reopenedVertical.Symmetry);
            Assert.NotNull(horizontal.Symmetry);
            await Layout(second);
            Capture(second, "07-axe-vertical");
            Click(Menu(reopenedViewport, reopenedVertical, "Revenir au mode alignement"));
            Assert.Null(reopenedVertical.Symmetry);
            Click(Menu(reopenedViewport, reopenedVertical, "Supprimer"));
            Assert.Single(reopened.Guides);
            Assert.True(second.UiCommands.TryExecute("edit.undo"));
            Assert.Equal(2, reopened.Guides.Count);
            File.WriteAllText(Path.Combine(output, "mesures.txt"),
                $"Axe horizontal Y = {horizontal.PositionMm:R} mm\nGuide vertical X = {vertical.PositionMm:R} mm\n" +
                $"Logo source {original.CenterX:R}, {original.CenterY:R} mm\nLogo opposé ajusté {independent.GetWorldBounds().CenterX:R}, {independent.GetWorldBounds().CenterY:R} mm\n");
        }

        Document DocumentOf(MainWindow window) => (Document)((MainWindowViewModel)window.DataContext!).Document;
        object? Call(MainWindow window, string name, params object?[] args) =>
            typeof(MainWindow).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, args);
        MenuItem Menu(CanvasViewportControl viewport, WorkspaceGuide guide, string title) =>
            viewport.ShowGuideContextMenu(guide).Items.OfType<MenuItem>().Single(item => Equals(item.Header, title));
        Button FindButton(Window window, string title) =>
            window.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, title));
        Window PreviewDialog(Window window) => Assert.Single(window.OwnedWindows,
            child => child.IsVisible && child.Title?.StartsWith("Duplication symétrique") == true);
        void Click(MenuItem item) => item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        void ClickButton(Button item) => item.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        void Capture(Window window, string name) =>
            Assert.True(CaptureNativeClient(window, Path.Combine(output, name + ".png")), name);
        async Task Layout(Window window)
        {
            window.UpdateLayout();
            await Task.Delay(240);
            window.UpdateLayout();
        }
    }
}
