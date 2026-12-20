// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Avalonia.LogicalTree;
using Avalonia.Interactivity;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;
using OpenDarkLivery.Candidate.Viewport;

namespace OpenDarkLivery.Candidate;
public partial class MainWindow
{
    async Task InkProof(string mode,Func<string,Task> shot,Action<string> note,Action<string,object> save)
    {
        void Test(bool ok,string s){if(!ok)throw new IOException(s);note("OK "+s);}
        var folder=Studio007Start.Proof!;
        string FileAt(string file)=>Path.Combine(folder,file);
        OdlMessageForTests=(_,text)=>throw new IOException(text);
        OdlConfirmForTests=(_,_)=>Task.FromResult(true);
        if(mode=="ink-old"){
            foreach(int v in new[]{6,7,8}){
                string file=v==8?Path.Combine(folder,"..","proof007-final","mat.odl"):Environment.GetEnvironmentVariable("ODL_V"+v)!;
                using var input=File.OpenRead(file);
                var old=await Task.Run(()=>OdlArchive.Read(input));
                Test(old.SchemaVersion==v&&old.Document.GlobalColors.Length==0,"Lecture V"+v);
                save("V"+v,new{old.SchemaVersion,objects=old.Document.Layers.Sum(l=>l.Shapes.Count)});
            }
            return;
        }
        bool studio=mode=="ink-studio";
        if(studio)await CreateStudio007("ac-ks-corvette-c7-stingray");else await NewProjectAsync();
        DockShell.ShowPanel("colors");await Task.Delay(400);
        var panel=_colorsPanel!;
        var doc=(Document)_viewModel!.Document;
        void Show(params int[] indexes){for(int i=0;i<8;i++)panel.Reveal(i,indexes.Contains(i));}
        Show(7);
        if(mode=="ink-ui"){
            var hex="#AE233D #23AE94 #233DAE #FAD98A #D46314 #3192CE #6A3655 #202D37 #FEF7DA #039879 #900972 #CDE820".Split(' ');
            Show(6);
            panel.CountBox.Value=12;
            await panel.Extract(ImagePixels.FromRgba(240,180,Enumerable.Range(0,240*180).SelectMany(n=>{
                var c=VectorColor.Parse(hex[n/240/60*4+n%240/60]);return new byte[]{c.R,c.G,c.B,255};
            }).ToArray()));
            Test(panel.Extracted.Order().SequenceEqual(hex.Order()),"12 nuances");
            await shot("extraction");
            Show(3);
            panel.Create(Enumerable.Range(0,1800).Select(i=>"#"+((i*87793)&0xffffff).ToString("X6")).ToArray());
            panel.MoveShade(0,12);doc.History.Undo();Test(panel.Current!.Colors[0]=="#000000","Ordre annulé");doc.History.Redo();
            for(int i=0;i<3;i++){
                panel.Width=i==0?320:i==1?390:450;
                panel.SetMode(i);await Task.Delay(420);
                var list=panel.GetVisualDescendants().OfType<ListBox>().First(l=>l.IsEffectivelyVisible&&l.ItemCount>100);
                list.ScrollIntoView(list.ItemCount-1);await Task.Delay(320);
                int realized=list.GetVisualDescendants().OfType<ListBoxItem>().Count();
                Test(realized>0&&realized<100,"Virtualisation "+i);
                save("mode"+i,new{list.ItemCount,realized,width=panel.Bounds.Width});
                await shot("mode"+i);
            }
            panel.Width=double.NaN;panel.SetMode(1);Show(5);panel.Kind.SelectedIndex=2;panel.SetInk("#AE233D");
            Test(panel.Proposal.SequenceEqual(new[]{"#AE233D","#3DAE23","#233DAE"}),"Triade");
            await shot("harmonie");return;
        }
        var page=doc.PageBounds;double w=page.Width,h=page.Height;
        var red=VectorColor.Parse("#C8102E");var blue=VectorColor.Parse("#003DA5");
        RectangleShape Box(double x,double y,double width,double height){
            var box=new RectangleShape(new Core.Point(w*x,h*y),w*width,h*height);
            box.VisualStyle.FillEnabled=true;box.VisualStyle.FillColor=red;box.VisualStyle.Stroke.IsEnabled=false;
            doc.ActiveLayer.AddShape(box);return box;
        }
        if(mode=="ink-actions"){
            T Find<T>(string name) where T:Control=>panel.GetLogicalDescendants().OfType<T>().Single(x=>x.Name==name);
            async Task Click(string label){
                var button=panel.GetLogicalDescendants().OfType<Button>().First(x=>x.IsEffectivelyVisible&&x.Content as string==label);
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await Task.Delay(150);
            }
            var one=Box(.25,.5,.4,.6);var two=Box(.75,.5,.4,.6);
            _selectionService.ReplaceSelection([one]);panel.SetInk(red.ToHex());
            Find<TextBox>("LinkedColorName").Text="Équipe";await Click("+ Créer");await Click("🔗 Lier");
            panel.SetInk(blue.ToHex());await Click("Modifier");
            Test(one.VisualStyle.FillColor==blue&&two.VisualStyle.FillColor==red,"Commandes de liaison");
            await Click("Dissocier");
            Test(one.VisualStyle.FillColor==blue&&one.VisualStyle.FillKey==null,"Dissociation");
            doc.History.Undo();Test(one.VisualStyle.FillKey!=null,"Restauration du lien");
            await Click("Remplacer une couleur");
            Find<TextBox>("ReplaceSource").Text=red.ToHex();Find<TextBox>("ReplaceDestination").Text="#DAA520";
            Find<ComboBox>("ReplaceScope").SelectedIndex=3;await Task.Delay(200);
            await shot("remplacer");await Click("Remplacer");
            Test(two.VisualStyle.FillColor.ToHex()=="#DAA520"&&one.VisualStyle.FillColor==blue,"Remplacement par valeur");
            doc.History.Undo();Test(two.VisualStyle.FillColor==red,"Annulation par valeur");
            save("commandes",true);return;
        }
        if(studio){
            for(int i=0;i<300&&_studio007!.Received<1;i++)await Task.Delay(70);
            Test(_studio007!.Received>0,"Studio prêt");
        }
        var a=Box(.25,.5,.5,.98);var b=Box(.75,.5,.5,.98);
        var c=Box(.5,.4,.06,.96);var d=Box(.5,.5,.9,.03);
        var main=GlobalInk.New("Équipe",red.ToHex());var twin=GlobalInk.New("Filet",red.ToHex());
        LinkedInks.Commit(doc,"Créer",[main,twin],[],null);
        _selectionService.ReplaceSelection([a,b]);panel.SetTarget(PaletteTarget.Fill);panel.BindInk(main);
        LinkedInks.Commit(doc,"Filet",doc.GlobalColors,[new(c,InkSlot.Fill),new(a,InkSlot.Stroke)],twin);
        ApplyFinish(doc,[a.Id],CarFinish.Presets[0]);ApplyFinish(doc,[b.Id],CarFinish.Presets[2]);
        _selectionService.ReplaceSelection([]);RedrawShapes();
        if(studio){
            var pane=_studio007!;
            await Task.Delay(800);
            for(int i=0;i<350&&(pane.FinishRevision<1||pane.Sent!=pane.Received);i++)await Task.Delay(60);
            Test(pane.FinishRevision>0,"Finitions reçues");
            pane.View("avant");await Task.Delay(500);await shot("avant");
        }
        var changed=main with{Hex=blue.ToHex()};
        int prior=_studio007?.Received??0,revision=_studio007?.FinishRevision??0;
        var watch=Stopwatch.StartNew();LinkedInks.Edit(doc,changed);double elapsed=watch.Elapsed.TotalMilliseconds;
        Test(a.VisualStyle.FillColor==blue&&b.VisualStyle.FillColor==blue&&c.VisualStyle.FillColor==red&&d.VisualStyle.FillColor==red&&a.VisualStyle.Stroke.Key==twin.Key,"Identités et canaux");
        Test(doc.Finishes!.Values[a.Id].Kind==FinishKind.Gloss&&doc.Finishes.Values[b.Id].Kind==FinishKind.Matte,"Brillant et mat");
        save("editionMs",elapsed);
        if(studio){
            var pane=_studio007!;
            for(int i=0;i<300&&pane.Received<=prior;i++)await Task.Delay(60);
            await Task.Delay(500);
            save("studio",new{prior,pane.Received,revision,pane.FinishRevision,pane.TextureMs,pane.Hash});
            Test(pane.Received>prior&&revision==pane.FinishRevision&&pane.Error==null,"Texture sans recalcul des finitions");
            await shot("apres");
            var rgba=CaptureTextureSurface(doc,pane.Car.Size,pane.Car.Size);
            var dds=FileAt("teinte.dds");
            await Task.Run(()=>DdsTexture.Export(dds,pane.Car.Size,pane.Car.Size,rgba,"R8G8B8A8_UNORM",false,true));
            var png=FileAt("teinte.png");
            CaptureRasterExport(RasterExportScope.Document).Write(png,new RasterExportOptions{Dpi=96,TextureSurface=true});
            foreach(var file in new[]{dds,png}){
                var pix=await Task.Run(()=>((ImageShape)new RasterImporter().Import(file).ActiveLayer.Shapes.Single()).Pixels);
                var bytes=pix.CopyRgba();
                int blues=0,reds=0;
                for(int pos=0;pos<bytes.Length;pos+=4){
                    if(bytes[pos]==blue.R&&bytes[pos+1]==blue.G&&bytes[pos+2]==blue.B)blues++;
                    if(bytes[pos]==red.R&&bytes[pos+1]==red.G&&bytes[pos+2]==red.B)reds++;
                }
                bool exact=bytes.SequenceEqual(rgba);
                save(Path.GetExtension(file),new{blues,reds,exactStudio=exact,pix.Width,pix.Height});
                Test(blues>0&&reds>0&&(file!=dds||exact),"Export "+Path.GetExtension(file));
            }
            LinkedInks.Edit(doc,changed with{Hex="#80003DA5"});
            for(int i=0;i<240&&pane.FinishRevision==revision;i++)await Task.Delay(60);
            Test(pane.FinishRevision>revision&&pane.ReusedInkMasks>0,"Alpha et masques conserves");
            save("masquesReutilises",pane.ReusedInkMasks);
            return;
        }
        doc.History.Undo();Test(a.VisualStyle.FillColor==red&&b.VisualStyle.FillColor==red,"Annuler");doc.History.Redo();
        var text=new TextShape(new(42,44),"ÉQUIPE","Arial",13,true);
        var gradient=new RectangleShape(new Core.Point(65,30),40,10);
        gradient.VisualStyle.FillEnabled=true;
        gradient.VisualStyle.FillGradient=new GradientFill(FillKind.RadialGradient,new(45,30),new(85,30),new(45,40),[new(0,red),new(1,red)]);
        var group=new GroupShape([text,gradient]);doc.ActiveLayer.AddShape(group);
        LinkedInks.Commit(doc,"Groupe",doc.GlobalColors,[new(text,InkSlot.Fill),new(gradient,0)],changed);
        var clone=new LinkedCloneShape(a.Id,id=>id==a.Id?a:null,new CloneTransform(2,1,FlipY:true));doc.ActiveLayer.AddShape(clone);
        LinkedInks.Edit(doc,main);LinkedInks.Edit(doc,changed);
        Test(text.VisualStyle.FillColor==blue&&gradient.VisualStyle.FillGradient!.Stops[0].Color==blue&&gradient.VisualStyle.FillGradient.Stops[1].Color==red&&clone.VisualStyle.FillColor==blue,"Groupe, texte, stop radial, clone miroir");
        var copy=ClipboardContent.Decode(ClipboardContent.Encode([a]));
        var dest=new Document();var pasted=ClipboardContent.Paste(dest,copy,1,[],_=>{});
        Test(dest.GlobalColors.Any(x=>x.Id==main.Id)&&pasted.Single().VisualStyle.FillKey==main.Key,"Copie interdocuments");
        LinkedInks.Edit(dest,main);
        var pastedAgain=ClipboardContent.Paste(dest,copy,2,[],_=>{});
        Test(pastedAgain.Single().VisualStyle.FillKey?.Id!=main.Id&&pasted.Single().VisualStyle.FillColor==red,"Collision remappée");
        var simple=new Document();
        var sample=new RectangleShape(new(10,10),4,4);
        sample.VisualStyle.FillEnabled=true;sample.VisualStyle.FillColor=red;
        sample.VisualStyle.FillGradient=new GradientFill(FillKind.LinearGradient,new(8,10),new(12,10),new(8,12),[new(0,red),new(1,red)]);
        simple.ActiveLayer.AddShape(sample);
        LinkedInks.Commit(simple,"Stop",[main],[new(sample,1)],main);
        LinkedInks.Edit(simple,changed);
        Test(sample.VisualStyle.FillGradient.Stops[1].Color==blue&&sample.VisualStyle.FillGradient.Stops[0].Color==red,"Stop linéaire");
        sample.IsVisible=false;sample.IsLocked=true;
        Test(LinkedInks.Matches(simple,[],3,blue,true,true,true,true,false,false).Length==0&&
            LinkedInks.Matches(simple,[],1,blue,true,true,true,false,true,false).Length==0&&
            LinkedInks.Matches(simple,[sample],0,blue,true,true,true,true,true,true).Length==1,"Masquage, verrous, sélection");
        LinkedInks.Restore(simple,[]);
        Test(simple.InkWarning!=null&&sample.VisualStyle.FillGradient.Stops[1].Key==null&&sample.VisualStyle.FillGradient.Stops[1].Color==blue,"Secours local");
        var slots=LinkedInks.Matches(doc,[group],2,red,true,true,true,false,false,false);
        Test(slots.Length==1,"Portée groupe");
        LinkedInks.Commit(doc,"Remplacer",doc.GlobalColors,slots,null,blue);doc.History.Undo();
        Test(gradient.VisualStyle.FillGradient.Stops[1].Color==red,"Annuler remplacement");doc.History.Redo();
        _selectionService.ReplaceSelection([a]);RedrawShapes();await shot("liaisons");
        string path=FileAt("couleurs.odl");
        OdlPathPickerForTests=(_,_)=>Task.FromResult<string?>(path);
        Test(await SaveDocumentAsync(true),"Sauvegarde");
        await CloseCurrentDocumentAsync();await OpenOdlProjectAsync(path);
        var restored=(Document)_viewModel!.Document;
        Test(restored.GlobalColors.Length==2&&LinkedInks.All(restored).Count(s=>s.Read().Key?.Id==main.Id)==4,"Réouverture V9");
        save("relecture",restored.GlobalColors);
        var batch=new Document();
        for(int i=0;i<100;i++){var r=new RectangleShape(new Core.Point(i+1,2),1,1);r.VisualStyle.FillEnabled=true;batch.ActiveLayer.AddShape(r);}
        LinkedInks.Commit(batch,"Lot",[main],LinkedInks.All(batch).Where(s=>s.Channel==-2),main);
        watch.Restart();LinkedInks.Edit(batch,changed);watch.Stop();
        Test(batch.ActiveLayer.Shapes.All(s=>s.VisualStyle.FillColor==blue),"100 objets");batch.History.Undo();
        Test(batch.ActiveLayer.Shapes.All(s=>s.VisualStyle.FillColor==red),"Une annulation pour 100 objets");batch.History.Redo();
        save("lot100Ms",watch.Elapsed.TotalMilliseconds);
    }
}
