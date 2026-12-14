// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

[Collection("Avalonia controls")]
public sealed class BasePaintTests(UiSmokeSession runtime) : IClassFixture<UiSmokeSession>
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    [Fact]
    public void ExplicitProtectionAndPngCoverage()
    {
        var directory = Path.GetDirectoryName(OdlPersistenceTests.Output("paint-mask.png"))!;
        var path = Path.Combine(directory, "paint-mask.png");
        var project = new LiveryProject("ams2", Ams2Vehicle.McLaren.Id, "GT3 Gen2", Ams2Vehicle.McLaren.Template,
            4, 2, Guid.NewGuid(), null, null, true, [], null, [], new string('a', 64), null, null);
        byte[] rgba = [
            255,255,255,255, 0,0,0,255, 255,255,255,0, 128,128,128,255,
            255,255,255,255, 0,0,0,255, 255,255,255,0, 255,255,255,255
        ];
        File.WriteAllBytes(path, LiveryTextures.EncodePng(4, 2, rgba));
        var imported = PaintMask.FromPng(path, project);
        Assert.Equal(Hash(path), imported.SourceHash);
        Assert.Equal(new byte[] { 255, 0, 0, 128, 255, 0, 0, 255 }, imported.Coverage);
        var excluded = new byte[32];
        excluded[3] = 128;
        excluded[31] = 255;
        var limited = BasePaint.ExcludeProtection(imported, ImagePixels.FromRgba(4, 2, excluded));
        Assert.Equal(new byte[] { 0, 0, 0, 128, 255, 0, 0, 0 }, limited.Coverage);
        var colored = BasePaint.Tint(limited, 4, 2, new VectorColor(255, 0, 0));
        Assert.Equal(new byte[] { 0, 0, 0, 0 }, colored.CopyRgba()[..4]);
        Assert.False(BasePaint.IsLimited(imported with { Coverage = Enumerable.Repeat((byte)255, 8).ToArray() }));
        Assert.False(BasePaint.IsLimited(imported with { Coverage = new byte[8] }));
        rgba[0] = 250;
        var bad = Path.Combine(directory, "colored-not-a-mask.png");
        File.WriteAllBytes(bad, LiveryTextures.EncodePng(4, 2, rgba));
        Assert.Throws<InvalidDataException>(() => PaintMask.FromPng(bad, project));
    }

    [Fact]
    public async Task OfficialMcLarenTemplateGuidedPaintBlueRedAndBodyDds()
    {
        var output = Environment.GetEnvironmentVariable("ODL_PAINT_022");
        var source = Environment.GetEnvironmentVariable("ODL_PAINT_022_PSD");
        if (output == null || source == null) return;
        var directory = Path.Combine(output, "McLaren-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var initialHash = Hash(source);
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(4));
        await runtime.Session.Dispatch(async () =>
        {
            CandidatePaths.UseDataDirectory(Path.Combine(directory, "app-state"));
            using var fixture = new UiSmokeWindow();
            var window = fixture.Window;
            var document = (Document)fixture.Model.Document;
            var file = Path.Combine(directory, "McLaren-Peinture.odl");
            window.OdlPathPickerForTests = (_, _) => Task.FromResult<string?>(file);
            window.OdlMessageForTests = (title, message) => throw new IOException(title + " · " + message);
            var vehicle = WorkshopCatalog.Resolve("ams2", "gt3-gen2", Ams2Vehicle.McLaren.CatalogId);
            var index = PsdTemplateIndex.Read(source);
            Assert.Equal(new[] { "BACKGROUND", "UV" }, index.Layers.Select(l => l.Name));
            Assert.All(index.Layers, layer => Assert.False(layer.Mask));
            Assert.Empty(index.Paths);
            Invoke("BeginWorkshopCreation", false, null, source);
            var draft = Field("_workshopDraft")!;
            foreach (var (name, value) in new (string, object)[] { ("Game", LiveryGames.Get("ams2")), ("Vehicle", vehicle),
                ("Step", 3), ("PendingTemplate", source) })
                draft.GetType().GetProperty(name, Private | BindingFlags.Public)!.SetValue(draft, value);
            Invoke("RenderWorkshopCreation");
            Click(await WaitFor(() => Find(window, "Importer et ouvrir l’atelier")));
            var original = await WaitFor(() => document.Livery);
            Assert.True(original.LevelsPrepared);
            var initialPaint = Assert.IsType<LiveryBasePaint>(original.Paint);
            Assert.Equal("Free", initialPaint.Origin);
            Assert.Equal("#FFFFFF", initialPaint.Color);
            document.Layers.Single(layer => layer.Id == initialPaint.Layer).IsLocked = false;
            var baseBefore = Raster();
            Invoke("OpenPaintProperties");
            Assert.Empty(window.OwnedWindows);
            Assert.False(Find(window, "Valider le masque")!.IsEnabled);
            SaveFrame(window, "01-sans-masque.png");
            Click(Find(window, "Polygone · ajouter")!);
            var bounds = document.PageBounds;
            foreach (var (x, y) in new[] { (.405, .362), (.59, .362), (.585, .442), (.42, .442) })
                fixture.Click(new Core.Point(bounds.MinX + x * bounds.Width, bounds.MinY + y * bounds.Height));
            Click(Find(window, "Ajouter la zone tracée")!);
            Click(window.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == "Bleu"));
            SaveFrame(window, "02-apercu-bleu.png");
            Click(Find(window, "Valider le masque")!);
            fixture.Flush();
            var blue = Assert.IsType<LiveryBasePaint>(document.Livery!.Paint);
            Assert.Equal("#215AE6", blue.Color);
            Assert.Equal("Zones", blue.Origin);
            Assert.Equal(original.GuideHash, blue.GuideHash);
            Assert.Equal(Ams2Vehicle.McLaren.Id, blue.Vehicle);
            Assert.Equal("BODY", blue.TextureRole);
            Assert.Equal(new byte[] { 33, 90, 230, 255 }, Pixel(Raster(), .50, .405));
            SaveFrame(window, "03-creation-bleu.png");
            var layer = document.Layers.Single(l => l.Id == blue.Layer);
            Click(window.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == "Rouge"));
            fixture.Flush();
            var red = Assert.IsType<LiveryBasePaint>(document.Livery!.Paint);
            Assert.Equal(blue.Layer, red.Layer);
            Assert.Equal(blue.SourceHash, red.SourceHash);
            Assert.Same(layer, Assert.Single(document.Layers, l => l.Name == BasePaint.LayerName));
            var afterRed = Raster();
            Assert.Equal(new byte[] { 224, 50, 66, 255 }, Pixel(afterRed, .50, .405));
            foreach (var point in new[] { (.15, .2), (.50, .28), (.15, .72), (.5, .85), (.9, .50) })
                Assert.Equal(Pixel(baseBefore, point.Item1, point.Item2), Pixel(afterRed, point.Item1, point.Item2));
            fixture.Command("edit.undo");
            Assert.Equal(blue, document.Livery.Paint);
            fixture.Command("edit.redo");
            Assert.Equal(red, document.Livery.Paint);

            var page = document.PageBounds;
            Core.Point At(double x, double y) => new(page.MinX + x * page.Width, page.MinY + y * page.Height);
            window.UiCommands.CreateShape.Execute(ShapeType.Rectangle);
            fixture.Drag(At(.44, .39), At(.55, .401));
            var stripe = Assert.IsType<RectangleShape>(Assert.Single(fixture.Selection.GetSelectedShapes()));
            AddText("91", .5, .42);
            AddText("McLaren", .45, .38);
            Assert.Equal(3, document.ActiveLayer.Shapes.Count);
            fixture.Command("edit.undo");
            Assert.DoesNotContain(document.ActiveLayer.Shapes.OfType<TextShape>(), text => text.Content == "McLaren");
            fixture.Command("edit.undo");
            Assert.Equal(2, document.ActiveLayer.Shapes.Count);
            fixture.Command("edit.redo");
            fixture.Command("edit.redo");
            Assert.Equal(3, document.ActiveLayer.Shapes.Count);
            Assert.DoesNotContain(stripe, layer.Shapes);
            var visibilities = document.Layers.Select(l => l.IsVisible).ToArray();
            Click(Find(window, "UV seuls")!);
            Assert.Contains(window.GetVisualDescendants().OfType<Image>(), image => image.Name == "UvContours" && !image.IsHitTestVisible);
            SaveFrame(window, "04-template-uv.png");
            Click(Find(window, "Texture finale")!);
            var final = Assert.IsType<Bitmap>(Field("_finalExportBitmap"));
            Assert.Equal((4096, 6144), (final.PixelSize.Width, final.PixelSize.Height));
            Assert.DoesNotContain(window.GetVisualDescendants().OfType<Image>(), image => image.Name == "UvContours" && image.IsEffectivelyVisible);
            Assert.Equal(visibilities, document.Layers.Select(l => l.IsVisible));
            Assert.Equal(red, document.Livery.Paint);
            SaveFrame(window, "05-export-final.png");
            var project = document.Livery;
            var profile = LiveryGames.Get(project);
            object?[] args = [document, project, profile, null, null, null];
            Assert.Empty(Assert.IsType<List<string>>(Invoke("PrepareLiveryPaint", args)));
            var body = profile.Encode(project, Assert.IsType<byte[]>(args[4]), null)["body.dds"];
            Assert.True(body.AsSpan(84, 4).SequenceEqual("DXT1"u8));
            Assert.Equal(13, BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(28, 4)));
            File.WriteAllBytes(Path.Combine(directory, "body.dds"), body);
            using var dds = new ImageMagick.MagickImage(body, ImageMagick.MagickFormat.Dds);
            var decoded = LiveryTextures.ReadRenderedPng(dds.ToByteArray(ImageMagick.MagickFormat.Png32));
            Assert.Equal((4096, 6144), (decoded.Width, decoded.Height));
            using var preview = new MemoryStream();
            final.Save(preview, PngBitmapEncoderOptions.Default);
            Assert.True(decoded.Rgba.SequenceEqual(LiveryTextures.ReadRenderedPng(preview.ToArray()).Rgba));
            var offset = (1390 + 2520 * decoded.Width) * 4;
            Assert.Equal(new byte[] { 255, 255, 255, 255 }, decoded.Rgba.Slice(offset, 4).ToArray());
            var inside = decoded.Rgba.Slice((2300 + 2590 * decoded.Width) * 4, 4).ToArray();
            Assert.InRange((int)inside[0], 215, 234);
            Assert.InRange((int)inside[1], 43, 57);
            Assert.InRange((int)inside[2], 56, 76);
            Assert.True(await (Task<bool>)Invoke("SaveDocumentAsync", true)!);
            using (var zip = ZipFile.OpenRead(file))
            using (var manifest = JsonDocument.Parse(zip.GetEntry("manifest.json")!.Open()))
                Assert.Equal(6, manifest.RootElement.GetProperty("schemaVersion").GetInt32());
            await (Task)Invoke("OpenOdlProjectAsync", file)!;
            window = WorkshopRecipe.Active(window);
            document = WorkshopRecipe.DocumentOf(window);
            Assert.Equal(red, document.Livery!.Paint);
            Assert.NotNull(BasePaint.Pixels(document, document.Livery));
            Assert.Equal(3, document.ActiveLayer.Shapes.Count);
            SaveFrame(window, "06-v4-reouvert.png");
            return true;

            void AddText(string value, double x, double y)
            {
                window.UiCommands.CreateShape.Execute(ShapeType.Text);
                fixture.Click(At(x, y));
                var editor = Assert.IsType<TextBox>(Field("_inlineTextEditor"));
                editor.Text = value;
                fixture.Flush();
                editor.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
                fixture.Flush();
                Assert.Equal(value, Assert.IsType<TextShape>(Assert.Single(fixture.Selection.GetSelectedShapes())).Content);
            }
            byte[] Raster() => window.CaptureLiveryPaint(document, document.Livery!, null, original.Width, original.Height);
            byte[] Pixel(byte[] rgba, double x, double y) => rgba.AsSpan(((int)(x * original.Width) + (int)(y * original.Height) * original.Width) * 4, 4).ToArray();
            object? Invoke(string name, params object?[] args) => typeof(MainWindow).GetMethod(name, Private)!.Invoke(window, args);
            object? Field(string name) => typeof(MainWindow).GetField(name, Private)!.GetValue(window);
            void Click(Button button) { button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); fixture.Flush(); }
            async Task<T> WaitFor<T>(Func<T?> read) where T : class
            {
                for (var i = 0; i < 360; i++)
                {
                    if (read() is { } result) return result;
                    await Task.Delay(100, timeout.Token);
                    fixture.Flush();
                }
                throw new InvalidOperationException("Étape introuvable dans l’atelier.");
            }
            void SaveFrame(Window target, string name)
            {
                using var frame = target.CaptureRenderedFrame();
                frame?.Save(Path.Combine(directory, name), PngBitmapEncoderOptions.Default);
            }
        }, timeout.Token);
        Assert.Equal(initialHash, Hash(source));
    }

    private static Button? Find(Window window, string text) => window.GetLogicalDescendants().OfType<Button>()
        .LastOrDefault(button => Equals(button.Content, text) && button.IsEffectivelyVisible);

    private static string Hash(string file)
    {
        using var input = File.OpenRead(file);
        return Convert.ToHexString(SHA256.HashData(input));
    }
}
