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
using Avalonia.VisualTree;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Viewport;

namespace OpenDarkLivery.Candidate;
public partial class MainWindow
{
    private Func<Window,Task>? ExportShot;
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
        Task Shot(string name)=>CaptureWindow(name,_workshops.Active!.DesktopFrame);
        async Task CaptureWindow(string name,Window win){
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
            DesktopFrame.WindowState=WindowState.Maximized;
            await Task.Delay(600);
            if(Environment.GetEnvironmentVariable("ODL_BIND_PROBE") is string bindingKey){
                await StudioRegistry.EnsureIndex();
                var entry=StudioRegistry.Find(bindingKey)!;
                if(entry.Game=="ac")await AcGarage.PrepareAsync();
                var option=VehicleChoice.Options(entry.Game).Single(o=>o.Entry?.Key==bindingKey);
                var mesh=Path.Combine(Studio007Start.Pack,entry.Asset(StudioRegistry.ReadProfile(entry).GetProperty("mesh").GetString()!));
                var model=await Task.Run(()=>PersonalModel.Import(mesh));
                var binding=option.Apply(new(entry.Game,"",model.Key,"","","","",proof,entry.Game));
                model=(model with {Card=new(entry.Manufacturer,entry.Label,"","","","",[binding])}).Associate(entry.Game,entry.NativeId,null);
                var read=PersonalModel.Read(model.Key).Links.Single();
                Check(binding==read,"Configuration non persistée");
                var current=await Task.Run(read.Workspace);
                Note("Profil relu "+entry.Key);
                await CreateStudio007(current.Key);
                var pane=_studio007!;
                await Synced(pane,0);
                var map=pane.Car.Islands!;
                var ids=map.Query(.1,.1,.9,.9);
                Check(ids.Length>0,"Rectangle UV vide");
                pane.SetIslands(pane.Settings with{Selection=ids});
                var layer=pane.Doc.ActiveLayer;
                var area=pane.Doc.PageBounds;
                var mark=new RectangleShape(new Core.Point(area.Width*.5,area.Height*.5),area.Width*.8,area.Height*.2);
                mark.VisualStyle.FillEnabled=true;mark.VisualStyle.FillColor=VectorColor.Parse("#23DDB7");
                pane.Doc.History.Push(new LiveryEdit("Décorer",()=>layer.AddShape(mark),()=>layer.RemoveShape(mark)));
                pane.Doc.History.Undo();
                Check(!layer.Shapes.Contains(mark),"Undo");
                pane.Doc.History.Redo();
                Check(layer.Shapes.Contains(mark),"Redo");
                Note("Rectangle "+ids.Length+" et Undo/Redo OK");
                var second=map.Atlas.Slots.First(s=>s.Uv&&!s.Protected&&s.Index!=map.Atlas.Index);
                var surface=await Task.Run(()=>model.Space(second.Index));
                var page=NewWorkshopTab(skipHome:true);
                await page.CreateStudio007(surface.Key,pane);
                var sibling=page._studio007!;
                await Synced(sibling,0);
                Check(sibling.Settings.Session==pane.Settings.Session,"Ateliers séparés");
                var decal=new RectangleShape(new Core.Point(2,2),2,2);
                sibling.Doc.ActiveLayer.AddShape(decal);
                SelectTab(this);
                CaptureMaterials(pane);
                using var buffer=new MemoryStream();
                OdlArchive.Write(buffer,OdlGraphMapper.Capture(pane.Doc));
                buffer.Position=0;
                var restored=OdlArchive.Read(buffer).Document;
                pane.Car.Validate(restored);
                var state=restored.Livery!.Model!.Islands!;
                Check(state.Selection!.SequenceEqual(ids),"Sélection perdue");
                using var packed=new MemoryStream(state.Materials![second.Index]);
                var doc2=OdlArchive.Read(packed).Document;
                sibling.Car.Validate(doc2);
                Check(doc2.ActiveLayer.Shapes.Any(s=>s.Id==decal.Id),"Décor secondaire perdu");
                Note("Deux ateliers relus");
                sibling.Doc.History.MarkSavePoint();
                var pixels=StudioPixels(restored,pane.Car,true);
                var output=await VehicleChoice.Export(read,current,pixels);
                Note("Export "+Path.GetFileName(output)+" "+new FileInfo(output).Length);
                code=0;return;
            }
            if(Environment.GetEnvironmentVariable("ODL_VEHICLE_BATCH") is string batch){
                var preview=new Border{Width=360,Height=204};
                var window=new Window{Content=preview,Width=400,Height=250,WindowStartupLocation=WindowStartupLocation.CenterOwner};
                window.Show(this);
                var count=0;
                try{
                    foreach(var samplePath in batch.Split('|')){
                        var car=await Task.Run(()=>PersonalModel.Import(samplePath));
                        await GenerateVehicleThumbnail(car,preview,default);
                        Check(File.Exists(car.Data("thumbnail.png")),"Vignette");
                        var stored=PersonalModel.Read(car.Key);
                        Check(stored.Hash==car.Hash && stored.Atlas!=null,"Ressources");
                        if(count==0){
                            var secondary=stored.Atlas!.Slots.FirstOrDefault(x=>x.Uv&&x.Index!=stored.Atlas.Index);
                            if(secondary!=null){
                                var other=await Task.Run(()=>stored.Space(secondary.Index));
                                Check(other.Mesh==stored.Mesh&&other.Key!=stored.Key&&other.Atlas?.Index==secondary.Index,"Surface indépendante");
                            }
                        }
                        Note("Import, fiche et vignette "+(++count));
                    }
                }finally{window.Close();}
                Check(PersonalModel.List().Length==count,"Lot");
                code=0;Note("Lot OK");return;
            }
            if(Environment.GetEnvironmentVariable("ODL_VEHICLE_PROBE") is string vehicleSample){
                var original=PersonalModel.Digest(vehicleSample);
                var own=await Task.Run(()=>PersonalModel.Import(vehicleSample));
                Check(own.Atlas is {Ready:true},"Gabarit absent");
                var games=LiveryGames.Profiles.Take(2).Select(g=>new ModelTarget(g.Id,"",own.Key,"","","","PNG","",g.Id)).ToArray();
                var linked=own with {Card=new("Test",own.Name,"","","","",games)};
                linked.Save();
                Check(PersonalModel.Read(own.Key).Links.Length==2,"Associations");
                Check(games.All(g=>linked.InGame(g.Game)),"Bibliothèques");
                var specific=games[0] with {Template=own.Data("uv.png"),Materials=own.Atlas!.Current.Name};
                var scoped=await Task.Run(specific.Workspace);
                Check(scoped.Key!=own.Key&&scoped.Guide!=null&&scoped.Mesh==own.Mesh,"Variante isolée");
                Check(games[1].Workspace().Key==own.Key,"Ressource commune");
                (linked with {Card=linked.Card! with {Targets=[]}}).Save();
                Check(PersonalModel.Read(own.Key).Links.Length==0,"Retour libre");
                linked.Save();
                await CreateStudio007(own.Key);
                var live=_studio007??throw new InvalidDataException("Atelier absent");
                await Synced(live,0);
                Check(live.Doc.Layers.Any(l=>l.Id==live.Doc.Livery!.GuideLayer&&l.IsVisible),"Guide masqué");
                live.View("avant");await Task.Delay(750);await Shot("atelier");
                if(live.Car.Islands is {} map){
                    var largest=map.Faces.Values.SelectMany(x=>x).GroupBy(x=>x).OrderByDescending(x=>x.Count()).First().Key;
                    if(Environment.GetEnvironmentVariable("ODL_CLIP")=="1"){
                        live.Host.Post(new{op="pickProof"});
                        await Wait(live,()=>live.Settings.Selection?.Length==1&&live.Marked>0,"Sélection croisée");
                        largest=live.Settings.Selection![0];
                        File.AppendAllText(Path.Combine(Studio007Start.Proof!,"croisement.txt"),"UV "+largest+" / triangles 3D "+live.Marked);
                    }
                    live.SetIslands(live.Settings with {Selection=[largest],Clip=Environment.GetEnvironmentVariable("ODL_CLIP")=="1"});
                    await Task.Delay(750);await Shot("contours");
                    Check(map.Mask(live.Settings with{Clip=true})!.Any(x=>x!=0),"Masque vide");
                }
                var before=live.Hash;var prior=live.Received;
                var area=live.Doc.PageBounds;
                var box=new RectangleShape(new Core.Point(area.Width*.50,area.Height*.50),area.Width*.94,area.Height*.20);
                box.VisualStyle.FillEnabled=true;box.VisualStyle.FillColor=VectorColor.Parse("#E82340");
                live.Doc.ActiveLayer.AddShape(box);live.Doc.History.InvalidateSavePoint();live.Doc.NotifyModified();RedrawShapes();
                await Synced(live,prior);Check(live.Hash!=before,"Décoration absente");await Shot("decoration");
                var pixels=StudioPixels(live.Doc,live.Car,true);
                WritePersonalTexture(own,Path.Combine(proof,"surface.png"),"png",pixels,live.Car.Size);
                WritePersonalTexture(own,Path.Combine(proof,"surface.glb"),"glb",pixels,live.Car.Size);
                WritePersonalTexture(own,Path.Combine(proof,"surface.dds"),"dds",pixels,live.Car.Size);
                if(Environment.GetEnvironmentVariable("ODL_MULTI")=="1"){
                    var otherSlot=own.Atlas!.Slots.First(x=>x.Index!=own.Atlas.Index&&x.Uv&&!x.Protected);
                    var other=await Task.Run(()=>own.Space(otherSlot.Index));
                    var secondary=await Task.Run(()=>new StudioProfile(other.Key));
                    var secondDoc=secondary.Create();
                    var bounds=secondDoc.PageBounds;
                    var stripe=new RectangleShape(new Core.Point(bounds.Width*.5,bounds.Height*.5),bounds.Width*.3,bounds.Height*.85);
                    stripe.VisualStyle.FillEnabled=true;stripe.VisualStyle.FillColor=VectorColor.Parse("#23DDB7");
                    secondDoc.ActiveLayer.AddShape(stripe);
                    using var packed=new MemoryStream();
                    OdlArchive.Write(packed,OdlGraphMapper.Capture(secondDoc));
                    live.SetIslands(live.Settings with {Materials=new(){[otherSlot.Index]=packed.ToArray()}});
                    var all=CollectMaterials(live,[own.Atlas.Index,otherSlot.Index]);
                    WriteVehicleGlb(own,Path.Combine(proof,"multi.glb"),all);
                    Note("GLB combiné "+otherSlot.Index);
                }
                using var archive=new MemoryStream();
                OdlArchive.Write(archive,OdlGraphMapper.Capture(live.Doc));archive.Position=0;
                var restored=OdlArchive.Read(archive).Document;
                var profile=await Task.Run(()=>new StudioProfile(own.Key));profile.Validate(restored);
                if(Environment.GetEnvironmentVariable("ODL_MULTI")=="1"){
                    var saved=restored.Livery!.Model!.Islands!.Materials!;
                    Check(saved.Count==1,"Archive multimatériau");
                    using var material=new MemoryStream(saved.Values.Single());
                    Check(OdlArchive.Read(material).Document.ActiveLayer.Shapes.Any(),"Décor secondaire absent");
                    var done=new TaskCompletionSource();
                    ExportShot=async dialog=>{
                        try{
                            var page=(StackPanel)((ScrollViewer)dialog.Content!).Content!;
                            var boxes=page.GetVisualDescendants().OfType<CheckBox>().ToArray();
                            Check(boxes.Length>=2&&boxes.TakeLast(2).All(x=>!x.IsEnabled),"Profil incomplet autorisé");
                            await CaptureWindow("export",dialog);done.SetResult();
                        }
                        catch(Exception ex){done.SetException(ex);}
                    };
                    ExportVehicle(live);
                    await done.Task.WaitAsync(TimeSpan.FromSeconds(15));
                    ExportShot=null;
                }
                Check(PersonalModel.Digest(vehicleSample)==original && PersonalModel.Digest(own.Mesh)==own.Hash,"Original");
                Save("vehicle",new {own.Key,profile.Material,profile.Size,slots=own.Atlas!.Slots.Length,live.Received,live.Hash});
                code=0;Note("Import et export OK");return;
            }
            if(Environment.GetEnvironmentVariable("ODL_DDS_PROBE") is string ddsMode)
            {
                if(ddsMode.StartsWith("mot-",StringComparison.Ordinal))await MotifProof(ddsMode,Shot,Note,Save);
                else if(ddsMode.StartsWith("ink-",StringComparison.Ordinal))await InkProof(ddsMode,Shot,Note,Save);
                else if(ddsMode.StartsWith("pal-",StringComparison.Ordinal))await PaletteProof(ddsMode,Shot,Note,Save);
                else if(ddsMode.StartsWith("fin-",StringComparison.Ordinal))await FinishProof(ddsMode,Shot,Note,Save);
                else await DdsProof(ddsMode,Shot,Note,Save);
                code=0;Note("Recette DDS OK");return;
            }
            if(Environment.GetEnvironmentVariable("ODL_LAUNCH_PROBE")=="1")
            {
                for(int i=0;i<200 && _workshops.Pages.Count(p=>p.TabPath!=null)<2;i++)await Task.Delay(100);
                var active=_workshops.Active!;
                Check(_workshops.Pages.Count(p=>p.TabPath!=null)==2 && active!=this,"Deux fichiers attendus");
                var handle=active.TryGetPlatformHandle()!.Handle;
                var root=DesktopFrame.TryGetPlatformHandle()!.Handle;
                Note($"Cadre {root} "+string.Join(",",_workshops.Pages.Select(p=>$"{p.TryGetPlatformHandle()!.Handle}/{GetAncestor(p.TryGetPlatformHandle()!.Handle,2)}")));
                Check(handle!=root && _workshops.Pages.All(p=>GetAncestor(p.TryGetPlatformHandle()!.Handle,2)==root),"Fenêtre commune");
                var existing=active._viewModel!.Document;
                foreach(var choice in new[]{"DontSave","Save"})
                {
                    var scratch=active.NewWorkshopTab(skipHome:true);
                    await scratch.NewProjectAsync();
                    var model=(Document)scratch._viewModel!.Document;
                    model.ActiveLayer.AddShape(new ImageShape(ImagePixels.FromRgba(1,1,[1,2,3,255]),new Core.Point(2,2)));
                    model.History.InvalidateSavePoint();
                    model.NotifyModified();
                    var folder=Directory.CreateDirectory(Path.Combine(proof,"onglets"));
                    string path=Path.Combine(folder.FullName,Guid.NewGuid().ToString("N")+".odl");
                    scratch.OdlPathPickerForTests=(_,_)=>Task.FromResult<string?>(path);
                    scratch.OdlMessageForTests=(_,message)=>throw new InvalidDataException(message);
                    async Task Answer(string answer)
                    {
                        var closing=scratch.CloseCurrentDocumentAsync();
                        await Task.Delay(150);
                        var dialog=scratch.OwnedWindows.Single(w=>w.Name=="SaveChangesDialog");
                        var button=dialog.GetVisualDescendants().OfType<Button>().Single(b=>b.Name=="SaveChanges"+answer);
                        Check(button.IsEnabled,answer);
                        button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                        await closing;
                    }
                    await Answer("Cancel");
                    Check(scratch.IsVisible && model.IsModified && !File.Exists(path),"Annulation");
                    await Answer(choice);
                    Check((choice=="Save")==File.Exists(path),"Enregistrement de l’onglet");
                    Check(_workshops.Active==active && active.IsVisible && active.TryGetPlatformHandle()!.Handle==handle &&
                        active._viewModel.Document==existing,"Retour au même éditeur");
                    Note("Onglet modifié OK "+choice);
                }
                await CloseCurrentDocumentAsync();
                Check(_workshops.Active==active && active.IsVisible && active.TryGetPlatformHandle()!.Handle==handle,"Fermeture inactive");
                await active.CloseCurrentDocumentAsync();
                Check(active.IsHomePage && active.TryGetPlatformHandle()!.Handle==handle && GetAncestor(handle,2)==root,"Retour accueil");
                Save("lanceur",new {opened=2,inactiveClosed=true,home=true,cancel=true,discard=true,save=true});
                code=0;Note("Lanceur OK");return;
            }
            if(Environment.GetEnvironmentVariable("ODL_LOAD_PROBE") is string keyToLoad)
            {
                if(keyToLoad=="uv-test")
                {
                    var source=Path.Combine(Studio007Start.Engine,"formula-guide.png");
                    var dir=Directory.CreateDirectory(Path.Combine(proof,"uv-test")).FullName;
                    var copy=Path.Combine(dir,"guide.png");
                    File.Copy(source,copy,true);
                    await LoadUvLibrary([dir,source]);
                    var library=UvLibrary.Scan([],[]);
                    var item=library.Items.Single(i=>i.Path==copy);
                    Check(item.Width==2048 && library.Items.Count(i=>i.Hash==item.Hash)>=2,"Doublons UV");
                    UvLibrary.Star(item.Hash,true);
                    Check(UvLibrary.Scan([],[]).Favorites.Contains(item.Hash),"Favori UV");
                    await Shot("gabarits");
                    var horizontal=new WorkspaceGuide(GuideOrientation.Horizontal,400);
                    var vertical=new WorkspaceGuide(GuideOrientation.Vertical,400);
                    var logo=new ShapeBounds(70,70,90,90);
                    Check(OppositeCenter(horizontal,new(70,710,90,730),[logo])==(0d,0d),"Équidistance horizontale");
                    Check(OppositeCenter(vertical,new(708,70,728,90),[logo])==(2d,0d),"Écart vertical");
                    var ivory=ImagePixels.FromRgba(100,100,Enumerable.Repeat(new byte[]{248,237,219,255},10000).SelectMany(p=>p).ToArray());
                    var background=new ImageShape(ivory,new Core.Point(ivory.WidthMm/2,ivory.HeightMm/2));
                    var sample=new Document{PageBounds=new ShapeBounds(0,0,ivory.WidthMm,ivory.HeightMm)};
                    sample.ActiveLayer.AddShape(background);
                    sample.Guides.Add(horizontal);
                    var before=background.GetWorldBounds();
                    PlaceWorkshopDesign(sample,background.Pixels,true,null);
                    Check(before==background.GetWorldBounds() && sample.Guides.Count==1 && background.IsVisible &&
                        background.Pixels.ContentKey==ivory.ContentKey,"Placement ivoire à dimensions identiques");
                    await NewProjectAsync();
                    var original=(Document)_viewModel!.Document;
                    original.ActiveLayer.AddShape(new ImageShape(ivory,new Core.Point(50,50)));
                    original.History.InvalidateSavePoint();
                    original.NotifyModified();
                    OnApplyDesignToVehicle(null,new Avalonia.Interactivity.RoutedEventArgs());
                    var association=_workshops.Active!;
                    Check(association!=this && original.IsModified && association._workshopDraft?.SourceDesign!=null,"Association indépendante");
                    var snapshot=OdlGraphMapper.Restore(association._workshopDraft!.SourceDesign!);
                    Check(snapshot.ActiveLayer.Shapes.Single() is ImageShape logoCopy && logoCopy.Pixels.ContentKey==ivory.ContentKey,"Copie ivoire");
                    await association.CloseCurrentDocumentAsync();
                    Check(_workshops.Active==this && original.IsModified,"Retour au design original");
                    code=0;Note("UV et symétrie OK");return;
                }
                if(keyToLoad=="no-uv")
                {
                    var positions=new float[]{-1,-1,0,1,-1,0,0,1,0};
                    var data=new byte[36];
                    Buffer.BlockCopy(positions,0,data,0,data.Length);
                    var path=Path.Combine(proof,"surface.gltf");
                    File.WriteAllBytes(path,JsonSerializer.SerializeToUtf8Bytes(new{
                        asset=new{version="2.0"},scene=0,scenes=new[]{new{nodes=new[]{0}}},nodes=new[]{new{mesh=0}},
                        meshes=new[]{new{primitives=new[]{new{attributes=new{POSITION=0}}}}},
                        buffers=new[]{new{uri="data:application/octet-stream;base64,"+Convert.ToBase64String(data),byteLength=36}},
                        bufferViews=new[]{new{buffer=0,byteLength=36}},
                        accessors=new[]{new{bufferView=0,componentType=5126,count=3,type="VEC3",min=new[]{-1,-1,0},max=new[]{1,1,0}}}
                    }));
                    var own=PersonalModel.Import(path);
                    Check(!own.HasUv && PersonalModel.Import(path).Key==own.Key,"Modèle sans UV");
                    await CreateStudio007(own.Key);
                    var live=_studio007??throw new InvalidDataException("Vue libre absente");
                    await Synced(live,0);
                    live.View("face");
                    await Wait(live,()=>live.Pose.ValueKind==JsonValueKind.Object,"Caméra sans UV");
                    code=0;Note("Exploration sans UV OK");return;
                }
                if(keyToLoad=="personal")
                {
                    var own=await Task.Run(()=>PersonalModel.Import(Path.Combine(Studio007Start.Pack,"formula.glb")));
                    Check(PersonalModel.List().Any(m=>m.Key==own.Key && m.HasUv),"Import GLB");
                    await CreateStudio007(own.Key);
                    var live=_studio007??throw new InvalidDataException("Aucun atelier libre");
                    await Synced(live,0);
                    Check(live.Doc.Livery!.Model!.UvConfirmed==false,"État expérimental");
                    var first=live.Hash;
                    var prior=live.Received;
                    var png=Path.Combine(Studio007Start.Engine,"formula-guide.png");
                    await ImportFilesAsync([png],true);
                    await Synced(live,prior);
                    Check(first!=live.Hash,"Décoration sans effet");
                    var identity=new LiveryIdentity(1,"Essai","Studio","Équipe","27","Exemple","1.0",null);
                    UpdateLiveryMetadata(live.Doc,live.Doc.Livery! with{Identity=identity},"Identité");
                    using var archive=new MemoryStream();
                    OdlArchive.Write(archive,OdlGraphMapper.Capture(live.Doc));
                    archive.Position=0;
                    var restored=OdlArchive.Read(archive).Document;
                    Check(restored.Livery?.Identity==identity,"Identité après lecture");
                    var files=new Dictionary<string,byte[]>();
                    AcTexture.Complete(files,identity.Name,identity);
                    var ui=JsonSerializer.Deserialize<JsonElement>(files["ui_skin.json"]);
                    Check(ui.GetProperty("team").GetString()==identity.Team && ui.GetProperty("number").GetString()=="27","Identité AC");
                    await Task.Run(()=>own.Associate("ac","formula_k",png));
                    var profile=await Task.Run(()=>new StudioProfile(own.Key));
                    profile.Validate(restored);
                    Check(profile.Personal?.Vehicle=="formula_k" && profile.Guide.ContentKey!=profile.Base.ContentKey,"Association");
                    await Shot("essai-libre");
                    Save("import",new{saved=true,linked=true,unverified=true,live.Last});
                    code=0;Note("Import personnel OK");return;
                }
                if(Environment.GetEnvironmentVariable("ODL_INDEX_PROBE")=="1")
                {
                    await StudioRegistry.EnsureIndex();
                    var acr=StudioCatalog(VehicleCatalog.For("acr"));
                    Save("index",new {count=StudioRegistry.Entries.Count(),standalone=StudioRegistry.Entries.Count(e=>e.Standalone),
                        acrLocal=acr.Classes.Where(c=>c.Id=="odl-studio-local").Sum(c=>c.Cars.Length)});
                }
                if(Environment.GetEnvironmentVariable("ODL_GAMES_PROBE")=="1")
                {
                    await StudioRegistry.EnsureIndex();
                    BeginWorkshopCreation(false);
                    await Task.Delay(550);
                    foreach(var id in new[]{"ac","acr","ac","acr"})
                    {
                        var toggle=this.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ToggleButton>()
                            .Single(b=>b.Name=="WorkshopGame_"+id);
                        toggle.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                        for(int i=0;i<300 && _simulatorTiming!=null;i++)await Task.Delay(50);
                        await Task.Delay(1200);
                        Check(_workshopDraft?.Game?.Id==id,"Changement "+id);
                        if(id=="ac")
                        {
                            var gallery=this.GetVisualDescendants().OfType<VehicleRows>().Single();
                            Check(gallery.ItemCount>0 && gallery.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ToggleButton>().Any(),"Galerie vide");
                            var field=this.GetVisualDescendants().OfType<TextBox>().First(t=>t.PlaceholderText?.StartsWith("Rechercher un modèle")==true);
                            field.Text="Audi quattro";
                            await Task.Delay(500);
                            Check(gallery.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ToggleButton>().Any(b=>b.Name=="Studio007"+keyToLoad),"Filtre Audi");
                        }
                    }
                    code=0;Note("Simulateurs OK");return;
                }
                if(Environment.GetEnvironmentVariable("ODL_BROWSER_PROBE")=="1")
                {
                    ShowStudioLibrary();
                    for(int i=0;i<200 && !this.GetVisualDescendants().OfType<TextBox>().Any(c=>c.Name=="StudioModelSearch");i++)
                        await Task.Delay(50);
                    await Task.Delay(500);
                    var search=this.GetVisualDescendants().OfType<TextBox>().Single(c=>c.Name=="StudioModelSearch");
                    if(Environment.GetEnvironmentVariable("ODL_PERSONAL_BROWSER")=="1")
                    {
                        search.Text="formula";
                        await Task.Delay(600);
                        await Shot("bibliotheque-personnelle");
                        var choice=this.GetVisualDescendants().OfType<Button>().First(c=>c.Name?.StartsWith("Studio007perso-")==true);
                        choice.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                        for(int i=0;i<200 && _studio007==null;i++)await Task.Delay(50);
                        var imported=_studio007??throw new InvalidDataException("Modèle absent");
                        await Synced(imported,0);
                        Check(imported.Car.Personal!=null,"Réouverture personnelle");
                        code=0;Note("Bibliothèque personnelle OK");return;
                    }
                    search.Text="Audi quattro";
                    await Task.Delay(750);
                    await Shot("modeles");
                    var button=this.GetVisualDescendants().OfType<Button>().Single(c=>c.Name=="Studio007"+keyToLoad);
                    button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                    for(int i=0;i<200 && _studio007==null;i++)await Task.Delay(50);
                }
                else await CreateStudio007(keyToLoad);
                var pane=_studio007??throw new InvalidDataException("Atelier absent");
                await Synced(pane,0);
                pane.View("avant");
                await Wait(pane,()=>pane.Pose.ValueKind==JsonValueKind.Object,"caméra");
                if(Environment.GetEnvironmentVariable("ODL_LAYOUT_PROBE") is string layoutMode)
                {
                    if(layoutMode=="write")
                    {
                        var home=NewWorkshopTab();
                        home.SelectTab(this);
                        _toolbarDock!.Update("context",ToolbarDock.Right,true,true);
                        _freeWorkshopLayout!.WorkshopSplitManual=true;
                        _freeWorkshopLayout.WorkshopSideBySideShare=.47;
                        _freeWorkshopLayout.StudioInspectorStackWidth=428;
                        SelectTab(home);
                        home.SelectTab(this);
                        await Task.Delay(1300);
                    }
                    var context=DockShell.Layout.Toolbars.Single(t=>t.Id=="context");
                    Check(context is {Dock:ToolbarDock.Right,InsidePanels:true,Visible:true} &&
                        _freeWorkshopLayout is {WorkshopSplitManual:true,WorkshopSideBySideShare:.47,StudioInspectorStackWidth:428} &&
                        _contextFrame!.IsVertical,"Disposition "+layoutMode);
                    Note("Disposition OK "+layoutMode);
                    if(layoutMode=="read")ResetStartupLayout();
                }
                if(Environment.GetEnvironmentVariable("ODL_EDIT_PROBE")=="1")
                {
                    var path=Path.Combine(proof,"Témoin rotation 002.png");
                    var rgba=new byte[480*240*4];
                    for(int i=0;i<rgba.Length;i+=4)
                    {
                        rgba[i]=248;rgba[i+1]=237;rgba[i+2]=219;rgba[i+3]=255;
                    }
                    File.WriteAllBytes(path,LiveryTextures.EncodePng(480,240,rgba));
                    SetRasterTool(RasterTool.Bucket);
                    var initial=pane.Received;
                    await ImportFilesAsync([path],true);
                    var image=(ImageShape)_selectionService.GetSelectedShapes().Single();
                    Check(_rasterTool==RasterTool.None && pane.Doc.ActiveLayer.Shapes.Contains(image),"Sélection après import");
                    await Synced(pane,initial);
                    var original=image.Pixels.ContentKey;
                    if(Environment.GetEnvironmentVariable("ODL_ROTATE_PROBE")=="1")
                    foreach(var split in new[]{true,false,true})
                    {
                        pane.Shown=split;
                        ArrangeStudio007();
                        await Task.Delay(350);
                        FitWorkshopPage(pane.Doc);
                        await Task.Delay(350);
                        foreach(var operation in new[]{"Rotation","Taille","Déplacement"})
                        {
                        var overlay=TransformationOverlayLayoutCalculator.Calculate(image,CanvasViewport.ViewportState);
                        var nw=overlay.Handles.Single(h=>h.Kind==TransformationHandleKind.NorthWest).Center;
                        var se=overlay.Handles.Single(h=>h.Kind==TransformationHandleKind.SouthEast).Center;
                        var point=operation switch {
                            "Rotation"=>overlay.Handles.Single(h=>h.Kind==TransformationHandleKind.Rotation).Center,
                            "Taille"=>se,
                            _=>new Avalonia.Point(nw.X*.35+se.X*.65,nw.Y*.35+se.Y*.65)
                        };
                        var before=ShapeStateCapture.Capture(image);
                        var prior=pane.Received;
                        await DragWindowPoint(CanvasViewport.InteractionSurface.PointToScreen(point),38,14);
                        var after=ShapeStateCapture.Capture(image);
                        Check(!before.StateEquals(after) && original==image.Pixels.ContentKey,operation+" "+split);
                        if(split)await Synced(pane,prior);
                        var digest=pane.Hash;
                        prior=pane.Received;
                        pane.Doc.History.Undo();
                        Check(before.StateEquals(ShapeStateCapture.Capture(image)),"Annulation "+operation);
                        if(split)await Synced(pane,prior);
                        prior=pane.Received;
                        pane.Doc.History.Redo();
                        Check(after.StateEquals(ShapeStateCapture.Capture(image)),"Rétablissement "+operation);
                        if(split){await Synced(pane,prior);Check(pane.Hash==digest,"Rendu "+operation);}
                        Note(operation+" "+(split?"partagée":"2D")+" OK");
                        }
                        var properties=_shapeProperties!;
                        var ratio=image.Width/image.Height;
                        properties.IsAspectRatioLocked=true;
                        properties.Width="80";
                        Check(Math.Abs(image.Width-80)<.001 && Math.Abs(image.Width/image.Height-ratio)<.001,"Proportions");
                        properties.IsAspectRatioLocked=false;
                        properties.Height="36";
                        Check(Math.Abs(image.Height-36)<.001 && Math.Abs(image.Width-80)<.001,"Dimensions libres");
                        properties.IsAspectRatioLocked=true;
                        properties.SetRotationPivotAnchor(RotationPivotAnchor.TopLeft);
                        Check(properties.IsPivotTopLeft,"Pivot");
                        properties.ResetRotationPivot();
                        foreach(var angle in new[]{90,180,270,23})
                        {
                            if(angle==23)properties.RotationDegrees="23";
                            else properties.ApplyRotationPreset(angle);
                            Check(Math.Abs(Math.IEEERemainder(image.RotationDegrees-angle,360))<.001,"Angle "+angle);
                        }
                        foreach(var direction in new[]{MirrorDirection.Horizontal,MirrorDirection.Vertical})
                        {
                            var state=ShapeStateCapture.Capture(image);
                            ApplyMirror(direction);
                            Check(!state.StateEquals(ShapeStateCapture.Capture(image)) && original==image.Pixels.ContentKey,"Miroir "+direction);
                        }
                        if(split)await Synced(pane,pane.Received);
                        Note("Proportions, pivot, angles et miroirs OK");
                    }
                    var target=Path.Combine(proof,"Création témoin 002.odl");
                    var other=Path.Combine(proof,"Autre projet 002.odl");
                    using(var stream=File.Create(other))OdlArchive.Write(stream,OdlGraphMapper.Capture(new Document()));
                    File.Copy(other,target,true);
                    _workshopDesignSourcePath=target;
                    int prompts=0,picks=0;
                    OdlPathPickerForTests=(_,_)=>{picks++;return Task.FromResult<string?>(target);};
                    OdlConfirmForTests=(_,_)=>Task.FromResult(++prompts==2);
                    OdlMessageForTests=(_,message)=>throw new InvalidDataException(message);
                    Check(await SaveDocumentAsync(true) && prompts==2 && picks==2,"Non puis Oui");
                    Check(await SaveDocumentAsync(false) && prompts==2 && picks==2,"Enregistrement direct");
                    using var saved=File.OpenRead(target);
                    var reopened=OdlArchive.Read(saved).Document;
                    var restored=reopened.Layers.SelectMany(layer=>layer.Shapes).OfType<ImageShape>().Single(item=>item.Id==image.Id);
                    Check(restored.Pixels.ContentKey==original && restored.GetWorldBounds()==image.GetWorldBounds(),"Rotation enregistrée");
                    Note("Enregistrement et relecture OK");
                }
                if(Environment.GetEnvironmentVariable("ODL_LOAD_SHOT")=="1")await Shot("atelier");
                if(Environment.GetEnvironmentVariable("ODL_SCREEN_PROBE")=="1")await ScaleProof(Shot,Save);
                code=0;Note("Fin OK");return;
            }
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
            DesktopFrame.WindowState=WindowState.Normal;await Task.Delay(450);
            foreach(var size in new[]{(1920,1080),(2560,1440),(3440,1440)}){
                DesktopFrame.Position=new PixelPoint(0,0); DesktopFrame.Width=size.Item1/RenderScaling;DesktopFrame.Height=size.Item2/RenderScaling;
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
            if(code==0 && _workshops.Frame is { } frame)
            {
                frame.Closed+=(_,_)=>Note("Cadre fermé");
                foreach(var editor in _workshops.Pages)
                    editor.Closed+=(_,_)=>Note("Éditeur fermé");
                frame.Close();
            }
            else if(Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                _workshops.ClosingAll=true;
                desktop.Shutdown(code);
            }
        }
    }
}
