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
            if(Environment.GetEnvironmentVariable("ODL_LAYOUT")=="1"){
                await CreateStudio007("zhonghua");var p=_studio007!;await Synced(p,0);
                await ScaleProof(Shot,Save);
                code=0;Note("Fin OK");return;
            }
            if(Environment.GetEnvironmentVariable("ODL_REOPEN_B") is string moved){
                await OpenOdlProjectAsync(moved);
                var pane=_studio007??throw new InvalidDataException("Ouverture vierge");
                var r=pane.Doc.Links007B.Single();
                await Synced(pane,0);
                var shape=(RectangleShape)pane.Doc.Layers.SelectMany(l=>l.Shapes).Single(x=>x.Id==r.Source);
                var original=pane.Hash;
                shape.VisualStyle.FillColor=VectorColor.Parse("#FAAD44");pane.Doc.NotifyModified();
                await Synced(pane,pane.Received);
                Check(pane.Hash!=original && pane.Doc.Links007B.Single().SourceHash!=r.SourceHash,"Mise à jour");
                await Shot("profil-vierge");
                Save("portable",new{r.Id,r.Source,r.Cache,original,after=pane.Hash});
                if(Environment.GetEnvironmentVariable("ODL_EXTRA_B")=="1"){
                    var text=new TextShape(new Core.Point(65,65),"ODL 7",fontSize:12);
                    var group=new GroupShape([text,new RectangleShape(new Core.Point(65,75),28,2)]);
                    var clone=new LinkedCloneShape(group.Id,id=>id==group.Id?group:null,new CloneTransform(50,5));
                    var layer=pane.Doc.Layers.Single(l=>l.Shapes.Contains(shape));
                    layer.AddShape(group);layer.AddShape(clone);
                    pane.Doc.NotifyModified();RedrawShapes();
                    var second=await Project007(pane,clone,r.Hit,.45,-10,false);
                    var file=Path.Combine(proof,"Groupe-texte-clone.odl");
                    using(var stream=File.Create(file))OdlArchive.Write(stream,OdlGraphMapper.Capture(pane.Doc));
                    var opened=OdlArchive.Read(new MemoryStream(File.ReadAllBytes(file)));
                    var loadedClone=opened.Document.Layers.SelectMany(l=>l.Shapes).OfType<LinkedCloneShape>().Single();
                    var loadedText=((GroupShape)loadedClone.Source).Children.OfType<TextShape>().Single();
                    Check(loadedText.Id==text.Id && loadedClone.Id==clone.Id && opened.Document.Links007B.Single(x=>x.Id==second.recipe.Id).Source==clone.Id,"Groupe et clone");
                    text.Content="ODL 8";pane.Doc.NotifyModified();RedrawShapes();
                    await Wait(pane,()=>pane.Doc.Links007B.Single(x=>x.Id==second.recipe.Id).SourceHash!=second.recipe.SourceHash,"Texte du groupe vers clone projeté");
                    Save("clone",new{opened.SchemaVersion,clone.Id,clone.SourceId,textId=text.Id,projection=second.recipe.Id});
                    await Shot("groupe-texte-clone");
                }
                code=0;Note("Fin OK");return;
            }
if(Environment.GetEnvironmentVariable("ODL_DEMO") is string demoKey){
                bool z=demoKey=="zhonghua";
                string? movedDemo=Environment.GetEnvironmentVariable("ODL_DEMO_OPEN");
                if(movedDemo==null)await CreateStudio007(demoKey);
                else await OpenOdlProjectAsync(movedDemo);
                var p=_studio007!;await Synced(p,0);
                var doc=p.Doc;var layer=doc.ActiveLayer;
                if(movedDemo==null){
                    var page=doc.PageBounds;
                    var pixels=LiveryTextures.ReadPng(File.ReadAllBytes(Path.Combine(Studio007Start.Engine,demoKey+"-design.png")));
                    layer.AddShape(new ImageShape(pixels,new Core.Point(page.CenterX,page.CenterY),name:z?"Vermillon • Or":"Corail • Marine"));
                    var sources=new Layer("Sources et masques UV"){IsVisible=false};doc.AddLayer(sources);
                    string accent=z?"#FFC21E":"#FC3E21";
                    var logo=Path.Combine(proof,"Vecta.svg");
                    File.WriteAllText(logo,"""<svg xmlns="http://www.w3.org/2000/svg" width="18mm" height="10mm" viewBox="0 0 18 10"><path fill="#091730" d="M0 0H5L9 6L13 0H18L11 10H7Z"/><path fill="#FA4826" d="M6 0H12L9 4Z M0 9C5 6 13 12 18 8L18 9C13 13 5 7 0 10Z"/></svg>""");
                    var svg=new SvgImporter(new GeometryService()).Import(logo);
                    var emblem=new GroupShape(svg.Layers.SelectMany(l=>l.Shapes).Select(s=>s.Clone()),name:"V • SVG");
                    var bounds=emblem.GetWorldBounds();emblem.Translate(20-bounds.CenterX,22-bounds.CenterY);
                    T Ink<T>(T s,string color) where T:IShape{
                        s.VisualStyle.Stroke.IsEnabled=false;s.VisualStyle.FillEnabled=true;s.VisualStyle.FillColor=VectorColor.Parse(color);return s;
                    }
                    var plate=Ink(new RectangleShape(new Core.Point(38,28),61,32),"#FFF6DB");
                    plate.VisualStyle.FillGradient=new GradientFill(FillKind.LinearGradient,new(7,28),new(69,28),new(7,44),[new ColorStop(0,VectorColor.Parse("#FFF6DB")),new ColorStop(1,VectorColor.Parse(z?"#FFD34E":"#FF957E"))]);
                    var number=Ink(new TextShape(new(49,28),z?"27":"84","Arial",53,true,true),"#091730");
                    var title=Ink(new TextShape(new(20,34),"VECTA","Arial",10,true),"#091730");
                    var group=new GroupShape([plate,emblem,number,title],name:z?"VECTA 27":"VECTA 84");
                    var clone=new LinkedCloneShape(group.Id,id=>id==group.Id?group:null,new CloneTransform(0,0){GuidePlacement=new GuideClonePlacement(GuideOrientation.Vertical,78,SymmetryContentOrientation.Preserve)});
                    sources.AddShape(group);sources.AddShape(clone);
                    doc.NotifyModified();RedrawShapes();
                    File.WriteAllBytes(Path.Combine(proof,"source.png"),SourcePng(doc,group));
                    foreach(int sign in new[]{1,-1}){
                        var prior=p.Hits;p.Camera.SelectedIndex=z?(sign==1?1:2):3;
                        await Task.Delay(350);
                        var point=z?new[]{.73354*sign,.315,.585}:new[]{.35115*sign,-.16253,.42042};
                        p.Host.Post(new{op="witness",point});
                        await Wait(p,()=>p.Hits>prior,"visée "+sign);
                        var hit=p.Hit!;
                        var mask=Ink(new RectangleShape(new Core.Point(page.Width*hit.Uv[0],page.Height*hit.Uv[1]),page.Width*.42,page.Height*.42,name:"Zone UV "+sign),"#FFFFFF");
                        sources.AddShape(mask);
                        var result=await Project007(p,sign==1?group:clone,hit,z?.74:.39,z?0:sign*90,false,limits:new([mask.Id],[],[hit.Uv]));
                        Save("placement"+sign,new{result.recipe,cpu=result.result.GetProperty("cpu"),gpu=result.result.GetProperty("gpu"),delta=result.result.GetProperty("different")});
                        Check(result.result.GetProperty("cpu").GetProperty("pixels").GetInt32()>0,"cache vide");
                    }
                }
                var paint=StudioPixels(doc,p.Car,true);
                await Wait(p,()=>p.Hash==StudioProfile.Hash(paint)&&p.Received==p.Sent,"texture finale");
                p.Host.Post(new{op="handles",r=(object?)null});
                p.Camera.SelectedIndex=z?1:3;
                var dds=await p.Export();var bytes=dds.GetProperty("data").GetBytesFromBase64();
                File.WriteAllBytes(Path.Combine(proof,p.Car.FileName),bytes);
                File.WriteAllBytes(Path.Combine(proof,"composite.png"),LiveryTextures.EncodePng(p.Car.Size,p.Car.Size,paint));
                using(var f=File.Create(Path.Combine(proof,demoKey+".odl")))OdlArchive.Write(f,OdlGraphMapper.Capture(doc));
                Check(doc.Links007B.Length==2 && doc.Links007B.All(r=>r.Limits?.Include.Length==1),"masques");
                Save("final",new{p.Hash,p.Last,links=doc.Links007B,dds=StudioProfile.Hash(bytes)});
                await Shot("partage");
                p.Camera.SelectedIndex=0;
                p.Showroom(true);await Task.Delay(500);await Shot("studio");p.Showroom(false);
                if(Environment.GetEnvironmentVariable("ODL_GESTE")=="1"){
                    var link=doc.Links007B[0];
                    p.Camera.SelectedIndex=z?1:3;p.Handles(link);await Task.Delay(950);
                    p.Host.Post(new{op="locate",index=1});
                    await Wait(p,()=>p.Location.ValueKind==JsonValueKind.Object,"poignée de la livrée");
                    var id=p.Received;
                    await DragProof(p,31,16);await Task.Delay(320);
                    if(p.PointerStats.ValueKind!=JsonValueKind.Object){
                        Note("Recentrage");p.View(z?"flanc":"dessus");await Task.Delay(700);p.Location=default;
                        p.Host.Post(new{op="locate",index=1});
                        await Wait(p,()=>p.Location.ValueKind==JsonValueKind.Object,"reprise");
                        await DragProof(p,31,16);
                    }
                    await Synced(p,id);
                    Save("souris",new{p.PointerStats,p.Last,initial=link.Width,after=doc.Links007B[0].Width});
                    await Shot("poignee");
                    id=p.Received;doc.History.Undo();await Synced(p,id);
                    Check(p.Hash==StudioProfile.Hash(paint),"Annulation à la souris");
                    p.Host.Post(new{op="handles",r=(object?)null});
                }
                var before=doc.Links007B;
                await p.DuplicateLink(before[1]);Check(doc.Links007B.Length==3,"copie");
                doc.History.Undo();
                foreach(string action in new[]{"projection","detach","source"}){
                    _selectionService.Select(doc.Layers.SelectMany(l=>l.Shapes).Single(x=>x.Id==before[1].Cache));
                    p.RemoveLink(action);
                    using var stream=new MemoryStream();OdlArchive.Write(stream,OdlGraphMapper.Capture(doc));stream.Position=0;
                    Check(OdlArchive.Read(stream).Document.Links007B.Length==1,action);
                    doc.History.Undo();doc.History.Redo();doc.History.Undo();
                    Check(doc.Links007B.Length==2,"annuler "+action);Note(action+" OK");
                }
                var firstLink=before[0];var m=firstLink.Limits!;
                byte[] Coverage()=>((ImageShape)doc.Layers.SelectMany(l=>l.Shapes).Single(x=>x.Id==firstLink.Cache)).Pixels.CopyRgba();
                var inside=Coverage();
                var cut=await Project007(p,doc.Layers.SelectMany(l=>l.Shapes).Single(x=>x.Id==firstLink.Source),firstLink.Hit,firstLink.Width,firstLink.Angle,false,
                    (ImageShape)doc.Layers.SelectMany(l=>l.Shapes).Single(x=>x.Id==firstLink.Cache),limits:m with{Include=[],Exclude=m.Include});
                var afterCut=cut.result.GetProperty("cpu").GetProperty("pixels").GetInt32();
                var outside=Coverage();int overlaps=0,removed=0;
                for(int offset=3;offset<inside.Length;offset+=4){
                    if(inside[offset]>127 && outside[offset]>127)overlaps++;
                    if(inside[offset]>127 && outside[offset]==0)removed++;
                }
                Note($"Exclusion {afterCut}, recouvrement {overlaps}, supprimés {removed}");
                Check(overlaps==0 && removed>0 && doc.Links007B[1].CacheHash==before[1].CacheHash,"exclusion indépendante");
                doc.History.Undo();
                Check(doc.Links007B[0].CacheHash==firstLink.CacheHash,"retour du masque");
                _selectionService.DeselectAll();_selectionService.Select(doc.Layers.SelectMany(l=>l.Shapes).Single(x=>x.Id==firstLink.Cache));
                p.RemoveLink("source");
                using(var stream=new MemoryStream()){
                    OdlArchive.Write(stream,OdlGraphMapper.Capture(doc));stream.Position=0;
                    Check(OdlArchive.Read(stream).Document.Links007B.Length==0,"suppression avec clones");
                }
                doc.History.Undo();Check(doc.Links007B.Length==2,"annuler la cascade");
                Save("masks",new{afterCut,overlaps,removed,independent=true,undo=true,cascade=true});
                code=0;Note("Fin OK");return;
            }
            if(Environment.GetEnvironmentVariable("ODL_MIRE")=="1"){
                await CreateStudio007("zhonghua");
                var p=_studio007!;await Synced(p,0);
                p.Camera.SelectedIndex=1;
                p.Host.Post(new{op="witness",point=new double[]{.73354,-.00119,.69008}});
                await Wait(p,()=>p.Hit!=null,"porte");
                string[] inks=["#FFFFFF","#000000","#FF0000","#00FF00","#0000FF","#00CDA6","#FFFF00"];
                var shapes=inks.Select((c,i)=>{
                    var a=new RectangleShape(new Core.Point(65+9*i,115),9,15,name:c);
                    a.VisualStyle.Stroke.IsEnabled=false;a.VisualStyle.FillEnabled=true;a.VisualStyle.FillColor=VectorColor.Parse(c);return a;
                }).ToArray();
                var group=new GroupShape(shapes,name:"Mire sRGB");
                p.Doc.ActiveLayer.AddShape(group);p.Doc.NotifyModified();RedrawShapes();
                var result=await Project007(p,group,p.Hit!,1.68,0,false);
                var paint=StudioPixels(p.Doc,p.Car,true);
                await Wait(p,()=>p.Hash==StudioProfile.Hash(paint)&&p.Received==p.Sent,"texture mire");
                var q=p.Last;
                File.WriteAllBytes(Path.Combine(proof,"composite.png"),LiveryTextures.EncodePng(1024,1024,paint));
                File.WriteAllBytes(Path.Combine(proof,"source.png"),SourcePng(p.Doc,group));
                var dds=await p.Export();File.WriteAllBytes(Path.Combine(proof,"BODY_D.dds"),dds.GetProperty("data").GetBytesFromBase64());
                using(var f=File.Create(Path.Combine(proof,"Mire.odl")))OdlArchive.Write(f,OdlGraphMapper.Capture(p.Doc));
                p.Host.Post(new{op="handles",r=(object?)null});
                await Shot("corrige");
                foreach(var mode in new[]{"historique","sansTeinte","neutre"}){
                    p.Host.Post(new{op="diagnostic",mode});await Shot(mode);
                }
                Save("mire",new{inks,q,p.Hash,result.recipe});code=0;Note("Fin OK");return;
            }
            if(Environment.GetEnvironmentVariable("ODL_STUDIES")=="1"){
                foreach(string k in new[]{"zhonghua","formula"}){
                    if(_workshopEditorOpened){_viewModel!.Document.History.MarkSavePoint();_workshopEditorOpened=false;ShowWorkshopHome();}
                    await CreateStudio007(k);
                    var p=_studio007!;await Synced(p,0);
                    p.Host.Post(new{op="studies"});
                    await Wait(p,()=>File.Exists(Path.Combine(proof,k+"3.png")),"études "+k);
                }
                code=0;Note("Fin OK");return;
            }
            await Shot("accueil");
            BeginWorkshopCreation(false,LiveryGames.Profiles.First(g=>g.Id=="ac"));
            foreach(string model in new[]{"Zhonghua","Formula K"}){
                _workshopDraft!.VehicleSearch=model;_workshopDraft.SearchAllCategories=true;
                RenderWorkshopCreation();await Shot("catalogue-"+model);
            }
            _workshopDraft=null;ShowWorkshopHome();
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
                var shape=new RectangleShape(center,page.Width*.067,page.Height*.033,name:"Repère 007C");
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
                pane.Host.Post(new{op="depositWitness",point});
                await Wait(pane,()=>pane.Deposited.HasValue,"dépôt depuis la sélection ODL");
                var result=pane.Deposited!.Value;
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
                var gestures=new List<object>();
                foreach(int index in new[]{1,2,0}){
                    prior=pane.Received;
                    pane.View(pose);await Task.Delay(450);
                    pane.PointerStats=default;pane.Location=default;
                    pane.Host.Post(new{op="locate",index});
                    await Wait(pane,()=>pane.Location.ValueKind==JsonValueKind.Object,"poignée Windows "+index);
                    try{await DragProof(pane,index==0?10:34,index==1?21:0);Note("Souris Windows "+index);}
                    catch(InvalidOperationException ex){
                        Note("Substitution synthétique "+ex.Message);
                        pane.Host.Post(new{op="exercise",index,dx=index==0?10:34,dy=index==1?21:0});
                    }
                    if(pane.PointerStats.ValueKind!=JsonValueKind.Object){
                        await Task.Delay(260);
                        if(pane.PointerStats.ValueKind!=JsonValueKind.Object){
                            Note("Cible manquée, reprise "+index);
                            pane.View(pose);await Task.Delay(500);pane.Location=default;
                            pane.Host.Post(new{op="locate",index});
                            await Wait(pane,()=>pane.Location.ValueKind==JsonValueKind.Object,"recentrage");
                            await DragProof(pane,index==0?16:34,index==1?21:0);
                            await Task.Delay(200);
                            if(pane.PointerStats.ValueKind!=JsonValueKind.Object){
                                Note("Repli "+index);
                                pane.View(pose);await Task.Delay(450);
                                pane.Host.Post(new{op="exercise",index,dx=index==0?10:34,dy=index==1?21:0});
                            }
                        }
                    }
                    var exact=Stopwatch.StartNew();
                    await Synced(pane,prior);
                    var current=doc.Links007B.Single();
                    Check(current.Id==result.recipe.Id && current.Cache==result.recipe.Cache && pane.Hash!=projected,"Poignée "+index);
                    gestures.Add(new{index,pane.PointerStats,residualMs=exact.Elapsed.TotalMilliseconds,current.Width,current.Angle,current.Hit.Point,pane.Hash});
                    prior=pane.Received;doc.History.Undo();
                    await Synced(pane,prior);Check(pane.Hash==projected,"Annulation de la poignée");
                }
                var dds=await pane.Export();
                File.WriteAllBytes(Path.Combine(proof,key+".dds"),dds.GetProperty("data").GetBytesFromBase64());
                var reference=await pane.Worker.Request(new{op="reference",key});
                var saved=Path.Combine(proof,key+".odl");
                using(var output=File.Create(saved))OdlArchive.Write(output,OdlGraphMapper.Capture(doc));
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
                Check(cache.Shapes.Single().Id==result.recipe.Cache && StudioProfile.Hash(StudioPixels(doc,car))==projected,"Reconstruction");
                await Shot(key+"-reouvert");
                var oldCache=cache.Shapes.Single().Id;
                var fill=source.VisualStyle.FillColor;
                void Color(VectorColor color){source.VisualStyle.FillColor=color;doc.NotifyModified();RedrawShapes();}
                doc.History.Push(new UndoableAction("Couleur témoin",()=>Color(fill),()=>Color(VectorColor.Parse("#FFBD42"))));
                await Synced(reopened,reopened.Received);
                var regenerated=reopened.Hash;
                Check(oldCache==cache.Shapes.Single().Id && regenerated!=projected,"Source modifiée ignorée");
                doc.History.Undo();
                await Synced(reopened,reopened.Received);
                Check(reopened.Hash==projected,"Annulation de la couleur");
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
                Save(key,new{gestures,scene,original,pose,camera,first,back,distance,paint,projection,checks,export,reference,bench,
                    regenerated,undoSource=true,protectedHitRejected=true,previewToggle=true,
                    schema=loaded.SchemaVersion,undo=true,redo=true,source=source.GetType().Name,rebuild=true});
            }
            ((Document)_viewModel!.Document).History.MarkSavePoint();
            var mainHandle=this.TryGetPlatformHandle()!.Handle;
            await OpenOdlProjectAsync(Environment.GetEnvironmentVariable("ODL_007_306")!);
            var peugeot=_workshops.Active!;
            Check(peugeot._studio007==null && peugeot._viewModel?.Document is Document {Livery.Game:"acr",Livery.Vehicle:"Peugeot306IIMaxi"},"Isolation Peugeot");
            await Shot("peugeot-306");
            Save("peugeot2D",true);
            await peugeot.CloseCurrentDocumentAsync();await Task.Delay(500);
            Check(_workshops.Active==this&&IsVisible&&this.TryGetPlatformHandle()!.Handle==mainHandle,"Retour à l’onglet initial");
            Save("onglet",new{sameWindow=true,RenderScaling});
            WindowState=WindowState.Normal;await Task.Delay(450);
            foreach(var size in new[]{(1920,1080),(2560,1440),(3440,1440)}){
                Position=new PixelPoint(0,0); Width=size.Item1/RenderScaling;Height=size.Item2/RenderScaling;
                await Task.Delay(600);
                Save("fenetre"+size.Item1,new{Bounds.Width,Bounds.Height,RenderScaling});
                await Shot("fenetre"+size.Item1);
            }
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
