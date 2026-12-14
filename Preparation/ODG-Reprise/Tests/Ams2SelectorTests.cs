// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using OpenDarkLivery.Candidate.Services;
using SkiaSharp;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

[Collection("Avalonia controls")]
public sealed class Ams2SelectorTests
{
    [Fact]
    public void NoLabelsNoSuggestions()
    {
        using var image = new SKBitmap(800, 400);
        image.Erase(SKColors.White);
        Assert.Empty(Ams2SelectorReader.Detect(image));
    }

    [Theory]
    [InlineData(true, 560)]
    [InlineData(false, 350)]
    public void ReadsOnlyPrefixedNumbersAndCropsTheCorrectRow(bool bottom, int pitch)
    {
        using var sample = Selector(bottom, pitch);
        var tiles = Ams2SelectorReader.Detect(sample);
        Assert.Equal(new int?[] { 55, 55, null }, tiles.Select(tile => tile.Id));
        Assert.True(tiles[2].Uncertain);
        for (var i = 0; i < tiles.Length; i++)
        {
            var tile = tiles[i];
            Assert.True(tile.Bounds.Contains(i * pitch + pitch / 2, 110));
            Assert.True(tile.Bounds.Contains(tile.Label.Left, tile.Label.Top));
            Assert.InRange(tile.Bounds.Right, i * pitch + pitch - 40, (i + 1) * pitch + 10);
        }
    }

    [Fact]
    public void AmbiguousOrecaPageNeedsVariantEvidenceEvenInALargerBatch()
    {
        var game = new Ams2LiveryCatalogue.Game("25391793", "1.6.9.96");
        var page = Enumerable.Range(51, 6)
            .Select(id => new Ams2GameLiveries.Row(id, null, null, null, "Capture", new string('A', 64), new string('B', 64)))
            .ToArray();
        var extra = page.First() with { Id = 58, Screenshot = new string('C', 64) };
        Assert.Contains("Gen1", Ams2GameLiveries.VariantIssue(Ams2Vehicle.Oreca, game, [.. page, extra]));
        Assert.Null(Ams2GameLiveries.VariantIssue(Ams2Vehicle.Mercedes, game, page));
        page[0] = page[0] with { RaceNumber = "20" };
        Assert.Null(Ams2GameLiveries.VariantIssue(Ams2Vehicle.Oreca, game, page));
        var gen1 = page.Zip(new[] { "15", "22", "35", "47", "50", "62" },
            (row, number) => row with { RaceNumber = number }).ToArray();
        Assert.Contains("Gen1", Ams2GameLiveries.VariantIssue(Ams2Vehicle.Oreca, game, gen1));
    }

    [Fact]
    public async Task ClipboardReviewRequiresConfirmedUniqueIdsAndKeepsLocalEvidenceSeparate()
    {
        var session = new LiveryRecipeTestSession();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var work = Directory.CreateTempSubdirectory("odl-ams2-selector-");
        var previous = CandidatePaths.DataDirectory;
        try
        {
            var car = Ams2Vehicle.Oreca;
            var root = Path.Combine(work.FullName, "common", "Game");
            var directory = Directory.CreateDirectory(Automobilista2Profile.OverrideDirectory(root, car)).FullName;
            File.WriteAllBytes(Path.Combine(root, "AMS2.exe"), []);
            var manifest = Path.Combine(work.FullName, "appmanifest_1066890.acf");
            File.WriteAllText(manifest, "\"buildid\" \"123\"");
            File.WriteAllText(Path.Combine(directory, car.DistributionFile), "BODY - test\n- 4096 x 4096\n- DXT1 with MIPs");
            var xml = Path.Combine(directory, car.UserFile);
            const string original = "<USER_OVERRIDES><LIVERY_OVERRIDE LIVERY=\"55\" NAME=\"PX\"/></USER_OVERRIDES>";
            File.WriteAllText(xml, original);
            CandidatePaths.UseDataDirectory(Path.Combine(work.FullName, "profile"));
            await session.Session.Dispatch<bool>(async () =>
            {
                await using var ui = new LiveryRecipeTestWindow();
                var method = typeof(MainWindow).GetMethod("ShowAms2SelectorCapture", BindingFlags.Instance | BindingFlags.NonPublic)!;
                var result = (Task<bool>)method.Invoke(ui.Window, [ui.Window, root, car, "LMP2"])!;
                var dialog = ui.Window.OwnedWindows.Single();
                T[] Controls<T>() => dialog.GetLogicalDescendants().OfType<T>().ToArray();
                using var sample = Selector(true, 560);
                using var png = sample.Encode(SKEncodedImageFormat.Png, 100);
                using var input = png.AsStream();
                await dialog.Clipboard!.SetBitmapAsync(new Bitmap(input));
                var paste = Controls<Button>().Single(b => Equals(b.Content, "Coller la capture"));
                paste.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                while (!paste.IsEnabled) await Task.Delay(20, timeout.Token);
                var fields = Controls<TextBox>().Where(box => box.Name == "Ams2CaptureId").ToArray();
                Assert.Equal(3, fields.Length);
                var group = Controls<CheckBox>().Single(box => box.Content is TextBlock);
                var save = Controls<Button>().Single(b => b.Name == "Ams2CaptureSave");
                Assert.False(group.IsEnabled);
                fields[2].Text = "56";
                foreach (var review in Controls<CheckBox>().Where(b => b.IsVisible && b != group))
                    review.IsChecked = true;
                Assert.False(group.IsEnabled); // Still two 55s
                fields[1].Text = "54";
                Assert.False(group.IsEnabled);
                var edited = Controls<CheckBox>().Single(b => b.IsVisible && b != group && b.IsChecked != true);
                edited.IsChecked = true;
                Assert.True(group.IsEnabled);
                group.IsChecked = true;
                fields[1].Text = "53";
                Assert.False(edited.IsChecked);
                Assert.False(save.IsEnabled);
                Assert.Empty(Ams2GameLiveries.Read(root, car));
                edited.IsChecked = true;
                group.IsChecked = true;
                Assert.True(save.IsEnabled);
                save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                return await result.WaitAsync(timeout.Token);
            }, timeout.Token);
            var rows = Ams2GameLiveries.Read(root, car);
            Assert.Equal(new[] { 53, 55, 56 }, rows.Select(row => row.Id));
            Assert.Equal("PX", rows.Single(row => row.Id == 55).SeenOverride);
            Assert.Equal(original, File.ReadAllText(xml));
            Assert.All(rows, row => Assert.NotNull(Ams2GameLiveries.ReadThumbnail(row)));
            Assert.Empty(Ams2GameLiveries.Read(root, car with { CatalogId = "oreca-07-gen1" }));
            Assert.Empty(Ams2GameLiveries.Read(root, Ams2Vehicle.Mercedes));
            File.WriteAllText(manifest, "\"buildid\" \"124\"");
            Assert.Empty(Ams2GameLiveries.Read(root, car));
            Assert.Throws<IOException>(() => Ams2GameLiveries.EnsureVerifiedForWrite(root, car, 55));
        }
        finally
        {
            CandidatePaths.UseDataDirectory(previous);
            work.Delete(recursive: true);
        }
    }

    // Synthetic opaque cards. No game screenshot or user thumbnail in the tests.
    private static SKBitmap Selector(bool bottom, int pitch)
    {
        var image = new SKBitmap(3 * pitch, 240);
        using var canvas = new SKCanvas(image);
        using var ink = new SKPaint { Color = SKColors.White };
        canvas.Clear(SKColors.DarkSlateGray);
        for (var i = 1; i <= 3; i++)
        {
            var x = i * pitch - 80;
            var y = bottom ? 187 : 60;
            canvas.DrawRect(x, y, 4, 18, ink);
            canvas.DrawRect(x + 7, y, 15, 18, ink);
            ink.Color = SKColors.DarkSlateGray;
            canvas.DrawRect(x + 11, y + 4, 7, 10, ink);
            ink.Color = SKColors.White;
            canvas.DrawRect(x + 25, y + 4, 5, 5, ink);
            canvas.DrawRect(x + 25, y + 13, 5, 5, ink);
            Five(x - 100, 110); // Unrelated number
            if (i == 3) continue;
            Five(x + 36, y);
            Five(x + 50, y);
        }
        return image;

        void Five(int x, int y)
        {
            canvas.DrawRect(x, y, 11, 4, ink);
            canvas.DrawRect(x, y, 4, 9, ink);
            canvas.DrawRect(x, y + 7, 11, 4, ink);
            canvas.DrawRect(x + 7, y + 8, 4, 9, ink);
            canvas.DrawRect(x, y + 14, 11, 4, ink);
        }
    }
}
