// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Headless;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.ViewModels;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

[Collection("Avalonia controls")]
public class Stabilisation002(UiSmokeSession runtime) : IClassFixture<UiSmokeSession>
{
    private static ImageShape Logo()
    {
        var rgba=Enumerable.Repeat(new byte[]{248,237,219,255},100*100).SelectMany(p=>p).ToArray();
        rgba[3]=0;
        return new ImageShape(ImagePixels.FromRgba(100,100,rgba),new Point(40,40));
    }

    [Theory]
    [InlineData(0,40,80,40)]
    [InlineData(40,0,40,80)]
    [InlineData(0,0,80,80)]
    public void BitmapCut(int x,int y,int x2,int y2)
    {
        var doc=new Document();
        var image=Logo();
        doc.ActiveLayer.AddShape(image);
        var path=new PathShape([new Point(x,y),new Point(x2,y2)],false);
        var session=new RasterCutSession(doc,image,path,[image]);
        session.Append(path);
        session.Transaction.Apply(session.Preview!,_=>{},SmartCutMode.Path);
        void Check(Document target)
        {
            Assert.Equal(2,target.ActiveLayer.Shapes.Count);
            Assert.All(target.ActiveLayer.Shapes,shape=>{
                var piece=Assert.IsType<ImageShape>(shape);
                Assert.NotNull(piece.Clip);
                Assert.Equal(image.Pixels.ContentKey,piece.Pixels.ContentKey);
            });
        }
        Check(doc);
        doc.History.Undo();
        Assert.Same(image,Assert.Single(doc.ActiveLayer.Shapes));
        doc.History.Redo();
        Check(doc);
        using var buffer=new MemoryStream();
        OdlArchive.Write(buffer,OdlGraphMapper.Capture(doc));
        Check(OdlArchive.Read(new MemoryStream(buffer.ToArray())).Document);
    }

    [Fact]
    public void ProtectedLayerPaste()
    {
        var doc=new Document();
        var original=doc.ActiveLayer;
        original.IsLocked=true;
        ClipboardContent.Paste(doc,[Logo(),Logo()],1,[],_=>{});
        Assert.Empty(original.Shapes);
        Assert.Equal(2,doc.ActiveLayer.Shapes.Count);
        Assert.False(doc.ActiveLayer.IsLocked);
        doc.History.Undo();
        Assert.Same(original,Assert.Single(doc.Layers));
        Assert.True(original.IsLocked);
        doc.History.Redo();
        Assert.Equal(2,doc.ActiveLayer.Shapes.Count);
    }

    [Fact]
    public async Task IvoryWithoutSelection()
    {
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await runtime.Session.Dispatch(()=>{
            using var ui=new UiSmokeWindow();
            ui.Model.Document.ActiveLayer.AddShape(Logo());
            ui.Flush();
            Assert.False(ui.Selection.HasSelection);
            ui.Command("color.eyedropper");
            Assert.Equal(new VectorColor(248,237,219),ui.Window.SampleComposite(new Point(40,40)));
            var empty=new Layer("Vide");
            ui.Model.Document.AddLayer(empty);
            ui.Model.Document.ActiveLayerId=empty.Id;
            Assert.Equal(new VectorColor(248,237,219),ui.Window.SampleComposite(new Point(40,40),2));
            Assert.Equal((byte)0,ui.Window.SampleComposite(new Point(40,40),1,true)?.A);
        },timeout.Token);
    }

    [Theory]
    [InlineData(GuideOrientation.Horizontal)]
    [InlineData(GuideOrientation.Vertical)]
    public async Task OneMenuOverBitmap(GuideOrientation orientation)
    {
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await runtime.Session.Dispatch(()=>{
            using var ui=new UiSmokeWindow();
            ui.Model.Document.ActiveLayer.AddShape(Logo());
            ui.Model.Document.Guides.Add(new WorkspaceGuide(orientation,40));
            ui.Viewport.AreGuidesVisible=true;
            ui.Flush();
            var at=ui.Screen(new Point(40,40));
            ui.Window.MouseDown(at,MouseButton.Right);
            ui.Window.MouseUp(at,MouseButton.Right);
            ui.Flush();
            Assert.False(ui.Viewport.FindControl<ContextMenu>("ViewportContextMenu")!.IsOpen);
            var menu=Assert.IsType<ContextMenu>(ui.Viewport.ActiveGuideMenu);
            Assert.True(menu.IsOpen);
            Assert.Equal(4,menu.Items.Count);
            menu.Close();
        },timeout.Token);
    }
}
