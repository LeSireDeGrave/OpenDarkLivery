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
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Services;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.ViewModels;
using OpenDarkLivery.Candidate.Views;
using Xunit;
using Pointer = Avalonia.Input.Pointer;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class StudioPorscheNativeTests
{
    [Fact]
    public async Task CreateAndDeliverPorscheInNativeStudio()
    {
        var folder = Environment.GetEnvironmentVariable("ODL_STUDIO_RECIPE");
        var source = Environment.GetEnvironmentVariable("ODL_STUDIO_PSD");
        if (!OperatingSystem.IsWindows() || folder == null || source == null) return;
        Directory.CreateDirectory(folder);
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                CandidatePaths.UseDataDirectory(Path.Combine(folder, "profile"));
                Program.BuildAvaloniaApp().AfterSetup(_ => Dispatcher.UIThread.Post(async () =>
                {
                    var desktop = (IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!;
                    try { await Recipe((MainWindow)desktop.MainWindow!, folder, source); }
                    catch (Exception error) { done.TrySetException(error); }
                    finally { desktop.Shutdown(); }
                }, DispatcherPriority.ApplicationIdle)).StartWithClassicDesktopLifetime([], ShutdownMode.OnExplicitShutdown);
                done.TrySetResult();
            }
            catch (Exception error) { done.TrySetException(error); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await done.Task.WaitAsync(TimeSpan.FromMinutes(5));
    }

    private static async Task Recipe(MainWindow window, string folder, string source)
    {
        const BindingFlags members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        Assert.NotEqual(IntPtr.Zero, window.TryGetPlatformHandle()!.Handle);
        ((App)Application.Current!).ThemeService.SetMode(ThemeMode.Sport);
        window.WindowState = WindowState.Normal;
        window.Width = 1600;
        window.Height = 1040;
        var file = Path.Combine(folder, "Porsche-47-Equipe-Horizon.odl");
        window.OdlMessageForTests = (title, message) => throw new InvalidOperationException(title + " · " + message);
        window.OdlPathPickerForTests = (_, _) => Task.FromResult<string?>(file);
        var document = (Document)((MainWindowViewModel)Field("_viewModel")!).Document;
        Call("BeginWorkshopCreation", false, null, null);
        var draft = Field("_workshopDraft")!;
        draft.GetType().GetProperty("Game", members)!.SetValue(draft, LiveryGames.Get("lmu"));
        draft.GetType().GetProperty("Vehicle", members)!.SetValue(draft, WorkshopCatalog.PorscheRsr);
        draft.GetType().GetProperty("Step", members)!.SetValue(draft, 3);
        draft.GetType().GetProperty("PendingTemplate", members)!.SetValue(draft, source);
        Call("RenderWorkshopCreation");
        await Until(() => Find("Importer et ouvrir l’atelier") != null);
        Capture("01-template-officiel");
        await Click(Find("Importer et ouvrir l’atelier")!);
        await Until(() => document.Livery != null && window.GetVisualDescendants().OfType<CanvasViewportControl>()
            .Any(candidate => candidate.IsEffectivelyVisible));
        await Layout();
        var project = Assert.IsType<LiveryProject>(document.Livery);
        Assert.Equal("porsche-911-rsr-19", project.Vehicle);
        Assert.Equal((4096, 4096), (project.Width, project.Height));
        Assert.NotNull(project.RegionLayer);
        Assert.Null(project.Model);
        var guide = document.Layers.Single(layer => layer.Id == project.GuideLayer);
        Assert.True(guide.IsLocked && guide.IsVisible);
        var canvas = window.GetVisualDescendants().OfType<CanvasViewportControl>().Single();
        var layers = window.GetVisualDescendants().OfType<ObjectBrowserControl>().Single();
        var properties = window.GetVisualDescendants().OfType<ShapePropertiesControl>().Single();
        var selection = (ISelectionService)Field("_selectionService")!;
        var inspector = (ShapePropertiesViewModel)Field("_shapeProperties")!;
        var browser = (ObjectBrowserViewModel)Field("_objectBrowser")!;
        Assert.True(layers.IsEffectivelyVisible && properties.IsEffectivelyVisible);
        await Click(Find("UV seuls")!);
        Assert.Contains(canvas.GetVisualDescendants().OfType<Image>(), image => image.Name == "UvContours" && !image.IsHitTestVisible);
        Capture("02-uv-seuls");
        await Click(Find("Création")!);
        Assert.Equal("Free", project.Paint?.Origin);
        var baseLayer = document.Layers.Single(layer => layer.Id == project.Paint!.Layer);
        SelectLayer(baseLayer);
        await Layout();
        var mask = window.GetVisualDescendants().OfType<Expander>().Single(item => Equals(item.Header, "Masque de carrosserie"));
        Assert.False(mask.IsExpanded);
        var paintColor = (CompactColorPickerControl)Field("_paintColor")!;
        paintColor.ColorHex = "#16374B";
        Assert.Equal("#16374B", document.Livery!.Paint!.Color);
        Capture("03-fond-libre");
        var bands = document.Layers.Single(layer => layer.Name == "Bandes");
        SelectLayer(bands);
        var selectionTool = () => Find("Sélection")!;
        foreach (var (start, end, color) in new[]
        {
            ((.43, .423), (.975, .454), "#E8603B"),
            ((.45, .457), (.951, .471), "#F2C76C"),
            ((.43, .768), (.975, .799), "#E8603B"),
            ((.45, .750), (.951, .764), "#F2C76C"),
            ((.14, .533), (.36, .558), "#E8603B"),
            ((.14, .564), (.36, .579), "#F2C76C")
        })
        {
            await Click(Find("Rectangle")!);
            PointerAt(start, end);
            Assert.IsType<RectangleShape>(Assert.Single(selection.GetSelectedShapes()));
            inspector.FillColor = color;
        }
        Assert.Equal(6, bands.Shapes.Count);
        await Click(selectionTool());
        var logos = document.Layers.Single(layer => layer.Name == "Logos");
        SelectLayer(logos);
        foreach (var (name, color, position) in new[]
        {
            ("HORIZON", "#FFE5A2", (.72, .399)), ("APEX", "#F4EEE4", (.89, .385))
        })
        {
            var logo = Path.Combine(folder, name + ".png");
            MakeLogo(logo, name, color);
            await (Task)Call("PrepareCreationImageAsync", logo, document.OdlId)!;
            await Layout();
            PointerAt(position, position);
            Assert.IsType<ImageShape>(Assert.Single(selection.GetSelectedShapes()));
        }
        Assert.Equal(2, logos.Shapes.Count);
        var numbers = document.Layers.Single(layer => layer.Name == "Numéros");
        SelectLayer(numbers);
        await TextAt("47", (.569, .411), "110", bold: true);
        await TextAt("47", (.569, .812), "110", bold: true);
        await TextAt("47", (.252, .602), "135", bold: true);
        Assert.Equal(3, numbers.Shapes.Count);
        var drivers = document.Layers.Single(layer => layer.Name == "Textes");
        SelectLayer(drivers);
        await TextAt("L. RIVIÈRE  /  N. DELMAS", (.729, .375), "35", bold: true);
        await TextAt("L. RIVIÈRE  /  N. DELMAS", (.729, .828), "35", bold: true);
        Assert.Equal(2, drivers.Shapes.Count);

        foreach (var shape in logos.Shapes.ToArray())
        {
            Call("SelectHistoryShapes", new object?[] { new IShape[] { shape } });
            Assert.True(window.UiCommands.TryExecute("clone.create"));
            var copy = Assert.IsType<LinkedCloneShape>(Assert.Single(selection.GetSelectedShapes()));
            Assert.Same(shape, copy.Source);
            var bounds = shape.GetWorldBounds();
            Call("MoveLiverySelection", new IShape[] { copy }, bounds.CenterX - copy.GetWorldBounds().CenterX,
                document.PageBounds.Height * 1.202 - bounds.CenterY - copy.GetWorldBounds().CenterY, "Reproduire sur le côté opposé");
        }
        Assert.Equal(4, logos.Shapes.Count);
        browser.ToggleLayerVisibility(logos);
        Assert.False(logos.IsVisible);
        Capture("04-logos-masques");
        browser.ToggleLayerVisibility(logos);
        Assert.True(logos.IsVisible);
        SelectLayer(bands);
        var opacity = window.GetVisualDescendants().OfType<Slider>()
            .Single(input => AutomationProperties.GetName(input) == "Opacité du calque");
        opacity.Value = 85;
        Assert.Equal(.85, document.Livery!.LayerOpacity(bands));
        var grouping = browser.Rows.OfType<ObjectBrowserLayerRowViewModel>()
            .Where(row => row.Layer == logos || row.Layer == drivers).Cast<object>().ToArray();
        layers.RestoreSelection(grouping);
        await Layout();
        await Click(layers.GetVisualDescendants().OfType<Button>().Single(button =>
            AutomationProperties.GetName(button) == "Nouveau groupe"));
        var grouped = Assert.Single(browser.Rows.OfType<ObjectBrowserLayerGroup>());
        Assert.Equal(grouped.Name, logos.BrowserFolder);
        Assert.Equal(grouped.Name, drivers.BrowserFolder);
        await Layout();
        Capture("05-livree-creation");

        await Click(Find("Texture finale")!);
        Assert.False(canvas.IsVisible);
        Capture("06-texture-finale");
        await Click(Find("Création")!);
        Assert.True(await (Task<bool>)Call("SaveDocumentAsync", true)!);
        Call("OnCloseWorkshopProject", null, new RoutedEventArgs());
        await Until(() => document.Livery == null);
        await (Task)Call("OpenOdlProjectAsync", file)!;
        await Layout();
        project = document.Livery!;
        Assert.Equal(grouped.Name, document.Layers.Single(layer => layer.Id == logos.Id).BrowserFolder);
        Assert.Equal(grouped.Name, document.Layers.Single(layer => layer.Id == drivers.Id).BrowserFolder);
        Assert.Equal("#16374B", project.Paint!.Color);
        Assert.Equal(.85, project.LayerOpacity(document.Layers.Single(layer => layer.Id == bands.Id)));
        Assert.Equal(4, document.Layers.Single(layer => layer.Id == logos.Id).Shapes.Count);
        var reopenedClones = document.Layers.Single(layer => layer.Id == logos.Id).Shapes.OfType<LinkedCloneShape>().ToArray();
        Assert.Equal(2, reopenedClones.Length);
        var reopenedBrowser = (ObjectBrowserViewModel)Field("_objectBrowser")!;
        var logoGroup = Assert.IsType<string>(document.Layers.Single(layer => layer.Id == logos.Id).BrowserFolder);
        reopenedBrowser.ToggleLayerGroup(logoGroup);
        reopenedBrowser.RevealShape(reopenedClones[0].Source);
        Assert.Contains(reopenedBrowser.Rows.OfType<ObjectBrowserShapeRowViewModel>(), row => row.Shape == reopenedClones[0].Source);
        foreach (var clone in reopenedClones)
        {
            var render = typeof(MainWindow).GetMethod("CreateShapeControl", members, null,
                [typeof(IShape), typeof(Func<ITextShape, ITextShape>)], null)!;
            var scene = RasterExportScene.Capture(document, RasterExportScope.Selection, [clone], null,
                shape => (Control?)render.Invoke(window, [shape, null]), frameBounds: document.PageBounds);
            var pixels = LiveryTextures.ReadRenderedPng(scene.EncodeTexture(1024, 1024)).CopyRgba();
            var bound = clone.GetWorldBounds();
            var page = document.PageBounds;
            var total = 0;
            for (var y = 0; y < 1024; y++)
            for (var x = 0; x < 1024; x++)
            {
                if (pixels[(y * 1024 + x) * 4 + 3] < 32) continue;
                total++;
                Assert.InRange(x, (int)((bound.MinX - page.MinX) / page.Width * 1024) - 2,
                    (int)((bound.MaxX - page.MinX) / page.Width * 1024) + 2);
                Assert.InRange(y, (int)((bound.MinY - page.MinY) / page.Height * 1024) - 2,
                    (int)((bound.MaxY - page.MinY) / page.Height * 1024) + 2);
            }
            Assert.True(total > 50);
        }
        Assert.All(document.Layers.Single(layer => layer.Id == numbers.Id).Shapes, shape => Assert.Equal("47", Assert.IsType<TextShape>(shape).Content));
        Assert.All(document.Layers.Single(layer => layer.Id == drivers.Id).Shapes, shape =>
            Assert.Equal("L. RIVIÈRE  /  N. DELMAS", Assert.IsType<TextShape>(shape).Content));
        Capture("07-projet-reouvert");
        var profile = LiveryGames.Get(project.Game);
        object?[] prepare = [document, project, profile, null, null, null];
        Assert.Empty(Assert.IsType<System.Collections.Generic.List<string>>(Call("PrepareLiveryPaint", prepare)));
        var textures = profile.Encode(project, Assert.IsType<byte[]>(prepare[4]), Assert.IsType<ImagePixels>(prepare[5]));
        var export = LiveryDelivery.Export(folder, textures);
        LiveryDelivery.VerifyExport(export, textures);
        Assert.Equal((4096, 4096), (LiveryTextures.ReadTga(Path.Combine(export, "customskin.tga")).Width,
            LiveryTextures.ReadTga(Path.Combine(export, "customskin_region.tga")).Height));

        void SelectLayer(ILayer layer)
        {
            var row = browser.Rows.OfType<ObjectBrowserLayerRowViewModel>().Single(row => row.Layer == layer);
            layers.RestoreSelection([row]);
            Assert.Contains(row, layers.SelectedItems!.Cast<object>());
        }
        async Task TextAt(string text, (double, double) point, string size, bool bold)
        {
            await Click(Find("Texte")!);
            PointerAt(point, point);
            await Layout();
            var editor = Assert.IsType<TextBox>(Field("_inlineTextEditor"));
            editor.Text = text;
            editor.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            Assert.Equal(text, Assert.IsType<TextShape>(Assert.Single(selection.GetSelectedShapes())).Content);
            inspector.TextFontSizePoints = size;
            inspector.TextBold = bold;
            inspector.FillColor = "#F4EEE4";
            await Layout();
        }
        void PointerAt((double X, double Y) from, (double X, double Y) to)
        {
            var surface = canvas.InteractionSurface;
            var page = document.PageBounds;
            Avalonia.Point Position((double X, double Y) point) => surface.TranslatePoint(canvas.ViewportState.WorldToScreen(
                new(page.MinX + point.X * page.Width, page.MinY + point.Y * page.Height)), window)!.Value;
            using var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true);
            surface.RaiseEvent(new PointerPressedEventArgs(surface, pointer, window, Position(from), 1,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed), KeyModifiers.None));
            if (from != to)
                surface.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, surface, pointer, window, Position(to), 2,
                    new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.Other), KeyModifiers.None));
            surface.RaiseEvent(new PointerReleasedEventArgs(surface, pointer, window, Position(to), 3,
                new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased), KeyModifiers.None, MouseButton.Left));
        }
        object? Field(string name) => typeof(MainWindow).GetField(name, members)!.GetValue(window);
        object? Call(string name, params object?[] args) => typeof(MainWindow).GetMethod(name, members)!.Invoke(window, args);
        Button? Find(string label) => window.GetLogicalDescendants().OfType<Button>().LastOrDefault(button =>
            button.IsEffectivelyEnabled && (Equals(button.Content, label) || AutomationProperties.GetName(button) == label));
        async Task Click(Button button)
        {
            typeof(Button).GetMethod("OnClick", members)!.Invoke(button, null);
            await Layout();
        }
        Task Layout() => Dispatcher.UIThread.InvokeAsync(window.UpdateLayout, DispatcherPriority.ApplicationIdle).GetTask();
        async Task Until(Func<bool> ready)
        {
            for (var attempt = 0; attempt < 400; attempt++)
            {
                if (ready()) return;
                await Task.Delay(100);
            }
            throw new InvalidOperationException(string.Join("\n", window.GetVisualDescendants().OfType<TextBlock>()
                .Where(label => label.IsEffectivelyVisible).Select(label => label.Text)));
        }
        void Capture(string name)
        {
            window.UpdateLayout();
            var scale = window.RenderScaling;
            using var image = new RenderTargetBitmap(new PixelSize((int)(window.ClientSize.Width * scale),
                (int)(window.ClientSize.Height * scale)), new Vector(96 * scale, 96 * scale));
            image.Render(window);
            image.Save(Path.Combine(folder, name + ".png"), PngBitmapEncoderOptions.Default);
        }
    }

    private static void MakeLogo(string path, string label, string color)
    {
        using var bitmap = new SkiaSharp.SKBitmap(420, 100);
        using var canvas = new SkiaSharp.SKCanvas(bitmap);
        canvas.Clear(SkiaSharp.SKColors.Transparent);
        using var paint = new SkiaSharp.SKPaint { Color = SkiaSharp.SKColor.Parse(color), IsAntialias = true };
        using var mark = new SkiaSharp.SKPath();
        mark.MoveTo(9, 87);
        mark.LineTo(68, 10);
        mark.LineTo(109, 10);
        mark.LineTo(51, 87);
        mark.Close();
        canvas.DrawPath(mark, paint);
        using var typeface = SkiaSharp.SKTypeface.FromFamilyName("Arial", SkiaSharp.SKFontStyle.BoldItalic);
        using var font = new SkiaSharp.SKFont(typeface, 54);
        canvas.DrawText(label, 116, 73, SkiaSharp.SKTextAlign.Left, font, paint);
        using var encoded = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        using var output = File.Create(path);
        encoded.SaveTo(output);
    }
}
