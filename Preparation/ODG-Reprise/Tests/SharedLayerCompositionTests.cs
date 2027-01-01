// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Services;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class SharedLayerCompositionTests
{
    private static Document Setup()
    {
        var doc=new Document();
        doc.WidthMm=doc.HeightMm=32*25.4/96;
        var guide=new Layer("UV"){IsLocked=true,IsVisible=false};
        var pixels=ImagePixels.FromRgba(32,32,new byte[32*32*4]);
        guide.AddShape(new ImageShape(pixels,new OpenDarkLivery.Candidate.Core.Point(doc.PageBounds.CenterX,doc.PageBounds.CenterY)){IsLocked=true});
        doc.AddLayer(guide);
        doc.Livery=new LiveryProject("studio3d","free","","guide",32,32,guide.Id,null,null,true,[],null,[],pixels.ContentKey,null,null);
        return doc;
    }
    private static RectangleShape Fill(Document doc,string color)
    {
        var page=doc.PageBounds;
        var shape=new RectangleShape(new OpenDarkLivery.Candidate.Core.Point(page.CenterX,page.CenterY),page.Width,page.Height);
        shape.VisualStyle.FillEnabled=true;shape.VisualStyle.FillColor=VectorColor.Parse(color);shape.VisualStyle.Stroke.IsEnabled=false;
        return shape;
    }
    private static async Task Run(Action<LiveryRecipeTestWindow> action)
    {
        var session=new LiveryRecipeTestSession();
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(45));
        await session.Session.Dispatch(()=>{using var fixture=new LiveryRecipeTestWindow();action(fixture);},timeout.Token);
    }
    [Fact]
    public Task MixedNestedGroupUsesItsOwnBlendAndOpacity()=>Run(fixture=>{
        var doc=Setup();
        doc.ActiveLayer.AddShape(Fill(doc,"#C86432"));
        var vector=new Layer("vector"){BrowserFolder="G\u001fS"};
        vector.AddShape(Fill(doc,"#64C864"));doc.AddLayer(vector);
        var raster=new Layer("raster"){BrowserFolder="G\u001fS"};
        var tile=ImagePixels.FromRgba(32,32,Enumerable.Range(0,1024).SelectMany(_=>new byte[]{128,128,255,255}).ToArray());
        raster.AddShape(RasterPaintLayers.MakeTile(doc,32,32,new PaintTile(0,0),tile,null));doc.AddLayer(raster);
        doc.Livery=doc.Livery! with {
            LayerSettings=[new(raster.Id,Raster:new(32,32,RasterBlend.Multiply))],
            FolderCompositions=[new("G",new(RasterBlend.Multiply,.5)),new("G\u001fS",new(RasterBlend.Normal,1))]
        };
        var pixels=fixture.Window.CaptureLiveryPaint(doc,doc.Livery,null,32,32,preserveAlpha:true);
        int middle=(16*32+16)*4;
        Assert.InRange(pixels[middle],118,122);
        Assert.InRange(pixels[middle+1],68,72);
        Assert.InRange(pixels[middle+2],33,37);
        Assert.Equal(255,pixels[middle+3]);
    });

    [Fact]
    public Task MaskFollowsAnchorUntilDetachedAndRoundTrips()=>Run(fixture=>{
        var doc=Setup();var layer=doc.ActiveLayer;
        var shape=Fill(doc,"#FF2222");layer.AddShape(shape);
        var origin=doc.PageBounds;
        var rgba=new byte[32*32*4];
        for(int y=0;y<32;y++)for(int x=0;x<16;x++)rgba[(y*32+x)*4+3]=255;
        var mask=new ImageShape(ImagePixels.FromRgba(32,32,rgba),new OpenDarkLivery.Candidate.Core.Point(origin.CenterX,origin.CenterY)){IsLocked=true,IsVisible=false};
        mask.Resize(origin.Width,origin.Height);layer.AddShape(mask);
        var effect=new LayerComposition(Mask:mask.Id,Anchor:shape.Id,AnchorFrame:LayerComposition.Frame(shape));
        doc.Livery=doc.Livery! with{LayerSettings=[new(layer.Id,Composition:effect)]};
        byte[] Capture()=>fixture.Window.CaptureLiveryPaint(doc,doc.Livery!,null,32,32,preserveAlpha:true);
        var before=Capture();Assert.Equal(255,before[(16*32+4)*4+3]);Assert.Equal(0,before[(16*32+24)*4+3]);
        shape.Translate(origin.Width/4,0);doc.NotifyModified();
        var linked=Capture();Assert.Equal(0,linked[(16*32+4)*4+3]);Assert.Equal(255,linked[(16*32+20)*4+3]);
        var detached=effect with{MaskTransform=effect.ResolveMask(doc),Anchor=null,AnchorFrame=null};
        doc.Livery=doc.Livery! with{LayerSettings=[new(layer.Id,Composition:detached)]};
        shape.Translate(origin.Width/4,0);doc.NotifyModified();
        var after=Capture();Assert.Equal(255,after[(16*32+20)*4+3]);Assert.Equal(0,after[(16*32+28)*4+3]);
        using var archive=new MemoryStream();OdlArchive.Write(archive,OdlGraphMapper.Capture(doc));archive.Position=0;
        var restored=OdlArchive.Read(archive).Document;
        Assert.Equal(detached,restored.Livery!.Settings(restored.ActiveLayer).Composition);
        Assert.Equal(after,fixture.Window.CaptureLiveryPaint(restored,restored.Livery,null,32,32,preserveAlpha:true));
    });

    [Fact]
    public Task WorkingAndExportTextureHaveSameComposition()=>Run(fixture=>{
        var doc=Setup();doc.ActiveLayer.AddShape(Fill(doc,"#FFFFFF"));
        var top=new Layer("ink");top.AddShape(Fill(doc,"#4488CC"));doc.AddLayer(top);
        doc.Livery=doc.Livery! with {LayerSettings=[new(top.Id,Opacity:.7,Composition:new(RasterBlend.Multiply))]};
        var displayed=fixture.Window.CaptureLiveryPaint(doc,doc.Livery,null,32,32,preserveAlpha:true,matchWorkingVisibility:true,
            previewArea:new PixelRect(0,0,32,32));
        var exported=fixture.Window.CaptureLiveryPaint(doc,doc.Livery,null,32,32,preserveAlpha:true);
        Assert.Equal(displayed,exported);
        var scene=RasterExportScene.Capture(doc,RasterExportScope.Document,[],null,shape=>
            (Avalonia.Controls.Control)typeof(MainWindow).GetMethod("CreateShapeControl",
                System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic,null,[typeof(IShape)],null)!
                .Invoke(fixture.Window,[shape])!);
        var preview=scene.ReadTextureBytes(32,32,new PixelRect(0,0,32,32));
        Assert.Equal(exported,preview);
        var png=LiveryTextures.ReadPng(scene.EncodeTexture(32,32));
        Assert.Equal(exported,png.CopyRgba());
        Assert.InRange(exported[(16*32+16)*4],121,127);
    });
}
