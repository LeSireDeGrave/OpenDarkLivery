// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Json;
using Avalonia.Controls;
using OpenDarkLivery.Candidate.Views;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Services;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.ViewModels;
using OpenDarkLivery.Candidate.Services;
using SkiaSharp;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class LayerBlendModeTests
{
    [Fact]
    public void ImportedImageUsesItsFileName()
    {
        var path = Path.Combine(TestOutput.WorkDirectory("layer-import-name"), "Paul Bracq.png");
        File.WriteAllBytes(path, LiveryTextures.EncodePng(2, 1, new byte[] { 10,20,30,255,40,50,60,255 }));
        var document = new RasterImporter().Import(path);
        var image = Assert.IsType<ImageShape>(document.ActiveLayer.Shapes.Single());
        Assert.Equal("Paul Bracq", image.Name);
    }

    [Fact]
    public async Task SolidFillLayerCoversPageAndCanBeRecolored()
    {
        var session = new LiveryRecipeTestSession();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await session.Session.Dispatch(() =>
        {
            using var fixture = new LiveryRecipeTestWindow();
            var doc = (Document)fixture.Model.Document;
            var decoration = doc.ActiveLayer;
            decoration.AddShape(new RectangleShape(new Point(5, 5), 2, 2));
            var browser = fixture.Window.FindControl<ObjectBrowserControl>("ObjectBrowserView")!;
            browser.CreateFillLayerRequested!(false);
            Assert.True(doc.Layers.IndexOf(doc.ActiveLayer) < doc.Layers.IndexOf(decoration));
            var solid = Assert.IsType<Layer>(doc.ActiveLayer);
            Assert.Empty(solid.Shapes);
            Assert.Equal(ArtworkKind.Solid, solid.Fill!.Kind);
            doc.History.Undo();
            Assert.DoesNotContain(solid, doc.Layers);
            doc.History.Redo();
            solid.Fill = new(ArtworkKind.Solid, [new(0,"#2B77CC"),new(1,"#2B77CC")]);
            doc.PageBounds = new(0,0,20,10);
            doc.Livery = new("studio3d","free","","guide",20,10,decoration.Id,null,null,true,[],null,[],new string('A',64),null,null);
            byte[] Pixels(bool studio) => fixture.Window.CaptureLiveryPaint(doc,doc.Livery!,null,20,10,
                preserveAlpha:true,applyUvPadding:false,matchWorkingVisibility:studio,
                previewArea:studio ? new Avalonia.PixelRect(0,0,20,10) : null);
            byte[] CanvasPixels() => RasterExportScene.Capture(doc,RasterExportScope.Document,[],null,_=>null,
                includeLayer:l=>l.IsVisible && l != decoration,respectLayerVisibility:false)
                .ReadTextureBytes(20,10,new Avalonia.PixelRect(0,0,20,10));
            var flat = Pixels(false);
            Assert.Equal(flat,CanvasPixels());
            Assert.Equal(flat, Pixels(true));
            Assert.Equal(new byte[]{43,119,204,255}, flat[^4..]);
            browser.CreateFillLayerRequested!(true);
            var gradient = Assert.IsType<Layer>(doc.ActiveLayer);
            Assert.Equal(ArtworkKind.Linear,gradient.Fill!.Kind);
            solid.IsVisible = false;
            Assert.NotEqual(Pixels(true)[0], Pixels(true)[76]);
            gradient.Fill = new(ArtworkKind.Radial,[new(0,"#FFFF0000"),new(.5,"#FF00FF00"),new(1,"#00000000")],45);
            var mask = new ImageShape(ImagePixels.FromRgba(2,1,[0,0,0,0,255,255,255,255]),new Point(10,5))
                { IsVisible=false,IsLocked=true };
            gradient.Shapes.Add(mask);
            doc.Livery = doc.Livery with {LayerSettings=[new(gradient.Id,.5,Composition:new(RasterBlend.Multiply,Mask:mask.Id))]};
            var faded = Pixels(true);
            Assert.Equal(faded,Pixels(false));
            Assert.Equal(faded,CanvasPixels());
            Assert.Equal(0,faded[4*(5*20+9)+3]);
            Assert.InRange(faded[4*(5*20+10)+3],(byte)126,(byte)129);
            doc.RemoveLayer(gradient);
            Assert.All(Pixels(true),value=>Assert.Equal(0,value));
            Assert.Equal(Pixels(false),Pixels(true));
            Assert.Equal(Pixels(false),CanvasPixels());
        }, timeout.Token);
    }

    [Fact]
    public void WholeGroupMovesAsOneAndUndoRestoresOrder()
    {
        var document = new Document();
        var first = document.ActiveLayer;
        var second = new Layer("second");
        var third = new Layer("third");
        document.AddLayer(second);
        document.AddLayer(third);
        using var browser = new ObjectBrowserViewModel(document, new SelectionService());
        browser.CreateFolder([first, second]);
        Assert.True(browser.CanMoveLayers([first, second], true));
        browser.MoveLayers([first, second], true);
        Assert.Equal(new ILayer[] {third, first, second}, document.Layers);
        document.History.Undo();
        Assert.Equal(new ILayer[] {first, second, third}, document.Layers);
        document.History.Redo();
        Assert.Equal(new ILayer[] {third, first, second}, document.Layers);
        document.History.Undo();
        var group = browser.Rows.OfType<ObjectBrowserLayerGroup>().Single(row => !row.IsSystem && row.Members.Length == 2);
        Assert.True(browser.CanReorderGroup(group, third));
        browser.ReorderGroup(group, third, true);
        Assert.Equal(new ILayer[] {third, first, second}, document.Layers);
        document.History.Undo();
        Assert.Equal(new ILayer[] {first, second, third}, document.Layers);
    }

    [Fact]
    public async Task RasterMaskCanBeCreatedInvertedAndUndone()
    {
        var session = new LiveryRecipeTestSession();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await session.Session.Dispatch(() =>
        {
            using var fixture = new LiveryRecipeTestWindow();
            var doc = new Document();
            var layer = doc.ActiveLayer;
            doc.Livery = new LiveryProject("studio3d", "free", "", "guide", 4, 2,
                Guid.NewGuid(), null, null, true, [], null, [], new string('A', 64), null, null,
                LayerSettings: [new(layer.Id, Raster: new(4, 2))]);
            var method = typeof(MainWindow).GetMethod("ApplyRasterLayerMask", BindingFlags.Instance | BindingFlags.NonPublic)!;
            void Run(string mode) => method.Invoke(fixture.Window, [doc, layer, false, mode]);
            byte Alpha() => RasterPaintLayers.Mask(layer)!.AvailablePixels!.CopyRgba()[3];
            Run("black");
            Assert.Equal(0, Alpha());
            Run("invert");
            Assert.Equal(255, Alpha());
            doc.History.Undo();
            Assert.Equal(0, Alpha());
            doc.History.Redo();
            Assert.Equal(255, Alpha());
            Run("white");
            Assert.Equal(255, Alpha());
            typeof(MainWindow).GetField("_pixelSelection", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(fixture.Window, new PixelSelection(4, 2, new byte[] {255,0,0,0,0,0,0,0}));
            Run("subtract");
            Assert.Equal(0, Alpha());
            doc.History.Undo();
            Assert.Equal(255, Alpha());
            var setting = doc.Livery!.Settings(layer) with { MaskDisabled = true };
            Assert.True(JsonSerializer.Deserialize<LiveryLayerSettings>(JsonSerializer.Serialize(setting))!.MaskDisabled);
            var rgba = Enumerable.Range(0, 8).SelectMany(i => new byte[] { 255, 255, 255, (byte)(i == 0 ? 64 : 255) }).ToArray();
            var tile = RasterPaintLayers.MakeTile(doc, 4, 2, new PaintTile(0, 0), ImagePixels.FromRgba(4, 2, rgba), null);
            layer.AddShape(tile);
            Run("alpha");
            Assert.Equal(64, Alpha());
            doc.History.Undo();
            Assert.Equal(255, Alpha());
        }, timeout.Token);
    }

    [Fact]
    public void ImageEdgeFadeIsNonDestructiveAndSerializable()
    {
        var original = Enumerable.Range(0, 8).SelectMany(_ => new byte[] { 200, 80, 40, 255 }).ToArray();
        var pixels = ImagePixels.FromRgba(8, 1, original);
        var settings = new ImageAdjustments { FadeLeftPixels = 2, FadeStrength = 100, FadeSoftness = 0 };
        using var bitmap = ImageAdjustmentRendering.Materialize(pixels, settings);
        Assert.InRange(bitmap.GetPixel(0,0).Alpha, 55, 75);
        Assert.Equal(255, bitmap.GetPixel(3,0).Alpha);
        Assert.Equal(original, pixels.CopyRgba());
        var saved = JsonSerializer.Deserialize<ImageAdjustments>(JsonSerializer.Serialize(settings));
        Assert.Equal(settings, saved);
        var document = new Document();
        var image = new ImageShape(pixels, new Point(2, 1));
        image.SetAdjustments(settings);
        document.ActiveLayer.AddShape(image);
        using var archive = new MemoryStream();
        OdlArchive.Write(archive, OdlGraphMapper.Capture(document));
        archive.Position = 0;
        var restored = Assert.IsType<ImageShape>(OdlArchive.Read(archive).Document.ActiveLayer.Shapes.Single());
        Assert.Equal(settings, restored.Adjustments);
        Assert.Equal(original, restored.Pixels.CopyRgba());
    }

    [Fact]
    public void GroupingSeparatedLayersMakesTheirStackContiguousAndUndoable()
    {
        var document = new Document();
        var first = document.ActiveLayer;
        var middle = new Layer("middle");
        var last = new Layer("last");
        document.AddLayer(middle);
        document.AddLayer(last);
        var rectangle = new RectangleShape(new Point(3, 5), 2, 4);
        first.AddShape(rectangle);
        var bounds = rectangle.GetWorldBounds();
        using var browser = new ObjectBrowserViewModel(document, new SelectionService());
        browser.CreateFolder([first, last]);
        Assert.Equal(new ILayer[] {first, last, middle}, document.Layers);
        Assert.Equal(bounds, rectangle.GetWorldBounds());
        document.History.Undo();
        Assert.Equal(new ILayer[] {first, middle, last}, document.Layers);
        Assert.Null(first.BrowserFolder);
        document.History.Redo();
        Assert.Equal(new ILayer[] {first, last, middle}, document.Layers);
    }

    [Fact]
    public void MultipleLayersKeepRelativeOrderWhenDragged()
    {
        var document = new Document();
        var first = document.ActiveLayer;
        var second = new Layer("second");
        var third = new Layer("third");
        var fourth = new Layer("fourth");
        document.AddLayer(second); document.AddLayer(third); document.AddLayer(fourth);
        using var browser = new ObjectBrowserViewModel(document, new SelectionService());
        browser.ReorderLayers([first, third], fourth, true);
        Assert.Equal(new ILayer[] {second, fourth, first, third}, document.Layers);
        document.History.Undo();
        Assert.Equal(new ILayer[] {first, second, third, fourth}, document.Layers);
        document.History.Redo();
        Assert.Equal(new ILayer[] {second, fourth, first, third}, document.Layers);
    }

    [Fact]
    public void GroupingAnExistingGroupPreservesItsHierarchyAndUndo()
    {
        var document = new Document();
        var first = document.ActiveLayer;
        var second = new Layer("second");
        var third = new Layer("third");
        document.AddLayer(second); document.AddLayer(third);
        using var browser = new ObjectBrowserViewModel(document, new SelectionService());
        browser.CreateFolder([first, second]);
        var oldGroup = browser.Rows.OfType<ObjectBrowserLayerGroup>().Single(row => !row.IsSystem);
        browser.GroupSelection([third], [oldGroup]);
        var parent = browser.Rows.OfType<ObjectBrowserLayerGroup>().Single(row => !row.IsSystem && row.Depth == 0);
        var nested = browser.Rows.OfType<ObjectBrowserLayerGroup>().Single(row => !row.IsSystem && row.Depth == 1);
        Assert.Equal(3, parent.Members.Length);
        Assert.Equal(2, nested.Members.Length);
        Assert.Equal(oldGroup.Name, nested.Name);
        Assert.Equal(parent.Key, browser.FolderOf(third));
        document.History.Undo();
        Assert.Null(third.BrowserFolder);
        Assert.Equal(oldGroup.Key, browser.FolderOf(first));
        document.History.Redo();
        Assert.Contains(browser.Rows.OfType<ObjectBrowserLayerGroup>(), row => row.Depth == 1 && row.Name == oldGroup.Name);
    }

    [Fact]
    public void NestedGroupsRoundTripAndPreventCycles()
    {
        var document = new Document();
        var first = document.ActiveLayer;
        var second = new Layer("second");
        document.AddLayer(second);
        using var browser = new ObjectBrowserViewModel(document, new SelectionService());
        browser.CreateFolder([first, second]);
        var parent = browser.Rows.OfType<ObjectBrowserLayerGroup>().Single(row => !row.IsSystem && row.Depth == 0);
        browser.CreateSubFolder(parent);
        var child = browser.Rows.OfType<ObjectBrowserLayerGroup>().Single(row => !row.IsSystem && row.Depth == 1);
        browser.MoveIntoFolder(second, child);
        parent = browser.Rows.OfType<ObjectBrowserLayerGroup>().Single(row => !row.IsSystem && row.Depth == 0);
        child = browser.Rows.OfType<ObjectBrowserLayerGroup>().Single(row => !row.IsSystem && row.Depth == 1);
        Assert.Equal(2, parent.Members.Length);
        Assert.Single(child.Members);
        Assert.False(browser.CanMoveGroupInto(parent, child));
        browser.RenameFolder(child, "Sous-groupe");
        child = browser.Rows.OfType<ObjectBrowserLayerGroup>().Single(row => row.Name == "Sous-groupe");
        Assert.Equal(1, child.Depth);
        using var archive = new MemoryStream();
        OdlArchive.Write(archive, OdlGraphMapper.Capture(document));
        archive.Position = 0;
        var restored = OdlArchive.Read(archive).Document;
        using var reopened = new ObjectBrowserViewModel(restored, new SelectionService());
        Assert.Contains(reopened.Rows.OfType<ObjectBrowserLayerGroup>(), row => row.Name == "Sous-groupe" && row.Depth == 1);
        Assert.Equal(child.Key, reopened.FolderOf(restored.Layers.Single(layer => layer.Id == second.Id)));
        document.History.Undo();
        Assert.DoesNotContain(browser.Rows.OfType<ObjectBrowserLayerGroup>(), row => row.Name == "Sous-groupe");
        document.History.Redo();
        Assert.Contains(browser.Rows.OfType<ObjectBrowserLayerGroup>(), row => row.Name == "Sous-groupe");
    }

    [Fact]
    public void FadeAndMultiplyKeepOpacityAndBackdrop()
    {
        using var source = new SKBitmap(8, 1, SKColorType.Rgba8888, SKAlphaType.Premul);
        using (var fill = new SKCanvas(source)) fill.Clear(new SKColor(200, 200, 200));
        using var bitmap = new SKBitmap(8, 1, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(new SKColor(100, 100, 100));
        ImageAdjustmentRendering.Draw(canvas, source, new SKRect(0, 0, 8, 1),
            new ImageAdjustments { FadeLeftPixels=2 }, .5, blend:SKBlendMode.Multiply);
        var edge = bitmap.GetPixel(0,0);
        var center = bitmap.GetPixel(3,0);
        Assert.True(edge.Red > center.Red);
        Assert.InRange(center.Red, 88, 91);
        Assert.Equal(255, edge.Alpha);
    }

    [Fact]
    public void ColorToAlphaKeepsOriginalAndHonorsTolerance()
    {
        var original = new byte[] { 255,255,255,255, 250,250,250,255, 200,10,20,255 };
        var pixels = ImagePixels.FromRgba(3, 1, original);
        var settings = new ImageAdjustments { ColorToAlpha = "#FFFFFF", ColorAlphaTolerance = 5 };
        using var bitmap = ImageAdjustmentRendering.Materialize(pixels, settings);
        Assert.Equal(0, bitmap.GetPixel(0,0).Alpha);
        Assert.Equal(0, bitmap.GetPixel(1,0).Alpha);
        Assert.Equal(255, bitmap.GetPixel(2,0).Alpha);
        Assert.Equal(original, pixels.CopyRgba());
        Assert.Equal(settings, JsonSerializer.Deserialize<ImageAdjustments>(JsonSerializer.Serialize(settings)));
    }

    [Theory]
    [InlineData((int)RasterBlend.Multiply, 20, 29, 39)]
    [InlineData((int)RasterBlend.Subtract, 50, 100, 150)]
    public void CompositesOpaquePixels(int value, byte r, byte g, byte b)
    {
        var mode = (RasterBlend)value;
        using var bitmap = new SKBitmap(1,1, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(new SKColor(100, 150, 200));
        using var layer = new SKPaint { BlendMode = RasterPaintLayers.SkiaBlend(mode) };
        if (RasterPaintLayers.Blender(mode) is {} blender) layer.Blender = blender;
        canvas.SaveLayer(new SKRect(0,0,1,1), layer);
        canvas.DrawColor(new SKColor(50, 50, 50));
        canvas.Restore();
        var pixel = bitmap.GetPixel(0,0);
        Assert.InRange(pixel.Red, r - 1, r + 1);
        Assert.InRange(pixel.Green, g - 1, g + 1);
        Assert.InRange(pixel.Blue, b - 1, b + 1);
        Assert.Equal(255,pixel.Alpha);
    }
}
