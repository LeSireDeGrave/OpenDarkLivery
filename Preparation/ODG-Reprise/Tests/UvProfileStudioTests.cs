// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Numerics;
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
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.ViewModels;
using OpenDarkLivery.Candidate.Views;
using Xunit;
using Pointer = Avalonia.Input.Pointer;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class UvProfileStudioTests
{
    [Fact]
    public void ProfileRejectsForeignGuideAndPreservesCroppedAlphaAndPairing()
    {
        var storage = TestOutput.WorkDirectory("uv-profile");
        var path = Path.Combine(storage, "Porsche.odluv");
        var key = new UvProfileKey("lmu", "porsche-911-rsr-19", "Template_GTE_PorscheRSR.psd", new string('A', 64), 32, 24);
        var coverage = new byte[32 * 24];
        coverage[7 * 32 + 11] = 220;
        coverage[8 * 32 + 12] = 160;
        var mask = UvProfileMask.From(new PixelSelection(32, 24, coverage));
        Assert.Equal((11, 7, 2, 2), (mask.X, mask.Y, mask.Width, mask.Height));
        var left = Guid.NewGuid();
        var right = Guid.NewGuid();
        var profile = new WorkshopUvProfile(1, key,
        [
            new(left, "Repère local A", UvEntryRole.Paintable, UvEntryOrigin.WireframeAssisted, UvEntryReview.LocallyReviewed, mask, right),
            new(right, "Repère local B", UvEntryRole.Island, UvEntryOrigin.WireframeAssisted, UvEntryReview.LocallyReviewed, mask, left)
        ]);
        profile.Write(path);
        var restored = WorkshopUvProfile.Read(path, key);
        Assert.Equal(right, restored.Entries[0].Counterpart);
        var decoded = new byte[coverage.Length];
        restored.Entries[0].Mask.Apply(decoded, 32, restored.Entries[0].Mask.Decode());
        Assert.Equal(coverage, decoded);
        Assert.Throws<InvalidDataException>(() => WorkshopUvProfile.Read(path, key with { GuideHash = new string('B', 64) }));
        Assert.Throws<InvalidDataException>(() => WorkshopUvProfile.Read(path, key with { Width = 64 }));
        var contents = File.ReadAllText(path);
        Assert.DoesNotContain("png", contents, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("obj", contents, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ConfirmedMeshHitDistinguishesNamesAndOverlappingIslands()
    {
        var document = new Document();
        var panels = new[] { new Vector2(.1f, .1f), new Vector2(.4f, .1f), new Vector2(.1f, .45f),
            new Vector2(.56f, .1f), new Vector2(.9f, .1f), new Vector2(.56f, .45f),
            new Vector2(.26f, .15f), new Vector2(.48f, .15f), new Vector2(.26f, .32f) };
        var hash = new string('A', 64);
        var model = new LiveryObjMesh([], panels,
        [
            new(new(0, 0), new(1, 1), new(2, 2), "hood"),
            new(new(3, 3), new(4, 4), new(5, 5), "roof"),
            new(new(6, 6), new(7, 7), new(8, 8), "other")
        ], [0, 1, 2], hash);
        var project = new LiveryProject("lmu", "vehicle", "GTE", "template", 100, 100, document.ActiveLayer.Id,
            null, null, true, [new("Capot", .1, .1, .3, .35, false, "hood")], new("confirmed.obj", hash, true), [],
            new string('B', 64), null, null);
        var source = Assert.IsType<RasterUvCoverage>(RasterUvCoverage.Load(document, project, model, 100, 100));
        var first = source.At(15, 15, project);
        Assert.Equal("Capot", first.Message);
        Assert.NotNull(first.Selection);
        Assert.Same(first.Selection, source.At(17, 16, project).Selection);
        Assert.NotNull(source.At(60, 16, project).Selection);
        Assert.Contains("superposés", source.At(28, 17, project).Message);
        Assert.Null(source.At(28, 17, project).Selection);
        Assert.Null(RasterUvCoverage.Load(document, project, model with { Sha256 = new string('C', 64) }, 100, 100));
    }

    [Fact]
    public async Task PorscheNativeUvProfileAndSecondLivery()
    {
        var output = Environment.GetEnvironmentVariable("ODL_UV4_RECIPE");
        var source = Environment.GetEnvironmentVariable("ODL_UV4_PORSCHE");
        var template = Environment.GetEnvironmentVariable("ODL_UV4_PSD");
        if (!OperatingSystem.IsWindows() || output == null || source == null || template == null) return;
        Directory.CreateDirectory(output);
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                CandidatePaths.UseDataDirectory(Path.Combine(output, "profile"));
                Program.BuildAvaloniaApp().AfterSetup(_ => Dispatcher.UIThread.Post(async () =>
                {
                    var lifetime = (IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!;
                    try { await Run((MainWindow)lifetime.MainWindow!, output, source, template); }
                    catch (Exception error) { finished.TrySetException(error); }
                    finally { lifetime.Shutdown(); }
                }, DispatcherPriority.ApplicationIdle)).StartWithClassicDesktopLifetime([], ShutdownMode.OnExplicitShutdown);
                finished.TrySetResult();
            }
            catch (Exception error) { finished.TrySetException(error); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await finished.Task.WaitAsync(TimeSpan.FromMinutes(5));
    }

    private static async Task Run(MainWindow window, string output, string source, string template)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        Assert.NotEqual(IntPtr.Zero, window.TryGetPlatformHandle()!.Handle);
        ((App)Application.Current!).ThemeService.SetMode(ThemeMode.Sport);
        window.WindowState = WindowState.Normal;
        window.Width = 1600;
        window.Height = 1040;
        var file = Path.Combine(output, "Porsche-47-Localisation.odl");
        window.OdlPathPickerForTests = (_, _) => Task.FromResult<string?>(file);
        window.OdlMessageForTests = (title, message) => throw new InvalidOperationException(title + " · " + message);
        await (Task)Call("OpenOdlProjectAsync", source)!;
        await Layout();
        var document = (Document)((MainWindowViewModel)Field("_viewModel")!).Document;
        var original = Assert.IsType<LiveryProject>(document.Livery);
        Assert.Equal("porsche-911-rsr-19", original.Vehicle);
        var key = UvProfileKey.For(original, (4096, 4096));
        var previousId = document.OdlId;
        var viewport = window.GetVisualDescendants().OfType<CanvasViewportControl>().Single();
        var stage = viewport.InteractionSurface;
        const string front = "Panneau central · repère local";
        const string side = "Panneau latéral · repère local";
        var a = (.25, .559);
        var b = (.68, .785);

        Call("SetRasterTool", RasterTool.Island);
        Gesture(a, a);
        Assert.Contains("Îlots non vérifiés", ((TextBlock)Field("_rasterStatus")!).Text);
        await Button("Contour assisté…");
        await Polygon(new[] { (.178, .525), (.330, .525), (.358, .575), (.305, .611), (.167, .593) }, "01-reperage-assiste");
        var first = Assert.IsType<PixelSelection>(Field("_pixelSelection"));
        Assert.True(In(first, a));
        Assert.False(In(first, b));
        await SaveWithFlyout(front);
        var profile = Assert.IsType<WorkshopUvProfile>(Call("CurrentUvProfile", document, document.Livery));
        Assert.Equal(UvEntryOrigin.WireframeAssisted, Assert.Single(profile.Entries).Origin);
        await Button("Pinceau");
        Assert.Equal((int)RasterPaintScope.Selection, ((ComboBox)Field("_rasterScopeChoice")!).SelectedIndex);
        SetBrush(285, "#64C5BF");
        Gesture((.127, .556), (.391, .566));
        var paint = Assert.Single(document.Layers, layer => document.Livery!.IsRasterLayer(layer.Id));
        AssertPaintWithin(paint, first);
        Capture("02-pinceau-localise");

        Call("SetRasterTool", RasterTool.UvAssist);
        await Polygon(new[] { (.558, .765), (.791, .747), (.848, .791), (.803, .820), (.566, .808) });
        var second = Assert.IsType<PixelSelection>(Field("_pixelSelection"));
        Assert.True(In(second, b));
        Assert.False(In(second, a));
        await SaveWithFlyout(side);
        Call("SetRasterTool", RasterTool.Island);
        Move(a);
        await Task.Delay(130);
        Assert.Contains(front, Assert.IsType<string>(Field("_uvHoverLabel")));
        Assert.NotNull(Field("_uvHoverOutline"));
        Capture("03-survol-avant-selection");
        Gesture(a, a);
        Gesture(b, b, KeyModifiers.Shift);
        var both = Assert.IsType<PixelSelection>(Field("_pixelSelection"));
        Assert.True(In(both, a) && In(both, b));
        Capture("04-selection-multiple");
        Gesture(a, a, KeyModifiers.Alt);
        var minus = Assert.IsType<PixelSelection>(Field("_pixelSelection"));
        Assert.False(In(minus, a));
        Assert.True(In(minus, b));
        Call("InvertOnUvSurfaces");
        var opposite = Assert.IsType<PixelSelection>(Field("_pixelSelection"));
        Assert.True(In(opposite, a));
        Assert.False(In(opposite, b));
        await Layout();
        Capture("05-inversion-dans-les-zones");
        Call("SelectPaintableSurfaces");
        both = Assert.IsType<PixelSelection>(Field("_pixelSelection"));
        WorkshopRecipe.AddRaster(window);
        var spray = document.Layers.Last();
        await Button("Aérographe");
        SetBrush(420, "#D2A9F6");
        Gesture((.14, .579), (.39, .579));
        Gesture((.51, .799), (.89, .799));
        AssertPaintWithin(spray, both);
        Capture("06-aerographe-sans-debordement");
        WorkshopRecipe.AddRaster(window);
        var gradient = document.Layers.Last();
        await Button("Dégradé raster");
        SetBrush(150, "#365A9F");
        typeof(MainWindow).GetField("_rasterOtherInk", flags)!.SetValue(window, VectorColor.Parse("#9FC9E4"));
        Call("BuildRasterContext");

        await Layout();
        Gesture((.20, .58), (.80, .79));
        AssertPaintWithin(gradient, both);
        var beforeRedo = gradient.Shapes.Count;
        Assert.True(window.UiCommands.TryExecute("edit.undo"));
        Assert.Empty(gradient.Shapes);
        Assert.True(window.UiCommands.TryExecute("edit.redo"));
        Assert.Equal(beforeRedo, gradient.Shapes.Count);
        Capture("07-degrade-annuler-retablir");
        await SaveWithFlyout("Union des repères", custom: true);

        var standalone = Path.Combine(output, "Porsche-RSR19-reperes-locaux.odluv");
        profile = Assert.IsType<WorkshopUvProfile>(Call("CurrentUvProfile", document, document.Livery));
        profile.Write(standalone);
        Assert.Equal(3, WorkshopUvProfile.Read(standalone, key).Entries.Length);
        Assert.True(await (Task<bool>)Call("SaveDocumentAsync", true)!);

        Call("BeginWorkshopCreation", false, null, null);
        window = WorkshopRecipe.Active(window);
        document = WorkshopRecipe.DocumentOf(window);
        viewport = window.GetVisualDescendants().OfType<CanvasViewportControl>().Single();
        stage = viewport.InteractionSurface;
        var draft = Field("_workshopDraft")!;
        draft.GetType().GetProperty("Game", flags)!.SetValue(draft, LiveryGames.Get("lmu"));
        draft.GetType().GetProperty("Vehicle", flags)!.SetValue(draft, WorkshopCatalog.PorscheRsr);
        draft.GetType().GetProperty("Step", flags)!.SetValue(draft, 3);
        draft.GetType().GetProperty("PendingTemplate", flags)!.SetValue(draft, template);
        Call("RenderWorkshopCreation");
        await Until(() => window.GetLogicalDescendants().OfType<Button>().Any(item => Equals(item.Content, "Importer et ouvrir l’atelier")));
        var import = window.GetLogicalDescendants().OfType<Button>().Last(item => Equals(item.Content, "Importer et ouvrir l’atelier"));
        Click(import);
        await Until(() => document.OdlId != previousId && document.Livery?.Vehicle == original.Vehicle);
        await Layout();
        var fresh = Assert.IsType<LiveryProject>(document.Livery);
        Assert.Equal(original.GuideHash, fresh.GuideHash);
        Assert.DoesNotContain(document.Layers, layer => fresh.IsRasterLayer(layer.Id));
        Call("SetRasterTool", RasterTool.Island);
        Move(b);
        await Task.Delay(130);
        Assert.Contains(side, Assert.IsType<string>(Field("_uvHoverLabel")));
        Gesture(b, b);
        Assert.True(In(Assert.IsType<PixelSelection>(Field("_pixelSelection")), b));
        await Button("Pinceau");
        ((ComboBox)Field("_rasterScopeChoice")!).SelectedIndex = (int)RasterPaintScope.Uv;
        var limit = window.GetVisualDescendants().OfType<CheckBox>().Single(box =>
            Avalonia.Automation.AutomationProperties.GetName(box) == "Limiter aux surfaces peinturables");
        limit.IsChecked = true;
        SetBrush(390, "#DC8267");
        await Layout();
        Gesture((.515, .788), (.88, .788));
        var freshPaint = Assert.Single(document.Layers, layer => document.Livery!.IsRasterLayer(layer.Id));
        AssertPaintWithin(freshPaint, both);
        Capture("08-profil-reutilise-sur-une-nouvelle-livree");

        file = Path.Combine(output, "Porsche-47-Nouvelle-Livree.odl");
        Assert.True(await (Task<bool>)Call("SaveDocumentAsync", true)!);
        await (Task)Call("OpenOdlProjectAsync", file)!;
        window = WorkshopRecipe.Active(window);
        document = WorkshopRecipe.DocumentOf(window);
        await Layout();
        ReleasePreviousFrames();
        ExportCurrent();
        ReleasePreviousFrames();
        await Button("Texture finale");
        Assert.IsType<Bitmap>(Field("_finalExportBitmap"));
        Capture("09-texture-lmu");

        void ExportCurrent()
        {
            var current = document.Livery!;
            var game = LiveryGames.Get(current.Game);
            object?[] parameters = [document, current, game, null, null, null];
            Assert.Empty(Assert.IsType<System.Collections.Generic.List<string>>(Call("PrepareLiveryPaint", parameters)));
            var textures = game.Encode(current, Assert.IsType<byte[]>(parameters[4]), Assert.IsType<ImagePixels>(parameters[5]));
            var export = LiveryDelivery.Export(output, textures, "LMU-Porsche-UV");
            LiveryDelivery.VerifyExport(export, textures);
        }

        static void ReleasePreviousFrames()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }

        object? Field(string member) => typeof(MainWindow).GetField(member, flags)!.GetValue(window);
        object? Call(string name, params object?[] args) => typeof(MainWindow).GetMethod(name, flags)!.Invoke(window, args);
        void SetBrush(double size, string ink)
        {
            typeof(MainWindow).GetField("_rasterBrush", flags)!.SetValue(window, new RasterBrush(size, .68, 1, .72, .12, 1, 42, true));
            typeof(MainWindow).GetField("_rasterInk", flags)!.SetValue(window, VectorColor.Parse(ink));
            Call("BuildRasterContext");
            window.UpdateLayout();
        }
        async Task SaveWithFlyout(string name, bool custom = false)
        {
            var button = window.GetVisualDescendants().OfType<Button>().Last(item => Equals(item.Content, "Profil UV") && item.IsEffectivelyVisible);
            var flyout = Assert.IsType<Flyout>(button.Flyout);
            flyout.ShowAt(button);
            await Layout();
            var content = Assert.IsType<StackPanel>(flyout.Content);
            content.Children.OfType<TextBox>().Single(item => AutomationProperties.GetName(item) == "Nom de la sélection UV").Text = name;
            content.Children.OfType<ComboBox>().Single(item => item.ItemsSource is string[]).SelectedIndex = custom ? 0 : (int)UvEntryRole.Paintable;
            Click(content.Children.OfType<Button>().Single(item => Equals(item.Content, custom ? "Mémoriser la sélection" : "Confirmer la zone et mémoriser")));
            await Layout();
            flyout.Hide();
            await Layout();
        }
        async Task Polygon((double, double)[] points, string? shot = null)
        {
            foreach (var point in points) Gesture(point, point);
            if (shot != null) Capture(shot);
            stage.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            await Layout();
        }
        bool In(PixelSelection selection, (double X, double Y) location) =>
            selection.Coverage[(int)(location.Y * selection.Height) * selection.Width + (int)(location.X * selection.Width)] > 0;
        void AssertPaintWithin(ILayer layer, PixelSelection selection)
        {
            var tiles = RasterPaintLayers.Read(document, layer.Shapes, 4096, 4096);
            Assert.NotEmpty(tiles);
            foreach (var (position, shape) in tiles)
            {
                var pixels = shape.Pixels;
                var rgba = pixels.Rgba;
                for (var y = 0; y < pixels.Height; y++)
                for (var x = 0; x < pixels.Width; x++)
                    if (rgba[(y * pixels.Width + x) * 4 + 3] != 0)
                        Assert.True(selection.Coverage[(y + position.Y) * 4096 + x + position.X] > 0);
            }
        }
        Task Layout() => Dispatcher.UIThread.InvokeAsync(window.UpdateLayout, DispatcherPriority.ApplicationIdle).GetTask();
        async Task Until(Func<bool> ready)
        {
            for (var i = 0; i < 500; i++)
            {
                if (ready()) return;
                await Task.Delay(100);
            }
            throw new InvalidOperationException(string.Join("\n", window.GetVisualDescendants().OfType<TextBlock>()
                .Where(item => item.IsEffectivelyVisible).Select(item => item.Text)));
        }
        void Click(Button button) => typeof(Button).GetMethod("OnClick", flags)!.Invoke(button, null);
        async Task Button(string name)
        {
            Click(window.GetVisualDescendants().OfType<Button>().Last(item => item.IsEffectivelyVisible &&
                (Equals(item.Content, name) || AutomationProperties.GetName(item) == name)));
            await Layout();
        }
        Avalonia.Point Position((double X, double Y) point)
        {
            var page = document.PageBounds;
            return stage.TranslatePoint(viewport.ViewportState.WorldToScreen(
                new(page.MinX + page.Width * point.X, page.MinY + page.Height * point.Y)), window)!.Value;
        }
        void Move((double X, double Y) to)
        {
            using var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true);
            stage.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, stage, pointer, window, Position(to), 1,
                new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.Other), KeyModifiers.None));
        }
        void Gesture((double X, double Y) from, (double X, double Y) to, KeyModifiers modifiers = KeyModifiers.None)
        {
            using var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true);
            stage.RaiseEvent(new PointerPressedEventArgs(stage, pointer, window, Position(from), 1,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed), modifiers));
            if (from != to) stage.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, stage, pointer, window, Position(to), 2,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.Other), modifiers));
            stage.RaiseEvent(new PointerReleasedEventArgs(stage, pointer, window, Position(to), 3,
                new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased), modifiers, MouseButton.Left));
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
