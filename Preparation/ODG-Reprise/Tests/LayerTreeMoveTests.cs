// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Core.Services;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.ViewModels;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class LayerTreeMoveTests
{
    private static ObjectBrowserLayerRowViewModel LayerRow(ObjectBrowserViewModel browser, ILayer layer) =>
        browser.Rows.OfType<ObjectBrowserLayerRowViewModel>().Single(row => row.Layer == layer);
    private static ObjectBrowserLayerGroup FolderRow(ObjectBrowserViewModel browser, string path) =>
        browser.Rows.OfType<ObjectBrowserLayerGroup>().Single(row => row.Key == path);
    private static ObjectBrowserShapeRowViewModel ShapeRow(ObjectBrowserViewModel browser, IShape shape) =>
        browser.Rows.OfType<ObjectBrowserShapeRowViewModel>().Single(row => row.Shape == shape);

    [Fact]
    public void A_VectorAndImageMovePreserveIdentityAndWorldPlacement()
    {
        var doc = new Document();
        var source = doc.ActiveLayer;
        var target = new Layer("Décoration");
        doc.AddLayer(target);
        var rectangle = new RectangleShape(new(10, 15), 8, 4);
        rectangle.Rotate(21);
        rectangle.VisualStyle.FillEnabled = true;
        rectangle.VisualStyle.FillColor = VectorColor.Parse("#2B70E4");
        var image = new ImageShape(ImagePixels.FromRgba(2, 2, Enumerable.Repeat((byte)255, 16).ToArray()), new(20, 20));
        image.Rotate(13);
        var group = new GroupShape([rectangle, image]) { DocumentTransform = DocumentAffine.Translation(15, 3) * DocumentAffine.Rotation(12) };
        source.AddShape(group);
        var clone = new LinkedCloneShape(rectangle.Id, id => id == rectangle.Id ? rectangle : null, new CloneTransform(0, 0));
        source.AddShape(clone);
        var selection = new SelectionService();
        using var browser = new ObjectBrowserViewModel(doc, selection);
        var originalWorld = new[] { AffineGeometry.EffectiveTransform(rectangle), AffineGeometry.EffectiveTransform(image) };
        var imageKey = image.Pixels.ContentKey;
        var style = rectangle.VisualStyle.FillColor;
        Assert.True(browser.MoveObjects([rectangle, image], LayerRow(browser, target), TreeDropPosition.Inside));
        Assert.Equal(new IShape[] { rectangle, image }, target.Shapes);
        Assert.Equal(originalWorld[0], AffineGeometry.EffectiveTransform(rectangle));
        Assert.Equal(originalWorld[1], AffineGeometry.EffectiveTransform(image));
        Assert.Equal(style, rectangle.VisualStyle.FillColor);
        Assert.Equal(imageKey, image.Pixels.ContentKey);
        Assert.Same(rectangle, clone.Source);
        Assert.Equal(target.Id, doc.ActiveLayerId);
        Assert.Equal(new IShape[] { rectangle, image }, selection.GetSelectedShapes());
        Assert.True(browser.MoveObjects([rectangle], ShapeRow(browser, image), TreeDropPosition.Above));
        Assert.Equal(new IShape[] { image, rectangle }, target.Shapes);
        target.IsLocked = true;
        Assert.NotNull(browser.MoveObjectsToLayerRefusal([rectangle], source));
        target.IsLocked = false;
        Assert.True(browser.MoveObjects([rectangle, image], ShapeRow(browser, group), TreeDropPosition.Inside));
        Assert.Equal(new IShape[] { image, rectangle }, group.Children);
        Assert.InRange(Math.Abs(AffineGeometry.EffectiveTransform(rectangle).E - originalWorld[0].E), 0, 1e-10);
    }

    [Fact]
    public void B_MultipleNodesAndNestedFoldersMoveAndUndoAsBlocks()
    {
        var doc = new Document();
        var a = doc.ActiveLayer;
        var b = new Layer("B") { BrowserFolder = "Parent\u001fChild" };
        var c = new Layer("C") { BrowserFolder = "Parent" };
        var d = new Layer("D");
        doc.AddLayer(b); doc.AddLayer(c); doc.AddLayer(d);
        doc.BrowserFolders = ["Parent", "Parent\u001fChild", "Empty"];
        var rectangle = new RectangleShape(new(4, 5), 2, 3);
        var ellipse = new RectangleShape(new(8, 6), 1, 2);
        a.AddShape(rectangle); a.AddShape(ellipse);
        var selection = new SelectionService();
        using var browser = new ObjectBrowserViewModel(doc, selection);
        Assert.True(browser.MoveObjects([rectangle, ellipse], LayerRow(browser, b), TreeDropPosition.Inside));
        doc.History.Undo();
        Assert.Equal(new IShape[] { rectangle, ellipse }, a.Shapes);
        doc.History.Redo();
        Assert.Equal(new IShape[] { rectangle, ellipse }, b.Shapes);
        var parent = FolderRow(browser, "Parent");
        var child = FolderRow(browser, "Parent\u001fChild");
        Assert.NotNull(browser.LayerDropRefusal([parent], child, TreeDropPosition.Inside));
        Assert.True(browser.MoveLayerTree([child, LayerRow(browser, d)], FolderRow(browser, "Empty"), TreeDropPosition.Inside));
        Assert.Equal("Empty\u001fChild", browser.FolderOf(b));
        Assert.Equal("Empty", browser.FolderOf(d));
        Assert.True(browser.MoveLayerTree([LayerRow(browser, b)], LayerRow(browser, a), TreeDropPosition.Below));
        Assert.Null(browser.FolderOf(b));
        doc.History.Undo();
        Assert.Equal("Empty\u001fChild", browser.FolderOf(b));
        doc.History.Undo();
        Assert.Equal("Parent\u001fChild", browser.FolderOf(b));
        Assert.Null(browser.FolderOf(d));
        Assert.Equal(new ILayer[] { a, b, c, d }, doc.Layers);
        doc.History.Redo();
        Assert.Equal("Empty\u001fChild", browser.FolderOf(b));
        doc.History.Redo();
        Assert.Null(browser.FolderOf(b));
        Assert.True(browser.MoveLayerTree([FolderRow(browser, "Empty\u001fChild")], LayerRow(browser, a), TreeDropPosition.Above));
        Assert.Contains("Child", doc.BrowserFolders);
        Assert.Equal("Child", FolderRow(browser, "Child").Key);
        var rows = browser.Rows.ToArray();
        Assert.True(Array.IndexOf(rows, FolderRow(browser, "Child")) < Array.IndexOf(rows, LayerRow(browser, a)));
    }

    [Fact]
    public async Task C_ArchiveAndStudioTextureRetainMovedComposition()
    {
        var session = new LiveryRecipeTestSession();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        await session.Session.Dispatch(() =>
        {
            using var fixture = new LiveryRecipeTestWindow();
            var doc = new Document();
            doc.WidthMm = doc.HeightMm = 32 * 25.4 / 96;
            var guide = new Layer("UV") { IsLocked = true, IsVisible = false };
            var pixels = ImagePixels.FromRgba(32, 32, new byte[32 * 32 * 4]);
            guide.AddShape(new ImageShape(pixels, new(doc.PageBounds.CenterX, doc.PageBounds.CenterY)) { IsLocked = true });
            doc.AddLayer(guide);
            doc.Livery = new LiveryProject("studio3d", "free", "", "guide", 32, 32, guide.Id, null, null, true, [], null, [], pixels.ContentKey, null, null);
            var back = doc.ActiveLayer;
            var front = new Layer("Décoration") { BrowserFolder = "G" };
            doc.AddLayer(front);
            var red = Fill("#FF0000");
            var blue = Fill("#0000FF");
            back.AddShape(red);
            back.AddShape(blue);
            doc.BrowserFolders = ["G", "H", "Vide"];
            doc.Livery = doc.Livery with { FolderCompositions = [new("G", new(RasterBlend.Normal, .5))] };
            using var browser = new ObjectBrowserViewModel(doc, new SelectionService());
            Assert.True(browser.MoveObjects([blue], LayerRow(browser, front), TreeDropPosition.Inside));
            Assert.True(browser.MoveLayerTree([FolderRow(browser, "G")], FolderRow(browser, "H"), TreeDropPosition.Inside));
            Assert.Equal("H\u001fG", doc.Livery.FolderCompositions!.Single().Path);
            Assert.True(browser.MoveLayerTree([FolderRow(browser, "H")], LayerRow(browser, back), TreeDropPosition.Above));
            Assert.True(browser.MoveLayerTree([FolderRow(browser, "Vide")], LayerRow(browser, back), TreeDropPosition.Above));
            byte[] Capture(Document d, bool working) => fixture.Window.CaptureLiveryPaint(d, d.Livery!, null, 32, 32,
                preserveAlpha: true, matchWorkingVisibility: working, previewArea: working ? new Avalonia.PixelRect(0, 0, 32, 32) : null);
            var composed = Capture(doc, false);
            Assert.Equal(composed, Capture(doc, true));
            var middle = (16 * 32 + 16) * 4;
            Assert.InRange(composed[middle], 126, 129);
            Assert.InRange(composed[middle + 2], 126, 129);
            using var archive = new MemoryStream();
            OdlArchive.Write(archive, OdlGraphMapper.Capture(doc)); archive.Position = 0;
            var restored = OdlArchive.Read(archive).Document;
            using var reopened = new ObjectBrowserViewModel(restored, new SelectionService());
            Assert.Equal("H\u001fG", reopened.FolderOf(restored.Layers.Single(layer => layer.Id == front.Id)));
            Assert.Equal(browser.Rows.OfType<ObjectBrowserLayerGroup>().Select(row => row.Key),
                reopened.Rows.OfType<ObjectBrowserLayerGroup>().Select(row => row.Key));
            var restoredRows = reopened.Rows.ToArray();
            Assert.True(Array.IndexOf(restoredRows, FolderRow(reopened, "Vide")) <
                Array.IndexOf(restoredRows, LayerRow(reopened, restored.Layers.Single(layer => layer.Id == back.Id))));
            Assert.Equal(blue.Id, restored.Layers.Single(layer => layer.Id == front.Id).Shapes.Single().Id);
            Assert.Equal(composed, Capture(restored, false));
            Assert.Equal(composed, Capture(restored, true));

            RectangleShape Fill(string color)
            {
                var area = doc.PageBounds;
                var shape = new RectangleShape(new(area.CenterX, area.CenterY), area.Width, area.Height);
                shape.VisualStyle.FillEnabled = true;
                shape.VisualStyle.FillColor = VectorColor.Parse(color);
                shape.VisualStyle.Stroke.IsEnabled = false;
                return shape;
            }
        }, timeout.Token);
    }
}
