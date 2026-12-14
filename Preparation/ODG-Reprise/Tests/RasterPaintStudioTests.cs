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
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.ViewModels;
using OpenDarkLivery.Candidate.Views;
using SkiaSharp;
using Xunit;
using Pointer = Avalonia.Input.Pointer;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class RasterPaintStudioTests
{
    [Fact]
    public void SparseStrokeSelectionIslandsAndPadding()
    {
        var brush = new RasterBrush(22, .8, 1, .9, .12, 1, 36, true);
        var wide = new RasterPaintStroke(4096, 6144, new System.Collections.Generic.Dictionary<PaintTile, ImageShape>(),
            null, RasterTool.Brush, brush, VectorColor.Parse("#FF8040"));
        wide.Move(new(245, 6000), 1);
        wide.FinishPath(new(780, 6000), 1);
        for (var x = 246; x < 780; x++) Assert.True(wide.Sample(x, 6000).A > 120);
        Assert.InRange(wide.Changed.Count(), 3, 5);
        Assert.Equal(0, wide.Sample(10, 6000).A);

        const int w = 90, h = 50;
        var islands = new byte[w * h];
        for (var y = 11; y < 30; y++)
        for (var x = 8; x < 85; x++)
            if (x < 28 || x > 55) islands[y * w + x] = 255;
        var trusted = new RasterUvCoverage(w, h, islands, null);
        var descriptor = new LiveryProject("lmu", "c", "gte", "UV", w, h, Guid.NewGuid(), null, null, true,
            [], null, [], new string('a', 64), null, null);
        var left = Assert.IsType<PixelSelection>(trusted.At(12, 20, descriptor).Selection);
        var right = Assert.IsType<PixelSelection>(trusted.At(60, 20, descriptor).Selection);
        var joint = left.Combine(right, PixelSelectionOperation.Add);
        Assert.Equal(islands, joint.Coverage);
        Assert.True(left.Combine(right, PixelSelectionOperation.Intersect).IsEmpty);
        Assert.Equal(left.Coverage, joint.Combine(right, PixelSelectionOperation.Subtract).Coverage);
        Assert.True(left.Filter(2, SelectionFilter.Grow).Coverage[20 * w + 7] > 0);
        Assert.Equal(0, left.Filter(2, SelectionFilter.Shrink).Coverage[20 * w + 8]);
        Assert.InRange(left.Filter(3, SelectionFilter.Feather).Coverage[20 * w + 8], 1, 254);
        foreach (var tool in new[] { RasterTool.Brush, RasterTool.Spray, RasterTool.Gradient, RasterTool.Bucket })
        {
            var stroke = new RasterPaintStroke(w, h, new System.Collections.Generic.Dictionary<PaintTile, ImageShape>(),
                joint.Coverage, tool, brush, VectorColor.Parse("#FF8040"));
            if (tool == RasterTool.Gradient) stroke.Gradient(new(1, 20), new(88, 20), VectorColor.Parse("#3061FF"));
            else if (tool == RasterTool.Bucket) stroke.Bucket(20, 20, 10);
            else { stroke.Move(new(10, 20), 1); stroke.FinishPath(new(80, 20), 1); }
            Assert.NotEmpty(stroke.Changed);
            for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
                if (islands[y * w + x] == 0) Assert.Equal(0, stroke.Sample(x, y).A);
        }
        var texture = new byte[w * h * 4];
        texture[(20 * w + 8) * 4] = 210;
        texture[(20 * w + 8) * 4 + 3] = 255;
        texture[(19 * w + 8) * 4] = 210;
        texture[(19 * w + 8) * 4 + 3] = 255;
        var protection = new byte[texture.Length];
        protection[(20 * w + 7) * 4 + 3] = 255;
        trusted.Pad(texture, 2, ImagePixels.FromRgba(w, h, protection));
        Assert.Equal(0, texture[(20 * w + 7) * 4 + 3]);
        Assert.Equal(210, texture[(19 * w + 7) * 4]);
        Assert.Equal(0, texture[(20 * w + 5) * 4 + 3]);
    }

    [Fact]
    public async Task PorscheRasterNativeRecipe()
    {
        var folder = Environment.GetEnvironmentVariable("ODL_RASTER_RECIPE");
        var input = Environment.GetEnvironmentVariable("ODL_RASTER_PORSCHE");
        var originalTexture = Environment.GetEnvironmentVariable("ODL_RASTER_BASELINE_TGA");
        if (!OperatingSystem.IsWindows() || folder == null || input == null || originalTexture == null) return;
        Directory.CreateDirectory(folder);
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                CandidatePaths.UseDataDirectory(Path.Combine(folder, "profile"));
                Program.BuildAvaloniaApp().AfterSetup(_ => Dispatcher.UIThread.Post(async () =>
                {
                    var lifetime = (IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!;
                    try { await Run((MainWindow)lifetime.MainWindow!, folder, input, originalTexture); }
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

    private static async Task Run(MainWindow window, string folder, string input, string originalTexture)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        Assert.NotEqual(IntPtr.Zero, window.TryGetPlatformHandle()!.Handle);
        ((App)Application.Current!).ThemeService.SetMode(ThemeMode.Sport);
        window.WindowState = WindowState.Normal;
        window.Width = 1600; window.Height = 1040;
        var file = Path.Combine(folder, "Porsche-47-Peinture-Raster.odl");
        window.OdlPathPickerForTests = (_, _) => Task.FromResult<string?>(file);
        window.OdlMessageForTests = (title, message) => throw new InvalidOperationException(title + " · " + message);
        await (Task)Call("OpenOdlProjectAsync", input)!;
        await Layout();
        var model = (MainWindowViewModel)Field("_viewModel")!;
        var document = (Document)model.Document;
        var project = Assert.IsType<LiveryProject>(document.Livery);
        Assert.Equal("porsche-911-rsr-19", project.Vehicle);
        Assert.Equal((4096, 4096), (project.Width, project.Height));
        var viewport = window.GetVisualDescendants().OfType<CanvasViewportControl>().Single();
        var profile = LiveryGames.Get(project.Game);
        var prior = Prepare().Paint;
        // The archived TGA used the local image origin for both copies. Verify its
        // entire pixel buffer separately, then check the opposite-side placement
        // specified by the Horizon recipe using detached images, without clone rendering.
        var logos = document.Layers.Single(l => l.Name == "Logos");
        var linked = logos.Shapes.OfType<LinkedCloneShape>().ToArray();
        Assert.Equal(2, linked.Length);
        var indices = linked.Select(c => logos.Shapes.IndexOf(c)).ToArray();
        var referencePixels = LiveryTextures.ReadTga(originalTexture).CopyRgba();
        try
        {
            for (var i = 0; i < linked.Length; ++i)
            {
                var clone = linked[i];
                var copy = Assert.IsType<ImageShape>(clone.Source.Clone());
                copy.DocumentTransform = DocumentAffine.Identity;
                copy.MoveTo(clone.Transform.X, clone.Transform.Y);
                copy.DocumentTransform = clone.DocumentTransform;
                logos.Shapes[indices[i]] = copy;
            }
            Assert.True(Prepare().Paint.AsSpan().SequenceEqual(referencePixels), "Témoin historique V4 différent.");
            for (var i = 0; i < linked.Length; ++i)
            {
                var source = linked[i].Source;
                var bounds = source.GetWorldBounds();
                var copy = Assert.IsType<ImageShape>(source.Clone());
                copy.DocumentTransform = DocumentAffine.Translation(0,
                    document.PageBounds.Height * 1.202 - 2 * bounds.CenterY) * source.DocumentTransform;
                logos.Shapes[indices[i]] = copy;
                Assert.Equal(bounds.CenterX, linked[i].GetWorldBounds().CenterX, 6);
                Assert.Equal(document.PageBounds.Height * 1.202 - bounds.CenterY, linked[i].GetWorldBounds().CenterY, 6);
            }
            Assert.True(prior.AsSpan().SequenceEqual(Prepare().Paint), "Les logos liés diffèrent des images indépendantes.");
        }
        finally
        {
            for (var i = 0; i < linked.Length; ++i) logos.Shapes[indices[i]] = linked[i];
        }
        var guide = LiveryTextures.TechnicalImage(document, project.GuideLayer, project.GuideHash);
        var guideKey = Assert.IsType<ImagePixels>(guide).ContentKey;
        var originalIds = document.Layers.Select(layer => layer.Id).ToArray();
        await Button("Pinceau");
        Set("_rasterBrush", new RasterBrush(150, .68, .9, .65, .15, .94, 50, true));
        Set("_rasterInk", VectorColor.Parse("#F79345"));
        Gesture((.432, .391), (.87, .414));
        await Layout();
        var free = Assert.Single(document.Layers, layer => document.Livery!.IsRasterLayer(layer.Id));
        Assert.DoesNotContain(free.Id, originalIds);
        Assert.Contains(viewport.GetVisualDescendants(), visual => visual is RasterPaintLayerControl);
        Assert.NotEmpty(free.Shapes);
        Assert.True(At(free, 2250, 1654).A > 0);
        Capture("01-pinceau-libre");

        Call("SetRasterTool", RasterTool.Polygon);
        foreach (var p in new[] { (.181, .525), (.332, .525), (.358, .575), (.305, .611), (.168, .593) }) Gesture(p, p);
        viewport.InteractionSurface.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
        var selected = Assert.IsType<PixelSelection>(Field("_pixelSelection"));
        Assert.False(selected.IsEmpty);
        Capture("02-lasso-sur-le-gabarit");
        WorkshopRecipe.AddRaster(window);
        var paint = document.Layers.Last();
        Assert.NotSame(free, paint);
        await Button("Aérographe");
        Set("_rasterBrush", new RasterBrush(330, .25, .85, .72, .10, 1, 80, true));
        Set("_rasterInk", VectorColor.Parse("#FFD570"));
        Scope(RasterPaintScope.Selection);
        Gesture((.14, .547), (.36, .547));
        Assert.NotEmpty(paint.Shapes);
        OnlyInside(paint, selected);
        Capture("03-spray-dans-la-selection");

        await Button("Dégradé raster");
        Set("_rasterInk", VectorColor.Parse("#E45731"));
        Set("_rasterOtherInk", VectorColor.Parse("#F9C965"));
        Gesture((.17, .545), (.35, .598));
        OnlyInside(paint, selected);
        await Button("Estompe");
        Set("_rasterBrush", new RasterBrush(150, .70, .9, .9, .12, 1, 22, true));
        var beforeSmudge = paint.Shapes.Cast<ImageShape>().Select(image => image.Pixels.ContentKey).ToArray();
        Gesture((.218, .551), (.28, .570));
        Assert.False(beforeSmudge.SequenceEqual(paint.Shapes.Cast<ImageShape>().Select(image => image.Pixels.ContentKey)));
        OnlyInside(paint, selected);
        Capture("04-degrade-et-estompe");

        await Button("Gomme");
        Set("_rasterBrush", new RasterBrush(62, .90, 1, 1, .10, 1, 22, true));
        var before = At(paint, 1050, 2310).A;
        Assert.True(before > 0);
        Gesture((.243, 2310d / 4096), (.273, 2310d / 4096));
        Assert.Equal(0, At(paint, 1050, 2310).A);
        Assert.True(window.UiCommands.TryExecute("edit.undo"));
        Assert.Equal(before, At(paint, 1050, 2310).A);
        Assert.True(window.UiCommands.TryExecute("edit.redo"));
        Assert.Equal(0, At(paint, 1050, 2310).A);
        Capture("05-gomme-et-historique");

        Call("ShowStudioLayerProperties", document, paint);
        var opacity = ((OpenDarkLivery.Candidate.Views.OpacityControl)Field("_studioLayerOpacity")!).Children.OfType<Slider>().Single();
        opacity.Value = 78;
        var blend = (ComboBox)Field("_studioRasterBlend")!;
        blend.SelectedIndex = (int)RasterBlend.Screen;
        Assert.Equal(.78, document.Livery!.Settings(paint).Opacity);
        Assert.Equal(RasterBlend.Screen, document.Livery!.Settings(paint).Raster!.Blend);
        Call("ApplyRasterLayerMask", document, paint, false);
        Assert.NotNull(RasterPaintLayers.Mask(paint));
        Capture("06-calque-alpha-fusion-et-masque");

        Call("SetRasterTool", RasterTool.Island);
        Gesture((.253, .55), (.253, .55));
        Assert.Contains("Îlots non vérifiés", ((TextBlock)Field("_rasterStatus")!).Text);
        await Button("Pinceau");
        Scope(RasterPaintScope.Uv);
        var unchanged = document.History.UndoCount;
        Gesture((.32, .57), (.37, .57));
        Assert.Equal(unchanged, document.History.UndoCount);
        Capture("07-couverture-uv-indisponible");
        Scope(RasterPaintScope.Free);

        Call("StopRasterTool", false);
        await (Task)Call("PrepareCreationImageAsync", Path.Combine(Path.GetDirectoryName(input)!, "APEX.png"), document.OdlId)!;
        await Layout();
        Gesture((.254, .582), (.254, .582));
        await Button("Texte");
        Gesture((.66, .385), (.66, .385));
        var editor = Assert.IsType<TextBox>(Field("_inlineTextEditor"));
        editor.Text = "HORIZON 47";
        editor.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
        Assert.Contains(document.Layers.SelectMany(layer => layer.Shapes).OfType<ITextShape>(), shape => shape.Content == "HORIZON 47");

        var rendered = Prepare();
        Assert.False(prior.AsSpan().SequenceEqual(rendered.Paint), "Les pixels du raster doivent atteindre la sortie LMU.");
        var pixel = (1654 * project.Width + 2250) * 4;
        Assert.False(prior.AsSpan(pixel, 4).SequenceEqual(rendered.Paint.AsSpan(pixel, 4)), "Le trait libre doit apparaître aux mêmes coordonnées à l’export.");
        await Button("Texture finale");
        Capture("08-texture-finale");
        await Button("Création");
        Assert.True(await (Task<bool>)Call("SaveDocumentAsync", true)!);
        await (Task)Call("OpenOdlProjectAsync", file)!;
        window = WorkshopRecipe.Active(window);
        document = WorkshopRecipe.DocumentOf(window);
        await Layout();
        var current = document.Livery!;
        Assert.Equal(guideKey, LiveryTextures.TechnicalImage(document, current.GuideLayer, current.GuideHash)?.ContentKey);
        var restored = document.Layers.Single(layer => layer.Id == paint.Id);
        Assert.Equal(.78, current.Settings(restored).Opacity);
        Assert.Equal(RasterBlend.Screen, current.Settings(restored).Raster!.Blend);
        Assert.NotNull(RasterPaintLayers.Mask(restored));
        var reopened = Prepare();
        Assert.True(reopened.Paint.AsSpan().SequenceEqual(rendered.Paint));
        var outputs = profile.Encode(current, reopened.Paint, reopened.Regions);
        var export = LiveryDelivery.Export(folder, outputs, "LMU-Porsche47-Raster");
        LiveryDelivery.VerifyExport(export, outputs);
        Capture("09-projet-reouvert");

        object? Call(string name, params object?[] args) => typeof(MainWindow).GetMethod(name, flags)!.Invoke(window, args);
        object? Field(string name) => typeof(MainWindow).GetField(name, flags)!.GetValue(window);
        void Set(string name, object value)
        {
            typeof(MainWindow).GetField(name, flags)!.SetValue(window, value);
            Call("BuildRasterContext");
        }
        void Scope(RasterPaintScope mode) => ((ComboBox)Field("_rasterScopeChoice")!).SelectedIndex = (int)mode;
        Task Layout() => Dispatcher.UIThread.InvokeAsync(window.UpdateLayout, DispatcherPriority.ApplicationIdle).GetTask();
        async Task Button(string name)
        {
            var button = window.GetVisualDescendants().OfType<Button>().Last(item => item.IsEffectivelyVisible &&
                (Equals(item.Content, name) || AutomationProperties.GetName(item) == name));
            typeof(Button).GetMethod("OnClick", flags)!.Invoke(button, null);
            await Layout();
        }
        (byte[] Paint, ImagePixels Regions) Prepare()
        {
            object?[] args = [document, document.Livery, profile, null, null, null];
            Assert.Empty(Assert.IsType<System.Collections.Generic.List<string>>(Call("PrepareLiveryPaint", args)));
            return (Assert.IsType<byte[]>(args[4]), Assert.IsType<ImagePixels>(args[5]));
        }
        VectorColor At(ILayer layer, int x, int y)
        {
            var key = PaintTile.At(x, y);
            var tiles = RasterPaintLayers.Read(document, layer.Shapes, 4096, 4096);
            if (!tiles.TryGetValue(key, out var tile)) return default;
            var pixels = tile.Pixels.Rgba;
            var i = ((y - key.Y) * tile.Pixels.Width + x - key.X) * 4;
            return new(pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]);
        }
        void OnlyInside(ILayer layer, PixelSelection selection)
        {
            foreach (var (key, tile) in RasterPaintLayers.Read(document, layer.Shapes, 4096, 4096))
            {
                var pixels = tile.Pixels.Rgba;
                for (var y = 0; y < tile.Pixels.Height; y++)
                for (var x = 0; x < tile.Pixels.Width; x++)
                    if (pixels[(y * tile.Pixels.Width + x) * 4 + 3] != 0)
                        Assert.True(selection.Coverage[(key.Y + y) * selection.Width + key.X + x] != 0);
            }
        }
        void Gesture((double X, double Y) from, (double X, double Y) to)
        {
            var surface = viewport.InteractionSurface;
            using var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true);
            Avalonia.Point Point((double X, double Y) p)
            {
                var page = document.PageBounds;
                return surface.TranslatePoint(viewport.ViewportState.WorldToScreen(
                    new(page.MinX + page.Width * p.X, page.MinY + page.Height * p.Y)), window)!.Value;
            }
            surface.RaiseEvent(new PointerPressedEventArgs(surface, pointer, window, Point(from), 1,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed), KeyModifiers.None));
            if (from != to) surface.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, surface, pointer, window, Point(to), 2,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.Other), KeyModifiers.None));
            surface.RaiseEvent(new PointerReleasedEventArgs(surface, pointer, window, Point(to), 3,
                new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased), KeyModifiers.None, MouseButton.Left));
        }
        void Capture(string filename)
        {
            window.UpdateLayout();
            var scale = window.RenderScaling;
            using var bitmap = new RenderTargetBitmap(new PixelSize((int)(window.ClientSize.Width * scale),
                (int)(window.ClientSize.Height * scale)), new Vector(96 * scale, 96 * scale));
            bitmap.Render(window);
            bitmap.Save(Path.Combine(folder, filename + ".png"), PngBitmapEncoderOptions.Default);
        }
    }
}
