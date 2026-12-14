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
using Point = Avalonia.Point;
using Pointer = Avalonia.Input.Pointer;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class UvIslandClickTests
{
    [Fact]
    public void ConfirmedMeshOffersBothOverlappingIslandsWithTheirExactMasks()
    {
        var document = new Document();
        var mesh = new LiveryObjMesh([], [new(.1f, .1f), new(.65f, .1f), new(.1f, .65f),
            new(.25f, .15f), new(.9f, .15f), new(.25f, .85f)],
            [new(new(0, 0), new(1, 1), new(2, 2), "hood"), new(new(3, 3), new(4, 4), new(5, 5), "roof")],
            [0, 1], new string('A', 64));
        var project = new LiveryProject("lmu", "car", "GTE", "template", 100, 100, document.ActiveLayer.Id,
            null, null, true, [new("Capot", .1, .1, .55, .55, false, "hood"), new("Toit", .25, .15, .65, .70, false, "roof")],
            new("car.obj", mesh.Sha256, true), [], new string('B', 64), null, null);
        var coverage = RasterUvCoverage.Load(document, project, mesh, 100, 100)!;
        var result = coverage.CandidatesAt(30, 25, project);
        Assert.False(result.SelfOverlap);
        Assert.Equal(new[] { "Capot", "Toit" }, result.Candidates.Select(item => item.Label));
        Assert.Null(coverage.At(30, 25, project).Selection);
        var capot = result.Candidates[0].Mask();
        var roof = result.Candidates[1].Mask();
        Assert.NotEqual(0, capot.Coverage[1200 + 12]);
        Assert.Equal(0, roof.Coverage[1200 + 12]);
        Assert.Equal(0, capot.Coverage[6000 + 59]);
        Assert.Equal("mesh:1", coverage.Resolve("mesh:1")!.Id);
    }

    [Fact]
    public async Task PorscheNativeDirectSelectionAndProtectedPainting()
    {
        var output = Environment.GetEnvironmentVariable("ODL_UV_CLICK_RECIPE");
        var source = Environment.GetEnvironmentVariable("ODL_UV_CLICK_SOURCE");
        var profile = Environment.GetEnvironmentVariable("ODL_UV_CLICK_PROFILE");
        if (!OperatingSystem.IsWindows() || output == null || source == null || profile == null) return;
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                CandidatePaths.UseDataDirectory(Path.Combine(output, "isolated-state"));
                Program.BuildAvaloniaApp().AfterSetup(_ => Dispatcher.UIThread.Post(async () =>
                {
                    var app = (IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!;
                    try { await Run((MainWindow)app.MainWindow!, output, source, profile); }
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

    private static async Task Run(MainWindow window, string output, string source, string profilePath)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        Assert.NotEqual(IntPtr.Zero, window.TryGetPlatformHandle()!.Handle);
        Assert.True(Environment.OSVersion.Version.Build >= 22000);
        ((App)Application.Current!).ThemeService.SetMode(ThemeMode.Sport);
        window.WindowState = WindowState.Normal;
        window.Width = 1510;
        window.Height = 970;
        window.OdlConfirmForTests = (_, _) => Task.FromResult(true);
        window.OdlMessageForTests = (title, error) => throw new InvalidOperationException(title + " · " + error);
        var working = Path.Combine(output, "Porsche-47.odl");
        window.OdlPathPickerForTests = (_, _) => Task.FromResult<string?>(working);
        var companion = Path.ChangeExtension(working, ".odluv");
        File.Copy(source, working, overwrite: true);
        File.Copy(profilePath, companion, overwrite: true);
        var viewport = window.GetVisualDescendants().OfType<CanvasViewportControl>().Single();
        var stage = viewport.InteractionSurface;
        var document = (Document)((MainWindowViewModel)Field("_viewModel")!).Document;
        await Open();
        var project = document.Livery!;
        Assert.Equal("porsche-911-rsr-19", project.Vehicle);
        const string savedName = "Deux îlots Porsche";
        var a = (.25, .559);
        var b = (.68, .785);
        var blank = (.94, .05);

        Call("SetRasterTool", RasterTool.Island);
        var settings = Field("_rasterBrush");
        var ink = Field("_rasterInk");
        var history = document.History.UndoCount;
        Move(a);
        Call("RefreshUvHover");
        Assert.Contains("Panneau central", Assert.IsType<string>(Field("_uvHoverLabel")));
        Assert.NotNull(Field("_uvHoverOutline"));
        Assert.Equal(history, document.History.UndoCount);
        Assert.False(document.IsModified);
        Capture("01-survol");
        Stroke(a, a);
        var first = Selection();
        Assert.True(Inside(first, a));
        Assert.False(Inside(first, b));
        Capture("02-selection-simple");
        viewport.ViewportState.ZoomAt(new Point(viewport.Bounds.Width / 2, viewport.Bounds.Height / 2), 1.18);
        viewport.ViewportState.PanBy(new Point(18, -15));
        Stroke(b, b, KeyModifiers.Shift);
        var both = Selection();
        Assert.Null(Field("_uvHoverLabel"));
        Assert.True(Inside(both, a) && Inside(both, b));
        viewport.FitWorldBounds(document.PageBounds);
        await Layout();
        Capture("03-selection-multiple");
        Assert.Equal(settings, Field("_rasterBrush"));
        Assert.Equal(ink, Field("_rasterInk"));
        Call("StoreUvSelection", document, project, savedName, UvEntryRole.Selection);
        var profile = Profile(project);
        var entry = profile.Entries.Single(item => item.Name == savedName);
        Assert.Equal(2, entry.Islands!.Ids.Length);
        var export = Path.Combine(output, "Selection-multiple.odluv");
        profile.Write(export);
        Stroke(a, a, KeyModifiers.Alt);
        Assert.False(Inside(Selection(), a));
        Assert.True(Inside(Selection(), b));
        Stroke(blank, blank);
        Assert.Null(Field("_pixelSelection"));
        document.History.Undo();
        Assert.True(Inside(Selection(), b));
        document.History.Redo();
        Assert.Null(Field("_pixelSelection"));
        Stroke(b, b);
        Assert.True(Inside(Selection(), b));
        Assert.True(await (Task<bool>)Call("SaveDocumentAsync", false)!);
        await Open();
        project = document.Livery!;
        profile = WorkshopUvProfile.Read(export, UvProfileKey.For(project, (4096, 4096)));
        Call("RecallUvEntry", document, project, profile, profile.Entries.Single(item => item.Name == savedName));
        Assert.True(Selection().Coverage.AsSpan().SequenceEqual(both.Coverage));
        // The current tool must be reactivated after reopening.
        Call("SetRasterTool", RasterTool.Island);
        Stroke(a, a, KeyModifiers.Alt);
        Assert.True(Inside(Selection(), b));
        Assert.False(Inside(Selection(), a));
        Stroke(a, a, KeyModifiers.Shift);
        var selected = Selection();

        var measurements = new System.Collections.Generic.List<string>();
        await Paint(RasterTool.Brush, (.12, .56), (.38, .56));
        await Paint(RasterTool.Spray, (.49, .785), (.87, .785));
        Capture("04-peinture-masquee");
        var uvControl = Assert.IsType<ComboBox>(Field("_rasterScopeChoice"));
        uvControl.SelectedIndex = (int)RasterPaintScope.Uv;
        var uvScope = Assert.IsType<byte[]>(Call("RasterUvPaintCoverage", document, document.Livery!, (4096, 4096)));
        await Paint(RasterTool.Brush, (.12, .56), (.38, .56), uvScope);

        Call("SetRasterTool", RasterTool.Island);
        profile = Profile(document.Livery!);
        var baseEntry = profile.Entries.First(item => item.Name.Contains("Panneau central"));
        var overlap = baseEntry with { Id = Guid.NewGuid(), Name = "Repère de contrôle superposé", Role = UvEntryRole.Island };
        Call("PersistUvProfile", profile with { Entries = [.. profile.Entries, overlap] });
        Move(a);
        Call("RefreshUvHover");
        Assert.Contains("superposés", Assert.IsType<string>(Field("_uvHoverLabel")));
        var before = Field("_pixelSelection");
        Stroke(a, a);
        Assert.Same(before, Field("_pixelSelection"));
        var chooser = Assert.IsType<ContextMenu>(Field("_uvIslandMenu"));
        Assert.Equal(2, chooser.Items.Count);
        Capture("05-chevauchement");
        var item = chooser.Items.OfType<MenuItem>().Single(item => item.Header?.ToString()?.Contains("de contrôle") == true);
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        chooser.Close();
        Assert.True(Inside(Selection(), a));
        Assert.False(Inside(Selection(), b));
        var changed = Profile(document.Livery!);
        var failure = Assert.Throws<TargetInvocationException>(() =>
            Call("RecallUvEntry", document, document.Livery!, changed, changed.Entries.Single(e => e.Name == savedName)));
        Assert.IsType<InvalidDataException>(failure.InnerException);

        foreach (var side in Enum.GetValues<ToolbarDock>())
        {
            ((ToolbarDockController)Field("_toolbarDock")!).Update("context", side, inside: true);
            await Layout();
            viewport.FitWorldBounds(document.PageBounds);
            await Layout();
            Stroke(b, b);
            Assert.True(Inside(Selection(), b));
            Assert.Equal(RasterTool.Island, Field("_rasterTool"));
        }
        File.WriteAllLines(Path.Combine(output, "controle-pixels.txt"), measurements);

        async Task Paint(RasterTool tool, (double X, double Y) start, (double X, double Y) end, byte[]? scope = null)
        {
            Call("SetRasterTool", tool);
            WorkshopRecipe.AddRaster(window);
            var layer = document.Layers.Last();
            Stroke(start, end);

            await Layout();
            var allowed = Assert.IsType<byte[]>(Call("ProtectRasterScope", document, document.Livery!, (4096, 4096), scope ?? selected.Coverage));
            var inside = 0;
            var outside = 0;
            foreach (var (position, tile) in RasterPaintLayers.Read(document, layer.Shapes, 4096, 4096))
            {
                var pixels = tile.Pixels;
                var rgba = pixels.Rgba;
                for (var y = 0; y < pixels.Height; y++)
                for (var x = 0; x < pixels.Width; x++)
                    if (rgba[(y * pixels.Width + x) * 4 + 3] != 0)
                    {
                        if (allowed[(position.Y + y) * 4096 + position.X + x] == 0) outside++;
                        else inside++;
                    }
            }
            Assert.True(inside > 0, tool.ToString());
            Assert.Equal(0, outside);
            measurements.Add($"{tool} ({(scope == null ? "sélection" : "UV uniquement")}): {inside} pixels dedans, {outside} dehors");
        }
        object? Field(string member) => typeof(MainWindow).GetField(member, flags)!.GetValue(window);
        object? Call(string name, params object?[] args) => typeof(MainWindow).GetMethod(name, flags)!.Invoke(window, args);
        PixelSelection Selection() => Assert.IsType<PixelSelection>(Field("_pixelSelection"));
        WorkshopUvProfile Profile(LiveryProject p) => Assert.IsType<WorkshopUvProfile>(Call("CurrentUvProfile", document, p));
        bool Inside(PixelSelection selection, (double X, double Y) p) =>
            selection.Coverage[(int)(p.Y * selection.Height) * selection.Width + (int)(p.X * selection.Width)] != 0;
        Task Layout() => Dispatcher.UIThread.InvokeAsync(window.UpdateLayout, DispatcherPriority.ApplicationIdle).GetTask();
        async Task Open()
        {
            await (Task)Call("OpenOdlProjectAsync", working)!;
            window = WorkshopRecipe.Active(window);
            document = WorkshopRecipe.DocumentOf(window);
            viewport = window.GetVisualDescendants().OfType<CanvasViewportControl>().Single();
            stage = viewport.InteractionSurface;
            await Layout();
            viewport.FitWorldBounds(document.PageBounds);
            await Layout();
        }
        Point At((double X, double Y) p)
        {
            var box = document.PageBounds;
            return stage.TranslatePoint(viewport.ViewportState.WorldToScreen(new(box.MinX + box.Width * p.X,
                box.MinY + box.Height * p.Y)), window)!.Value;
        }
        void Move((double X, double Y) p)
        {
            using var mouse = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true);
            stage.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, stage, mouse, window, At(p), 1,
                new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.Other), KeyModifiers.None));
        }
        void Stroke((double X, double Y) from, (double X, double Y) to, KeyModifiers keys = KeyModifiers.None)
        {
            using var mouse = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true);
            stage.RaiseEvent(new PointerPressedEventArgs(stage, mouse, window, At(from), 1,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed), keys));
            if (from != to)
                stage.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, stage, mouse, window, At(to), 2,
                    new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.Other), keys));
            stage.RaiseEvent(new PointerReleasedEventArgs(stage, mouse, window, At(to), 3,
                new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased), keys, MouseButton.Left));
        }
        void Capture(string name)
        {
            window.UpdateLayout();
            var scale = window.RenderScaling;
            using var bitmap = new RenderTargetBitmap(new PixelSize((int)(window.ClientSize.Width * scale),
                (int)(window.ClientSize.Height * scale)), new Avalonia.Vector(96 * scale, 96 * scale));
            bitmap.Render(window);
            bitmap.Save(Path.Combine(output, name + ".png"), PngBitmapEncoderOptions.Default);
        }
    }
}
