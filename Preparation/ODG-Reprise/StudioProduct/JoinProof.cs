// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.VisualTree;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private async Task JoinProof(string file,string folder,Func<string,Window,Task> capture,Action<string> note)
    {
        void Test(bool ok,string text){if(!ok)throw new IOException(text);note("OK "+text);}
        OdlMessageForTests=(_,text)=>throw new IOException(text);
        OdlConfirmForTests=(_,_)=>Task.FromResult(true);
        await OpenOdlProjectAsync(file);
        var doc=(Document)_viewModel!.Document;
        var p=doc.Livery!;
        var source=doc.Layers.SelectMany(l=>l.Shapes).First(s=>s.Name=="Rectangle 1");
        void Select(IShape s){_selectionService.ReplaceSelection([s]);RefreshAfterHistory();}
        Window Dialog(bool editing)
        {
            ExtendUv(editing);
            return OwnedWindows.Single(w=>w.IsDialog);
        }
        Action<double,double> Click(Window window)=>(Action<double,double>)window.GetVisualDescendants().OfType<Canvas>().Single(c=>c.Name=="SeamAtlas").Tag!;
        async Task Apply(Window window)
        {
            await Task.Delay(350);
            var button=window.GetVisualDescendants().OfType<Button>().Single(b=>b.Name=="JoinApply");
            if(!button.IsEnabled)throw new IOException(string.Join(" ",window.GetVisualDescendants().OfType<TextBlock>().Select(t=>t.Text)));
            button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            await Task.Delay(450);
        }
        if(p.Game=="studio3d")
        {
            var pane=_studio007??throw new IOException("Studio absent");
            async Task Sync(int prior)
            {
                for(int n=0;n<250&&(pane.Received<=prior||pane.Sent!=pane.Received);n++)await Task.Delay(100);
                Test(pane.Received>prior&&pane.Received==pane.Sent,"Studio "+pane.Received+" "+pane.Error);
            }
            await Sync(0);
            var prior=pane.Received;
            Select(source);
            var view=Dialog(false);await Task.Delay(300);
            var pick=Click(view);
            var uv=GetUvCoverage(doc,p,RasterSize(p))??throw new IOException("UV indisponibles");
            Test(uv.UsesMesh,"maillage confirmé");
            pick(2610,2207);pick(2640,2216);
            await Task.Delay(650);
            if(pane.SeamDraft==null)
            {
                note("Désignation des segments");
                view.GetVisualDescendants().OfType<Expander>().First().IsExpanded=true;
                await Task.Delay(300);
                view.GetVisualDescendants().OfType<Button>().Single(b=>b.Name=="JoinSegments").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                pick(2625,2170);pick(2605,2250);pick(2643,2170);pick(2623,2250);
                await Task.Delay(700);
            }
            await capture("BMW-UV",view);
            Test(pane.SeamDraft!=null,"aperçu valide");
            await Sync(prior);
            view.Position=new Avalonia.PixelPoint(12,65);
            await capture("Studio",DesktopFrame);
            view.Close(false);return;
        }
        var previous=doc.Layers.SelectMany(l=>l.Shapes).OfType<LinkedCloneShape>().First(c=>c.SourceId==source.Id);
        Select(previous);
        Test(SelectedJoin() is {State:null},"ancien raccord lié sans masque source");
        ChangeJoin(true);
        Select(source);
        var dialog=Dialog(false);
        await Task.Delay(300);
        await capture("Raccord",dialog);
        var click=Click(dialog);
        click(1690,3151);await capture("Source",dialog);
        click(1690,3179);await capture("Pieces",dialog);
        dialog.GetVisualDescendants().OfType<Button>().Single(b=>b.Name=="JoinFocus").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await capture("Apercu",dialog);
        await Apply(dialog);
        var join=SelectedJoin()??throw new IOException("Création");
        Test(join.State!=null&&join.Copy is LinkedCloneShape,"deux désignations et validation");
        await capture("Confinement",DesktopFrame);
        var edit=Dialog(true);await Task.Delay(300);
        edit.GetVisualDescendants().OfType<Expander>().First().IsExpanded=true;
        await Task.Delay(200);
        edit.GetVisualDescendants().OfType<NumericUpDown>().Skip(1).First().Value=1;
        await capture("Modification",edit);
        await Apply(edit);
        join=SelectedJoin()!;
        Test(join.State?.X==1,"modification");
        doc.History.Undo();Test(doc.Livery!.LayerSettings!.Any(s=>s.Join?.X==0),"annuler");
        doc.History.Redo();Test(doc.Livery!.LayerSettings!.Any(s=>s.Join?.X==1),"rétablir");
        Select(join.Copy);
        var color=source.VisualStyle.FillColor;
        source.VisualStyle.FillColor=VectorColor.Parse("#FA3434");
        Test(join.Copy.VisualStyle.FillColor.Equals(source.VisualStyle.FillColor),"couleur liée");
        source.VisualStyle.FillColor=color;
        var store=new OdlFileStore();
        string output=Path.Combine(folder,"controle.odl");
        await store.SaveAsync(output,TakeSnapshot(doc),null);
        var read=(await store.LoadAsync(output)).Project.Document;
        var project=read.Livery!;
        Test(project.LayerSettings!.Any(s=>s.Join?.X==1),"persistance");
        byte[] Mask(ILayer layer)
        {
            var m=doc.Livery!.Settings(layer).Composition!.Mask;
            return RasterUvCoverage.ResizeAlpha(((ImageShape)layer.Shapes.Single(s=>s.Id==m)).AvailablePixels!,4096,4096);
        }
        var a=Mask(join.Basis);var b=Mask(join.Target);
        for(int i=0;i<a.Length;i++)if(a[i]!=0&&b[i]!=0)throw new IOException("Chevauchement");
        Test(a[3151*4096+1690]>0&&b[3179*4096+1690]>0&&a[3160*4096+1690]==0&&b[3160*4096+1690]==0,"masques disjoints et espace libre");
        var profile=LiveryGames.Get(project);
        var errors=PrepareLiveryOutput(read,project,profile,null,out var paint,out var regions,out var patch);
        if(errors.Count>0)throw new IOException(string.Join(" ",errors));
        var files=EncodeLivery(profile,project,paint!,regions,null,patch);
        var dir=LiveryDelivery.Export(folder,files);
        LiveryDelivery.VerifyExport(dir,files);
        note("Export relu "+string.Join(" ",files.Keys));
        ChangeJoin(false);Test(SelectedJoin()?.Copy is not LinkedCloneShape,"dissociation");
        ChangeJoin(true);Test(doc.Layers.Any(l=>l.Id==join.State!.OriginalLayer&&l.Shapes.Contains(source)),"retour du motif original");
    }
}
