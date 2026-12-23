// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    internal static LiveryVariant SetTeamInk(LiveryVariant car,Guid ink,string? color)
    {
        var inks=car.TeamInks?.ToDictionary()??new Dictionary<Guid,string>();
        if(color==null)inks.Remove(ink);
        else inks[ink]=VectorColor.Parse(color).ToHex();
        return car with {TeamInks=inks.Count==0?null:inks};
    }

    private void ShowProduction(Window owner,Document document,LiveryProject project,List<LiveryVariant> target,
        Func<LiveryVariant,LiveryVariant[],Task> compare,Action<HashSet<Guid>?> finish,Action cancel)
    {
        var cars=target.ToList();
        var chosen=cars.Select(c=>c.VariantId!.Value).ToHashSet();
        var checks=new Dictionary<Guid,string>();
        var status=LiveryLabel("");
        var count=LiveryLabel("");
        var search=new TextBox{PlaceholderText="Numéro, pilote, équipe…",Width=210};
        var rows=new StackPanel{Spacing=4};
        var scroll=new ScrollViewer{Content=rows,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        var top=new StackPanel{Spacing=8};
        var layout=new Grid{Margin=new Thickness(16),RowDefinitions=new("Auto,*,Auto"),RowSpacing=10};
        var inks=document.GlobalColors;
        var inkList=new ComboBox{Width=165,ItemsSource=inks.Select(i=>i.Name).ToArray(),SelectedIndex=inks.Length==0?-1:0};
        GlobalInk? Ink()=>inks.ElementAtOrDefault(inkList.SelectedIndex);
        var common=new CompactColorPickerControl{ColorHex=Ink()?.Hex??"#FFFFFF"};
        var sponsor=new TextBox{PlaceholderText="Sponsor commun",Width=160,MaxLength=256};
        var teamList=new ComboBox{Width=180,PlaceholderText="Choisir une équipe"};
        CrewBook book=new([],[]);
        TeamCard? Team()=>book.Teams.ElementAtOrDefault(teamList.SelectedIndex);
        void Load()
        {
            try
            {
                var path=Path.Combine(PersonalLibrary.Root,"equipages-v1.json");
                book=File.Exists(path)?CrewBook.Load(path):new([],[]);
                teamList.ItemsSource=book.Teams.Select(t=>t.Name).ToArray();
                teamList.SelectedIndex=-1;
            }
            catch(Exception e){status.Text=e.Message;}
        }
        Load();
        var order=0;
        bool reverse=false;
        Guid Id(LiveryVariant v)=>v.VariantId!.Value;
        LiveryVariant[] Selection()=>cars.Where(v=>chosen.Contains(Id(v))).ToArray();
        void Count()=>count.Text=$"Sélection · {chosen.Count} / {cars.Count}";
        string Members(LiveryVariant v)=>string.Join(" / ",CrewIdentity.From(v).Members.Select(m=>m.Display));
        IEnumerable<LiveryVariant> Visible()
        {
            var found=cars.Where(v=>string.Join(" ",v.Name,v.Number,Members(v),v.Crew?.Team?.Name,v.Sponsor,v.Country)
                .Contains(search.Text?.Trim()??"",StringComparison.CurrentCultureIgnoreCase));
            var sorted=found.OrderBy(v=>order switch{1=>Members(v),2=>v.Crew?.Team?.Name,3=>v.Sponsor,_=>v.Number});
            return reverse?sorted.Reverse():sorted;
        }
        bool Valid()
        {
            try
            {
                if(cars.Any(c=>string.IsNullOrWhiteSpace(c.Name))||cars.GroupBy(c=>c.Name,StringComparer.OrdinalIgnoreCase).Any(g=>g.Count()>1))
                    throw new InvalidDataException("Chaque variante doit avoir un nom unique.");
                (project with {Variants=cars.ToArray()}).Validate();
                return true;
            }
            catch(Exception e){status.Text=e.Message;return false;}
        }
        void Apply(bool export)
        {
            if(export&&chosen.Count==0){status.Text="Sélectionnez une voiture.";return;}
            if(!Valid())return;
            target.Clear();target.AddRange(cars);
            finish(export?chosen:null);
        }
        void Batch(Func<LiveryVariant,LiveryVariant> update)
        {
            if(chosen.Count==0){status.Text="Sélectionnez les voitures à modifier.";return;}
            for(int i=0;i<cars.Count;i++)
                if(chosen.Contains(Id(cars[i]))){checks.Remove(Id(cars[i]));cars[i]=update(cars[i]);}
            Refresh();
        }
        void Import()
        {
            ProjectCsv(owner,status,cars,updated=>{
                chosen.Clear();
                foreach(var car in updated.Where(c=>!cars.Contains(c)))chosen.Add(Id(car));
                cars=updated.ToList();checks.Clear();Load();Refresh();
            });
        }
        void Drivers()
        {
            Load();
            var selection=new HashSet<Guid>();
            var grid=new Grid{RowDefinitions=new("Auto,*"),Margin=new Thickness(15)};
            var drivers=DriverTable(book,_=>{},selection,null);
            Grid.SetRow(drivers,1);
            grid.Children.Add(LiveryRow(WorkshopHeading("Pilotes individuels",17),CrewButton("Créer les voitures",()=>{
                chosen.Clear();
                foreach(var d in book.Drivers.Where(d=>selection.Contains(d.Id)))
                {
                    var existing=cars.FirstOrDefault(c=>c.Crew?.Mode==CrewMode.Solo&&c.Crew.Members[0].Id==d.Id);
                    if(existing!=null){chosen.Add(Id(existing));continue;}
                    var name=d.Display;
                    for(int i=2;cars.Any(c=>c.Name.Equals(name,StringComparison.OrdinalIgnoreCase));i++)name=d.Display+" "+i;
                    var car=new LiveryVariant(name,d.Display,d.Favorite,d.Country,d.Sponsor,Team()?.Category??"",
                        VariantId:Guid.NewGuid(),Crew:new(CrewMode.Solo,[d],Team()));
                    cars.Add(car);chosen.Add(Id(car));
                }
                owner.Content=layout;Refresh();
            },true),CrewButton("Retour",()=>{owner.Content=layout;Refresh();})));
            grid.Children.Add(drivers);owner.Content=grid;
        }
        const string columns="36,85,66,2*,1.2*,1.1*,82,108,115";
        Grid Line(params Control[] cells)
        {
            var grid=new Grid{ColumnDefinitions=new(columns),ColumnSpacing=6,MinWidth=960};
            for(int i=0;i<cells.Length;i++)
            {
                cells[i].VerticalAlignment=VerticalAlignment.Center;
                Grid.SetColumn(cells[i],i);grid.Children.Add(cells[i]);
            }
            return grid;
        }
        void Refresh()
        {
            rows.Children.Clear();Count();
            foreach(var initial in Visible().ToArray())
            {
                var id=Id(initial);
                int index=cars.IndexOf(initial);
                var check=new CheckBox{IsChecked=chosen.Contains(id)};
                check.IsCheckedChanged+=(_,_)=>{if(check.IsChecked==true)chosen.Add(id);else chosen.Remove(id);Count();};
                var preview=new Image{Width=80,Height=66};
                void Render()
                {
                    (preview.Source as IDisposable)?.Dispose();preview.Source=null;
                    try{preview.Source=VariantThumbnail(document,project,cars[index]);}
                    catch(Exception e){ToolTip.SetTip(preview,e.Message);}
                }
                preview.DetachedFromVisualTree+=(_,_)=>{(preview.Source as IDisposable)?.Dispose();preview.Source=null;};
                Render();
                var message=checks.GetValueOrDefault(id,"À vérifier");
                var result=LiveryLabel(message.StartsWith("Erreur")?"Erreur":message);
                ToolTip.SetTip(result,message);
                void Change(LiveryVariant v)
                {
                    cars[index]=v;checks.Remove(id);result.Text="À vérifier";ToolTip.SetTip(result,null);
                }
                TextBox Field(string text,Func<LiveryVariant,string,LiveryVariant> edit)
                {
                    var box=new TextBox{Text=text,MaxLength=256};
                    box.TextChanged+=(_,_)=>{if(box.Text!=text){text=box.Text??"";Change(edit(cars[index],text));}};
                    box.LostFocus+=(_,_)=>Render();
                    return box;
                }
                var drivers=new StackPanel{Spacing=2};
                var crew=CrewIdentity.From(initial);
                foreach(var member in crew.Members)
                {
                    var field=Field(member.Display,(v,value)=>{
                        var current=v.Crew??crew;
                        var next=current with{Members=current.Members.Select(m=>m.Id==member.Id?m with{Display=value}:m).ToArray()};
                        return v with{Crew=next,Driver=next.Members[0].Display};
                    });
                    Grid.SetColumn(field,1);
                    var flag=new Button{Content=DriverFlag(member,25),Padding=new Thickness(1),MinWidth=28};
                    ToolTip.SetTip(flag,"Drapeau · "+member.Country);
                    var flyout=new Flyout();
                    flag.Flyout=flyout;
                    flyout.Opening+=(_,_)=>{
                        var current=cars[index].Crew??crew;
                        var person=current.Members.First(m=>m.Id==member.Id);
                        flyout.Content=FlagChooser(owner,person,updated=>{
                            var next=current with{Members=current.Members.Select(m=>m.Id==member.Id?updated:m).ToArray()};
                            Change(cars[index] with{Crew=next,Country=next.Members[0].Country});
                            flyout.Hide();Refresh();
                        });
                    };
                    drivers.Children.Add(new Grid{ColumnDefinitions=new("32,*"),Children={flag,field}});
                }
                Control color=LiveryLabel("—");
                if(Ink() is {} ink)
                {
                    var picker=new CompactColorPickerControl{ColorHex=initial.TeamInks?.GetValueOrDefault(ink.Id)??ink.Hex};
                    picker.PropertyChanged+=(sender,e)=>{
                        if(e.Property==CompactColorPickerControl.ColorHexProperty&&VectorColor.TryParse(picker.ColorHex,out _))
                        {Change(SetTeamInk(cars[index],ink.Id,picker.ColorHex));Render();}
                    };
                    var reset=CrewButton("↶",()=>{Change(SetTeamInk(cars[index],ink.Id,null));Refresh();});
                    ToolTip.SetTip(reset,"Reprendre la couleur du maître");
                    color=LiveryRow(picker,reset);
                }
                var number=Field(initial.Number,(v,s)=>v with{Number=s});
                number.Name="ProductionNumber";
                var line=Line(check,preview,number,drivers,
                    LiveryLabel(initial.Crew?.Team?.Name??"—"),Field(initial.Sponsor,(v,s)=>v with{Sponsor=s}),
                    color,LiveryLabel(initial.Detached?"Indépendante":"Liée"),result);
                rows.Children.Add(line);
            }
        }
        Button Sort(string title,int key)=>CrewButton(title,()=>{reverse=order==key&&!reverse;order=key;Refresh();});
        void ValidateSelection()
        {
            if(!Valid())return;
            var draft=project with{Variants=cars.ToArray()};
            foreach(var v in Selection())
            {
                try
                {
                    var errors=PrepareLiveryOutputForTarget(document,draft,LiveryGames.Get(draft),v,null,out _,out _,out _);
                    checks[Id(v)]=errors.Count==0?"Prête":"Erreur · "+string.Join(" ",errors);
                }
                catch(Exception e){checks[Id(v)]="Erreur · "+e.Message;}
            }
            Refresh();
        }
        top.Children.Add(LiveryRow(WorkshopHeading("Produire une écurie",19),LiveryLabel("Maître · "+project.Vehicle+" · "+project.Width+" × "+project.Height),
            CrewButton("Appliquer",()=>Apply(false),true),CrewButton("Appliquer et exporter…",()=>Apply(true)),CrewButton("Annuler",cancel)));
        top.Children.Add(LiveryRow(CrewButton("Pilotes…",Drivers),CrewButton("Équipages et CSV…",Import),
            teamList,CrewButton("Affecter l’équipe",()=>{
                if(Team() is {} team)Batch(v=>v with{Crew=CrewIdentity.From(v) with{Team=team}});
                else status.Text="Choisissez une équipe dans la bibliothèque.";
            }),sponsor,CrewButton("Affecter le sponsor",()=>Batch(v=>v with{Sponsor=sponsor.Text??""}))));
        if(inks.Length>0)top.Children.Add(LiveryRow(LiveryLabel("Couleur liée"),inkList,common,
            CrewButton("Appliquer à la sélection",()=>{if(Ink() is {} ink)Batch(v=>SetTeamInk(v,ink.Id,common.ColorHex));})));
        else top.Children.Add(LiveryLabel("Associez une couleur liée aux objets du maître pour la décliner par voiture."));
        top.Children.Add(LiveryRow(search,CrewButton("Tout visible",()=>{chosen.UnionWith(Visible().Select(Id));Refresh();}),
            CrewButton("Aucune",()=>{chosen.Clear();Refresh();}),count,CrewButton("Vérifier",ValidateSelection),
            CrewButton("Comparer…",async ()=>{
                var set=Selection();
                if(set.Length<2){status.Text="Sélectionnez au moins deux voitures.";return;}
                if(Valid())await compare(set[0],set);
            })));
        search.TextChanged+=(_,_)=>Refresh();
        inkList.SelectionChanged+=(_,_)=>{if(Ink() is {} ink)common.ColorHex=ink.Hex;Refresh();};
        var header=Line(new Border(),LiveryLabel("Livrée"),Sort("N°",0),Sort("Pilotes",1),Sort("Équipe",2),Sort("Sponsor",3),
            LiveryLabel("Couleur"),LiveryLabel("Lien"),LiveryLabel("Préflight"));
        var body=new Grid{RowDefinitions=new("Auto,*"),RowSpacing=6,MinWidth=980};
        Grid.SetRow(scroll,1);body.Children.Add(header);body.Children.Add(scroll);
        var viewport=new ScrollViewer{Content=body,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled};
        Grid.SetRow(viewport,1);Grid.SetRow(status,2);
        layout.Children.Add(top);layout.Children.Add(viewport);layout.Children.Add(status);
        owner.Content=layout;Refresh();
    }
}
