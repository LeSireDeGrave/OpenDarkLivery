// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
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
        Assert.Empty(RasterVectorization.DominantColors(ImagePixels.FromRgba(1, 1, [255, 0, 0, 0]), 8, CancellationToken.None));
        var red = VectorColor.Parse("#80FF0000");
        Assert.Equal(new[] { "#80FF0000", "#8000FFFF" }, PersonalPaletteDialog.Harmony(red, 0));
        Assert.Equal(new[] { "#80FF0000", "#8000FF00", "#800000FF" }, PersonalPaletteDialog.Harmony(red, 2));
    }
}
