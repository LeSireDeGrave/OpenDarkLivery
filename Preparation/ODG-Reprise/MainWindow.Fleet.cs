// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private sealed record Entry(Guid Id,Guid Team,string Game,string Class,string Vehicle,string Number,
        Guid Crew,string Color,string? File=null,Guid? Variant=null,string? VariantName=null,string? Atlas=null,
        Guid? Project=null,string? Sponsor=null,Guid? Ink=null,string? Tint=null,CrewIdentity? Identity=null)
    {
        internal WorkshopVehicle Car=>WorkshopCatalog.Resolve(Game,Class,Vehicle);
        internal string Title=>File==null?"Sans livrée":Path.GetFileNameWithoutExtension(File)+(VariantName==null?"":" · "+VariantName);
        internal CrewIdentity People(CrewBook book,bool latest=false)
        {
            var team=book.Teams.First(t=>t.Id==Team);
            var group=book.Cars?.FirstOrDefault(c=>c.Id==Crew);
            if(!latest&&Identity is {} saved)
                return saved with{Team=saved.Team! with{Logo=team.Logo},Members=saved.Members.Select(m=>
                    m with{Custom=book.Drivers.FirstOrDefault(d=>d.Id==m.Id)?.Custom}).ToArray()};
            return new(group?.Mode??CrewMode.Solo,(group?.Members??[Crew]).Select(id=>
                book.Drivers.FirstOrDefault(d=>d.Id==id)??throw new IOException("Pilote ou équipage absent")).ToArray(),team);
        }
        internal CrewIdentity Snapshot(CrewBook book)
        {
            var crew=People(book,true);
            return crew with{Team=crew.Team! with{Logo=null},Members=crew.Members.Select(m=>m with{Custom=null}).ToArray()};
        }
    }
    private string FleetFile=>Path.Combine(PersonalLibrary.Root,"ecuries-v1.json");
    private Entry[] ReadFleet()=>File.Exists(FleetFile)?
        JsonSerializer.Deserialize<Entry[]>(File.ReadAllBytes(FleetFile))??throw new IOException("Écuries illisibles"):[];
    private void WriteFleet(Entry[] entries,DateTime expected)
    {
        Directory.CreateDirectory(PersonalLibrary.Root);
        var tmp=FleetFile+"."+Guid.NewGuid()+".tmp";
        try
        {
            File.WriteAllBytes(tmp,JsonSerializer.SerializeToUtf8Bytes(entries));
            if(File.GetLastWriteTimeUtc(FleetFile)!=expected)throw new IOException("Écuries modifiées. Rouvrez l’onglet.");
            File.Move(tmp,FleetFile,true);
        }
        finally{File.Delete(tmp);}
    }

    private void CheckEntry(WorkshopVehicle car,Document d,string? atlas=null)
    {
        var p=d.Livery??throw new IOException("Ce projet ne contient aucune livrée.");
        // Legacy projects can carry a previous class label. Resolve both technical keys.
        if(p.Game!=car.Game||p.Vehicle!=car.Id||WorkshopCatalog.Resolve(p.Game,p.VehicleClass,p.Vehicle).Key!=car.Key)
            throw new IOException("Simulateur, catégorie ou identifiant du véhicule incompatible.");
        var known=_workshopCatalog.Find(car);
        if(string.IsNullOrEmpty(p.GuideHash)||atlas!=null&&atlas!=p.GuideHash||
            known!=null&&(known.GuideContentKey!=p.GuideHash||known.Width!=p.Width||known.Height!=p.Height)||
            car.Width>0&&car.Game!="ams2"&&(car.Width!=p.Width||car.Height!=p.Height))
            throw new IOException("Gabarit UV incompatible.");
        var uv=LiveryTextures.TechnicalImage(d,p.GuideLayer,p.GuideHash);
        if(uv==null||uv.Width!=p.Width||uv.Height!=p.Height)throw new IOException("Guide UV absent ou altéré.");
    }

    private async Task<(Document Doc,LiveryProject Project,LiveryVariant Variant)> LoadEntry(Entry row,CrewBook book)
    {
        if(row.File==null)throw new IOException("Sans livrée");
        if(!File.Exists(row.File))throw new IOException("Projet introuvable · réassociez la livrée");
        var d=(await new OdlFileStore().LoadAsync(row.File)).Project.Document;
        CheckEntry(row.Car,d,row.Atlas);
        if(row.Project!=d.OdlId)throw new IOException("Projet remplacé · réassociez la livrée");
        var p=d.Livery!;
        var crew=row.People(book);
        var driver=crew.Members[0];
        var v=row.VariantName==null?new LiveryVariant("Écurie "+row.Id.ToString("N")[..8],driver.Display,row.Number,
            driver.Country,book.Cars?.FirstOrDefault(c=>c.Id==row.Crew)?.Sponsor??driver.Sponsor,row.Class,VariantId:row.Id,DisplayName:p.Identity?.Name):
            p.Variants.SingleOrDefault(x=>row.Variant!=null?x.VariantId==row.Variant:x.Name==row.VariantName)
            ??throw new IOException("Variante introuvable");
        int index=Array.IndexOf(p.Variants,v);
        v=v with{Number=row.Number,Driver=driver.Display,Country=driver.Country,Crew=crew,Sponsor=row.Sponsor??v.Sponsor};
        if(row.Ink is Guid key)
        {
            if(!d.GlobalColors.Any(i=>i.Id==key))throw new IOException("Couleur liée absente");
            v=SetTeamInk(v,key,row.Tint);
        }
        p=p with{Variants=index<0?[..p.Variants,v]:p.Variants.Select((x,i)=>i==index?v:x).ToArray()};
        d.Livery=p;
        return(d,p,v);
    }

    private static ComboBox FleetList(IEnumerable<string> names,int index=0,double width=200)=>
        new(){ItemsSource=names.ToArray(),SelectedIndex=index,Width=width};

    private Control FleetPage(Window owner,CrewBook book,Action create,TextBlock warning,Guid? focus)
    {
        var stamp=File.GetLastWriteTimeUtc(FleetFile);
        var entries=ReadFleet();
        var teams=FleetList(book.Teams.Select(t=>t.Name),Math.Max(0,Array.FindIndex(book.Teams,t=>t.Id==focus)),290);
        TeamCard? Team()=>book.Teams.ElementAtOrDefault(teams.SelectedIndex);
        var title=WorkshopHeading("",18);
        var logo=new ContentControl{IsVisible=Team()?.Logo!=null};
        var totals=LiveryLabel("");
        var count=WorkshopSecondary("");
        var search=new TextBox{PlaceholderText="Véhicule, livrée, numéro, pilote ou équipage…",Width=330,Name="FleetSearch"};
        var games=FleetList(LiveryGames.Profiles.Select(g=>g.Name).Prepend("Tous les simulateurs"),0,215);
        var classes=FleetList(["Toutes les catégories"]);
        var chosen=new HashSet<Guid>();
        var status=new Dictionary<Guid,string>();
        var body=new Grid{ColumnDefinitions=new("42,74,157,200,215,205,160"),RowSpacing=4};
        int order=0;
        bool desc=false;
        var buttons=new List<(Button Button,int Min,int Max)>();
        Button Command(string label,Action action,int min=1,int max=int.MaxValue)
        {
            var b=CrewButton(label,action,min==0);
            buttons.Add((b,min,max));
            return b;
        }
        Entry[] Selection()=>entries.Where(e=>chosen.Contains(e.Id)&&e.Team==Team()?.Id).ToArray();
        void Save(Entry[] next)
        {
            WriteFleet(next,stamp);
            entries=next;
            stamp=File.GetLastWriteTimeUtc(FleetFile);
            chosen.RemoveWhere(id=>!entries.Any(e=>e.Id==id));
            ResetFilters();
        }
        void Edit(Entry? old,bool associate=false)
        {
            if(Team() is {} team)EditEntry(owner,book,team,old,associate,e=>{
                status.Remove(e.Id);
                Save(old==null?[..entries,e]:entries.Select(x=>x.Id==e.Id?e:x).ToArray());
            });
        }
        async void Remove()
        {
            var ids=Selection().Select(e=>e.Id).ToHashSet();
            var dialog=LiveryDialog("Retirer les engagements",out var panel);
            dialog.Height=220;
            panel.Children.Add(LiveryLabel($"Retirer {ids.Count} engagement(s) ? Les projets ODL resteront sur le disque."));
            panel.Children.Add(LiveryRow(CrewButton("Retirer",()=>dialog.Close(true),true),CrewButton("Annuler",dialog.Close)));
            if(await dialog.ShowDialog<bool>(owner))
                try{Save(entries.Where(e=>!ids.Contains(e.Id)).ToArray());}catch(Exception e){warning.Text=e.Message;}
        }
        async void Review(int mode)
        {
            try{await ReviewEntries(owner,book,Selection(),mode,status,SaveChanges);Refresh();}
            catch(Exception e){warning.Text=e.Message;}
            void SaveChanges(Entry[] updates)
            {
                var byId=updates.ToDictionary(x=>x.Id);
                Save(entries.Select(x=>byId.GetValueOrDefault(x.Id,x)).ToArray());
            }
        }
        var actions=LiveryRow(Command("+ Ajouter un véhicule",()=>Edit(null),0),
            Command("Associer une livrée",()=>Edit(Selection().Single(),true),1,1),
            Command("Modifier l’affectation",()=>Edit(Selection().Single()),1,1),Command("Retirer",Remove),
            Command("Comparer",()=>Review(0),2),Command("Exporter la sélection",()=>Review(1)),
            Command("Installer la sélection",()=>OpenFleetDistribution(owner,book,Selection(),false)),
            Command("Créer un pack ZIP",()=>OpenFleetDistribution(owner,book,Selection(),true)),
            Command("Actualiser l’identité",()=>Review(2)));
        void ResetFilters()
        {
            classes.ItemsSource=entries.Where(x=>x.Team==Team()?.Id).Select(e=>e.Class).Distinct().Order().Prepend("Toutes les catégories").ToArray();
            classes.SelectedIndex=0;
            games.SelectedIndex=0;
            search.Text="";
            Refresh();
        }
        void Refresh()
        {
            var all=entries.Where(e=>e.Team==Team()?.Id).ToArray();
            title.Text=Team()?.Name??"Créez une équipe pour commencer";
            totals.Text=$"{all.Length} engagements · {all.Select(x=>x.Car.Label).Distinct(StringComparer.OrdinalIgnoreCase).Count()} modèles · {all.Select(x=>x.Game).Distinct().Count()} simulateurs";
            string State(Entry e)=>e.File==null?"Sans livrée":!File.Exists(e.File)?"Projet manquant":status.GetValueOrDefault(e.Id,"À vérifier");
            string Group(Entry e)=>book.Cars?.FirstOrDefault(x=>x.Id==e.Crew)?.Name??"";
            DriverCard[] Drivers(Entry e){try{return e.People(book).Members;}catch(IOException){return [];}}
            string[] Values(Entry e)=>[e.Number,LiveryGames.Get(e.Game).Name,e.Car.Label,e.Title,
                Group(e)+" "+string.Join(" / ",Drivers(e).Select(d=>d.Display)),State(e)];
            var visible=all.Where(e=>(games.SelectedIndex<=0||LiveryGames.Profiles[games.SelectedIndex-1].Id==e.Game)
                &&(classes.SelectedIndex<=0||e.Class==classes.SelectedItem as string)
                &&string.Join(" ",Values(e).Append(e.Class).Append(e.Game)).Contains(search.Text?.Trim()??"",StringComparison.CurrentCultureIgnoreCase))
                .OrderBy(e=>Values(e)[order],StringComparer.CurrentCultureIgnoreCase).ToArray();
            if(desc)Array.Reverse(visible);
            void Count()
            {
                count.Text=$"{visible.Length} / {all.Length} engagements · {chosen.Count} sélectionnés";
                foreach(var (b,min,max) in buttons)b.IsEnabled=Team()!=null&&chosen.Count>=min&&chosen.Count<=max;
            }
            Count();
            body.Children.Clear();body.RowDefinitions.Clear();
            void Line(params Control[] cells)
            {
                int n=body.RowDefinitions.Count;
                body.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                for(int i=0;i<cells.Length;i++)
                {
                    var c=cells[i];Grid.SetColumn(c,i);Grid.SetRow(c,n);
                    c.Margin=new Thickness(4,4,8,4);c.VerticalAlignment=VerticalAlignment.Center;
                    body.Children.Add(c);
                }
            }
            var select=new CheckBox{IsChecked=visible.Length>0&&visible.All(x=>chosen.Contains(x.Id)),Name="FleetAll"};
            ToolTip.SetTip(select,"Tout sélectionner dans les résultats");
            select.IsCheckedChanged+=(_,_)=>{
                foreach(var e in visible)if(select.IsChecked==true)chosen.Add(e.Id);else chosen.Remove(e.Id);
                Refresh();
            };
            Control Header(string name,int i)
            {
                var b=CrewButton(name+(order==i?desc?" ↓":" ↑":""),()=>{desc=i==order&&!desc;order=i;Refresh();});
                b.HorizontalAlignment=HorizontalAlignment.Stretch;
                return b;
            }
            Line(select,Header("N°",0),Header("Simulateur",1),Header("Véhicule",2),Header("Livrée / projet ODL",3),Header("Équipage",4),Header("Préflight",5));
            foreach(var e in visible)
            {
                var v=Values(e);
                var check=new CheckBox{IsChecked=chosen.Contains(e.Id)};
                check.IsCheckedChanged+=(_,_)=>{if(check.IsChecked==true)chosen.Add(e.Id);else chosen.Remove(e.Id);Count();};
                var crew=new StackPanel{Spacing=3};
                if(Group(e)!="")crew.Children.Add(WorkshopSecondary(Group(e)));
                foreach(var d in Drivers(e))crew.Children.Add(LiveryRow(DriverFlag(d,23),LiveryLabel(d.Display)));
                if(crew.Children.Count==0)crew.Children.Add(LiveryLabel("Affectation manquante"));
                var link=LiveryLabel(e.Title);
                ToolTip.SetTip(link,e.File??"Associer une livrée");
                link.DoubleTapped+=async (_,_)=>{
                    if(!File.Exists(e.File)){Edit(e,true);return;}
                    if(owner!=this)owner.Close();
                    await OpenProjectAsync(suppliedPath:e.File);
                };
                var state=LiveryLabel(v[5].Length>48?"À vérifier":v[5]);ToolTip.SetTip(state,v[5]);
                Line(check,LiveryRow(new Border{Width=9,Height=25,CornerRadius=new(2),Background=Avalonia.Media.Brush.Parse(e.Color)},LiveryLabel(e.Number)),
                    LiveryLabel(v[1]),new StackPanel{Children={LiveryLabel(v[2]),WorkshopSecondary(e.Class)}},link,crew,state);
            }
            for(int i=1;i<body.ColumnDefinitions.Count;i++)
            {
                body.ColumnDefinitions[i].MinWidth=65;
                var grip=new GridSplitter{Width=5,HorizontalAlignment=HorizontalAlignment.Left,ResizeDirection=GridResizeDirection.Columns,
                    ResizeBehavior=GridResizeBehavior.PreviousAndCurrent,Opacity=.28};
                Grid.SetColumn(grip,i);Grid.SetRowSpan(grip,body.RowDefinitions.Count);body.Children.Add(grip);
            }
        }
        teams.SelectionChanged+=(_,_)=>{chosen.Clear();logo.IsVisible=Team()?.Logo!=null;logo.Content=CrewIcon(Team()?.Logo,54);ResetFilters();};
        logo.Content=CrewIcon(Team()?.Logo,54);
        games.SelectionChanged+=(_,_)=>Refresh();classes.SelectionChanged+=(_,_)=>Refresh();search.TextChanged+=(_,_)=>Refresh();
        var top=new StackPanel{Spacing=6,Children={
            WorkshopPanel(new StackPanel{Children={LiveryRow(logo,title,totals),LiveryRow(LiveryLabel("Écurie"),teams,CrewButton("+ Nouvelle écurie",create))}},10),
            actions,LiveryRow(search,games,classes,CrewButton("Aucune",()=>{chosen.Clear();Refresh();})),count}};
        var scroll=new ScrollViewer{Content=body,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto};
        Grid.SetRow(scroll,1);
        ResetFilters();
        warning.Text="Chaque engagement conserve son projet, son gabarit UV et son profil d’export. Double-cliquez sur une livrée pour l’ouvrir.";
        return new Grid{RowDefinitions=new("Auto,*"),RowSpacing=6,Children={top,scroll}};
    }

    private (Entry Row,Guid Document)? _fleetPending;
    private async Task LinkCreatedEntry(string path,Document d)
    {
        if(_fleetPending is not {} pending||pending.Document!=d.OdlId)return;
        try
        {
            var row=pending.Row;
            CheckEntry(row.Car,d);
            var stamp=File.GetLastWriteTimeUtc(FleetFile);
            var all=ReadFleet();
            var current=all.SingleOrDefault(x=>x.Id==row.Id);
            if(current==null||current.File!=null||current.Car.Key!=row.Car.Key)throw new IOException("L’engagement a changé. Réassociez le projet.");
            WriteFleet(all.Select(x=>x.Id==row.Id?x with{File=path,Project=d.OdlId,Atlas=d.Livery!.GuideHash}:x).ToArray(),stamp);
            _fleetPending=null;
        }
        catch(Exception ex){await OdlMessage("Projet enregistré · association impossible",ex.Message);}
    }

    private async void EditEntry(Window owner,CrewBook book,TeamCard team,Entry? old,bool associate,Action<Entry> save)
    {
        var dialog=LiveryDialog(associate?"Associer une livrée":old==null?"Ajouter un véhicule":"Modifier l’affectation",out var panel);
        dialog.Height=730;
        var error=LiveryLabel("");
        var profiles=LiveryGames.Profiles.ToArray();
        var game=FleetList(profiles.Select(p=>p.Name),Math.Max(0,Array.FindIndex(profiles,p=>p.Id==old?.Game)),280);
        var category=FleetList([],-1,255);
        var vehicle=FleetList([],-1,510);
        WorkshopVehicle[] cars=[];
        var people=book.Drivers.Select(d=>(d.Id,d.Display)).Concat((book.Cars??[]).Select(c=>(c.Id,c.Name+" · "+c.Number))).ToArray();
        var crew=FleetList(people.Select(x=>x.Item2),Array.FindIndex(people,x=>x.Id==old?.Crew),315);
        crew.PlaceholderText="Pilote ou équipage";
        var number=new TextBox{Text=old?.Number,PlaceholderText="N°",Width=80,MaxLength=32};
        var color=new CompactColorPickerControl{ColorHex=old?.Color??team.Primary};
        var file=LiveryLabel(old?.Title??"Sans livrée");
        var variants=FleetList(["Livrée principale"],0,400);
        variants.IsVisible=false;
        var workshops=_workshops.Pages.Where(w=>w._workshopEditorOpened&&w._viewModel?.Document is Document{Livery:not null}).ToArray();
        var open=workshops.Where(w=>w.TabPath!=null).Select(w=>w.TabPath!).ToArray();
        var paths=open.Concat(_recentFiles.Files).Where(x=>x.EndsWith(".odl",StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var recent=FleetList(paths.Select(x=>(open.Contains(x)?"Ouvert · ":"")+x),-1,520);
        recent.PlaceholderText="Projets ouverts et récents · version enregistrée";
        WorkshopVehicle? Car()=>cars.ElementAtOrDefault(vehicle.SelectedIndex);
        string? path=old?.File,atlas=old?.Atlas,name=old?.VariantName;
        Guid? project=old?.Project,id=old?.Variant;
        LiveryVariant[] choices=[];
        void Clear()
        {
            path=atlas=name=null;project=id=null;variants.IsVisible=false;file.Text="Sans livrée";recent.SelectedIndex=-1;
        }
        void Vehicles()
        {
            var current=profiles.ElementAtOrDefault(game.SelectedIndex);
            cars=[];
            if(current!=null&&category.SelectedItem is string group)
            {
                var snapshot=VehicleCatalog.For(current.Id);
                cars=snapshot.Classes.Where(c=>c.Name==group).SelectMany(c=>c.Cars.Select(x=>WorkshopCatalog.Describe(new(snapshot,c,x))))
                    .Concat(_workshopCatalog.KnownVehicles.Keys.Select(x=>x.Split('/',3)).Where(x=>x.Length==3&&x[0]==current.Id&&x[1]==group)
                        .Select(x=>WorkshopCatalog.Resolve(x[0],x[1],x[2]))).DistinctBy(x=>x.Key).OrderBy(x=>x.Label).ToArray();
            }
            vehicle.ItemsSource=cars.Select(x=>x.Label).ToArray();
            vehicle.SelectedIndex=Array.FindIndex(cars,x=>x.Id==old?.Vehicle);
        }
        void Categories()
        {
            try
            {
                var key=profiles[game.SelectedIndex].Id;
                if(key=="ac")AcGarage.Refresh();
                var groups=VehicleCatalog.For(key).Classes.Select(c=>c.Name)
                    .Concat(_workshopCatalog.KnownVehicles.Keys.Select(x=>x.Split('/',3)).Where(x=>x.Length==3&&x[0]==key).Select(x=>x[1]))
                    .Distinct().Order().ToArray();
                category.ItemsSource=groups;
                category.SelectedIndex=Math.Max(0,Array.IndexOf(groups,old?.Class));
                Vehicles();
            }
            catch(Exception ex){cars=[];vehicle.ItemsSource=null;error.Text=ex.Message;}
        }
        Categories();
        game.SelectionChanged+=(_,_)=>{Clear();Categories();};
        category.SelectionChanged+=(_,_)=>{Clear();Vehicles();};
        vehicle.SelectionChanged+=(_,_)=>Clear();
        game.IsEnabled=category.IsEnabled=vehicle.IsEnabled=!associate;
        variants.SelectionChanged+=(_,_)=>{
            var v=choices.ElementAtOrDefault(variants.SelectedIndex-1);name=v?.Name;id=v?.VariantId;
        };
        async Task Attach(string source)
        {
            panel.IsEnabled=false;
            try
            {
                var car=Car()??throw new IOException("Choisissez le véhicule.");
                var doc=(await new OdlFileStore().LoadAsync(source)).Project.Document;
                CheckEntry(car,doc,old?.Car.Key==car.Key?old.Atlas:null);
                path=source;project=doc.OdlId;atlas=doc.Livery!.GuideHash;
                choices=doc.Livery.Variants;
                variants.ItemsSource=choices.Select(v=>v.Number+" · "+v.Name).Prepend("Livrée principale").ToArray();
                variants.SelectedIndex=old?.File==source&&old.VariantName!=null?1+Array.FindIndex(choices,v=>v.Name==old.VariantName):0;
                variants.IsVisible=choices.Length>0;
                var selected=choices.ElementAtOrDefault(variants.SelectedIndex-1);
                name=selected?.Name;id=selected?.VariantId;
                file.Text=Path.GetFileName(path)+" · "+doc.Livery.Width+" × "+doc.Livery.Height;
                error.Text="";
            }
            catch(Exception ex){error.Text=ex.Message;}
            finally{panel.IsEnabled=true;}
        }
        recent.SelectionChanged+=async (_,_)=>{if(recent.SelectedIndex>=0)await Attach(paths[recent.SelectedIndex]);};
        void Apply(bool create)
        {
            try
            {
                var car=Car()??throw new IOException("Sélectionnez un véhicule.");
                if(crew.SelectedIndex<0||string.IsNullOrWhiteSpace(number.Text))throw new IOException("Renseignez le numéro et l’équipage.");
                if(create)Clear();
                var row=new Entry(old?.Id??Guid.NewGuid(),team.Id,car.Game,car.Category,car.Id,number.Text.Trim(),
                    people[crew.SelectedIndex].Id,VectorColor.Parse(color.ColorHex).ToHex(),path,id,name,atlas,project,old?.Sponsor,
                    old?.Project==project?old?.Ink:null,old?.Project==project?old?.Tint:null);
                save(row with{Identity=old?.Crew==row.Crew&&old.Identity!=null?old.Identity:row.Snapshot(book)});
                dialog.Close();
                if(create)
                {
                    if(owner!=this)owner.Close();
                    var page=NewWorkshopTab(true);
                    page._workshopDraft=new(false){Game=profiles[game.SelectedIndex],Vehicle=car,Category=car.Category,Step=3,FleetRow=row};
                    page.RenderWorkshopCreation();
                }
            }
            catch(Exception ex){error.Text=ex.Message;}
        }
        panel.Children.Add(LiveryRow(WorkshopHeading(team.Name,18),CrewButton("Enregistrer",()=>Apply(false),true),CrewButton("Annuler",dialog.Close)));
        panel.Children.Add(LiveryLabel("Simulateur et catégorie"));
        panel.Children.Add(LiveryRow(game,category));
        panel.Children.Add(LiveryLabel("Véhicule"));panel.Children.Add(vehicle);
        panel.Children.Add(LiveryLabel("Numéro, équipage et couleur distinctive"));
        panel.Children.Add(LiveryRow(number,crew,color));
        panel.Children.Add(WorkshopHeading("Livrée",16));panel.Children.Add(file);panel.Children.Add(variants);
        panel.Children.Add(recent);
        foreach(var page in workshops.Where(w=>w.TabPath==null))
            panel.Children.Add(CrewButton("Enregistrer et associer · "+page.TabName,async ()=>{
                if(await page.SaveDocumentAsync(true)&&page.TabPath is {} saved)await Attach(saved);
            }));
        panel.Children.Add(LiveryRow(CrewButton("Parcourir…",async ()=>{
            try{
                var files=await dialog.StorageProvider.OpenFilePickerAsync(new(){FileTypeFilter=[new("ODL"){Patterns=["*.odl"]}]});
                if(files.FirstOrDefault()?.TryGetLocalPath() is {} source)await Attach(source);
            }catch(Exception ex){error.Text=ex.Message;}
        }),CrewButton("Sans livrée",Clear),CrewButton("Enregistrer et créer une livrée…",()=>Apply(true))));
        panel.Children.Add(error);
        dialog.Opened+=async (_,_)=>{if(associate&&old?.File is {} source&&File.Exists(source))await Attach(source);};
        await dialog.ShowDialog(owner);
    }

    private async Task ReviewEntries(Window owner,CrewBook book,Entry[] rows,int mode,Dictionary<Guid,string> states,
        Action<Entry[]> update,string? parent=null)
    {
        if(mode==1&&(parent??=await PickLiveryDirectory(owner,"Destination des livrées",null))==null)return;
        var title=mode switch{0=>"Comparer les engagements",1=>"Exporter la sélection",_=>"Actualiser l’identité"};
        var window=LiveryDialog(title,out _);
        window.Width=1120;window.Height=740;
        var cards=new WrapPanel();
        var summary=LiveryLabel("Vérification des projets…");
        var ready=new List<(Entry Row,TextBlock Result)>();
        var changes=new List<Func<Entry>>();
        Button apply=null!;
        apply=CrewButton(mode==1?"Exporter":"Appliquer",async ()=>{
            if(mode==2){try{update(changes.Select(f=>f()).ToArray());window.Close();}catch(Exception ex){summary.Text=ex.Message;}return;}
            int ok=0;
            window.IsEnabled=false;
            try
            {
                foreach(var (row,result) in ready)
                {
                    try
                    {
                        var (d,p,v)=await LoadEntry(row,book);
                        var dir=await ExportTeamMember(d,p,LiveryGames.Get(p),v,parent!,null,null,row.Game+"-"+row.Number+"-"+row.Car.Label);
                        result.Text="Export vérifié · "+dir;
                        ok++;
                    }
                    catch(Exception ex){result.Text=states[row.Id]=ex.Message;}
                }
                summary.Text=$"{ok} export(s) vérifié(s) · {ready.Count-ok} échec(s) · {rows.Length-ready.Count} exclu(s)";
                apply.IsVisible=false;
            }
            finally{window.IsEnabled=true;}
        },true);
        apply.Name="FleetApply";apply.IsVisible=mode!=0;apply.IsEnabled=false;
        var top=new StackPanel{Spacing=5,Children={LiveryRow(WorkshopHeading(title,20),apply,CrewButton("Fermer",window.Close)),summary}};
        if(mode==1)top.Children.Add(LiveryLabel(parent+" · Un dossier unique par voiture, sans écrasement. Aucun déploiement en jeu."));
        if(mode==2)top.Children.Add(LiveryLabel("Identités dynamiques de la bibliothèque · choisissez les sponsors et couleurs à appliquer à la production. Les fichiers sources restent inchangés."));
        var scroll=new ScrollViewer{Content=cards};Grid.SetRow(scroll,1);
        window.Content=new Grid{Margin=new Thickness(18),RowDefinitions=new("Auto,*"),RowSpacing=12,Children={top,scroll}};
        var closed=window.ShowDialog(owner);
        foreach(var row in rows)
        {
            if(closed.IsCompleted)return;
            var content=new StackPanel{Spacing=7,Width=305};
            var card=WorkshopPanel(content,14);card.Margin=new Thickness(6);
            cards.Children.Add(card);
            var result=LiveryLabel("");
            var heading=WorkshopHeading("N° "+row.Number+" · "+row.Car.Label,15);
            Grid.SetColumn(heading,1);
            content.Children.Add(new Grid{ColumnDefinitions=new("18,*"),MinHeight=42,Children={
                new Border{Background=Avalonia.Media.Brush.Parse(row.Color),Width=9,Height=28,HorizontalAlignment=HorizontalAlignment.Left},heading}});
            content.Children.Add(WorkshopSecondary(LiveryGames.Get(row.Game).Name+" · "+row.Class));
            content.Children.Add(LiveryLabel(row.Title));
            try
            {
                var people=row.People(book);
                content.Children.Add(LiveryLabel(string.Join(" / ",people.Members.Select(d=>d.Display))));
                var (d,p,v)=await LoadEntry(row,book);
                if(mode==0)
                {
                    var image=new Image{Height=235,Source=VariantThumbnail(d,p,v)};
                    image.DetachedFromVisualTree+=(_,_)=>{(image.Source as IDisposable)?.Dispose();image.Source=null;};
                    var label=WorkshopSecondary("Aperçu 2D · projet enregistré");
#if ODL_STUDIO_PRODUCT
                    var studio=_workshops.Pages.FirstOrDefault(w=>w.TabPath==row.File)?._studio007;
                    if(studio is {Ready:true,Shown:true}&&studio.Doc.OdlId==d.OdlId&&studio.Doc.Livery?.GuideHash==p.GuideHash&&p.Model?.UvConfirmed==true)
                    {
                        try
                        {
                            using var stream=new MemoryStream(await studio.TeamImage(v));
                            var bitmap=new Avalonia.Media.Imaging.Bitmap(stream);
                            (image.Source as IDisposable)?.Dispose();image.Source=bitmap;label.Text="Studio 3D · atelier actif";
                        }
                        catch(Exception){label.Text="Aperçu 2D · Studio indisponible";}
                    }
#endif
                    content.Children.Add(image);content.Children.Add(label);
                    content.Children.Add(LiveryLabel("Repère "+row.Color+" · base "+p.BaseColor));
                }
                if(mode==2)
                {
                    var fresh=row.Snapshot(book);
                    var team=fresh.Team!;
                    var identity=new CheckBox{Content="Équipe et pilotes · "+people.Team!.Name+" → "+team.Name};
                    var sponsor=new CheckBox{Content="Sponsor · "+v.Sponsor+" → "+team.Sponsors};
                    var inks=d.GlobalColors;
                    var ink=FleetList(inks.Select(i=>i.Name+" · "+i.Hex).Prepend("Conserver les couleurs"),0,275);
                    var shade=FleetList(["Principale "+team.Primary,"Secondaire "+team.Secondary],0,275);
                    shade.IsVisible=false;
                    ink.SelectionChanged+=(_,_)=>shade.IsVisible=ink.SelectedIndex>0;
                    content.Children.Add(identity);
                    content.Children.Add(LiveryLabel("→ "+string.Join(" / ",fresh.Members.Select(m=>m.Display+" "+m.Country))));
                    content.Children.Add(sponsor);content.Children.Add(ink);content.Children.Add(shade);
                    changes.Add(()=>row with{Identity=identity.IsChecked==true?fresh:row.Identity,
                        Sponsor=sponsor.IsChecked==true?team.Sponsors:row.Sponsor,
                        Ink=ink.SelectedIndex>0?inks[ink.SelectedIndex-1].Id:row.Ink,
                        Tint=ink.SelectedIndex>0?shade.SelectedIndex==0?team.Primary:team.Secondary:row.Tint});
                }
                else
                {
                    var profile=LiveryGames.Get(p);
                    if(!profile.CanExport)throw new IOException("Profil d’export indisponible");
                    var errors=PrepareLiveryOutputForTarget(d,p,profile,v,null,out _,out _,out _);
                    if(errors.Count!=0)throw new IOException(string.Join(" ",errors));
                    ready.Add((row,result));
                }
                result.Text=states[row.Id]=mode==2?"À vérifier":"Prêt";
            }
            catch(Exception ex){result.Text="Exclu · "+(states[row.Id]=ex.Message);}
            content.Children.Add(result);
        }
        var n=mode==2?changes.Count:ready.Count;
        summary.Text=$"{n} / {rows.Length} engagements disponibles · {rows.Length-n} exclu(s)";
        apply.IsEnabled=n>0;
        await closed;
    }
}
