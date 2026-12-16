// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

[Collection("Avalonia controls")]
public sealed class PersonalPaletteTests(UiSmokeSession runtime) : IClassFixture<UiSmokeSession>
{
    [Fact]
    public async Task ConfigurableExtractionAndTriadicHarmonyRenderInThePaletteWorkshop()
    {
        var imagePath = OdlPersistenceTests.Output("Palette-image.png");
        var folder = Path.GetDirectoryName(imagePath)!;
        var sourceColors = new[]
        {
            "#AE233D", "#E47132", "#E5BC4A", "#89A640", "#397D4F", "#277861",
            "#2A9DB0", "#316BB1", "#494992", "#76549B", "#AB4D86", "#DB788B"
        };
        const int width = 480, height = 360, cell = 120;
        var pixels = new byte[width * height * 4];
        using (var bitmap = new SkiaSharp.SKBitmap(width, height))
        using (var canvas = new SkiaSharp.SKCanvas(bitmap))
        using (var paint = new SkiaSharp.SKPaint())
        {
            for (var index = 0; index < sourceColors.Length; index++)
            {
                var color = VectorColor.Parse(sourceColors[index]);
                paint.Color = new(color.R, color.G, color.B);
                var left = index % 4 * cell;
                var top = index / 4 * cell;
                canvas.DrawRect(left, top, cell, cell, paint);
                for (var y = top; y < top + cell; y++)
                for (var x = left; x < left + cell; x++)
                {
                    var offset = (y * width + x) * 4;
                    pixels[offset] = color.R;
                    pixels[offset + 1] = color.G;
                    pixels[offset + 2] = color.B;
                    pixels[offset + 3] = 255;
                }
            }
            canvas.Flush();
            using var png = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(imagePath, png.ToArray());
        }

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        await runtime.Session.Dispatch(async () =>
        {
            using var fixture = new UiSmokeWindow();
            var image = new ImageShape(ImagePixels.FromRgba(width, height, pixels), new(200, 190), name: "Image de recette");
            fixture.Model.Document.ActiveLayer.Shapes.Add(image);
            fixture.Model.Document.NotifyModified();
            fixture.Selection.Select(image);
            fixture.Window.FindControl<DockWorkspace>("DockShell")!.ShowPanel("colors");
            fixture.Flush();
            var panel = Assert.Single(fixture.Window.GetVisualDescendants().OfType<ColorsPanelControl>());
            panel.PaletteStoreOverride = new PersonalPaletteStore(Path.Combine(folder, "personal-palettes.json"));
            static T ControlIn<T>(Control parent, string name) where T : Control =>
                parent.GetLogicalDescendants().OfType<T>().Single(control => control.Name == name);
            static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            void Capture(Window window, string name)
            {
                fixture.Flush();
                using var frame = window.CaptureRenderedFrame();
                Assert.NotNull(frame);
                frame.Save(Path.Combine(folder, name), PngBitmapEncoderOptions.Default);
            }

            var manage = ControlIn<Button>(panel, "ManagePersonalPalettes");
            Click(manage);
            var manager = Assert.IsType<PersonalPaletteDialog>(Assert.Single(fixture.Window.OwnedWindows));
            ControlIn<TextBox>(manager, "PersonalPaletteName").Text = "Image · 12 nuances";
            var count = ControlIn<NumericUpDown>(manager, "PersonalPaletteExtractionCount");
            Assert.Equal(8, count.Value);
            count.Value = 12;
            var hex = ControlIn<TextBox>(manager, "PersonalPaletteColors");
            Click(ControlIn<Button>(manager, "PersonalPaletteExtract"));
            while (string.IsNullOrEmpty(hex.Text)) await Task.Delay(20, timeout.Token);
            Assert.Equal(sourceColors.Order(), hex.Text.Split(' ').Order());
            Capture(manager, "Extraction-12.png");
            Click(ControlIn<Button>(manager, "PersonalPaletteSave"));
            var selector = ControlIn<ComboBox>(panel, "PersonalPalettesSelector");
            manager.Close();
            while (selector.SelectedItem == null) await Task.Delay(20, timeout.Token);
            var dockColors = ControlIn<WrapPanel>(panel, "PersonalPaletteSwatches");
            dockColors.BringIntoView();
            Assert.Equal(12, dockColors.Children.Count);
            Capture(fixture.Window, "Panneau-Couleurs.png");

            Click(manage);
            var harmony = Assert.IsType<PersonalPaletteDialog>(Assert.Single(fixture.Window.OwnedWindows));
            string[] modes = ["complémentaire", "analogue", "triadique"];
            for (var index = 0; index < modes.Length; index++)
            {
                Click(ControlIn<Button>(harmony, "PersonalPaletteNew"));
                ControlIn<TextBox>(harmony, "PersonalPaletteName").Text = "Harmonie " + modes[index];
                ControlIn<CompactColorPickerControl>(harmony, "PersonalPaletteSeed").ColorHex = "#AE233D";
                ControlIn<ComboBox>(harmony, "PersonalPaletteHarmony").SelectedIndex = index;
                Click(ControlIn<Button>(harmony, "PersonalPaletteHarmony"));
                Assert.Equal(PersonalPaletteDialog.Harmony(VectorColor.Parse("#AE233D"), index),
                    ControlIn<TextBox>(harmony, "PersonalPaletteColors").Text!.Split(' '));
                Capture(harmony, "Harmonie-" + modes[index] + ".png");
            }
            harmony.Close();
            return true;
        }, timeout.Token);
    }

    [Fact]
    public async Task PersonalPaletteSavedInOneWorkshopAppliesToAnotherProject()
    {
        var path = OdlPersistenceTests.Output("workshop-palettes.json");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        await runtime.Session.Dispatch(async () =>
        {
            ColorsPanelControl OpenColors(UiSmokeWindow fixture)
            {
                fixture.Window.FindControl<DockWorkspace>("DockShell")!.ShowPanel("colors");
                fixture.Flush();
                var panel = Assert.Single(fixture.Window.GetVisualDescendants().OfType<ColorsPanelControl>());
                panel.PaletteStoreOverride = new PersonalPaletteStore(path);
                return panel;
            }
            static Button ButtonIn(Control parent, string name) =>
                parent.GetLogicalDescendants().OfType<Button>().Single(button => button.Name == name);
            static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

            using (var first = new UiSmokeWindow())
            {
                Click(ButtonIn(OpenColors(first), "ManagePersonalPalettes"));
                var manager = Assert.IsType<PersonalPaletteDialog>(Assert.Single(first.Window.OwnedWindows));
                manager.GetLogicalDescendants().OfType<TextBox>().Single(box => box.Name == "PersonalPaletteName").Text = "Écurie";
                manager.GetLogicalDescendants().OfType<TextBox>().Single(box => box.Name == "PersonalPaletteColors").Text = "#2D68A4";
                Click(ButtonIn(manager, "PersonalPaletteSave"));
                Assert.Single(new PersonalPaletteStore(path).List());
                manager.Close();
                first.Flush();
            }

            using var second = new UiSmokeWindow();
            second.Create(ShapeType.Rectangle, "toolbar");
            var rectangle = Assert.Single(second.Model.Document.ActiveLayer.Shapes);
            second.Selection.Select(rectangle);
            var colors = OpenColors(second);
            var manage = ButtonIn(colors, "ManagePersonalPalettes");
            Click(manage);
            Assert.IsType<PersonalPaletteDialog>(Assert.Single(second.Window.OwnedWindows)).Close();
            // The async modal return refreshes the dock with the shared profile collection.
            var selector = colors.GetLogicalDescendants().OfType<ComboBox>().Single(box => box.Name == "PersonalPalettesSelector");
            while (selector.SelectedItem == null)
            {
                await Task.Delay(20, timeout.Token);
                second.Flush();
            }
            Assert.Equal("Écurie", Assert.IsType<ColorPalette>(selector.SelectedItem).Name);
            var swatches = colors.GetLogicalDescendants().OfType<WrapPanel>().Single(panel => panel.Name == "PersonalPaletteSwatches");
            Click(Assert.IsType<Button>(Assert.Single(swatches.Children)));
            Assert.Equal("#2D68A4", rectangle.VisualStyle.FillColor.ToHex());
            return true;
        }, timeout.Token);
    }

    [Fact]
    public void CollectionsPersistAndMergeWithoutReplacingPersonalColors()
    {
        var path = OdlPersistenceTests.Output("personal-palettes.json");
        var first = new PersonalPaletteStore(path);
        var saved = first.Save(null, "Personnelle", ["#a0203040", "#0055ff", "#0055FF"]);
        var reopened = new PersonalPaletteStore(path);
        var loaded = Assert.Single(reopened.List());
        Assert.Equal(saved.Id, loaded.Id);
        Assert.Equal(new[] { "#A0203040", "#0055FF" }, loaded.Colors);
        reopened.Save(saved.Id, "Personnelle modifiée", loaded.Colors.Append("#FFFFFF"));
        Assert.Equal("Personnelle modifiée", Assert.Single(first.List()).Name);

        var copy = new PersonalPaletteStore(Path.Combine(Path.GetDirectoryName(path)!, "copy.json"));
        var export = Path.Combine(Path.GetDirectoryName(path)!, "Collection.odlpalette.json");
        reopened.Export(export);
        Assert.Equal(1, copy.Import(export));
        Assert.Equal(0, copy.Import(export));
        copy.Save(saved.Id, "Variante locale", ["#000000"]);
        Assert.Equal(1, copy.Import(export));
        Assert.Equal(2, copy.List().Select(palette => palette.Id).Distinct().Count());
        Assert.Equal("#000000", Assert.Single(copy.List().Single(palette => palette.Id == saved.Id).Colors));
        File.WriteAllText(export, """{"Version":2,"Palettes":[]}""");
        Assert.Throws<InvalidDataException>(() => copy.Import(export));
        Assert.Equal(2, copy.List().Length);
    }

    [Fact]
    public void ExtractionOrdersVisibleColorsAndHarmoniesKeepAlpha()
    {
        byte[] rgba = [255, 0, 0, 255, 255, 0, 0, 255, 0, 0, 255, 255, 0, 255, 0, 0];
        var image = ImagePixels.FromRgba(4, 1, rgba);
        Assert.Equal(new[] { "#FF0000", "#0000FF" }, RasterVectorization.DominantColors(image, 8, CancellationToken.None));
        Assert.Single(RasterVectorization.DominantColors(image, 1, CancellationToken.None));
        Assert.Equal(2, RasterVectorization.DominantColors(image, int.MaxValue, CancellationToken.None).Length);
        Assert.Empty(RasterVectorization.DominantColors(ImagePixels.FromRgba(1, 1, [255, 0, 0, 0]), 8, CancellationToken.None));
        var red = VectorColor.Parse("#80FF0000");
        Assert.Equal(new[] { "#80FF0000", "#8000FFFF" }, PersonalPaletteDialog.Harmony(red, 0));
        Assert.Equal(new[] { "#80FF0000", "#8000FF00", "#800000FF" }, PersonalPaletteDialog.Harmony(red, 2));
    }
}
