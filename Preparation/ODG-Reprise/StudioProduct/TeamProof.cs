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
    private async Task DistributionProof(string root,string folder,Func<string,Window,Task> capture,Action<string> note)
    {
        var driver=new DriverCard(Guid.NewGuid(),"Pilote de démonstration",Country:"FR");
        var team=new TeamCard(Guid.NewGuid(),"Apex Racing","APX","#CB354E","#F9C456","","GT",[driver.Id]);
        var book=new CrewBook([driver],[team]);
        var pmr=Path.Combine(folder,"Simulation","ProjectMotorRacing","mods");
        var acr=Path.Combine(folder,"Simulation","Rally");
        Directory.CreateDirectory(pmr);
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(pmr)!,"gameSettings.xml"),"<settings/>");
        async Task<Shipment> Sample(string file,int index,string destination)
        {
            var doc=(await new OdlFileStore().LoadAsync(file)).Project.Document;
            var p=doc.Livery!;
            var v=p.Variants[index];
            return new(new(Guid.NewGuid(),team.Id,p.Game,p.VehicleClass,p.Vehicle,v.Number,driver.Id,
                index==0?"#D6384A":"#57A6E5",file,v.VariantId,v.Name,p.GuideHash,doc.OdlId)){Root=destination};
        }
        var file=Path.Combine(root,"local027","Temoins","PMR","ODL027-PMR.odl");
        var first=await Sample(file,0,pmr);
        var second=new Shipment(first.Row with{Id=Guid.NewGuid(),Number="07",Color="#57A6E5"}){Root=pmr};
        var rally=await Sample(Path.Combine(root,"local027","Temoins","Rally","ODL027-Rally.odl"),0,acr);
        try{await InspectShipment(rally,book);throw new IOException("Destination absente acceptée");}
        catch(IOException ex) when(ex.Message=="Dossier manquant"){note("Destination absente détectée");}
        Directory.CreateDirectory(Path.Combine(acr,"Liveries",rally.Row.Vehicle));
        Shipment[] set=[first,second,rally];
        var run=DistributionDialog(this,book,set,false,folder);
        var win=OwnedWindows.Single(w=>w.IsDialog);
        async Task Wait(Func<bool> done)
        {
            for(int i=0;i<1200;i++)
            {
                if(run.IsCompleted){await run;throw new IOException("Fenêtre fermée");}
                if(done())return;
                await Task.Delay(100);
            }
            throw new IOException("Délai dépassé · "+string.Join(" ",win.GetVisualDescendants().OfType<TextBlock>().Select(t=>t.Text)));
        }
        void Click(Button b)=>b.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Button Find(string id)=>win.GetVisualDescendants().OfType<Button>().Single(b=>b.Name==id);
        async Task Submit()
        {
            Click(Find("PrepareDistribution"));
            await Wait(()=>win.OwnedWindows.Any(w=>w.IsDialog));
            await Task.Delay(300);
            var dialog=win.OwnedWindows.Single(w=>w.IsDialog);
            Click(dialog.GetVisualDescendants().OfType<Button>().First(b=>b.Classes.Contains("workshop-command")));
            await Wait(()=>((Control)win.Content!).IsEnabled);
        }
        await Wait(()=>((Control)win.Content!).IsEnabled);
        if(set.Any(s=>!s.Ready))throw new IOException(string.Join(" / ",set.Select(s=>s.State)));
        note("Préflight des deux profils OK");
        await capture("Installation",win);
        await Submit();
        note(string.Join(" / ",set.Select(s=>s.State)));
        if(first.Receipt==null||rally.Receipt==null||second.Receipt!=null)throw new IOException("Doublon ou installation");
        var hash=LiveryDelivery.Fingerprint(first.Destination);
        Click(Find("RecheckDistribution"));
        await Wait(()=>((Control)win.Content!).IsEnabled);
        if(second.Ready||!second.Occupied||hash==null)throw new IOException("Conflit non détecté");
        note("Paquet PMR occupé ignoré");
        await capture("Conflit",win);
        Click(Find("PackTab"));
        await capture("Pack",win);
        await Submit();
        var path=Path.Combine(folder,"Apex Racing.zip");
        using var zip=System.IO.Compression.ZipFile.OpenRead(path);
        foreach(var entry in zip.Entries)note(entry.FullName);
        if(zip.GetEntry("Installation.txt")==null||zip.Entries.Count(e=>e.Name.EndsWith(".zip"))!=2||
            !zip.Entries.Any(e=>e.Name=="livery.json")||hash!=LiveryDelivery.Fingerprint(first.Destination))
            throw new IOException("Contenu du pack incorrect");
        note("Pack relu et paquet installé préservé");
        win.Close();await run;
    }

    private async Task FleetProof(string root,string folder,Func<string,Window,Task> capture,Action<string> note)
    {
        PersonalLibraryRootOverride=Path.Combine(folder,"Profil","Demo");
        var drivers=new[]{"Luc Martin","Sara Conti","Jan Keller"}.Select((name,i)=>
            new DriverCard(Guid.NewGuid(),name,Country:new[]{"FR","IT","DE"}[i])).ToArray();
        var ids=drivers.Select(m=>m.Id).ToArray();
        var team=new TeamCard(Guid.NewGuid(),"Apex Racing","APX","#CB354E","#F9C456","Horizon","GT",ids);
        var rally=new CsvCar(Guid.NewGuid(),"Duo Alpes","14",CrewMode.Rally,ids[..2],team.Id,"Rallye","Horizon");
        var enduro=new CsvCar(Guid.NewGuid(),"Endurance","21",CrewMode.Endurance,ids,team.Id,"GT","Horizon");
        var book=new CrewBook(drivers,[team],[rally,enduro]);
        book.Store(Path.Combine(PersonalLibrary.Root,"equipages-v1.json"),false);
        var list=new System.Collections.Generic.List<Entry>();
        foreach(var file in new[]{Path.Combine(root,"local030","proof3","Ecurie.odl")}
            .Concat(Directory.GetFiles(Path.Combine(root,"local027","Temoins"),"*.odl",SearchOption.AllDirectories)
                .Where(x=>!x.EndsWith("-LMU.odl"))))
        {
            var doc=(await new OdlFileStore().LoadAsync(file)).Project.Document;
            var p=doc.Livery!;
            var car=WorkshopCatalog.Resolve(p.Game,p.VehicleClass,p.Vehicle);
            note(p.Game+" "+p.Vehicle+" "+p.VehicleClass);
            try{CheckEntry(car,doc);}catch(Exception ex){note(ex.Message);continue;}
            for(int i=0;i<(p.Game=="lmu"?2:1);i++)
            {
                var v=p.Variants.ElementAtOrDefault(i);
                list.Add(new(Guid.NewGuid(),team.Id,p.Game,car.Category,p.Vehicle,v?.Number??(list.Count+12).ToString(),
                    i==1?enduro.Id:p.Game=="acr"?rally.Id:ids[list.Count%3],
                    new[]{"#E43849","#37AA70","#489AF5","#E5A526"}[list.Count%4],file,v?.VariantId,v?.Name,p.GuideHash,doc.OdlId));
            }
        }
        list=list.Select(row=>row with{Identity=row.Snapshot(book)}).ToList();
        WriteFleet(list.ToArray(),File.GetLastWriteTimeUtc(FleetFile));
        var rows=ReadFleet();
        if(rows[0].Number!="07"||!rows.Select(x=>x.Id).SequenceEqual(list.Select(x=>x.Id)))throw new IOException("Relecture");
        var window=LiveryDialog(CrewLibraryTitle,out _);
        window.Width=1330;window.Height=920;
        window.Content=LibraryPage(window,3);
        _=window.ShowDialog(this);
        await Task.Delay(500);
        var search=window.GetVisualDescendants().OfType<TextBox>().Single(x=>x.Name=="FleetSearch");
        search.Text="07";await Task.Delay(150);
        if(window.GetVisualDescendants().OfType<CheckBox>().Count()!=2)throw new IOException("Filtre 07");
        search.Text="";await Task.Delay(150);
        window.GetVisualDescendants().OfType<CheckBox>().Single(x=>x.Name=="FleetAll").IsChecked=true;
        await capture("Ecuries",window);
        var exports=Path.Combine(folder,"Exports");
        Directory.CreateDirectory(exports);
        var states=new System.Collections.Generic.Dictionary<Guid,string>();
        foreach(int mode in new[]{2,0,1})
        {
            states.Clear();
            var task=ReviewEntries(window,book,rows,mode,states,_=>{},exports);
            while(states.Count<rows.Length&&!task.IsCompleted)await Task.Delay(200);
            if(task.IsCompleted)await task;
            var dialog=window.OwnedWindows.Single(w=>w.IsDialog);
            foreach(var row in rows)note(row.Game+" "+row.Number+" "+states[row.Id]);
            if(mode!=2)await capture(mode==0?"Comparaison":"Export",dialog);
            if(mode==1)
            {
                var button=dialog.GetVisualDescendants().OfType<Button>().Single(x=>x.Name=="FleetApply");
                button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                while(!dialog.IsEnabled)await Task.Delay(200);
                foreach(var row in rows)note("Export "+row.Game+" "+states[row.Id]);
                int count=Directory.GetDirectories(exports).Length;
                note("Dossiers vérifiés "+count);
                if(count<2||rows.Where(r=>states[r.Id]=="Prêt").Select(r=>r.Game).Distinct().Count()<2)
                    throw new IOException("Export multisimulateur insuffisant");
                await capture("Bilan",dialog);
            }
            dialog.Close();await task;
        }
        window.Close();
        WriteFleet(rows[1..],File.GetLastWriteTimeUtc(FleetFile));
        if(!File.Exists(rows[0].File)||ReadFleet().Length!=rows.Length-1)throw new IOException("Retrait");
        note("Retrait et projet préservé OK");
    }

    private async Task TeamProof(string sample,string folder,Func<string,Window,Task> capture,Action<string> note)
    {
        void Require(bool ok,string label){if(!ok)throw new IOException(label);note(label+" OK");}
        OdlMessageForTests=(_,text)=>throw new IOException(text);
        OdlConfirmForTests=(_,_)=>Task.FromResult(true);
        var path=Path.Combine(folder,"Source.odl");
        File.Copy(sample,path);
        await OpenOdlProjectAsync(path);
        var d=(Document)_viewModel!.Document;
        var p=d.Livery!;
        note(p.Game+" "+p.Vehicle);
        var ink=GlobalInk.New("Bande","#FFA030");
        d.GlobalColors=[..d.GlobalColors,ink];
        var layer=new Layer("Décoration commune");
        d.AddLayer(layer);
        var page=d.PageBounds;
        var band=new RectangleShape(new Core.Point(page.Width*.1,page.Height*.32),page.Width*.8,page.Height*.18);
        band.VisualStyle.FillEnabled=true;band.VisualStyle.FillColor=VectorColor.Parse(ink.Hex);
        band.VisualStyle.FillKey=ink.Key;
        layer.AddShape(band);
        var title=new TextShape(new Core.Point(page.Width*.15,page.Height*.14),"{numero}   {pilote}","Arial",page.Width*.05,true);
        title.VisualStyle.FillEnabled=true;
        title.VisualStyle.FillColor=VectorColor.Parse("#08235B");
        layer.AddShape(title);
        var drivers=new[]{"Luc Martin","Sara Conti","Jan Keller"}.Select((name,i)=>
            new DriverCard(Guid.NewGuid(),name,Country:new[]{"FR","IT","DE"}[i])).ToArray();
        var team=new TeamCard(Guid.NewGuid(),"Apex","APX","#111111","#EEEEEE","Horizon","GT",drivers.Select(m=>m.Id).ToArray());
        var colors=new[]{"#F14237","#28AE77","#407DF0"};
        var book=new CrewBook(drivers,[team]);
        var cars=drivers.Select((m,i)=>SetTeamInk(CsvVariant(book,new CsvCar(Guid.NewGuid(),m.Display,
            new[]{"07","21","38"}[i],CrewMode.Solo,[m.Id],team.Id,"GT","Horizon"),null),ink.Id,colors[i])).ToList();
        d.Livery=p with{Variants=cars.ToArray()};
        byte[] Paint(Document doc,int index)=>CaptureLiveryPaint(doc,doc.Livery!,null,256,256,doc.Livery!.Variants[index],applyUvPadding:false);
        Require(!Paint(d,0).SequenceEqual(Paint(d,1))&&!Paint(d,1).SequenceEqual(Paint(d,2)),"Couleurs distinctes");
        var third=Paint(d,2);
        ChangeVariant(d,d.Livery,cars,2,"Dissocier");
        Require(third.SequenceEqual(Paint(d,2)),"Rendu identique après dissociation");
        var before=Enumerable.Range(0,3).Select(i=>Paint(d,i)).ToArray();
        band.DocumentTransform=DocumentAffine.Translation(0,page.Height*.16);
        for(int i=0;i<3;i++)Require(before[i].SequenceEqual(Paint(d,i))==(i==2),"Propagation "+i);
        var store=new OdlFileStore();
        string file=Path.Combine(folder,"Ecurie.odl");
        await store.SaveAsync(file,TakeSnapshot(d),null);
        var read=(await store.LoadAsync(file)).Project.Document;
        var project=read.Livery!;
        Require(project.Variants[0].Number=="07"&&project.Variants[2].Detached,"07 et dissociation");
        foreach(var i in Enumerable.Range(0,3))
            Require(project.Variants[i].Crew!.Members[0]==drivers[i]&&Paint(d,i).SequenceEqual(Paint(read,i)),"Relecture "+i);
        var exports=Path.Combine(folder,"Exports");
        Directory.CreateDirectory(exports);
        foreach(var car in project.Variants)
            note(await ExportTeamMember(read,project,LiveryGames.Get(project),car,exports,null,null,"{numero}"));
        Require(Directory.GetDirectories(exports).Length==3,"Trois dossiers");
        OnLiveryVariants(null,new Avalonia.Interactivity.RoutedEventArgs());
        await Task.Delay(600);
        var window=OwnedWindows.Single(w=>w.IsDialog);
        void Click(string caption)
        {
            var button=window.GetVisualDescendants().OfType<Button>().First(b=>b.Content?.ToString()==caption||
                b.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text==caption));
            button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        }
        Click("Produire une écurie…");
        await Task.Delay(500);
        var field=window.GetVisualDescendants().OfType<TextBox>().First(t=>t.Name=="ProductionNumber");
        Require(field.Text=="07","Numéro du tableau");
        field.Text="007";await Task.Delay(150);
        field.Text="07";await Task.Delay(150);
        Click("Vérifier");
        await capture("Tableau",window);
        Click("Comparer…");await Task.Delay(600);
        var compare=window.OwnedWindows.Single(w=>w.IsDialog);
        await capture("Comparaison",compare);
        compare.Close();window.Close();
        note("Captures OK");
    }
}
