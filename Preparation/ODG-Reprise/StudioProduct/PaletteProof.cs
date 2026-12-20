// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Interactivity;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Views;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;
public partial class MainWindow
{
    async Task PaletteProof(string mode,Func<string,Task> shot,Action<string> note,Action<string,object> save)
    {
        void Test(bool ok,string s){if(!ok)throw new IOException(s);note("OK "+s);}
        OdlMessageForTests=(_,text)=>throw new IOException(text);
        OdlConfirmForTests=(_,_)=>Task.FromResult(true);
        var dir=Studio007Start.Proof!;
        bool studio=mode=="pal-studio";
        if(studio)await CreateStudio007("ac-ks-corvette-c7-stingray");else await NewProjectAsync();
        var panel=_colorsPanel!;
        var doc=(Document)_viewModel!.Document;
        var store=PersonalPaletteStore.ForCurrentProfile();
        DockShell.ShowPanel("colors");
        await Task.Delay(500);
        void Show(params int[] indexes){for(int i=0;i<7;i++)panel.Reveal(i,indexes.Contains(i));}
        if(mode=="pal-extra"){
            var legacy=Path.Combine(dir,"version1.json");
            File.WriteAllText(legacy,System.Text.Json.JsonSerializer.Serialize(new{Version=1,Palettes=new[]{new{Id=Guid.NewGuid().ToString("N"),Name="V1",Colors=new[]{"#abcdef","#80ABCDEF"}}}}));
            store.Merge(legacy,true);
            Test(store.List().Single(p=>p.Name=="V1").Colors.SequenceEqual(new[]{"#ABCDEF","#80ABCDEF"}),"Lecture v1");
            var pixels=ImagePixels.FromRgba(3,1,[1,2,3,0,255,0,0,128,255,0,0,128]);
            await panel.Extract(pixels);
            Test(panel.Extracted.SequenceEqual(new[]{"#80FF0000"}),"Alpha et transparence");
            var path=Environment.GetEnvironmentVariable("ODL_DDS_AC");
            Test(File.Exists(path),"DDS disponible");
            var watch=Stopwatch.StartNew();
            await panel.Extract(null,path);
            Test(panel.Extracted.Length==8,"DDS 8 nuances");
            save("dds",new{panel.Extracted,ms=watch.ElapsedMilliseconds});
            return;
        }
        var page=doc.PageBounds;
        var mid=new Core.Point(page.Width*.5,page.Height*.5);
        if(!studio)
        {
            Show(0,1,3);
            var hex="#AE233D #23AE94 #233DAE #FAD98A #D46314 #3192CE #6A3655 #202D37 #FEF7DA #039879 #900972 #CDE820".Split(' ');
            var pixels=ImagePixels.FromRgba(240,180,Enumerable.Range(0,240*180).SelectMany(n=>{
                var c=VectorColor.Parse(hex[n/240/60*4+n%240/60]);return new byte[]{c.R,c.G,c.B,255};
            }).ToArray());
            panel.Create(hex[..4]);panel.Append(["#80ABCDEF"]);
            panel.EditShades(v=>v[2]=("#233DAE","Bleu",v[2].Id));panel.MoveShade(2,0);
            panel.Change(p=>p with{Favorite=true,Category="Atelier"});
            var row=panel.Current!;
            var file=Path.Combine(dir,"palette.odlpalette.json");
            store.ExportOne(file,row);store.Merge(file,false);store.Merge(file,true);
            Test(store.List().Any(x=>x.Favorite&&x.ShadeNames[0]=="Bleu"&&x.Colors.Last()=="#80ABCDEF"&&x.ShadeIds.SequenceEqual(row.ShadeIds)),"JSON, alpha, ordre et noms");
            var invalid=Path.Combine(dir,"invalide.json");File.WriteAllText(invalid,"{}");
            int before=store.List().Length;
            try{store.Merge(invalid,true);}catch(InvalidDataException){}
            Test(store.List().Length==before,"Archive invalide");
            await shot("panel");
            Show(6);
            Test(panel.CountBox.Value==8,"8 par défaut");panel.CountBox.Value=12;
            var timer=Stopwatch.StartNew();await panel.Extract(pixels);long ms=timer.ElapsedMilliseconds;
            Test(panel.Extracted.Order().SequenceEqual(hex.Order()),"12 aplats exacts");
            await shot("extraction");panel.Create(panel.Extracted);
            Show(5);panel.SetInk(hex[0]);
            for(int i=0;i<6;i++){
                panel.Kind.SelectedIndex=i;panel.RefreshWheel();
                Test(panel.Proposal.Length==new[]{2,3,3,3,4,4}[i],"Harmonie "+i);
                if(i==0)Test(panel.Proposal[1]=="#23AE94","Complémentaire");
                if(i==2)Test(panel.Proposal.SequenceEqual(new[]{"#AE233D","#3DAE23","#233DAE"}),"Triade");
                save("harmonie"+i,panel.Proposal);
            }
            panel.SetInk("#AB5072");panel.Kind.SelectedIndex=4;await shot("wheel");panel.Create(panel.Proposal);
            var image=new ImageShape(pixels,mid);doc.ActiveLayer.AddShape(image);doc.NotifyModified();RedrawShapes();
            var sampled=SampleComposite(mid);
            Test(sampled.HasValue&&hex.Contains(sampled.Value.ToHex()),"Prélèvement composite "+sampled);
            KeepSample(sampled!.Value);KeepSample(sampled.Value);
            Test(panel.Ink==sampled.Value.ToHex()&&CompactColorPickerControl.RecentColors.Colors.Count(x=>x==panel.Ink)==1,"Pipette sans doublon");
            save("extraction",new{ms,hex=panel.Extracted,prelevement=panel.Ink});
        }
        else{
            Test(store.List().Any(p=>p.Favorite&&p.Colors.Last()=="#80ABCDEF"&&p.ShadeNames.First()=="Bleu"),"Redémarrage");
            Show(3);
            for(int i=0;i<350&&_studio007!.Received<1;i++)await Task.Delay(70);
            Test(_studio007!.Received>0,"Studio");
        }
        var box=new RectangleShape(mid,page.Width*.94,page.Height*.94,name:"Essai palette");
        box.VisualStyle.FillEnabled=true;box.VisualStyle.FillColor=VectorColor.Black;
        doc.ActiveLayer.AddShape(box);doc.NotifyModified();
        _selectionService.ReplaceSelection([box]);_shapeProperties!.Refresh();
        ApplyFinish(doc,[box.Id],CarFinish.Presets[0]);
        if(studio){
            for(int i=0;i<300&&_studio007!.FinishRevision==0;i++)await Task.Delay(60);
            Test(_studio007!.FinishRevision>0,"Brillant reçu");
            await Task.Delay(500);
        }
        int revision=_studio007?.FinishRevision??0;
        int sent=_studio007?.Sent??0;
        string color=studio?store.List().First(p=>p.Favorite).Colors[0]:panel.Ink;
        if(!studio){
            KeepSample(VectorColor.Parse(color));
            Test(box.VisualStyle.FillColor==VectorColor.Black,"Pipette non destructive avec sélection");
        }
        var timer2=Stopwatch.StartNew();
        if(studio){
            var selector=panel.GetLogicalDescendants().OfType<ComboBox>().Single(b=>b.Name=="PersonalPalettesSelector");
            selector.SelectedItem=selector.Items.Cast<ColorPalette>().First(p=>p.Favorite);
            await Task.Delay(120);
            var swatches=panel.GetLogicalDescendants().OfType<StackPanel>().Single(b=>b.Name=="PersonalPaletteSwatches");
            Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(swatches).OfType<Button>().First(b=>b.Tag as string==color).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        else panel.ApplyPaletteColor(color);
        long apply=timer2.ElapsedMilliseconds;
        Test(box.VisualStyle.FillColor.ToHex()==color&&doc.Finishes!.Values[box.Id].Kind==FinishKind.Gloss,"Couleur et brillant");
        if(studio){
            var pane=_studio007!;
            for(int i=0;i<300&&pane.Received<=sent;i++)await Task.Delay(60);
            await Task.Delay(550);
            save("changementRvb",new{revision,apres=pane.FinishRevision,sent,pane.Received,pane.TextureMs});
            Test(pane.Received>sent&&pane.FinishRevision==revision,"Texture seule sans recomposition des cartes");
        }
        doc.History.Undo();Test(box.VisualStyle.FillColor==VectorColor.Black,"Annuler");
        doc.History.Redo();Test(box.VisualStyle.FillColor.ToHex()==color,"Rétablir");
        ApplyFinish(doc,[box.Id],CarFinish.Presets[2]);
        Test(box.VisualStyle.FillColor.ToHex()==color,"Mat conserve couleur");
        save("application",new{apply,color});
        if(studio){
            _selectionService.ReplaceSelection([]);RedrawShapes();await Task.Delay(850);
            var pane=_studio007!;
            for(int i=0;i<300&&pane.Received!=pane.Sent;i++)await Task.Delay(80);
            Test(pane.Received==pane.Sent&&pane.Received>1&&pane.Error==null,"Texture synchronisée");
            pane.View("avant");await Task.Delay(650);await shot("studio-palette");
            save("studio",new{pane.Received,pane.TextureMs,pane.Hash});return;
        }
        var project=Path.Combine(dir,"mat.odl");
        OdlPathPickerForTests=(_,_)=>Task.FromResult<string?>(project);
        Test(await SaveDocumentAsync(true),"Sauvegarde");
        await CloseCurrentDocumentAsync();await OpenOdlProjectAsync(project);
        doc=(Document)_viewModel!.Document;
        Test(doc.Finishes!.Values[box.Id].Kind==FinishKind.Matte&&doc.Layers.SelectMany(x=>x.Shapes).Single(x=>x.Id==box.Id).VisualStyle.FillColor.ToHex()==color,"Réouverture");
        save("relecture",true);
    }
}
