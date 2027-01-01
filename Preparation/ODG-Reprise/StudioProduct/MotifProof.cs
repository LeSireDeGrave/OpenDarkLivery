// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Threading.Tasks;
using Avalonia.Controls;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Viewport;

namespace OpenDarkLivery.Candidate;
public partial class MainWindow
{
    async Task MotifProof(string mode,Func<string,Task> shot,Action<string> note,Action<string,object> save)
    {
        void Test(bool ok,string s){if(!ok)throw new IOException(s);note("OK "+s);}
        var folder=Studio007Start.Proof!;
        string At(string name)=>Path.Combine(folder,name);
        OdlMessageForTests=(_,text)=>throw new IOException(text);
        OdlConfirmForTests=(_,_)=>Task.FromResult(true);
        if(mode=="mot-old"){
            foreach(int v in new[]{6,7,8,9}){
                string file=v==9?At("../proof008/couleurs.odl"):v==8?At("../proof007-final/mat.odl"):Environment.GetEnvironmentVariable("ODL_V"+v)!;
                using var input=File.OpenRead(file);
                var old=await Task.Run(()=>OdlArchive.Read(input));Test(old.SchemaVersion==v,"Lecture V"+v);save("V"+v,true);
            }
            return;
        }
        bool studio=mode=="mot-studio";
        if(studio)await CreateStudio007("ac-ks-corvette-c7-stingray");else await NewProjectAsync();
        var doc=(Document)_viewModel!.Document;
        var page=doc.PageBounds;double w=page.Width,h=page.Height;
        var red=GlobalInk.New("Équipe","#E32142");var dark=GlobalInk.New("Graphite","#242630");
        LinkedInks.Commit(doc,"Nuances",[red,dark],[]);
        void Select(params IShape[] shapes){_selectionService.ReplaceSelection(shapes);RedrawShapes();UpdateSelectionUI();}
        RectangleShape Box(double x,double y,double width,double height){
            var box=new RectangleShape(new Core.Point(w*x,h*y),w*width,h*height);
            box.VisualStyle.FillEnabled=true;box.VisualStyle.FillColor=VectorColor.Parse(red.Hex);box.VisualStyle.Stroke.IsEnabled=false;
            doc.ActiveLayer.AddShape(box);return box;
        }
        OpenPatterns();await Task.Delay(350);
        if(mode=="mot-array"){
            var box=Box(.18,.28,.044,.026);Select(box);
            _mode9=0;_v9["Nombre"]=8;_v9["Pas"]=w*.085;_v9["Angle"]=12;_v9["Rotation par pas"]=7;_v9["Opacité finale %"]=35;
            Fields9();Apply9();await Task.Delay(350);
            var array=doc.ActiveLayer.Shapes.OfType<DynamicArrayShape>().Single();
            Test(array.Parameters.Occurrences==8&&array.Children.Count==1,"Ligne");await shot("ligne");
            _mode9=1;_v9["Angle"]=0;_v9["Lignes"]=5;_v9["Pas Y"]=h*.095;_v9["Décalage lignes"]=w*.04;_v9["Graine"]=75;_v9["Position ±"]=.6;_v9["Rotation par pas"]=0;
            Fields9();Apply9();await Task.Delay(300);Test(array.Parameters.Occurrences==40,"Grille");
            var m=array.CreatePlacementProvider()(13);Test(m.Equals(array.Clone() is DynamicArrayShape twin?twin.CreatePlacementProvider()(13):default),"Graine stable");await shot("grille");
            _v9["Instance"]=3;Local9(1);Test(array.Materialize().Children.Count==39,"Exclusion");doc.History.Undo();
            Test(array.Materialize().Children.Count==40,"Annulation");_v9["Instance"]=2;Local9(3);Test(doc.ActiveLayer.Shapes.Count==2,"Dissociation");doc.History.Undo();Select(array);
            array.Source.VisualStyle.FillColor=VectorColor.Parse("#E79A12");doc.NotifyModified();
            _mode9=2;_v9["Centre X"]=w*.5;_v9["Centre Y"]=h*.5;_v9["Rayon"]=Math.Min(w,h)*.3;_v9["Nombre"]=16;_orientation9.SelectedIndex=2;
            Fields9();Apply9();await Task.Delay(250);
            Test(array.Parameters.Occurrences==16&&array.Materialize().Children.All(s=>s.VisualStyle.FillColor.ToHex()=="#E79A12"),"Cercle et maître");await shot("cercle");
            var guide=new BezierShape([new(w*.1,h*.65),new(w*.3,h*.02),new(w*.7,h*.98),new(w*.9,h*.35)]);
            doc.ActiveLayer.AddShape(guide);Select(array);_guide9=guide;_mode9=3;_orientation9.SelectedIndex=1;Fields9();Apply9();await Task.Delay(300);
            Test(array.Parameters.Layout?.Mode=="Chemin","Chemin");await shot("chemin");
            var prior=array.CreatePlacementProvider()(3);guide.Translate(2,1);doc.NotifyModified();Test(!prior.Equals(array.CreatePlacementProvider()(3)),"Guide éditable");
            var entry=await PersonalLibrary.AddAsync(PersonalLibraryContent.Capture(doc,[array]),"Série","Motifs","");
            var reloaded=await PersonalLibrary.LoadAsync(entry.Id);
            Test(reloaded.Single() is DynamicArrayShape r&&r.Parameters.Layout?.Mode=="Chemin","Bibliothèque");
            save("instances",array.Parameters.Occurrences);
            var reflected=new LinkedCloneShape(array.Id,id=>id==array.Id?array:null,new CloneTransform(w*.5,h*.75,FlipY:true));
            Test(reflected.Materialize() is DynamicArrayShape mirror&&mirror.Parameters.Occurrences==16,"Clone dynamique miroir");
            doc.ActiveLayer.AddShape(reflected);
            var timer=Stopwatch.StartNew();
            var big=new DynamicArrayShape(box.Clone(),new DynamicArrayParameters(40,25){Layout=new Distribution{Step=5,Rise=5,Jitter=.3}});
            var bounds=big.GetWorldBounds();var copies=big.CreatePlacementProvider();
            double sum=Enumerable.Range(0,1000).Sum(i=>copies(i).E);
            save("mille",new{ms=timer.Elapsed.TotalMilliseconds,bounds.Width,sum});
            var group=new GroupShape([box.Clone(),new TextShape(new(15,15),"TEAM","Arial",7)]);
            timer.Restart();var complex=new DynamicArrayShape(group,new DynamicArrayParameters(20,10){Layout=new Distribution{Step=10,Rise=10,Turn=2}});
            var span=complex.GetWorldBounds();save("complexe200",new{ms=timer.Elapsed.TotalMilliseconds,span.Width});
        }else{
            if(studio){
                for(int i=0;i<320&&_studio007!.Received<1;i++)await Task.Delay(60);
                Test(_studio007!.Received>0,"Studio prêt");
            }
            var plate=Box(.5,.5,studio?1:.8,studio?1:.62);
            Select(plate);OpenPatterns();_mode9=4;_inkA9.SelectedIndex=1;_inkB9.SelectedIndex=2;_v9["Taille"]=w/9;_v9["Angle"]=25;
            for(int i=0;i<3;i++){
                _tile9=i;Fields9();Apply9();await Task.Delay(300);
                Test(plate.VisualStyle.Pattern?.Kind==i,"Motif "+i);
                if(!studio)await shot("motif"+i);
            }
            _tile9=1;Apply9();
            if(!studio){
                var entry=await PersonalLibrary.AddAsync(PersonalLibraryContent.Capture(doc,[plate]),"Damier paramétrique","Motifs","",favorite:true);
                var loaded=await PersonalLibrary.LoadAsync(entry.Id);
                Test(loaded.Single().VisualStyle.Pattern?.Key?.Id==dark.Id,"Motif lié en bibliothèque");
                var destination=new Document();
                var inserted=PersonalLibraryContent.Insert(destination,loaded,new(90,90),[],_=>{});
                Test(destination.GlobalColors.Length==2&&inserted.Single().Id!=plate.Id,"Insertion autonome et identifiants");
            }
            ApplyFinish(doc,[plate.Id],CarFinish.Presets[3]);
            var band=Box(.5,.5,.12,.95);ApplyFinish(doc,[band.Id],CarFinish.Presets[2]);
            LinkedInks.Edit(doc,red with{Hex="#2472D8"});
            Test(plate.VisualStyle.FillColor.ToHex()=="#2472D8"&&plate.VisualStyle.Pattern?.Key==dark.Key&&doc.Finishes!.Values.Count==2,"Deux liens, deux finitions");
            if(studio){
                Select();_studio007!.View("avant");await Task.Delay(1400);var pane=_studio007;
                for(int i=0;i<350&&(pane.Received<2||pane.Sent!=pane.Received);i++)await Task.Delay(65);
                Test(pane.Received>=2&&pane.Received==pane.Sent&&pane.Error==null,"Texture synchronisée");
                await shot("automobile");save("studio",new{pane.Received,pane.TextureMs,pane.Hash});
                var pixels=CaptureTextureSurface(doc,pane.Car.Size,pane.Car.Size);
                await Task.Run(()=>DdsTexture.Export(At("motif.dds"),pane.Car.Size,pane.Car.Size,pixels,"R8G8B8A8_UNORM",false,true));
                var check=((ImageShape)new RasterImporter().Import(At("motif.dds")).ActiveLayer.Shapes.Single()).Pixels;
                Test(check.CopyRgba().SequenceEqual(pixels),"DDS identique");
            }
            CaptureRasterExport(RasterExportScope.Document).Write(At(mode+".png"),new RasterExportOptions{Dpi=96,TextureSurface=true});
            var png=((ImageShape)new RasterImporter().Import(At(mode+".png")).ActiveLayer.Shapes.Single()).Pixels;
            var rgba=png.CopyRgba();
            int blue=0,graphite=0;
            for(int j=0;j<rgba.Length;j+=4){
                if(rgba[j]==36&&rgba[j+1]==114&&rgba[j+2]==216)blue++;
                if(rgba[j]==36&&rgba[j+1]==38&&rgba[j+2]==48)graphite++;
            }
            Test(blue>0&&graphite>0&&(studio||rgba[3]==0),"PNG et limite du motif");
            save("PNG",new{png.Width,png.Height,blue,graphite});
            if(!studio)new SvgExporter().Export(doc,At("motif.svg"));
            save("motifs",true);
        }
        if(!studio){
            var file=At(mode+".odl");OdlPathPickerForTests=(_,_)=>Task.FromResult<string?>(file);
            Test(await SaveDocumentAsync(true),"Sauvegarde");
            using var stream=File.OpenRead(file);var result=OdlArchive.Read(stream);
            Test(result.SchemaVersion==10,"V10");save("schema",result.SchemaVersion);
            Test(mode=="mot-array"?result.Document.ActiveLayer.Shapes.OfType<DynamicArrayShape>().Single().Parameters.Layout?.Mode=="Chemin":result.Document.ActiveLayer.Shapes.Any(s=>s.VisualStyle.Pattern?.Kind==1),"Relecture");
        }
    }
}
