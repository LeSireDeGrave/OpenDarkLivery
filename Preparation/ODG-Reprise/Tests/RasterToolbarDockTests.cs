// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.ViewModels;
using OpenDarkLivery.Candidate.Views;
using Xunit;
using Pointer = Avalonia.Input.Pointer;
using Point = Avalonia.Point;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class RasterToolbarDockTests
{
    [Fact]
    public async Task PorscheNativeToolbarAndUvCoverage()
    {
        var root = Environment.GetEnvironmentVariable("ODL_TOOLBAR_DOCK_RECIPE");
        var source = Environment.GetEnvironmentVariable("ODL_TOOLBAR_DOCK_SOURCE");
        var profile = Environment.GetEnvironmentVariable("ODL_TOOLBAR_DOCK_PROFILE");
        if (!OperatingSystem.IsWindows() || root == null || source == null || profile == null) return;
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                var state = Path.Combine(root, "etat-isole");
                CandidatePaths.UseDataDirectory(state);
                Program.BuildAvaloniaApp().AfterSetup(_ => Dispatcher.UIThread.Post(async () =>
                {
                    var app = (IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!;
                    try { await Run((MainWindow)app.MainWindow!, root, source, profile, state); }
                    catch (Exception error) { done.TrySetException(error); }
                    finally { app.Shutdown(); }
                }, DispatcherPriority.ApplicationIdle)).StartWithClassicDesktopLifetime([], ShutdownMode.OnExplicitShutdown);
                done.TrySetResult();
            }
            catch (Exception error) { done.TrySetException(error); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await done.Task.WaitAsync(TimeSpan.FromMinutes(3));
    }

    private static async Task Run(MainWindow window, string output, string source, string profilePath, string state)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        Assert.NotEqual(IntPtr.Zero, window.TryGetPlatformHandle()!.Handle);
        Assert.True(Environment.OSVersion.Version.Build >= 22000);
        ((App)Application.Current!).ThemeService.SetMode(ThemeMode.Sport);
        window.WindowState = WindowState.Normal;
        window.Width = 1520;
        window.Height = 1000;
        window.OdlConfirmForTests = (_, _) => Task.FromResult(true);
        window.OdlMessageForTests = (title, error) => throw new InvalidOperationException(title + " · " + error);
        var missingFolder = Path.Combine(output, "sans-profil");
        Directory.CreateDirectory(missingFolder);
        var missing = Path.Combine(missingFolder, "Porsche-sans-couverture.odl");
        var work = Path.Combine(output, "Porsche-couverture.odl");
        var saved = Path.Combine(output, "Porsche-controle-raster.odl");
        File.Copy(source, missing, overwrite: true);
        File.Copy(source, work, overwrite: true);
        File.Copy(profilePath, Path.Combine(output, "Porsche-RSR19-reperes.odluv"), overwrite: true);
        window.OdlPathPickerForTests = (_, _) => Task.FromResult<string?>(saved);
        var viewport = window.GetVisualDescendants().OfType<CanvasViewportControl>().Single();
        var stage = viewport.InteractionSurface;
        var document = (Document)((MainWindowViewModel)Field("_viewModel")!).Document;
        await Open(missing);
        var project = document.Livery!;
        Assert.Equal("porsche-911-rsr-19", project.Vehicle);
        Assert.NotNull(LiveryTextures.ArtworkGuide(document, project));
        Assert.Null(project.Model);
        Assert.Null(project.UvCoverage);
        Call("SetRasterTool", RasterTool.Brush);
        Scope(RasterPaintScope.Uv);
        var before = document.Layers.Select(layer => layer.Shapes.Count).ToArray();
        Stroke((.12, .56), (.38, .56));
        Assert.Equal(before, document.Layers.Select(layer => layer.Shapes.Count).ToArray());
        Assert.Contains("Couverture UV indisponible. Le guide est chargé.", Assert.IsType<TextBlock>(Field("_rasterStatus")).Text);
        Assert.True(Assert.IsType<Button>(Field("_rasterUvHelp")).IsEffectivelyVisible);
        await Layout();
        Capture("06-sans-couverture");

        await Open(work);
        project = document.Livery!;
        var key = UvProfileKey.For(project, (4096, 4096));
        Assert.False(File.Exists(WorkshopUvProfile.LibraryPath(state, key)));
        var profile = Assert.IsType<WorkshopUvProfile>(Call("CurrentUvProfile", document, project));
        Assert.True(profile.Key.Matches(key));
        Assert.Equal(2, profile.Entries.Count(entry => entry.Role == UvEntryRole.Paintable));
        var coverage = Assert.IsType<byte[]>(Call("RasterUvPaintCoverage", document, project, (4096, 4096)));

        Call("SetRasterTool", RasterTool.Spray);
        Scope(RasterPaintScope.Uv);
        var diameter = Stepper("Diamètre (px)");
        var opacity = window.GetVisualDescendants().OfType<Slider>().Single(slider =>
            AutomationProperties.GetName(slider) == "Opacité de l’outil de peinture" && slider.IsEffectivelyVisible);
        var hardness = Stepper("Dureté (%)");
        diameter.FindControl<TextBox>("ValueEditor")!.Text = "168";
        opacity.Value = 62;
        hardness.FindControl<TextBox>("ValueEditor")!.Text = "49";
        var pressure = window.GetVisualDescendants().OfType<CheckBox>().Single(Box("Pression stylet"));
        pressure.IsChecked = false;
        var limit = window.GetVisualDescendants().OfType<CheckBox>().Single(Box("Limiter aux surfaces peinturables"));
        limit.IsChecked = true;
        var dock = Assert.IsType<ToolbarDockController>(Field("_toolbarDock"));
        var frame = Assert.IsType<ToolbarFrame>(Field("_contextFrame"));
        var controls = new[] { "Diamètre (px)", "Dureté (%)", "Débit (%)", "Espacement (%)", "Diffusion (%)", "Densité" }.Select(Stepper).ToArray();
        var brushBefore = Assert.IsType<RasterBrush>(Field("_rasterBrush"));
        Assert.Equal(168, brushBefore.Diameter);
        Assert.Equal(.62, brushBefore.Opacity);
        Assert.Equal(.49, brushBefore.Hardness);
        foreach (var (position, name) in new[] { (ToolbarDock.Top, "01-haut"), (ToolbarDock.Bottom, "02-bas"),
            (ToolbarDock.Left, "03-gauche"), (ToolbarDock.Right, "04-droite") })
        {
            dock.Update("context", position, inside: true);

            await Layout();
            Assert.Equal(brushBefore, Field("_rasterBrush"));
            Assert.Equal(RasterTool.Spray, Field("_rasterTool"));
            Assert.Equal(RasterPaintScope.Uv, Field("_rasterScope"));
            Assert.False(pressure.IsChecked);
            Assert.True(limit.IsChecked);
            Assert.True(frame.IsEffectivelyVisible);
            Assert.Equal(position is ToolbarDock.Left or ToolbarDock.Right, frame.IsVertical);
            Assert.True(opacity.IsEffectivelyVisible);
            Assert.Equal(62, opacity.Value);
            opacity.Value++;
            Assert.Equal(.63, Assert.IsType<RasterBrush>(Field("_rasterBrush")).Opacity);
            opacity.Value--;
            Assert.Contains(window.GetVisualDescendants().OfType<Button>(), b => AutomationProperties.GetName(b) == "Sélections raster" && b.IsEffectivelyVisible);
            Assert.Contains(window.GetVisualDescendants().OfType<Button>(), b => Equals(b.Content, "Profil UV") && b.IsEffectivelyVisible);
            var scroll = frame.Children.OfType<ScrollViewer>().Single();
            scroll.Offset = default;
            await Layout();
            foreach (var field in controls)
            {
                Assert.Same(field, Stepper(AutomationProperties.GetName(field)!));
                var incr = field.FindControl<Button>("IncrementButton")!;
                var decr = field.FindControl<Button>("DecrementButton")!;
                Assert.True(incr.IsEffectivelyVisible && decr.IsEffectivelyVisible && incr.Bounds.Width >= 20 && decr.Bounds.Width >= 20);
                var value = field.Text;
                var atMaximum = double.Parse(value, field.Culture) == field.Maximum;
                Click(atMaximum ? decr : incr);
                Assert.NotEqual(value, field.Text);
                Click(atMaximum ? incr : decr);
                Assert.Equal(value, field.Text);
            }
            Assert.Equal(brushBefore, Field("_rasterBrush"));
            viewport.FitWorldBounds(document.PageBounds);
            await Layout();
            Capture(name);
        }
        window.Width = 950;
        window.Height = 640;
        await Layout();
        var narrowScroll = frame.Children.OfType<ScrollViewer>().Single();
        Assert.True(narrowScroll.Extent.Height > narrowScroll.Viewport.Height);
        narrowScroll.Offset = new(0, narrowScroll.Extent.Height - narrowScroll.Viewport.Height);
        await Layout();
        Assert.True(narrowScroll.Offset.Y > 0);
        var lastPosition = controls[^1].TranslatePoint(new Point(0, controls[^1].Bounds.Height), narrowScroll)!.Value;
        Assert.InRange(lastPosition.Y, 0, narrowScroll.Bounds.Height + 1);
        Capture("05-defilement-vertical");
        var editor = controls[^1].FindControl<TextBox>("ValueEditor")!;
        var density = controls[^1].Text;
        editor.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Up });
        Assert.NotEqual(density, controls[^1].Text);
        editor.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Down });
        Assert.Equal(density, controls[^1].Text);
        dock.Update("context", ToolbarDock.Top);
        await Layout();
        var compactTop = frame.Children.OfType<ScrollViewer>().Single();
        compactTop.Offset = new(0, Math.Max(0, compactTop.Extent.Height - compactTop.Viewport.Height));
        await Layout();
        var lastAtTop = controls[^1].TranslatePoint(new Point(0, controls[^1].Bounds.Height), compactTop)!.Value;
        Assert.InRange(lastAtTop.Y, 0, compactTop.Bounds.Height + 1);
        dock.Update("context", ToolbarDock.Right);
        window.Width = 1520;
        window.Height = 1000;
        await Layout();
        viewport.FitWorldBounds(document.PageBounds);
        await Layout();

        Call("SetRasterTool", RasterTool.Brush);
        limit = window.GetVisualDescendants().OfType<CheckBox>().Single(Box("Limiter aux surfaces peinturables"));
        limit.IsChecked = false;
        var free = NewPaintLayer();
        Scope(RasterPaintScope.Free);
        Stroke((.12, .56), (.38, .56));
        var freeCounts = Count(free, coverage);
        Assert.True(freeCounts.Inside > 0 && freeCounts.Outside > 0);

        var selected = NewPaintLayer();
        var selectedCoverage = new byte[4096 * 4096];
        var area = profile.Entries.First(entry => entry.Role == UvEntryRole.Paintable);
        area.Mask.Apply(selectedCoverage, 4096, area.Mask.Decode());
        Call("SetPixelSelection", new PixelSelection(4096, 4096, selectedCoverage));
        Scope(RasterPaintScope.Selection);
        Stroke((.12, .56), (.38, .56));
        var selectionCounts = Count(selected, selectedCoverage);
        Assert.True(selectionCounts.Inside > 0);
        Assert.Equal(0, selectionCounts.Outside);

        var uv = NewPaintLayer();
        Scope(RasterPaintScope.Uv);
        Stroke((.12, .56), (.38, .56));
        var uvCounts = Count(uv, coverage);
        Assert.True(uvCounts.Inside > 0);
        Assert.Equal(0, uvCounts.Outside);
        await Layout();
        Capture("07-peinture-masquee");
        Assert.True(await (Task<bool>)Call("SaveDocumentAsync", true)!);
        await Open(saved);
        Call("SetRasterTool", RasterTool.Brush);
        Scope(RasterPaintScope.Uv);
        var reopenedCoverage = Assert.IsType<byte[]>(Call("RasterUvPaintCoverage", document, document.Livery!, (4096, 4096)));
        Assert.True(reopenedCoverage.AsSpan().SequenceEqual(coverage));
        Assert.Equal(uvCounts, Count(document.Layers.Single(layer => layer.Id == uv.Id), reopenedCoverage));
        var savedLayout = new WorkspaceLayoutStore(Path.Combine(state, "OpenDarkLivery.Candidate", "workspace-layout.json")).Load();
        Assert.Equal(ToolbarDock.Right, savedLayout.StudioContext?.Dock);
        var startupLayout = Assert.IsType<WorkspaceLayout>(typeof(MainWindow).GetMethod("CreateStudioLayout", flags | BindingFlags.Static)!
            .Invoke(null, [savedLayout]));
        Assert.Equal(ToolbarDock.Right, startupLayout.Toolbars.Single(toolbar => toolbar.Id == "context").Dock);
        File.WriteAllText(Path.Combine(output, "controle-pixels.txt"),
            $"Windows {Environment.OSVersion.Version}\nLibre intérieur {freeCounts.Inside}, extérieur {freeCounts.Outside}\n"
            + $"Sélection intérieur {selectionCounts.Inside}, extérieur {selectionCounts.Outside}\n"
            + $"UV intérieur {uvCounts.Inside}, extérieur {uvCounts.Outside}\n"
            + "Sans couverture : aucun pixel modifié.\nProjet rouvert : empreinte du guide, couverture et pixels vérifiés.\n");

        Func<CheckBox, bool> Box(string label) => box => box.IsEffectivelyVisible
            && (Equals(box.Content, label) || AutomationProperties.GetName(box) == label);
        object? Field(string member) => typeof(MainWindow).GetField(member, flags)!.GetValue(window);
        object? Call(string name, params object?[] args) => typeof(MainWindow).GetMethod(name, flags)!.Invoke(window, args);
        void Scope(RasterPaintScope scope) => Assert.IsType<ComboBox>(Field("_rasterScopeChoice")).SelectedIndex = (int)scope;
        void Click(Button b) => typeof(Button).GetMethod("OnClick", flags)!.Invoke(b, null);
        NumericStepperControl Stepper(string label) => window.GetVisualDescendants().OfType<NumericStepperControl>()
            .Single(field => field.IsEffectivelyVisible && AutomationProperties.GetName(field) == label);
        Task Layout() => Dispatcher.UIThread.InvokeAsync(window.UpdateLayout, DispatcherPriority.ApplicationIdle).GetTask();
        async Task Open(string path)
        {
            await (Task)Call("OpenOdlProjectAsync", path)!;
            window = WorkshopRecipe.Active(window);
            document = WorkshopRecipe.DocumentOf(window);
            viewport = window.GetVisualDescendants().OfType<CanvasViewportControl>().Single();
            stage = viewport.InteractionSurface;
            await Layout();
            viewport.FitWorldBounds(document.PageBounds);
            await Layout();
        }
        ILayer NewPaintLayer()
        {
            WorkshopRecipe.AddRaster(window);
            return document.Layers.Last();
        }
        void Stroke((double X, double Y) from, (double X, double Y) to)
        {
            using var mouse = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true);
            Point At((double X, double Y) p)
            {
                var box = document.PageBounds;
                return stage.TranslatePoint(viewport.ViewportState.WorldToScreen(new(box.MinX + box.Width * p.X,
                    box.MinY + box.Height * p.Y)), window)!.Value;
            }
            stage.RaiseEvent(new PointerPressedEventArgs(stage, mouse, window, At(from), 1,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed), KeyModifiers.None));
            stage.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, stage, mouse, window, At(to), 2,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.Other), KeyModifiers.None));
            stage.RaiseEvent(new PointerReleasedEventArgs(stage, mouse, window, At(to), 3,
                new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased), KeyModifiers.None, MouseButton.Left));
        }
        (int Inside, int Outside) Count(ILayer layer, byte[] allowed)
        {
            var inside = 0;
            var outside = 0;
            var tiles = RasterPaintLayers.Read(document, layer.Shapes, 4096, 4096);
            foreach (var (origin, tile) in tiles)
            {
                var pixels = tile.Pixels;
                var rgba = pixels.Rgba;
                for (var y = 0; y < pixels.Height; y++)
                for (var x = 0; x < pixels.Width; x++)
                {
                    if (rgba[(y * pixels.Width + x) * 4 + 3] == 0) continue;
                    if (allowed[(origin.Y + y) * 4096 + origin.X + x] != 0) inside++;
                    else outside++;
                }
            }
            return (inside, outside);
        }
        void Capture(string name)
        {
            window.UpdateLayout();
            var scale = window.RenderScaling;
            using var bitmap = new RenderTargetBitmap(new PixelSize((int)(window.ClientSize.Width * scale),
                (int)(window.ClientSize.Height * scale)), new Vector(96 * scale, 96 * scale));
            bitmap.Render(window);
            bitmap.Save(Path.Combine(output, name + ".png"), PngBitmapEncoderOptions.Default);
        }
    }
}
