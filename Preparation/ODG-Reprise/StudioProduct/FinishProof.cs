// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;
public partial class MainWindow
{
    private async Task FinishProof(string mode,Func<string,Task> shot,Action<string> note,Action<string,object> save)
    {
        var folder=Studio007Start.Proof!;
        string PathOf(string name)=>Path.Combine(folder,name);
        static void Check(bool success,string detail){if(!success)throw new IOException(detail);}
        static RectangleShape Box(Document doc,string name,string color,double x,double y,double w,double h)
        {
            var p=doc.PageBounds;
            var shape=new RectangleShape(new Core.Point(x*p.Width,y*p.Height),p.Width*w,p.Height*h,name:name);
            shape.VisualStyle.Stroke.IsEnabled=false;
            shape.VisualStyle.FillEnabled=true;
            shape.VisualStyle.FillColor=VectorColor.Parse(color);
            doc.ActiveLayer.AddShape(shape);
            return shape;
        }
        OdlMessageForTests=(_,text)=>throw new IOException(text);
        OdlConfirmForTests=(_,_)=>Task.FromResult(true);
        var clock=Stopwatch.StartNew();
        async Task Panel()
        {
            OpenFinishes();await Task.Delay(450);
            Check(_finishButtons.Count==8,"Panneau absent");
            _selectionService.ReplaceSelection([]);
        }
        async Task Click(int index)
        {
            var button=_finishButtons[index];button.BringIntoView();await Task.Delay(220);
            Check(button.IsEffectivelyVisible,"Bouton masqué");
            var point=button.PointToScreen(new Avalonia.Point(button.Bounds.Width/2,button.Bounds.Height/2));
            clock.Restart();
            await DragWindowPoint(point,0,0);
            await Task.Delay(100);
        }
        async Task SaveReopen(string name)
        {
            var path=PathOf(name+".odl");
            OdlPathPickerForTests=(_,_)=>Task.FromResult<string?>(path);
            Check(await SaveDocumentAsync(true),"Sauvegarde "+name);
            await CloseCurrentDocumentAsync();await OpenOdlProjectAsync(path);
            Check(((Document)_viewModel!.Document).Finishes!=null,"Finitions absentes "+name);
            note("Relu "+name);
        }
        if(mode=="fin-studio")
        {
            await CreateStudio007("ac-ks-audi-sport-quattro-rally");
            var pane=_studio007!;var doc=pane.Doc;
            async Task Wait(Func<bool> done)
            {
                for(int n=0;n<290&&!done();n++){if(pane.Error!=null)throw new IOException(pane.Error);await Task.Delay(60);}
                Check(done(),"Synchronisation matière "+pane.Status());
            }
            await Wait(()=>pane.Received>0);
            await Panel();
            var initial=pane.Received;
            Box(doc,"Base témoin rouge","#A50719",.5,.5,1,1);
            doc.NotifyModified();RedrawShapes();await Wait(()=>pane.Received>initial);
            pane.View("avant");await Task.Delay(500);var pose=pane.Pose.ToString();
            var hash=pane.Hash;
            await shot("panneau");
            foreach(var index in new[]{0,2,1,4,6,3})
            {
                var old=pane.FinishRevision;
                await Click(index);
                Check(doc.Finishes?.Values[Guid.Empty].Kind==(FinishKind)index,"Sélection finition "+index);
                await Wait(()=>pane.FinishRevision>old);
                Check(pane.Error==null,pane.Error??"Rendu WebGL");
                save("clic-"+index,new{avecGeste=clock.ElapsedMilliseconds,rendu=pane.FinishMs});
                Check(hash==pane.Hash&&pose==pane.Pose.ToString(),"Couleur ou caméra");
                await shot("matiere-"+index);
                note("Finition "+index);
            }
            var rev=pane.FinishRevision;
            var red=CarFinish.Presets[3] with{Rough=17,Strength=91,Tint="#FFB1A1"};
            ApplyFinish(doc,[Guid.Empty],red);
            await Wait(()=>pane.FinishRevision>rev);
            doc.History.Undo();Check(doc.Finishes!.Values[Guid.Empty].Rough==26,"Annuler");
            doc.History.Redo();Check(doc.Finishes!.Values[Guid.Empty]==red,"Rétablir");
            var carbon=Box(doc,"Capot carbone","#232328",.278,.373,.27,.273);
            var logo=Box(doc,"Emblème","#F4F4F4",.3,.36,.076,.065);
            var stripe=new TextShape(new Core.Point(doc.WidthMm*.515,doc.HeightMm*.62),"S1","Arial",95,true,true);
            stripe.VisualStyle.FillEnabled=true;stripe.VisualStyle.FillColor=VectorColor.Parse("#FAF6F1");doc.ActiveLayer.AddShape(stripe);
            ApplyFinish(doc,[carbon.Id],CarFinish.Presets[6]);
            ApplyFinish(doc,[logo.Id,stripe.Id],CarFinish.Presets[5]);
            doc.NotifyModified();RedrawShapes();rev=pane.FinishRevision;
            await Wait(()=>pane.FinishRevision>rev&&pane.Sent==pane.Received);
            var before=await GenerateFinishes(doc,2048,2048);
            int Get(FinishMaps map,double u)=>map.Surface[4*((int)(.36*2048)*2048+(int)(u*2048))+1];
            note("Métal "+Get(before,.3));
            Check(Get(before,.3)==FinishMaps.Unit(97),"Chrome");
            rev=pane.FinishRevision;
            logo.Translate(-.09*doc.WidthMm,0);doc.NotifyModified();RedrawShapes();
            await Wait(()=>pane.FinishRevision>rev&&pane.Sent==pane.Received);
            var after=await GenerateFinishes(doc,2048,2048);
            Check(Get(after,.3)==FinishMaps.Unit(16)&&Get(after,.21)==FinishMaps.Unit(97),"Suivi masque");
            save("masque",new{avant=Get(before,.3),ancien=Get(after,.3),nouveau=Get(after,.21),transferts=pane.Sent});
            await shot("plusieurs");
            pane.Compare(true);await shot("avant");pane.Compare(false);await shot("apres");
            FinishLibrary.Save([new(Guid.NewGuid(),"Grenat 17","Peintures",true,red)]);
            _materialShelf!.IsExpanded=true;await Task.Delay(400);_materialShelf.BringIntoView();await shot("bibliotheque");
            _materialShelf.IsExpanded=false;
            await SaveReopen("Audi-S1");
            Check(((Document)_viewModel!.Document).Finishes!.Values.Count==4,"Objets relus");
            return;
        }
        if(mode=="fin-rally")
        {
            var path=Environment.GetEnvironmentVariable("ODL_DDS_RALLY")!;
            await OpenProjectAsync(suppliedPath:path);
            var doc=(Document)_viewModel!.Document;
            save("ouverture4K",clock.ElapsedMilliseconds);
            await Panel();FitWorkshopPage(doc);await Click(0);await shot("rally-brillant");
            await Click(2);Check(doc.Finishes?.Values[Guid.Empty].Kind==FinishKind.Matte,"Rally mat");
            var logo=new TextShape(new Core.Point(doc.WidthMm*.5,doc.HeightMm*.4),"RALLY   84","Arial",95,true,true);
            logo.VisualStyle.FillEnabled=true;logo.VisualStyle.FillColor=VectorColor.Parse("#FFF2D6");
            doc.ActiveLayer.AddShape(logo);
            ApplyFinish(doc,[logo.Id],CarFinish.Presets[0]);
            doc.NotifyModified();RedrawShapes();await shot("rally-mat");
            clock.Restart();var map=await GenerateFinishes(doc,4096,4096);
            save("cartes4K",clock.ElapsedMilliseconds);
            var rough=map.Channel(0);
            Check(rough.Any(v=>v==FinishMaps.Unit(22))&&rough.Any(v=>v==FinishMaps.Unit(88)),"Contraste mat brillant");
            await File.WriteAllBytesAsync(PathOf("rugosite.png"),LiveryTextures.EncodePng(4096,4096,rough));
            clock.Restart();
            var files=await Task.Run(()=>map.Rally(null));
            foreach(var (file,bytes) in files)await File.WriteAllBytesAsync(PathOf(file),bytes);
            save("rallyDDS",new{ms=clock.ElapsedMilliseconds,cartes=files.Keys});
            var origin=Path.GetDirectoryName(path)!;
            var package=files.ToDictionary();
            foreach(var file in new[]{"body_livery_albedo.dds","icon.png","livery.json"})
                package.Add(file,await File.ReadAllBytesAsync(Path.Combine(origin,file)));
            await Task.Run(()=>LiveryGuideTransfer.VerifyRally(doc.OdlId,"AudiQuattroGr4",package));
            save("installationIsolee",true);
            await SaveReopen("Audi-Rally-4K");
            return;
        }
        if(mode=="fin-lmu")
        {
            await OpenOdlProjectAsync(Environment.GetEnvironmentVariable("ODL_LMU")!);
            var doc=(Document)_viewModel!.Document;
            var project=doc.Livery!;var profile=LiveryGames.Get(project);
            note(project.Vehicle+" "+project.Width);
            var shelf=FinishLibrary.Load();
            Check(shelf.Any(x=>x.Name=="Grenat 17"&&x.Material.Rough==17),"Réouverture bibliothèque");
            ApplyFinish(doc,[Guid.Empty],shelf.First(x=>x.Name=="Grenat 17").Material);
            Check(doc.Finishes!.Values[Guid.Empty].Rough==17,"Réemploi");
            await Panel();await Click(0);
            Check(doc.Finishes!.Values[Guid.Empty].Kind==FinishKind.Gloss,"Base brillante");
            var layer=new Layer("Témoin de finition");doc.AddLayer(layer);doc.ActiveLayerId=layer.Id;
            var area=Box(doc,"Décor mat","#BA1935",.5,.5,.75,.084);
            ApplyFinish(doc,[area.Id],CarFinish.Presets[2]);doc.NotifyModified();RedrawShapes();
            await shot("corvette");
            var errors=PrepareLiveryPaint(doc,project,profile,null,out var paint,out var regions);
            Check(errors.Count==0,string.Join(", ",errors));
            clock.Restart();
            var (modified,_)=await FinishOutput(doc,project,null,regions,null);
            Check(LiveryTextures.FirstInvalidLmuRegionPixel(modified!)<0,"Palette LMU");
            var original=regions!.CopyRgba();var updated=modified!.CopyRgba();
            var overlay=LiveryTextures.TechnicalImage(doc,project.ProtectedLayer,project.ProtectedHash)!.CopyRgba();
            int changed=0,protectedPixels=0;
            for(int i=0;i<updated.Length;i+=4)
            {
                if(overlay[i+3]>0)protectedPixels++;
                if(original.AsSpan(i,4).SequenceEqual(updated.AsSpan(i,4)))continue;
                Check(overlay[i+3]==0&&updated[i+1]==255&&original[i]==0&&original[i+1]==0&&original[i+2]==0,"Protection LMU");
                changed++;
            }
            Check(changed>0,"Aucune région modifiée");
            var output=profile.Encode(project,paint!,modified);
            foreach(var (file,bytes) in output)await File.WriteAllBytesAsync(PathOf(file),bytes);
            await File.WriteAllBytesAsync(PathOf("regions.png"),LiveryTextures.EncodePng(project.Width,project.Height,updated));
            save("LMU",new{project.Vehicle,project.Width,changed,protectedPixels,ms=clock.ElapsedMilliseconds,fichiers=output.Keys});
            await Task.Run(()=>LiveryGuideTransfer.VerifyPair(folder,output));
            save("installationIsolee",true);
            await SaveReopen("Corvette-LMU");return;
        }
        if(mode=="fin-compat")
        {
            foreach(var version in new[]{6,7})
            {
                var path=Environment.GetEnvironmentVariable("ODL_V"+version)!;
                clock.Restart();await OpenOdlProjectAsync(path);var ms=clock.ElapsedMilliseconds;
                var doc=(Document)_viewModel!.Document;
                Check(doc.Finishes==null,"Finition automatique");
                var pixels=CaptureRasterExport(RasterExportScope.Document).ReadTextureBytes(768,768,new PixelRect(0,0,768,768));
                var original=doc.Layers.SelectMany(l=>l.Shapes).SelectMany(GroupHierarchy.Nodes).OfType<ImageShape>().FirstOrDefault(i=>i.DdsOriginal!=null)?.DdsOriginal;
                Check(version!=7||original!=null,"Source V7");
                var count=doc.Layers.Count;
                ApplyFinish(doc,[Guid.Empty],CarFinish.Presets[1]);await SaveReopen("compat-"+version);
                doc=(Document)_viewModel!.Document;
                var check=CaptureRasterExport(RasterExportScope.Document).ReadTextureBytes(768,768,new PixelRect(0,0,768,768));
                Check(pixels.SequenceEqual(check)&&doc.Layers.Count==count,"Couleur V"+version);
                if(original!=null)Check(doc.Layers.SelectMany(l=>l.Shapes).SelectMany(GroupHierarchy.Nodes).OfType<ImageShape>()
                    .Any(i=>i.DdsOriginal!=null&&i.DdsOriginal.Bytes.SequenceEqual(original.Bytes)),"DDS relu");
                save("V"+version,new{ms,count,rgbaIdentique=true});
                await CloseCurrentDocumentAsync();
            }
            return;
        }
        if(mode=="fin-alpha")
        {
            await NewProjectAsync();
            var doc=(Document)_viewModel!.Document;
            var raw=new byte[512*512*4];
            for(int y=0;y<512;y++)for(int x=0;x<512;x++)
            {
                int i=4*(512*y+x);
                raw[i]=241;raw[i+1]=211;raw[i+2]=92;
                raw[i+3]=x<170?(byte)0:x<340?(byte)128:(byte)255;
            }
            var png=LiveryTextures.EncodePng(512,512,raw);
            var path=PathOf("alpha.png");File.WriteAllBytes(path,png);
            var picture=(ImageShape)new RasterImporter().Import(path).ActiveLayer.Shapes.Single();
            doc.PageBounds=new(0,0,picture.Pixels.WidthMm,picture.Pixels.HeightMm);
            var bounds=picture.GetWorldBounds();
            picture.Translate(doc.PageBounds.CenterX-bounds.CenterX,doc.PageBounds.CenterY-bounds.CenterY);
            var group=new GroupShape([picture],name:"Groupe alpha");
            doc.ActiveLayer.AddShape(group);doc.NotifyModified();RedrawShapes();
            await Panel();
            ApplyFinish(doc,[Guid.Empty],CarFinish.Presets[2]);
            ApplyFinish(doc,[doc.ActiveLayer.Id],CarFinish.Presets[1]);
            ApplyFinish(doc,[group.Id],CarFinish.Presets[0]);
            ApplyFinish(doc,[picture.Id],CarFinish.Presets[5]);
            var map=await GenerateFinishes(doc,512,512);
            byte Rough(FinishMaps m,int x)=>m.Surface[4*(512*256+x)];
            var values=new[]{(int)Rough(map,64),Rough(map,256),Rough(map,444)};
            note("Alpha "+string.Join(",",values));
            Check(values[0]==224&&values[1] is >=122 and <=125&&values[2]==23,"Canal alpha");
            var files=await Task.Run(()=>map.Evo(null));
            var imported=files["EXT_Skin_M.png"];
            Check(ReferenceEquals(map.Evo(files)["EXT_Skin_M.png"],imported),"Carte importée");
            foreach(var pair in files)await File.WriteAllBytesAsync(PathOf(pair.Key),pair.Value);
            ApplyFinish(doc,[picture.Id],null);
            Check(Rough(await GenerateFinishes(doc,512,512),444)==56,"Héritage groupe");
            ApplyFinish(doc,[group.Id],null);
            Check(Rough(await GenerateFinishes(doc,512,512),444)==112,"Héritage calque");
            group.IsVisible=false;
            Check(Rough(await GenerateFinishes(doc,512,512),444)==224,"Objet caché");
            group.IsVisible=true;
            ApplyFinish(doc,[group.Id],CarFinish.Presets[0]);
            FitWorkshopPage(doc);
            _mapShelf!.IsExpanded=true;await Task.Delay(350);
            _mapShelf.BringIntoView();
            var button=_mapShelf.GetVisualDescendants().OfType<Button>().First(b=>b.Content?.ToString()=="Aperçu");
            button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            await Task.Delay(450);await shot("cartes");
            save("alpha",new{values,files=files.Keys,masque=true,heritage=true});
            await SaveReopen("Sans-modele");
            return;
        }
        throw new InvalidDataException(mode);
    }
}
