// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;
public partial class MainWindow
{
    private async void RunStudio007Proof()
    {
        string proof=Studio007Start.Proof!;
        Directory.CreateDirectory(proof);
        var report=new Dictionary<string,object>();
        int code=1;
        void Note(string s)=>File.AppendAllText(Path.Combine(proof,"progression.txt"),s+Environment.NewLine);
        void Save(string key,object result){
            report[key]=result;
            File.WriteAllText(Path.Combine(proof,"mesures.json"),JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true}));
        }
        async Task Shot(string name){
            var win=_workshops.Active!;
            win.Topmost=true;
            try{
            win.Activate();await Task.Delay(550);
            string file=Path.Combine(proof,name+".png");
            var proc=new ProcessStartInfo(Path.Combine(Studio007Start.Engine,"python","python.exe")){
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true,
                ArgumentList={"-I","-B",Path.Combine(Studio007Start.Root,"qualification","capture.py"),
                    win.TryGetPlatformHandle()!.Handle.ToString(),file}};
            using var p=Process.Start(proc)!;
            await p.WaitForExitAsync();
            if(p.ExitCode!=0)throw new IOException("Capture indisponible "+name+" "+await p.StandardError.ReadToEndAsync());
            }finally{win.Topmost=false;}
        }
        static void Check(bool success,string detail){if(!success)throw new InvalidDataException(detail);}
        async Task Wait(StudioPane pane,Func<bool> ok,string label){
            Note(label);
            for(int i=0;i<320;i++){
                if(pane.Error!=null)throw new InvalidDataException(pane.Error);
                if(ok())return;
                await Task.Delay(60);
            }
            throw new TimeoutException(label+" · "+pane.Status());
        }
        async Task<object> Synced(StudioPane pane,int prior){
            await Wait(pane,()=>pane.Received>prior && pane.Received==pane.Sent,"texture après "+prior);
            var q=pane.Last;
            Check(q.GetProperty("digest").GetString()==pane.Hash && q.GetProperty("gpu").GetProperty("different").GetInt32()==0,"GPU");
            return new{pixels=pane.Hash,totalMs=pane.TextureMs,view=q};
        }
        try{
            WindowState=WindowState.Maximized;
            await Task.Delay(600);
            await Shot("accueil");
            var old=new List<object>();
            foreach(string env in new[]{"BASE_A","BASE_B","ODL_007_306"}){
                string file=Environment.GetEnvironmentVariable(env)!;
                using var input=File.OpenRead(file);
                var loaded=OdlArchive.Read(input);
                var d=loaded.Document;
                using var stream=new MemoryStream();
                OdlArchive.Write(stream,OdlGraphMapper.Capture(d));stream.Position=0;
                var copy=OdlArchive.Read(stream).Document;
                Check(copy.OdlId==d.OdlId&&copy.Layers.Count==d.Layers.Count&&copy.Livery?.GuideHash==d.Livery?.GuideHash,"ancien projet");
                old.Add(new{loaded.SchemaVersion,game=d.Livery?.Game,vehicle=d.Livery?.Vehicle,layers=d.Layers.Count});
            }
            Save("anciens",old);
            foreach(string key in new[]{"zhonghua","formula"}){
                Note("création "+key);
                if(_workshopEditorOpened){
                    ((Document)_viewModel!.Document).History.MarkSavePoint();
                    _workshopEditorOpened=false;
                    ShowWorkshopHome();
                }
                await CreateStudio007(key);
                var pane=_studio007??throw new InvalidDataException("Aucune vue intégrée "+key);
                var doc=pane.Doc;var car=pane.Car;
                var original=await Synced(pane,0);
                await Shot(key+"-initial");
                Check(pane.Hash==car.BaseHash,"Base différente "+pane.Hash+" / "+car.BaseHash);
                string pose=key=="zhonghua"?"flanc":"dessus";
                pane.Camera.SelectedIndex=key=="zhonghua"?1:3;
                await Wait(pane,()=>pane.Pose.ValueKind==JsonValueKind.Object,"navigation");
                Check(pane.Pose.GetProperty("name").GetString()==pose,"Caméra inattendue");
                var camera=pane.Pose;
                double[] point=key=="zhonghua"?[.73354,-.00119,.69008]:[.35115,-.16253,.42042];
                pane.Host.Post(new{op="witness",point});
                await Wait(pane,()=>pane.Hits>=1,"sélection 3D");
                var first=pane.Hit??throw new InvalidDataException("Impact absent ou protégé");
                await Shot(key+"-selection");
                pane.Target(first.Uv[0],first.Uv[1]);
                await Wait(pane,()=>pane.Hits>=2,"retour UV");
                var back=pane.Hit??throw new InvalidDataException("UV ambiguë");
                double distance=Math.Sqrt(first.Point.Zip(back.Point,(a,b)=>(a-b)*(a-b)).Sum());
                Check(distance<.0005 && first.Node==back.Node && first.Face==back.Face,"Divergence UV "+distance);
                pane.View(pose);
                var page=doc.PageBounds;
                var center=new Core.Point(page.Width*first.Uv[0],page.Height*first.Uv[1]);
                var shape=new RectangleShape(center,page.Width*.067,page.Height*.033,name:"Repère 007A");
                shape.VisualStyle.Stroke.IsEnabled=false;shape.VisualStyle.FillEnabled=true;
                shape.VisualStyle.FillColor=VectorColor.Parse("#00CDA6");
                var layer=doc.ActiveLayer;
                var prior=pane.Received;
                doc.History.Push(new UndoableAction("Repère 2D",()=>layer.RemoveShape(shape),()=>layer.AddShape(shape)));
                doc.NotifyModified();RedrawShapes();_selectionService.Select(shape);
                var paint=await Synced(pane,prior);
                var edited=pane.Hash;
                Check(edited!=car.BaseHash,"Modification 2D sans effet");
                await Shot(key+"-edition");
                prior=pane.Received;
                pane.WidthMetres.Value=key=="formula"?.59m:1.55m;
                pane.Angle.Value=14;
                pane.UseGpu.IsChecked=key=="formula";
                var result=await Project007(pane,shape,first,(double)pane.WidthMetres.Value.Value,(double)pane.Angle.Value.Value,false);
                Check(result.result.GetProperty("different").GetInt32()==0,"Divergence CPU et OpenCL");
                var projection=await Synced(pane,prior);
                var projected=pane.Hash;
                Check(projected!=edited,"Projection absente");
                await Shot(key+"-projection");
                prior=pane.Received;doc.History.Undo();
                await Synced(pane,prior);
                Check(pane.Hash==edited && layer.Shapes.Contains(shape),"Annulation ou source perdue");
                prior=pane.Received;doc.History.Redo();
                await Synced(pane,prior);Check(pane.Hash==projected,"Rétablissement");
                var dds=await pane.Export();
                File.WriteAllBytes(Path.Combine(proof,key+".dds"),dds.GetProperty("data").GetBytesFromBase64());
                var reference=await pane.Worker.Request(new{op="reference",key});
                var saved=Path.Combine(proof,key+".odl");
                using(var output=File.Create(saved))OdlArchive.Write(output,OdlGraphMapper.Capture(doc));
                File.Copy(result.recipe.PathName,Path.Combine(proof,key+"-projection.json"),true);
                pane.Host.Post(new{op="bench"});
                await Wait(pane,()=>pane.Benchmark.ValueKind==JsonValueKind.Object,"mesure GPU");
                var bench=pane.Benchmark;
                var scene=pane.Scene;
                var loaded=OdlArchive.Read(new MemoryStream(File.ReadAllBytes(saved)));
                doc.AdoptOdl(loaded.Document,null);RefreshOpenedDocument();
                var reopened=_studio007??throw new InvalidDataException("Vue perdue à la réouverture");
                await Synced(reopened,0);Check(reopened.Hash==projected,"Réouverture");
                var source=doc.Layers.SelectMany(l=>l.Shapes).Single(s=>s.Id==shape.Id);
                Check(source is RectangleShape,"Source vectorielle perdue");
                var cache=doc.Layers.Single(l=>l.Shapes.Any(s=>s.Id==result.recipe.Cache));
                await Rebuild007(reopened,source);
                Check(cache.Shapes.Single().Id!=result.recipe.Cache && StudioProfile.Hash(StudioPixels(doc,car))==projected,"Reconstruction");
                await Shot(key+"-reouvert");
                var oldCache=cache.Shapes.Single().Id;
                var fill=source.VisualStyle.FillColor;
                void Color(VectorColor color){source.VisualStyle.FillColor=color;doc.NotifyModified();RedrawShapes();}
                doc.History.Push(new UndoableAction("Couleur témoin",()=>Color(fill),()=>Color(VectorColor.Parse("#FFBD42"))));
                var changedSource=StudioProfile.Hash(StudioPixels(doc,car));
                await Rebuild007(reopened,source);
                var regenerated=StudioProfile.Hash(StudioPixels(doc,car));
                Check(oldCache!=cache.Shapes.Single().Id && changedSource!=regenerated && regenerated!=projected,"Source modifiée ignorée");
                doc.History.Undo();
                Check(oldCache==cache.Shapes.Single().Id && StudioProfile.Hash(StudioPixels(doc,car))==changedSource,"Annulation du recalcul");
                doc.History.Undo();
                Check(StudioProfile.Hash(StudioPixels(doc,car))==projected,"Annulation de la couleur");
                int guard=0;
                while(car.Protection[guard*4+3]==0)guard++;
                var count=reopened.Hits;
                reopened.Target((guard%car.Size+.5)/car.Size,(guard/car.Size+.5)/car.Size);
                Check(reopened.Hits==count+1&&reopened.Hit==null,"Protection du point UV");
                SetArtworkView(ArtworkView.FinalExport);
                await Task.Delay(360);
                Check(!_workshopPreviewHost!.IsVisible && !CanvasViewport.IsVisible,"Aperçu final");
                SetArtworkView(ArtworkView.Creation);
                Check(_workshopPreviewHost.IsVisible && CanvasViewport.IsVisible,"Retour à la vue mixte");
                var checks=result.result.EnumerateObject().Where(p=>p.Name!="data").ToDictionary(p=>p.Name,p=>p.Value);
                var export=dds.EnumerateObject().Where(p=>p.Name!="data").ToDictionary(p=>p.Name,p=>p.Value);
                Save(key,new{scene,original,pose,camera,first,back,distance,paint,projection,checks,export,reference,bench,
                    regenerated,changedSource,undoRebuild=true,protectedHitRejected=true,previewToggle=true,
                    schema=loaded.SchemaVersion,undo=true,redo=true,source=source.GetType().Name,rebuild=true});
            }
            ((Document)_viewModel!.Document).History.MarkSavePoint();
            await OpenOdlProjectAsync(Environment.GetEnvironmentVariable("ODL_007_306")!);
            var peugeot=_workshops.Active!;
            Check(peugeot._studio007==null && peugeot._viewModel?.Document is Document {Livery.Game:"acr",Livery.Vehicle:"Peugeot306IIMaxi"},"Isolation Peugeot");
            await Shot("peugeot-306");
            Save("peugeot2D",true);
            code=0;Note("Fin OK");
        }
        catch(Exception ex){
            Note(ex.ToString());Save("erreur",ex.ToString());
            try{await Shot("erreur");}catch(Exception e){Note(e.Message);}
        }
        finally{
            _viewModel?.Document.History.MarkSavePoint();
            if(Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)desktop.Shutdown(code);
        }
    }
}
