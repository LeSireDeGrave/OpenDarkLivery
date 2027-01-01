// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class Performance020Tests
{
    [Fact]
    public async Task NativeLayers()
    {
        if (Environment.GetEnvironmentVariable("ODL_PERF_REPORT") is not string path) return;
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        await new LiveryRecipeTestSession().Session.Dispatch(() =>
        {
            using var fixture = new LiveryRecipeTestWindow();
            var doc = (Document)fixture.Model.Document;
            var top = doc.ActiveLayer;
            var rect = new RectangleShape(new(15,15),12,10);
            var baseLayer = new Layer("Base") { Fill=new(ArtworkKind.Solid,[new(0,"#334455"),new(1,"#334455")]) };
            var tint = new Layer("Teinte") { Fill=new(ArtworkKind.Linear,[new(0,"#AA0088FF"),new(1,"#228800FF")]) };
            var image = ImagePixels.FromRgba(2,1,[255,255,255,128,255,0,0,0]);
            var mask = new ImageShape(image,new Point(2,2)){IsLocked=true,IsVisible=false};
            using(doc.DeferStateChanges())
            {
                doc.PageBounds=new(0,0,100,150);
                doc.AddLayer(baseLayer);doc.MoveLayer(baseLayer,0);
                doc.AddLayer(tint);doc.MoveLayer(tint,1);
                tint.Shapes.Add(mask);
                top.Shapes.Add(new ImageShape(image,new Point(30,30)));
                rect.VisualStyle.FillEnabled=true;
                rect.VisualStyle.FillColor=VectorColor.Parse("#FA2200");
                top.Shapes.Add(rect);
                doc.BrowserFolders=["Décor"];
                top.BrowserFolder=tint.BrowserFolder="Décor";
                doc.Livery=new("studio3d","perf","","guide",4096,6144,Guid.NewGuid(),null,null,true,[],null,[],new string('A',64),null,null,
                    LayerSettings:[new(tint.Id,.75,Composition:new(RasterBlend.Multiply,Mask:mask.Id))]);
            }
            Dispatcher.UIThread.RunJobs();
            void Sample(string action,Action change)
            {
                using var capture=InteractionPerformance.Begin();
                long allocated=GC.GetAllocatedBytesForCurrentThread();
                var sw=Stopwatch.StartNew();
                change();
                var dispatch=sw.Elapsed.TotalMilliseconds;
                Dispatcher.UIThread.RunJobs();
                var total=sw.Elapsed.TotalMilliseconds;
                File.AppendAllText(path,JsonSerializer.Serialize(new{action,dispatch,total,bytes=GC.GetAllocatedBytesForCurrentThread()-allocated,
                    metrics=capture.Metrics.Where(k=>k.Key.StartsWith("Composite.")||k.Key.Contains("RedrawShapes")||k.Key.Contains("RebuildRows")||k.Key.Contains("UIStateChanged")).ToDictionary()})+"\n");
            }
            Sample("visibility",()=>tint.IsVisible=false);
            Sample("show",()=>tint.IsVisible=true);
            Sample("paint",()=>baseLayer.Fill=new(ArtworkKind.Solid,[new(0,"#667788"),new(1,"#667788")]));
            Sample("move",()=>{rect.MoveTo(20,25);doc.NotifyModified();});
            Sample("order",()=>doc.MoveLayer(tint,2));
            Sample("name",()=>top.Name="Logo");
            Sample("lock",()=>top.IsLocked=true);
            Sample("select",()=>doc.ActiveLayerId=tint.Id);
            Sample("opacity",()=>{doc.Livery=doc.Livery! with { LayerSettings=[doc.Livery.Settings(tint) with {Opacity=.5}] };doc.NotifyModified();});
            Sample("delete",()=>top.Shapes.Remove(rect));
            var panel = (OpenDarkLivery.Candidate.ViewModels.ObjectBrowserViewModel)typeof(MainWindow)
                .GetField("_objectBrowser",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!
                .GetValue(fixture.Window)!;
            var rows = panel.Rows.ToArray();
            panel.ToggleLayerVisibility(tint);
            Assert.False(tint.IsVisible);
            doc.History.Undo();
            Assert.True(tint.IsVisible);
            doc.History.Redo();
            Assert.False(tint.IsVisible);
            doc.History.Undo();
            Assert.True(tint.IsVisible);
            Assert.Equal(rows.Length,panel.Rows.Count);
            for (int i=0;i<rows.Length;i++) Assert.Same(rows[i],panel.Rows[i]);
            Dispatcher.UIThread.RunJobs();
            var encoded=OdlPersistenceTests.Encode(doc);
            string? expected=null;
            var restored=OdlPersistenceTests.Decode(encoded).Document;
            foreach(var d in new[]{doc,restored})
            {
                var pixels=fixture.Window.CaptureLiveryPaint(d,d.Livery!,null,4096,6144,preserveAlpha:true,applyUvPadding:false);
                Assert.Equal(4096*6144*4,pixels.Length);
                var hash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(pixels));
                expected ??= hash;
                Assert.Equal(expected,hash);
                File.AppendAllText(path,hash+"\n");
            }
        },timeout.Token);
    }
}
