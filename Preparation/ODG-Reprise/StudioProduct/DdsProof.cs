// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using Avalonia.Styling;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Viewport;

namespace OpenDarkLivery.Candidate;
public partial class MainWindow
{
    private async Task DdsProof(string mode,Func<string,Task> shot,Action<string> note,Action<string,object> save)
    {
        static void Require(bool ok,string detail){if(!ok)throw new InvalidDataException(detail);}
        var folder=Studio007Start.Proof!;
        var ac=Environment.GetEnvironmentVariable("ODL_DDS_AC")!;
        var rally=Environment.GetEnvironmentVariable("ODL_DDS_RALLY")!;
        OdlMessageForTests=(_,text)=>throw new IOException(text);
        var watch=Stopwatch.StartNew();
        if(mode=="logos")
        {
            BeginWorkshopCreation(false);
            await Task.Delay(750);
            var ids=new[]{"lmu","ams2","acevo","acr","ac","pmr"};
            ToggleButton Card(string id)=>this.GetVisualDescendants().OfType<ToggleButton>().Single(b=>b.Name=="WorkshopGame_"+id);
            foreach(var theme in new[]{ThemeVariant.Light,ThemeVariant.Dark,App.SportTheme})
            {
                RequestedThemeVariant=theme;
                await Task.Delay(450);
                await shot("logos-"+theme.Key);
                foreach(var id in ids)Require(Card(id).GetVisualDescendants().OfType<Image>().Any(i=>i.Name=="WorkshopGameLogo" && i.Source!=null),"Logo "+id);
            }
            foreach(var id in ids)
            {
                var card=Card(id);
                var center=card.PointToScreen(new Avalonia.Point(card.Bounds.Width/2,card.Bounds.Height/2));
                await DragWindowPoint(center,0,0);
                for(int i=0;i<300 && _simulatorTiming!=null;i++)await Task.Delay(50);
                Require(_workshopDraft?.Game?.Id==id && _studio007==null,"Sélection "+id);
                note("Sélection "+id);
                await Task.Delay(200);
            }
            return;
        }
        if(mode=="formats")
        {
            await Task.Run(()=>
            {
                var test=Path.Combine(folder,"controle.dds");
                var pattern=new byte[128*64*4];
                for(int i=0;i<pattern.Length;i+=4)
                {
                    pattern[i]=(byte)(i/4%128*2);
                    pattern[i+1]=(byte)(i/512*4);
                    pattern[i+2]=80;
                    pattern[i+3]=(byte)(i%512==0?0:255);
                }
                foreach(var f in DdsTexture.Outputs)
                {
                    watch.Restart();
                    DdsTexture.Export(test,128,64,pattern,f,true,true);
                    var item=(ImageShape)ReadDdsDocument(test).ActiveLayer.Shapes.Single();
                    var info=DdsTexture.Inspect(item.DdsOriginal!.Bytes);
                    Require(info.Width==128 && info.Height==64 && info.Levels==8 && info.Srgb==f.EndsWith("_SRGB",StringComparison.Ordinal),f);
                    save(f,new{info,ms=watch.ElapsedMilliseconds,delta=CompareDds(pattern,item.Pixels)});
                    note(f+" OK");
                }
                foreach(var (name,file) in new[]{("BC6H",Path.Combine(folder,"hdr","R8G8B8A8_UNORM.dds")),
                    ("AMS2",Environment.GetEnvironmentVariable("ODL_DDS_AMS")!),
                    ("PMR",Path.Combine(folder,"PMR.dds")),("AC",ac),("ACR",rally)})
                {
                    watch.Restart();
                    var d=ReadDdsDocument(file);
                    var item=(ImageShape)d.ActiveLayer.Shapes.Single();
                    var info=DdsTexture.Inspect(item.DdsOriginal!.Bytes);
                    Require(TextureDimensions(d)==(info.Width,info.Height),name);
                    var decode=watch.ElapsedMilliseconds;
                    watch.Restart();
                    using var stream=File.OpenRead(file);
                    var thumb=DdsTexture.Import(file,stream,default,256,256);
                    Require(TextureDimensions(thumb).Width<=256 && TextureDimensions(thumb).Height<=256,"Vignette");
                    save(name,new{info,decode,apercu=watch.ElapsedMilliseconds});
                    note(name+" OK");
                }
                var large=Path.Combine(folder,Guid.NewGuid().ToString("N")+".dds");
                var pixels=new byte[8192*8192*4];
                pixels[0]=255;pixels[^1]=177;
                try
                {
                    DdsTexture.Export(large,8192,8192,pixels,"R8G8B8A8_UNORM",false,false);
                    watch.Restart();
                    var doc=ReadDdsDocument(large);
                    var img=(ImageShape)doc.ActiveLayer.Shapes.Single();
                    Require(TextureDimensions(doc)==(8192,8192) && pixels.AsSpan().SequenceEqual(img.Pixels.Rgba),"8K");
                    save("8K",watch.ElapsedMilliseconds);
                }
                finally {File.Delete(large);}
            });
            return;
        }
        if(mode=="studio")
        {
            await CreateStudio007("ac-ks-audi-sport-quattro-rally");
            var pane=_studio007!;
            async Task Sync(int prior)
            {
                for(int i=0;i<320 && (pane.Received<=prior || pane.Received!=pane.Sent);i++)await Task.Delay(60);
                Require(pane.Received>prior && pane.Received==pane.Sent && pane.Last.GetProperty("digest").GetString()==pane.Hash &&
                    pane.Last.GetProperty("gpu").GetProperty("different").GetInt32()==0,"Synchronisation GPU");
            }
            await Sync(0);
            var data=new DataTransfer();
            var file=await StorageProvider.TryGetFileFromPathAsync(ac)??throw new IOException(ac);
            data.Add(DataTransferItem.CreateFile(file));
            var source=new Border{Width=120,Height=32,Background=Avalonia.Media.Brushes.SteelBlue};
            pane.Tools.Children.Insert(0,source);
            source.PointerPressed+=async (_,args)=>{
                note("Glissement DDS");
                var effect=await DragDrop.DoDragDropAsync(args,data,DragDropEffects.Copy);
                note("Dépôt "+effect);
            };
            await Task.Delay(700);
            var prior=pane.Received;
            var surface=CanvasViewport.InteractionSurface;
            var pt=source.PointToScreen(new Avalonia.Point(40,15));
            var dest=surface.PointToScreen(new Avalonia.Point(surface.Bounds.Width/2,surface.Bounds.Height/2));
            SetRasterTool(RasterTool.Bucket);
            watch.Restart();
            await DragWindowPoint(pt,dest.X-pt.X,dest.Y-pt.Y);
            for(int i=0;i<150 && (_fileOperationActive || !_selectionService.GetSelectedShapes().OfType<ImageShape>().Any());i++)await Task.Delay(60);
            pane.Tools.Children.Remove(source);
            var image=(ImageShape)_selectionService.GetSelectedShapes().Single();
            Require(image.DdsOriginal!=null && image.Pixels.Width==2048 && _rasterTool==RasterTool.None,"Dépôt DDS AC");
            var hash=image.Pixels.ContentKey;
            await Sync(prior);
            save("depotAvecGesteEtGpu",watch.ElapsedMilliseconds);
            FitWorkshopPage(pane.Doc);await Task.Delay(450);
            _shapeProperties!.Width="290";
            await Task.Delay(800);
            foreach(var kind in new[]{TransformationHandleKind.SouthEast,TransformationHandleKind.Rotation,TransformationHandleKind.None})
            {
                var overlay=TransformationOverlayLayoutCalculator.Calculate(image,CanvasViewport.ViewportState);
                var a=overlay.Handles.Single(h=>h.Kind==TransformationHandleKind.NorthWest).Center;
                var b=overlay.Handles.Single(h=>h.Kind==TransformationHandleKind.SouthEast).Center;
                var pos=kind==TransformationHandleKind.None?new Avalonia.Point(a.X*.35+b.X*.65,a.Y*.35+b.Y*.65):overlay.Handles.Single(h=>h.Kind==kind).Center;
                var before=ShapeStateCapture.Capture(image);
                prior=pane.Received;
                await DragWindowPoint(surface.PointToScreen(pos),34,18);
                Require(!before.StateEquals(ShapeStateCapture.Capture(image)) && hash==image.Pixels.ContentKey,"Transformation "+kind);
                await Sync(prior);
                note("Transformation "+kind+" OK");
            }
            await shot("dds-studio-outils");
            save("transfert",pane.Last);
            var export=CaptureTextureSurface(pane.Doc,pane.Car.Size,pane.Car.Size);
            var exported=Path.Combine(folder,"Audi-studio.dds");
            await Task.Run(()=>DdsTexture.Export(exported,pane.Car.Size,pane.Car.Size,export,"BC3_UNORM",false,true));
            var reloaded=await Task.Run(()=>ReadDdsDocument(exported));
            Require(TextureDimensions(reloaded)==(pane.Car.Size,pane.Car.Size),"Export Studio");
            save("relectureStudio",CompareDds(export,((ImageShape)reloaded.ActiveLayer.Shapes.Single()).Pixels));
            prior=pane.Received;
            for(int i=0;i<4;i++)pane.Doc.History.Undo();
            await Sync(prior);
            await Task.Delay(500);
            await shot("dds-studio");
            return;
        }
        if(mode=="surface")
        {
            await OpenProjectAsync(suppliedPath:rally);
            var doc=(Document)_viewModel!.Document;
            var image=(ImageShape)doc.ActiveLayer.Shapes.Single();
            var size=TextureDimensions(doc);
            Require(size==(4096,4096) && image.DdsOriginal!=null,"DDS Rally");
            save("ouverture",new{ms=watch.ElapsedMilliseconds,largeur=size.Width,hauteur=size.Height});
            await Task.Delay(900);
            FitWorkshopPage(doc);
            await Task.Delay(400);
            _shapeProperties!.RotationDegrees="13";
            Require(Math.Abs(image.RotationDegrees-13)<.001,"Rotation");
            await Task.Delay(500);
            await shot("dds-rally");
            var point=new Core.Point(doc.WidthMm/2,doc.HeightMm/2);
            StartColorTool(ColorTool.Eyedropper);
            var sample=SampleComposite(point);
            Require(sample!=null,"Pipette");
            var screen=CanvasViewport.ViewportState.WorldToScreen(new Avalonia.Point(point.X,point.Y));
            await DragWindowPoint(CanvasViewport.InteractionSurface.PointToScreen(screen),0,0);
            Require(_rasterInk==sample,"Lecture à la souris");
            note("Pipette "+sample);
            EndColorTool();
            var project=Path.Combine(folder,"Audi-Rally.odl");
            OdlPathPickerForTests=(_,_)=>Task.FromResult<string?>(project);
            OdlConfirmForTests=(_,_)=>Task.FromResult(true);
            watch.Restart();
            Require(await SaveDocumentAsync(true),"Sauvegarde");
            save("enregistrement",watch.ElapsedMilliseconds);
            await CloseCurrentDocumentAsync();
            Require(IsHomePage,"Fermeture");
            watch.Restart();
            await OpenOdlProjectAsync(project);
            doc=(Document)_viewModel.Document;
            image=(ImageShape)doc.ActiveLayer.Shapes.Single();
            Require(image.DdsOriginal!=null && image.DdsOriginal.Bytes.AsSpan().SequenceEqual(File.ReadAllBytes(rally)) &&
                Math.Abs(image.RotationDegrees-13)<.001,"Original ou édition après relecture");
            save("relecture",watch.ElapsedMilliseconds);
            PersonalLibraryRootOverride=Path.Combine(folder,"bibliotheque");
            watch.Restart();
            var entry=await PersonalLibrary.AddAsync([image.Clone()],"Audi Rally","DDS","Recette");
            var duplicate=await PersonalLibrary.AddAsync([image.Clone()],"Audi Rally","DDS","Recette");
            Require(duplicate.Id==entry.Id,"Doublon DDS");
            var thumbnail=await PersonalLibrary.ThumbnailAsync(entry);
            var loaded=await PersonalLibrary.LoadAsync(entry.Id);
            Require(loaded.Single() is ImageShape restored && restored.DdsOriginal!=null && restored.Pixels.ContentKey==image.Pixels.ContentKey &&
                thumbnail.Length>0,"Bibliothèque");
            save("bibliotheque",new{ms=watch.ElapsedMilliseconds,apercu=thumbnail.Length});
            watch.Restart();
            var rgba=CaptureTextureSurface(doc,size.Width,size.Height);
            save("composition",watch.ElapsedMilliseconds);
            var png=Path.Combine(folder,"Audi-Rally.png");
            watch.Restart();
            CaptureRasterExport(RasterExportScope.Document).Write(png,new RasterExportOptions{Dpi=96,TextureSurface=true});
            var checkPng=await Task.Run(()=>((ImageShape)new RasterImporter().Import(png).ActiveLayer.Shapes.Single()).Pixels);
            Require(checkPng.Width==size.Width && checkPng.Height==size.Height,"PNG");
            save("PNG",new{ms=watch.ElapsedMilliseconds,delta=CompareDds(rgba,checkPng)});
            foreach(var format in new[]{"R8G8B8A8_UNORM","BC3_UNORM"})
            {
                var dest=Path.Combine(folder,format+".dds");
                watch.Restart();
                await Task.Run(()=>DdsTexture.Export(dest,size.Width,size.Height,rgba,format,false,true));
                var ms=watch.ElapsedMilliseconds;
                watch.Restart();
                var result=await Task.Run(()=>ReadDdsDocument(dest));
                var pixels=((ImageShape)result.ActiveLayer.Shapes.Single()).Pixels;
                Require(TextureDimensions(result)==size,"Dimensions");
                var check=await Task.Run(()=>CompareDds(rgba,pixels));
                save(format,new{ecriture=ms,lectureComparaison=watch.ElapsedMilliseconds,check});
                Require(format!="R8G8B8A8_UNORM" || rgba.AsSpan().SequenceEqual(pixels.Rgba),"Perte RGBA");
            }
            return;
        }
        throw new InvalidDataException(mode);
    }

    private static object CompareDds(byte[] original, ImagePixels pixels)
    {
        var data=pixels.Rgba;
        long rgb=0,alpha=0,transparent=0,opaque=0;
        for(int i=0;i<data.Length;i+=4)
        {
            for(int j=0;j<3;j++)rgb+=Math.Abs(data[i+j]-original[i+j]);
            alpha+=Math.Abs(data[i+3]-original[i+3]);
            if(data[i+3]==0)transparent++;
            if(data[i+3]==255)opaque++;
        }
        return new{rgb=rgb*4d/(data.Length*3L),alpha=alpha*4d/data.Length,transparent,opaque};
    }
}
