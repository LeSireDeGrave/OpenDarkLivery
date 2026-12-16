// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Viewport;
using OpenDarkLivery.Candidate.Views;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

[Collection("Avalonia controls")]
public sealed class PersonalLibraryTests(UiSmokeSession runtime) : IClassFixture<UiSmokeSession>
{
    [Theory]
    [InlineData(50, -120, 45, 0, 1, true)]
    [InlineData(100, 145, -90, 0, 1, false)]
    [InlineData(250, -185, -55, 1, 1.25, false)]
    public async Task TileDragPlacesAtPreviewCenterAndKeepsGeometry(int zoom, int panX, int panY, int rotation, double dpiScale, bool cancelFirst)
    {
        var root = OdlPersistenceTests.Output("workshop-drag");
        var source = new GroupShape([
            new RectangleShape(new(25, 30), 20, 12),
            new RectangleShape(new(53, 38), 8, 6)
        ], name: "Groupe éditable");
        var original = source.GetWorldBounds();
        var store = new PersonalLibraryStore(root);
        var saved = await store.AddAsync([source], "Libellé de bibliothèque", "", "");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        await runtime.Session.Dispatch(async () =>
        {
            using var fixture = new UiSmokeWindow();
            var window = fixture.Window;
            window.Width = 3440;
            window.Height = 1440;
            window.SetRenderScaling(dpiScale);
            window.PersonalLibraryRootOverride = root;
            window.FindControl<DockWorkspace>("DockShell")!.ShowPanel("library");
            var panel = window.FindControl<PersonalLibraryPanelControl>("LibraryPanel")!;
            await panel.ReloadAsync();
            fixture.Flush();
            Assert.Equal(3440, window.ClientSize.Width);
            Assert.Equal(1440, window.ClientSize.Height);
            var surface = fixture.Viewport.InteractionSurface;
            fixture.Viewport.SetViewOrientation(rotation);
            Assert.True(fixture.Viewport.SetZoomPercentage(zoom));
            var screen = surface.TranslatePoint(new Avalonia.Point(surface.Bounds.Width * .54, surface.Bounds.Height * .42), window)!.Value;
            var camera = fixture.Viewport.ViewportState;
            var beforePan = camera.ScreenOrigin;
            window.MouseMove(screen);
            window.MouseDown(screen, MouseButton.Middle);
            window.MouseMove(screen + new Avalonia.Vector(panX, panY), RawInputModifiers.MiddleMouseButton);
            window.MouseUp(screen + new Avalonia.Vector(panX, panY), MouseButton.Middle);
            fixture.Flush();
            Assert.Equal(panX, camera.ScreenOrigin.X - beforePan.X, 6);
            Assert.Equal(panY, camera.ScreenOrigin.Y - beforePan.Y, 6);

            var local = new Avalonia.Point(surface.Bounds.Width * .60, surface.Bounds.Height * .48);
            var destination = surface.TranslatePoint(local, window)!.Value;
            var expected = camera.ScreenToWorld(local);
            var tile = window.GetVisualDescendants().OfType<ToggleButton>().Single(button => Equals(button.Tag, saved.Id));
            var from = tile.TranslatePoint(new Avalonia.Point(tile.Bounds.Width / 2, tile.Bounds.Height / 2), window)!.Value;
            var document = fixture.Model.Document;
            var overlay = OverlayLayer.GetOverlayLayer(surface)!;
            var previousUndoCount = document.History.UndoCount;
            var sample = fixture.Screen(new(expected.X + 25 - original.CenterX, expected.Y + 30 - original.CenterY));
            int SampleGreenContrast()
            {
                using var frame = window.CaptureRenderedFrame()!;
                using var png = new MemoryStream();
                frame.Save(png, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
                png.Position = 0;
                using var bitmap = SkiaSharp.SKBitmap.Decode(png);
                var pixel = bitmap.GetPixel((int)(sample.X * dpiScale), (int)(sample.Y * dpiScale));
                return pixel.Green - pixel.Red;
            }
            var backgroundContrast = zoom == 100 ? SampleGreenContrast() : 0;

            async Task StartDrag()
            {
                window.MouseMove(from);
                window.MouseDown(from, MouseButton.Left);
                window.MouseMove(destination - new Avalonia.Vector(31, 24), RawInputModifiers.LeftMouseButton);
                await window.PersonalLibraryCompletion;
                fixture.Flush();
                var preview = Assert.Single(overlay.Children.OfType<Canvas>(), child => child.Name == "LibraryPlacementPreview");
                Assert.InRange(preview.Opacity, .1, .9);
                Assert.False(preview.IsHitTestVisible);
                AssertPreviewAt(preview, destination - new Avalonia.Vector(31, 24));
                window.MouseMove(destination, RawInputModifiers.LeftMouseButton);
                fixture.Flush();
                AssertPreviewAt(preview, destination);
                Assert.Empty(document.ActiveLayer.Shapes);
                Assert.Equal(previousUndoCount, document.History.UndoCount);
            }

            void AssertPreviewAt(Canvas preview, Avalonia.Point target)
            {
                var at = preview.TranslatePoint(new Avalonia.Point(original.CenterX, original.CenterY), window)!.Value;
                Assert.Equal(target.X, at.X, 6);
                Assert.Equal(target.Y, at.Y, 6);
            }

            if (cancelFirst)
            {
                await StartDrag();
                fixture.Key(Key.Escape);
                window.MouseUp(destination, MouseButton.Left);
                fixture.Flush();
                Assert.DoesNotContain(overlay.Children, child => child.Name == "LibraryPlacementPreview");
                Assert.Empty(document.ActiveLayer.Shapes);
                Assert.Equal(previousUndoCount, document.History.UndoCount);
            }
            await StartDrag();
            var previewContrast = zoom == 100 ? SampleGreenContrast() : 0;
            if (zoom == 100) Assert.True(previewContrast > backgroundContrast, "The preview must paint the resource.");
            window.MouseUp(destination, MouseButton.Left);
            fixture.Flush();
            if (zoom == 100) Assert.True(SampleGreenContrast() > previewContrast, "The preview must be less opaque than the placed resource.");
            Assert.DoesNotContain(overlay.Children, child => child.Name == "LibraryPlacementPreview");
            var dropped = Assert.IsType<GroupShape>(Assert.Single(document.ActiveLayer.Shapes));
            Assert.Equal(source.Name, dropped.Name);
            Assert.Equal(2, dropped.Children.Count);
            Assert.All(dropped.Children, child => Assert.IsType<RectangleShape>(child));
            Assert.Same(dropped, Assert.Single(fixture.Selection.GetSelectedShapes()));
            var bounds = dropped.GetWorldBounds();
            Assert.Equal(original.Width, bounds.Width, 6);
            Assert.Equal(original.Height, bounds.Height, 6);
            Assert.Equal(expected.X, bounds.CenterX, 6);
            Assert.Equal(expected.Y, bounds.CenterY, 6);
            var layout = fixture.Viewport.CurrentTransformationLayout();
            var pivot = Assert.Single(layout.Handles, handle => handle.Kind == TransformationHandleKind.GroupRotationPivot);
            Assert.Equal(local.X, pivot.Center.X, 6);
            Assert.Equal(local.Y, pivot.Center.Y, 6);
            Assert.Equal(previousUndoCount + 1, document.History.UndoCount);
            fixture.Command("edit.undo");
            Assert.Empty(document.ActiveLayer.Shapes);
            fixture.Command("edit.redo");
            Assert.Equal(bounds, Assert.Single(document.ActiveLayer.Shapes).GetWorldBounds());
            fixture.Command("edit.undo");

            panel.Select(saved.Id);
            panel.GetLogicalDescendants().OfType<Button>().Single(button => button.Name == "LibraryInsert")
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await window.PersonalLibraryCompletion;
            var byButton = Assert.IsType<GroupShape>(Assert.Single(document.ActiveLayer.Shapes));
            var centered = byButton.GetWorldBounds();
            Assert.Equal(document.PageBounds.CenterX, centered.CenterX, 6);
            Assert.Equal(document.PageBounds.CenterY, centered.CenterY, 6);
            Assert.Equal(bounds.Width, centered.Width, 6);
            Assert.Equal(bounds.Height, centered.Height, 6);

            if (rotation == 0)
            {
                // This is a separate gesture after the insertion. The opposite corner
                // stays at the same document position, even with a translated group.
                var beforeResize = byButton.GetWorldBounds();
                var corner = fixture.Viewport.CurrentTransformationLayout().Handles.Single(handle =>
                    handle.Kind == TransformationHandleKind.SouthEast).Center;
                var at = camera.ScreenToWorld(corner);
                fixture.Drag(new(at.X, at.Y), new(at.X + beforeResize.Width / 2, at.Y + beforeResize.Height / 2));
                var enlarged = byButton.GetWorldBounds();
                Assert.Equal(beforeResize.MinX, enlarged.MinX, 6);
                Assert.Equal(beforeResize.MinY, enlarged.MinY, 6);
                Assert.Equal(beforeResize.Width * 1.5, enlarged.Width, 6);
                Assert.Equal(beforeResize.Height * 1.5, enlarged.Height, 6);
            }
            if (zoom == 100)
            {
                var rectangleEntry = await store.AddAsync([new RectangleShape(new(25, 30), 12, 20)], "Rectangle", "", "");
                await panel.ReloadAsync();
                panel.Select(rectangleEntry.Id);
                panel.GetLogicalDescendants().OfType<Button>().Single(button => button.Name == "LibraryInsert")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await window.PersonalLibraryCompletion;
                fixture.Flush();
                var rectangle = Assert.IsType<RectangleShape>(Assert.Single(fixture.Selection.GetSelectedShapes()));
                var beforeResize = rectangle.GetWorldBounds();
                var corner = fixture.Viewport.CurrentTransformationLayout().Handles.Single(handle =>
                    handle.Kind == TransformationHandleKind.SouthEast).Center;
                var fromCorner = surface.TranslatePoint(corner, window)!.Value;
                var end = new OpenDarkLivery.Candidate.Core.Point(beforeResize.MaxX + 6, beforeResize.MaxY + 10);
                var endScreen = fixture.Screen(end);
                window.MouseMove(fromCorner);
                window.MouseDown(fromCorner, MouseButton.Left);
                window.MouseMove(endScreen, RawInputModifiers.LeftMouseButton);
                fixture.Flush();
                var feedback = Assert.IsType<TransformationFeedback>(fixture.Viewport.TransformationFeedback);
                Assert.Equal(end.X, feedback.AnchorWorld.X, 6);
                Assert.Equal(end.Y, feedback.AnchorWorld.Y, 6);
                Assert.Equal(18, feedback.PrimaryValue, 6);
                Assert.Equal(30, feedback.SecondaryValue, 6);
                window.MouseUp(endScreen, MouseButton.Left);
                fixture.Flush();
                var enlarged = rectangle.GetWorldBounds();
                Assert.Equal(beforeResize.MinX, enlarged.MinX, 6);
                Assert.Equal(beforeResize.MinY, enlarged.MinY, 6);
                Assert.Equal(18, enlarged.Width, 6);
                Assert.Equal(30, enlarged.Height, 6);
            }
            return true;
        }, timeout.Token);
    }

    [Fact]
    public async Task WorkshopSavesSearchesAndInsertsAfterClosingTheWindow()
    {
        var root = OdlPersistenceTests.Output("workshop-library");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        await runtime.Session.Dispatch(async () =>
        {
            using (var source = new UiSmokeWindow())
            {
                source.Window.PersonalLibraryRootOverride = root;
                var group = new GroupShape([new RectangleShape(new(50, 50), 30, 20)], name: "Numéro d'essai");
                source.Model.Document.ActiveLayer.Shapes.Add(group);
                source.Model.Document.NotifyModified();
                source.Selection.Select(group);
                source.Command("library.add");
                Window? dialog = null;
                while (dialog == null)
                {
                    await Task.Delay(20, timeout.Token);
                    dialog = source.Window.OwnedWindows.SingleOrDefault(window => window.Name == "PersonalLibraryEntryDialog");
                }
                dialog.GetLogicalDescendants().OfType<TextBox>().Single(box => box.Name == "LibraryEntryTags").Text = "qualification";
                dialog.GetLogicalDescendants().OfType<CheckBox>().Single(box => box.Name == "LibraryEntryFavorite").IsChecked = true;
                dialog.GetLogicalDescendants().OfType<Button>().Single(button => button.Name == "LibraryEntrySave")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await source.Window.PersonalLibraryCompletion;
                Assert.Single(Directory.GetFiles(root, "*" + PersonalLibraryStore.Extension));
            }

            using var destination = new UiSmokeWindow();
            destination.Window.PersonalLibraryRootOverride = root;
            destination.Window.FindControl<DockWorkspace>("DockShell")!.ShowPanel("library");
            var panel = destination.Window.FindControl<PersonalLibraryPanelControl>("LibraryPanel")!;
            await panel.ReloadAsync();
            var search = panel.GetLogicalDescendants().OfType<TextBox>().Single(box => box.Name == "LibrarySearch");
            var results = panel.GetLogicalDescendants().OfType<ListBox>().Single(box => box.Name == "LibraryItems");
            search.Text = "introuvable"; destination.Flush();
            Assert.Empty(results.Items);
            var clearSearch = Assert.IsType<Button>(search.InnerRightContent);
            Assert.True(clearSearch.IsVisible);
            var favorites = panel.GetLogicalDescendants().OfType<CheckBox>().Single(box => box.Name == "LibraryFavorites");
            favorites.IsChecked = true;
            clearSearch.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            destination.Flush();
            Assert.True(string.IsNullOrEmpty(search.Text));
            Assert.False(clearSearch.IsVisible);
            Assert.True(favorites.IsChecked);
            Assert.Single(results.Items);
            search.Text = "Numéro d’essai"; destination.Flush();
            Assert.Single(results.Items);
            var refresh = panel.GetLogicalDescendants().OfType<Button>().Single(button => button.Name == "LibraryRefresh");
            refresh.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await panel.Completion;
            Assert.Single(results.Items);
            search.Text = "qualification"; destination.Flush();
            var row = Assert.IsType<PersonalLibraryEntry[]>(Assert.Single(results.Items));
            panel.Select(Assert.Single(row).Id);
            panel.GetLogicalDescendants().OfType<Button>().Single(button => button.Name == "LibraryInsert")
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await destination.Window.PersonalLibraryCompletion;
            var inserted = Assert.IsType<GroupShape>(Assert.Single(destination.Model.Document.ActiveLayer.Shapes));
            Assert.Equal("Numéro d'essai", inserted.Name);
            Assert.IsType<RectangleShape>(Assert.Single(inserted.Children));
            return true;
        }, timeout.Token);
    }

    [Fact]
    public async Task ReopenedLibraryReusesEditableGroupInAnotherV6Project()
    {
        var path = OdlPersistenceTests.Output("destination.odl");
        var root = Path.Combine(Path.GetDirectoryName(path)!, "library");
        var source = new Document();
        byte[] rgba = [255, 0, 0, 128, 0, 0, 0, 0, 0, 0, 255, 255, 0, 255, 0, 64];
        var pixels = ImagePixels.FromRgba(2, 2, rgba);
        var group = new GroupShape([
            new RectangleShape(new(20, 20), 8, 6),
            new ImageShape(pixels, new(24, 21)),
            new ImageShape(pixels, new(27, 21))
        ], name: "Numéro d'essai");
        source.ActiveLayer.Shapes.Add(group);
        var category = "Course / Numéros";
        IShape[] Capture() => PersonalLibraryContent.Capture(source, [group]);
        var writer = new PersonalLibraryStore(root);
        var saved = await writer.AddAsync(Capture(), group.Name, category, "", tags: "endurance, 27", favorite: true);
        var duplicate = await writer.AddAsync(Capture(), "Autre nom", "", "");
        Assert.Equal(saved.Id, duplicate.Id);
        Assert.Single(Directory.GetFiles(root, "*" + PersonalLibraryStore.Extension));

        var reopened = new PersonalLibraryStore(root);
        var listing = await reopened.ListAsync();
        Assert.Empty(listing.Errors);
        Assert.Contains("Course", listing.Categories);
        var found = Assert.Single(listing.Entries, item => item.InCategory("Course") && item.Favorite && item.Matches("endurance"));
        Assert.Equal(saved.Id, found.Id);
        Assert.NotEmpty(await reopened.ThumbnailAsync(found));
        var destination = new Document();
        var inserted = Assert.IsType<GroupShape>(Assert.Single(PersonalLibraryContent.Insert(
            destination, await reopened.LoadAsync(found.Id), new(80, 60), [], _ => { })));
        Assert.IsType<RectangleShape>(inserted.Children[0]);
        var images = inserted.Children.OfType<ImageShape>().ToArray();
        Assert.Equal(2, images.Length);
        Assert.Same(images[0].Pixels, images[1].Pixels);
        Assert.Same(images[0].Pixels, Assert.IsType<ImageShape>(
            Assert.IsType<GroupShape>(Assert.Single(await reopened.LoadAsync(found.Id))).Children[1]).Pixels);
        Assert.Equal(rgba, images[0].Pixels.CopyRgba());
        destination.History.Undo();
        Assert.Empty(destination.ActiveLayer.Shapes);
        destination.History.Redo();
        Assert.Same(inserted, Assert.Single(destination.ActiveLayer.Shapes));
        await new OdlProjectSession(destination).SaveAsync(path, null);
        var opened = await new OdlFileStore().LoadAsync(path);
        var restored = Assert.IsType<GroupShape>(Assert.Single(opened.Project.Document.ActiveLayer.Shapes));
        Assert.Equal(rgba, restored.Children.OfType<ImageShape>().First().Pixels.CopyRgba());

        var archive = Path.Combine(Path.GetDirectoryName(path)!, "course.odglibrary.zip");
        await reopened.AddAsync([new RectangleShape(new(20, 20), 3, 5)], "Autre ressource", "Divers", "");
        await reopened.BackupAsync(archive, category: "Course");
        var imported = new PersonalLibraryStore(root + "-imported");
        Assert.Equal(1, await imported.RestoreAsync(archive));
        Assert.Equal(0, await imported.RestoreAsync(archive));
        var restoredEntry = Assert.Single((await imported.ListAsync()).Entries);
        Assert.Equal(found.Id, restoredEntry.Id);
        Assert.Equal(found.Tags, restoredEntry.Tags);
        Assert.True(restoredEntry.Favorite);
    }
}
