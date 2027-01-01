// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.VisualTree;
using Avalonia.Platform.Storage;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{

    private sealed record CrewBook(DriverCard[] Drivers,TeamCard[] Teams,CsvCar[]? Cars=null,CsvLink? Link=null)
    {
        public static CrewBook Load(string path)
        {
            if(new FileInfo(path).Length>64*1024*1024)throw new IOException("Bibliothèque trop volumineuse.");
            var book=JsonSerializer.Deserialize<CrewBook>(File.ReadAllBytes(path));
            if(book?.Drivers==null||book.Teams==null||book.Drivers.Any(x=>x?.Valid!=true)
                ||book.Teams.Any(x=>x?.Valid!=true)||book.Drivers.DistinctBy(x=>x.Id).Count()!=book.Drivers.Length
                ||book.Teams.DistinctBy(x=>x.Id).Count()!=book.Teams.Length)
                throw new IOException("Fiches invalides ou en double.");
            foreach(var bytes in book.Drivers.Select(d=>d.Custom).Concat(book.Teams.Select(t=>t.Logo)))
                if(bytes!=null)LiveryTextures.ReadPng(bytes,1024);
            var drivers=book.Drivers.Select(d=>d.Id).ToHashSet();
            var teams=book.Teams.Select(t=>t.Id).ToHashSet();
            var cars=new HashSet<Guid>();
            if(book.Cars?.Any(c=>c==null||c.Members==null||string.IsNullOrWhiteSpace(c.Name)||c.Number==null||c.Sponsor==null||c.Category==null||
                c.Id==Guid.Empty||!cars.Add(c.Id)||!Enum.IsDefined(c.Mode)||c.Members.Length==0||
                c.Mode==CrewMode.Rally&&c.Members.Length!=2||c.Mode==CrewMode.Solo&&c.Members.Length!=1||
                c.Team.HasValue&&!teams.Contains(c.Team.Value)||c.Members.Distinct().Count()!=c.Members.Length||
                c.Members.Any(id=>!drivers.Contains(id)))==true)
                throw new IOException("Équipage incomplet.");
            if(book.Link is {} link&&(string.IsNullOrWhiteSpace(link.File)||link.Baseline==null||link.Cars==null||
                link.Headers==null||link.Mapping==null||link.Headers.Length!=link.Mapping.Length))
                throw new IOException("Liaison CSV incomplète.");
            return book;
        }
        public void Store(string path,bool overwrite)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp=path+"."+Guid.NewGuid()+".tmp";
            try
            {
                File.WriteAllBytes(temp,JsonSerializer.SerializeToUtf8Bytes(this));
                Load(temp);
                File.Move(temp,path,overwrite);
            }
            finally{File.Delete(temp);}
        }
    }

    private static CrewBook MergeBook(CrewBook book,CrewBook other)=>book with{
        Drivers=book.Drivers.Concat(other.Drivers).DistinctBy(x=>x.Id).ToArray(),
        Teams=book.Teams.Concat(other.Teams).DistinctBy(x=>x.Id).ToArray(),
        Cars=(book.Cars??[]).Concat(other.Cars??[]).DistinctBy(x=>x.Id).ToArray()};

    private static async void PickCrewImage(Window owner,TextBlock warning,Action<byte[]> apply)
    {
        try
        {
            var files=await owner.StorageProvider.OpenFilePickerAsync(new(){Title="PNG · 1 024 px maximum",FileTypeFilter=[new("PNG"){Patterns=["*.png"]}]});
            if(files.FirstOrDefault()?.TryGetLocalPath() is not {} path)return;
            if(new FileInfo(path).Length>1048576)throw new IOException("Choisissez une image PNG de 1 Mo maximum.");
            var data=File.ReadAllBytes(path);
            LiveryTextures.ReadPng(data,1024);
            apply(data);
        }
        catch(Exception e){warning.Text=e.Message;}
    }

    private Action? _reloadCrew;
    private void ShowCrewHome()
    {
        var page=LibraryPage(this);
        var screen=WorkshopScreen("Pilotes et équipes",page);
        screen.SizeChanged+=(_,e)=>page.Height=Math.Max(450,e.NewSize.Height-48);
        SetWorkshopScreen(screen);
    }

    private async void OpenCrewBook(Window parent,int tab=-1,DriverCard? source=null,
        Action<DriverCard>? useDriver=null,Action<TeamCard?>? useTeam=null,Action<LiveryVariant>? useCar=null,Func<LiveryProject>? draft=null)
    {
        var dialog=LiveryDialog(CrewLibraryTitle,out _);
        dialog.Width=1150;
        dialog.Height=680;
        dialog.MinWidth=660;
        dialog.Content=LibraryPage(dialog,tab,source,useDriver,useTeam,useCar,parent.Title,draft);
        await dialog.ShowDialog(parent);
    }

    private const string CrewLibraryTitle="Gestion des pilotes et équipes";

    private static Action<string?> CrewFieldError(StackPanel parent,Control input)
    {
        parent.Children.Remove(input);
        var outline=new Border{Child=input,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(4)};
        var message=LiveryLabel("");
        message.FontSize=12;
        message.IsVisible=false;
        parent.Children.Add(outline);
        parent.Children.Add(message);
        return error=>{
            outline.BorderBrush=error==null?null:Avalonia.Media.Brushes.Crimson;
            message.Text=error??"";
            message.IsVisible=error!=null;
            Avalonia.Automation.AutomationProperties.SetHelpText(input,error??"");
        };
    }

    private Control LibraryPage(Window owner,int tab=-1,DriverCard? source=null,
        Action<DriverCard>? useDriver=null,Action<TeamCard?>? useTeam=null,Action<LiveryVariant>? useCar=null,string? origin=null,Func<LiveryProject>? draft=null)
    {
        var path=Path.Combine(PersonalLibrary.Root,"equipages-v1.json");
        var stamp=File.GetLastWriteTimeUtc(path);
        CrewBook book;
        try{book=File.Exists(path)?CrewBook.Load(path):new CrewBook([],[]);}
        catch(Exception e){return WorkshopPanel(LiveryLabel(e.Message));}
        var warning=LiveryLabel("Bibliothèque personnelle · Les modifications restent indépendantes des projets.");
        var search=new TextBox{PlaceholderText="Rechercher…"};
        var results=new StackPanel{Spacing=4};
        var form=new StackPanel{Spacing=8,MaxWidth=840,HorizontalAlignment=HorizontalAlignment.Left};
        var chosen=new HashSet<Guid>();
        var general=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};
        var commands=new WrapPanel();
        var tabs=new WrapPanel();
        var scroll=new ScrollViewer{Content=form};
        Guid? selected=null;
        bool creatingTeam=false;
        void Store(CrewBook next,bool propagate=false,Guid? saved=null)
        {
            try
            {
                if(File.GetLastWriteTimeUtc(path)!=stamp)throw new IOException("Bibliothèque modifiée. Rouvrez les fiches.");
                next.Store(path,true);
                stamp=File.GetLastWriteTimeUtc(path);
                book=next;
                selected=saved;
                search.Text="";
                Filter();
                warning.Text="Bibliothèque enregistrée. Les projets restent inchangés.";
            }
            catch(Exception e){warning.Text=e.Message;if(propagate)throw;}
        }
        void Edit(DriverCard? d=null,TeamCard? t=null,CsvCar? car=null,bool duplicate=false)
        {
            var pilots=tab==0;
            form.Children.Clear();
            commands.Children.Clear();
            scroll.Offset=default;
            var old=d?.Id??t?.Id??car?.Id;
            var id=duplicate?Guid.NewGuid():old??Guid.NewGuid();
            var caption=d?.Display??t?.Name??car?.Name??"";
            var fields=new WrapPanel();
            TextBox Field(string caption,string? text)
            {
                var cell=new StackPanel{Width=195,Margin=new Thickness(0,0,9,6)};
                fields.Children.Add(cell);
                return LiveryField(cell,caption,text??"");
            }
            var hint=LiveryLabel("* Champ obligatoire");
            hint.FontSize=12;
            form.Children.Add(hint);
            form.Children.Add(fields);
            var titleLabel=pilots?"Nom d’affichage":tab==1?"Nom complet":"Nom de l’équipage";
            var title=Field(titleLabel+" *",caption+(duplicate?" · copie":""));
            var titleError=CrewFieldError((StackPanel)title.Parent!,title);
            title.TextChanged+=(_,_)=>{if(!string.IsNullOrWhiteSpace(title.Text))titleError(null);};
            bool CheckTitle()
            {
                if(!string.IsNullOrWhiteSpace(title.Text))return true;
                titleError(pilots?"Renseignez le nom d’affichage.":tab==1?"Renseignez le nom de l’équipe.":"Nommez l’équipage.");
                title.Focus();
                title.BringIntoView();
                return false;
            }
            var actions=commands;
            if(tab==2)
            {
                var number=Field("Numéro de course",car?.Number);
                var category=Field("Catégorie",car?.Category);
                var sponsor=Field("Sponsor",car?.Sponsor);
                var teams=book.Teams.OrderBy(x=>x.Name).ToArray();
                var team=new ComboBox{Width=195,ItemsSource=teams.Select(x=>x.Name).Prepend("Sans équipe").ToArray(),
                    SelectedIndex=1+Array.FindIndex(teams,x=>x.Id==car?.Team)};
                form.Children.Add(LiveryRow(WorkshopSecondary("Équipe"),team));
                var mode=car?.Mode??CrewMode.Solo;
                var members=(car?.Members??[]).ToList();
                var drivers=book.Drivers.OrderBy(x=>x.Display).ToArray();
                var roster=new StackPanel{Spacing=6};
                form.Children.Add(roster);
                var places=new List<(ComboBox Input,Action<string?> Error,string Role)>();
                bool submitted=false;
                ComboBox? CheckPlaces()
                {
                    var used=new HashSet<Guid>();
                    ComboBox? invalid=null;
                    for(int i=0;i<places.Count;i++)
                    {
                        var (input,error,role)=places[i];
                        string? problem=members[i]==Guid.Empty?"Choisissez le "+role.ToLowerInvariant()+".":
                            !used.Add(members[i])?"Ce pilote occupe déjà une place.":null;
                        error(problem);
                        if(problem!=null)invalid??=input;
                    }
                    return invalid;
                }
                int Count()=>mode==CrewMode.Solo?1:mode==CrewMode.Rally?2:Math.Max(1,members.Count);
                void Draw()
                {
                    places.Clear();
                    roster.Children.Clear();
                    var modes=LiveryRow();
                    foreach(var (value,label) in new[]{(CrewMode.Solo,"Individuel"),(CrewMode.Rally,"Rallye"),(CrewMode.Endurance,"Endurance")})
                        modes.Children.Add(CrewButton(label,()=>{mode=value;Draw();},mode==value));
                    roster.Children.Add(modes);
                    if(drivers.Length==0)roster.Children.Add(LiveryLabel("Créez une fiche dans Pilotes pour composer cet équipage."));
                    while(members.Count<Count())members.Add(Guid.Empty);
                    for(int i=0;i<Count();i++)
                    {
                        int n=i;
                        var pick=new ComboBox{Width=215,PlaceholderText="Choisir un pilote",
                            ItemsSource=drivers.Select(x=>x.Display+"  "+x.Country+"  "+x.Favorite).ToArray(),
                            SelectedIndex=Array.FindIndex(drivers,x=>x.Id==members[n])};
                        var role=mode==CrewMode.Rally&&n==1?"Copilote":mode==CrewMode.Endurance?"Pilote "+(n+1):"Pilote";
                        var cell=new StackPanel{Width=219,Spacing=3};
                        places.Add((pick,CrewFieldError(cell,pick),role));
                        pick.SelectionChanged+=(_,_)=>{
                            if(n>=places.Count||places[n].Input!=pick)return;
                            members[n]=pick.SelectedIndex<0?Guid.Empty:drivers[pick.SelectedIndex].Id;
                            if(submitted)CheckPlaces();
                        };
                        var row=LiveryRow(WorkshopSecondary(role+" *"),cell);
                        if(mode==CrewMode.Endurance&&members.Count>1)
                            row.Children.Add(CrewButton("Retirer",()=>{members.RemoveAt(n);Draw();}));
                        roster.Children.Add(row);
                    }
                    if(mode==CrewMode.Endurance)roster.Children.Add(CrewButton("+ Pilote",()=>{members.Add(Guid.Empty);Draw();}));
                    if(submitted)CheckPlaces();
                }
                Draw();
                actions.Children.Add(CrewButton("Enregistrer",()=>{
                    submitted=true;
                    var invalid=CheckPlaces();
                    if(!CheckTitle())return;
                    if(invalid!=null){invalid.Focus();invalid.BringIntoView();return;}
                    var ids=members.Take(Count()).ToArray();
                    var next=new CsvCar(id,title.Text!.Trim(),number.Text??"",mode,ids,teams.ElementAtOrDefault(team.SelectedIndex-1)?.Id,category.Text??"",sponsor.Text??"");
                    Store(book with{Cars=(book.Cars??[]).Where(x=>x.Id!=id).Append(next).ToArray()},saved:id);
                },true));
            }
            else if(pilots)
            {
                var card=d??new DriverCard(id,"");
                var first=Field("Prénom",card.First);
                var last=Field("Nom",card.Last);
                var alias=Field("Pseudonyme",card.Alias);
                var initials=Field("Initiales",card.Initials);
                var favorite=Field("Numéro favori",card.Favorite);
                var team=Field("Équipe",card.Team);
                var sponsor=Field("Sponsor personnel",card.Sponsor);
                var country=WorkshopSecondary(card.Country);
                var flagPreview=new ContentControl{Content=DriverFlag(card,42)};
                form.Children.Add(LiveryRow(flagPreview,country));
                form.Children.Add(FlagChooser(owner,card,m=>{card=m;country.Text=m.Country;flagPreview.Content=DriverFlag(m,42);}));
                actions.Children.Add(CrewButton("Enregistrer",()=>{
                    if(!CheckTitle())return;
                    var next=card with{Id=id,Display=title.Text!.Trim(),First=first.Text??"",Last=last.Text??"",Alias=alias.Text??"",
                        Initials=initials.Text??"",Favorite=favorite.Text??"",Team=team.Text??"",Sponsor=sponsor.Text??""};
                    Store(book with{Drivers=book.Drivers.Where(m=>m.Id!=id).Append(next).ToArray()},saved:id);
                },true));
            }
            else
            {
                var shortName=Field("Nom court",t?.Short);
                var sponsors=Field("Sponsors communs",t?.Sponsors);
                var category=Field("Catégorie",t?.Category);
                var primary=new Views.CompactColorPickerControl{ColorHex=t?.Primary??"#B82036"};
                var secondary=new Views.CompactColorPickerControl{ColorHex=t?.Secondary??"#FFFFFF"};
                var logo=t?.Logo;
                var icon=new ContentControl{Content=CrewIcon(logo)};
                form.Children.Add(LiveryRow(WorkshopSecondary("Fond"),primary,WorkshopSecondary("Texte"),secondary,
                    icon,CrewButton("Logo…",()=>PickCrewImage(owner,warning,b=>icon.Content=CrewIcon(logo=b))),
                    CrewButton("Sans logo",()=>{logo=null;icon.Content=null;})));
                var roster=new HashSet<Guid>(t?.Drivers??[]);
                var members=new WrapPanel();
                foreach(var m in book.Drivers)
                {
                    var toggle=new CheckBox{Content=m.Display,IsChecked=roster.Contains(m.Id),Margin=new Thickness(5)};
                    toggle.IsCheckedChanged+=(_,_)=>{if(toggle.IsChecked==true)roster.Add(m.Id);else roster.Remove(m.Id);};
                    members.Children.Add(toggle);
                }
                form.Children.Add(members);
                actions.Children.Add(CrewButton("Enregistrer",()=>{
                    if(!CheckTitle())return;
                    var next=new TeamCard(id,title.Text!.Trim(),shortName.Text??"",primary.ColorHex!,secondary.ColorHex!,sponsors.Text??"",category.Text??"",roster.ToArray(),logo);
                    if(!next.Valid){warning.Text="Vérifiez les couleurs de l’équipe.";return;}
                    Store(book with{Teams=book.Teams.Where(m=>m.Id!=id).Append(next).ToArray()},saved:id);
                    if(creatingTeam&&book.Teams.Contains(next))Switch(3,id);
                },true));
            }
            actions.Children.Add(CrewButton("Annuler",Filter));
            if(old!=null&&!duplicate)
            {
                actions.Children.Add(CrewButton("Dupliquer",()=>Edit(d,t,car,true)));
                actions.Children.Add(CrewButton("Supprimer…",()=>{
                    if(d!=null&&(book.Cars??[]).Any(c=>c.Members.Contains(id)))
                    {warning.Text="Retirez d’abord ce pilote des équipages concernés.";return;}
                    form.Children.Clear();
                    commands.Children.Clear();
                    form.Children.Add(LiveryLabel("Supprimer « "+caption+" » de la bibliothèque ? Les livrées conservent leur copie."));
                    form.Children.Add(LiveryRow(CrewButton("Confirmer",()=>Store(tab switch{
                        0=>book with{Drivers=book.Drivers.Where(x=>x.Id!=id).ToArray(),
                            Teams=book.Teams.Select(x=>x with{Drivers=x.Drivers.Where(k=>k!=id).ToArray()}).ToArray()},
                        1=>book with{Teams=book.Teams.Where(x=>x.Id!=id).ToArray(),
                            Cars=book.Cars?.Select(c=>c.Team==id?c with{Team=null}:c).ToArray()},
                        _=>book with{Cars=book.Cars?.Where(c=>c.Id!=id).ToArray()}})),CrewButton("Annuler",Filter)));
                }));
                if(d!=null&&useDriver!=null)actions.Children.Add(CrewButton("Utiliser le pilote",()=>{useDriver(d);owner.Close();}));
                if(t!=null&&useTeam!=null)actions.Children.Add(CrewButton("Utiliser l’équipe",()=>{useTeam(t);owner.Close();}));
                if(car!=null&&useCar!=null)actions.Children.Add(CrewButton("Utiliser cet équipage",()=>{useCar(CsvVariant(book,car,null));owner.Close();}));
            }
            foreach(var b in actions.Children)b.Margin=new Thickness(0,0,6,5);
        }
        void Filter()
        {
            chosen.Clear();
            if(tab==3)
            {
                try { general.Content=FleetPage(owner,book,()=>{Switch(1);creatingTeam=true;Edit();},warning,selected); }
                catch(Exception e){general.Content=LiveryLabel(e.Message);}
                return;
            }
            if(tab==-1)
            {
                general.Content=DriverTable(book,id=>Switch(0,id),chosen,useDriver==null?null:m=>{useDriver(m);owner.Close();});
                return;
            }
            results.Children.Clear();
            var entries=new List<(Guid Id,string Name,string Detail,Action Open)>();
            if(tab==0)foreach(var m in book.Drivers)
                entries.Add((m.Id,m.Display,string.Join(" ",m.Country,m.Favorite,m.Alias,string.Join(", ",DriverTeams(book,m)),m.First,m.Last).Trim(),()=>Edit(d:m)));
            if(tab==1)foreach(var t in book.Teams)
                entries.Add((t.Id,t.Name,t.Short+"  "+t.Category,()=>Edit(t:t)));
            if(tab==2)foreach(var car in book.Cars??[])
                entries.Add((car.Id,car.Name,car.Number+"  "+string.Join(" / ",car.Members.Select(k=>book.Drivers.First(x=>x.Id==k).Display)),()=>Edit(car:car)));
            var visible=entries.Where(x=>(x.Name+" "+x.Detail).Contains(search.Text?.Trim()??"",StringComparison.CurrentCultureIgnoreCase)).OrderBy(x=>x.Name).ToArray();
            if(!visible.Any(x=>x.Id==selected))selected=visible.Length==0?null:visible[0].Id;
            foreach(var entry in visible)
            {
                var b=CrewButton(entry.Name,()=>{selected=entry.Id;Filter();},entry.Id==selected);
                b.HorizontalAlignment=HorizontalAlignment.Stretch;
                b.HorizontalContentAlignment=HorizontalAlignment.Left;
                var line=new StackPanel{Spacing=3};
                var summary=new WrapPanel();
                var car=tab==2?book.Cars?.First(c=>c.Id==entry.Id):null;
                var team=book.Teams.FirstOrDefault(t=>t.Id==(tab==1?entry.Id:car?.Team));
                if(team?.Logo!=null)summary.Children.Add(CrewIcon(team.Logo,26));
                if(tab==0)summary.Children.Add(DriverFlag(book.Drivers.First(x=>x.Id==entry.Id),24));
                if(car!=null)foreach(var k in car.Members)summary.Children.Add(DriverFlag(book.Drivers.First(x=>x.Id==k),22));
                summary.Children.Add(LiveryLabel("  "+entry.Name));
                line.Children.Add(summary);
                var detail=LiveryLabel((car!=null&&team!=null?team.Name+" · ":"")+entry.Detail);
                detail.FontSize=12;
                line.Children.Add(detail);
                b.Content=line;
                ToolTip.SetTip(b,entry.Name+"  "+entry.Detail);
                results.Children.Add(b);
                if(entry.Id==selected)entry.Open();
            }
            if(visible.Length==0)
            {
                results.Children.Add(LiveryLabel(entries.Count==0?"Aucune fiche":"Aucun résultat"));
                Edit();
            }
        }
        CrewBook ExportBook()
        {
            if(tab!=-1||chosen.Count==0)return book;
            var drivers=book.Drivers.Where(d=>chosen.Contains(d.Id)).ToArray();
            var cars=(book.Cars??[]).Where(c=>c.Members.All(chosen.Contains)).ToArray();
            var teams=book.Teams.Where(t=>t.Drivers.Any(chosen.Contains)||cars.Any(c=>c.Team==t.Id))
                .Select(t=>t with{Drivers=t.Drivers.Where(chosen.Contains).ToArray()}).ToArray();
            return new(drivers,teams,cars);
        }
        async void ExportCsv()
        {
            try
            {
                if(tab!=-1){OpenCsv(owner,warning,book,next=>Store(next,true),null,null);return;}
                var subset=ExportBook();
                if(subset.Drivers.Length==0){warning.Text="Aucun pilote à exporter.";return;}
                var file=await owner.StorageProvider.SaveFilePickerAsync(new(){SuggestedFileName="Pilotes.csv",DefaultExtension="csv"});
                if(file?.TryGetLocalPath() is not {} output)return;
                WriteCsv(output,subset.Drivers.Select(d=>{
                    var team=subset.Teams.FirstOrDefault(t=>t.Drivers.Contains(d.Id));
                    return new LiveryVariant(d.Display,d.Display,"",d.Country,"",team?.Category??"",Crew:new(CrewMode.Solo,[d],team));
                }),true);
                warning.Text="Pilotes exportés. Utilisez aussi le JSON pour les images.";
            }
            catch(Exception e){warning.Text=e.Message;}
        }
        async void Transfer(bool import)
        {
            try
            {
                if(import)
                {
                    var files=await owner.StorageProvider.OpenFilePickerAsync(new(){FileTypeFilter=[new("Bibliothèque"){Patterns=["*.json"]}]});
                    if(files.FirstOrDefault()?.TryGetLocalPath() is not {} file)return;
                    var other=CrewBook.Load(file);
                    Store(MergeBook(book,other));
                }
                else if((await owner.StorageProvider.SaveFilePickerAsync(new(){SuggestedFileName="Equipages.json"}))?.TryGetLocalPath() is {} output)
                    (ExportBook() with{Link=null}).Store(output,false);
            }
            catch(Exception e){warning.Text=e.Message;}
        }
        var page=new Grid{Margin=new Thickness(20),RowDefinitions=new("Auto,Auto,*,Auto"),RowSpacing=10};
        var split=new Grid{ColumnDefinitions=new("2*,5*"),ColumnSpacing=12};
        var list=new ScrollViewer{Content=results};
        WrapPanel toolbar=null!;
        toolbar=LiveryRow(WorkshopHeading(CrewLibraryTitle,19),
            CrewButton("Importer CSV",()=>OpenCsv(owner,warning,book,next=>Store(next,true),null,null,true)),
            CrewButton("Exporter CSV",ExportCsv),
            CrewButton("Liaison CSV…",()=>OpenCsv(owner,warning,book,next=>Store(next,true),null,null)),
            CrewButton("Importer JSON",()=>Transfer(true)),CrewButton("Exporter JSON",()=>Transfer(false)));
        toolbar.Children.Add(CrewButton("Récupérer les pilotes et équipes du projet ouvert",()=>RecoverCrew(owner,book,next=>Store(next,true),warning,draft)));
        if(origin!=null)toolbar.Children.Add(CrewButton("Fermer",owner.Close));
        page.Children.Add(toolbar);
        Grid.SetRow(tabs,1);
        page.Children.Add(tabs);
        Grid.SetRow(split,2);
        page.Children.Add(split);
        Grid.SetRow(general,2);
        page.Children.Add(general);
        var left=new Grid{RowDefinitions=new("Auto,*"),RowSpacing=10};
        left.Children.Add(search);
        Grid.SetRow(list,1);
        left.Children.Add(list);
        split.Children.Add(WorkshopPanel(left,12));
        var right=new Grid{RowDefinitions=new("Auto,*"),RowSpacing=10};
        right.Children.Add(commands);
        Grid.SetRow(scroll,1);
        right.Children.Add(scroll);
        var panel=WorkshopPanel(right,16);
        Grid.SetColumn(panel,1);
        split.Children.Add(panel);
        Grid.SetRow(warning,3);
        page.Children.Add(warning);
        void Switch(int choice,Guid? focus=null)
        {
            tab=choice;
            creatingTeam=false;
            split.IsVisible=choice is >=0 and <=2;
            general.IsVisible=!split.IsVisible;
            foreach(var item in toolbar.Children.Skip(1))item.IsVisible=choice!=3||item==toolbar.Children.Last()&&origin!=null;
            selected=focus;
            search.Text="";
            list.Offset=default;
            tabs.Children.Clear();
            foreach(var (label,n) in new[]{("Liste générale",-1),("Pilotes",0),("Équipes",1),("Équipages",2),("Écuries",3)})
                tabs.Children.Add(CrewButton(label,()=>Switch(n),tab==n));
            if(split.IsVisible)tabs.Children.Add(CrewButton("+ Nouvelle fiche",()=>Edit()));
            if(tab==0&&source!=null)tabs.Children.Add(CrewButton("Depuis le pilote",()=>Edit(source,null,null,true)));
            if(tab==1&&useTeam!=null)tabs.Children.Add(CrewButton("Retirer l’équipe",()=>{useTeam(null);owner.Close();}));
            if(origin!=null)tabs.Children.Add(WorkshopSecondary(origin));
            foreach(var b in tabs.Children)b.Margin=new Thickness(0,0,8,0);
            Filter();
        }
        if(origin==null)
        {
            void Reload()
            {
                if(File.GetLastWriteTimeUtc(path)==stamp)return;
                try
                {
                    book=CrewBook.Load(path);
                    stamp=File.GetLastWriteTimeUtc(path);
                    Filter();
                }
                catch(Exception e){warning.Text=e.Message;}
            }
            page.AttachedToVisualTree+=(_,_)=>_reloadCrew=Reload;
            page.DetachedFromVisualTree+=(_,_)=>_reloadCrew=null;
        }
        Switch(tab);
        string? lastSearch=search.Text;
        search.TextChanged+=(_,_)=>{if(search.Text!=lastSearch){lastSearch=search.Text;Filter();}};
        return page;
    }
}
