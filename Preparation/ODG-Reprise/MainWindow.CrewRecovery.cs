// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    // Older drawings may contain named lettering groups with a country image.
    // Only propose a name when both text parts and the group label agree.
    private static IEnumerable<DriverCard> LetteredDrivers(Document doc)
    {
        static IEnumerable<GroupShape> Groups(IShape shape)
        {
            if(shape is not GroupShape g)yield break;
            yield return g;
            foreach(var child in g.Children.SelectMany(Groups))yield return child;
        }
        var flags=LinkedCloneService.Leaves(doc).OfType<ImageShape>().Select(i=>i.Name.Split('·',StringSplitOptions.TrimEntries))
            .Where(a=>a.Length==2&&CrewFlags.Code(a[1])!="").ToArray();
        foreach(var g in doc.Layers.SelectMany(l=>l.Shapes).SelectMany(Groups))
        {
            var words=g.Children.OfType<TextShape>().Select(t=>t.Content.Trim()).ToArray();
            if(words.Length!=2||!g.Name.Equals(string.Join(" ",words),StringComparison.OrdinalIgnoreCase))continue;
            var country=g.Children.OfType<ImageShape>().Select(i=>CrewFlags.Code(i.Name.Split('·').Last().Trim())).FirstOrDefault(c=>c!="");
            if(country==null)
            {
                var codes=flags.Where(a=>words[0].Equals(a[0],StringComparison.OrdinalIgnoreCase)).Select(a=>CrewFlags.Code(a[1])).Distinct().ToArray();
                if(codes.Length!=1)continue;
                country=codes[0];
            }
            string Title(string value)=>System.Globalization.CultureInfo.GetCultureInfo("fr-FR").TextInfo.ToTitleCase(value.ToLowerInvariant());
            yield return new DriverCard(CsvId("groupe",g.Id.ToString()),Title(g.Name),Title(words[0]),Title(words[1]),Country:country);
        }
    }

    private async void RecoverCrew(Window owner,CrewBook book,Action<CrewBook> store,TextBlock warning,
        Func<LiveryProject>? draft)
    {
        try
        {
            var dialog=LiveryDialog("Récupérer les pilotes et équipes",out var body);
            dialog.Width=810;
            var docs=(draft==null?_workshops.Pages.AsEnumerable():new[]{this})
                .Select(p=>p._viewModel?.Document).OfType<Document>().Where(d=>d.Livery!=null).Distinct().ToArray();
            if(docs.Length==0){warning.Text="Ouvrez une livrée pour en récupérer les fiches.";return;}
            var preview=new StackPanel{Spacing=10};
            void Show(Document doc)
            {
                preview.Children.Clear();
                var project=draft?.Invoke()??doc.Livery!;
                var identity=project.Identity;
                var variants=project.Variants.ToList();
                var legacy=!variants.Any(v=>v.Crew!=null)?LetteredDrivers(doc).DistinctBy(x=>x.Display).ToArray():Array.Empty<DriverCard>();
                preview.Children.Add(WorkshopHeading(doc.Title,18));
                if(legacy.Length>0&&!variants.Any(v=>legacy.Any(m=>m.Display.Equals(v.Driver,StringComparison.OrdinalIgnoreCase))))
                {
                    preview.Children.Add(LiveryLabel("Noms et pays repérés dans le dessin. Vérifiez les rôles proposés et le numéro avant de confirmer."));
                    var mode=legacy.Length==1?CrewMode.Solo:legacy.Length==2&&project.Rally!=null?CrewMode.Rally:CrewMode.Endurance;
                    variants.Add(new(doc.Title,legacy[0].Display,identity?.Number??"",legacy[0].Country,"",project.Category,
                        VariantId:CsvId("dessin",string.Join("|",legacy.Select(x=>x.Id))),Crew:new(mode,legacy)));
                }
                var header=new WrapPanel();
                var teamName=LiveryField(header,"Équipe de la livrée",identity?.Team??"");
                teamName.Width=245;
                preview.Children.Add(header);
                var reverse=new CheckBox{Content="Inverser pilote et copilote"};
                if(legacy.Length==2&&project.Rally!=null)preview.Children.Add(reverse);
                var choices=new List<(CheckBox Pick,LiveryVariant Variant,CrewIdentity Crew,TextBox Number)>();
                foreach(var v in variants)
                {
                    var crew=v.Crew??new CrewIdentity(CrewMode.Solo,[new DriverCard(CsvId("historique",(v.VariantId?.ToString()??project.GuideLayer+v.Name)),v.Driver,Country:v.Country,Sponsor:v.Sponsor)]);
                    var pick=new CheckBox{Content=v.Name,IsChecked=crew.Valid&&(legacy.Length==0||v.Crew!=null),IsEnabled=crew.Valid};
                    var number=new TextBox{Width=95,Text=v.Number,MaxLength=256,PlaceholderText="N°"};
                    var block=new StackPanel{Spacing=6};
                    block.Children.Add(LiveryRow(pick,WorkshopSecondary("N° de course"),number,WorkshopSecondary(crew.Team?.Name??"")));
                    int i=0;
                    foreach(var m in crew.Members)
                    {
                        var role=crew.Mode==CrewMode.Rally&&i==1?"Copilote":"Pilote "+(i+1);
                        block.Children.Add(LiveryRow(DriverFlag(m),LiveryLabel(role+" · "+m.Display+"  "+m.Country+
                            (book.Drivers.Any(x=>x.Id==m.Id)?" · fiche locale conservée":""))));
                        i++;
                    }
                    preview.Children.Add(WorkshopPanel(block,12));
                    choices.Add((pick,v,crew,number));
                }
                var note=LiveryLabel("Les fiches locales sont prioritaires. Le projet reste inchangé.");
                preview.Children.Add(note);
                void Confirm()
                {
                    try
                    {
                        var drivers=new List<DriverCard>();
                        var teams=new List<TeamCard>();
                        var cars=new List<CsvCar>();
                        var name=teamName.Text?.Trim()??"";
                        TeamCard? master=null;
                        if(name!="")
                        {
                            master=book.Teams.Concat(choices.Select(x=>x.Crew.Team).OfType<TeamCard>())
                                .FirstOrDefault(x=>x.Name.Equals(name,StringComparison.OrdinalIgnoreCase))??
                                new TeamCard(CsvId("équipe",name.ToUpperInvariant()),name,"","#B82036","#FFFFFF","","",[]);
                            teams.Add(master);
                        }
                        foreach(var (pick,v,crew,number) in choices.Where(x=>x.Pick.IsChecked==true))
                        {
                            var team=crew.Team??master;
                            if(team!=null)teams.Add(team);
                            var ids=new List<Guid>();
                            foreach(var m in reverse.IsChecked==true&&crew.Members==legacy?crew.Members.Reverse():crew.Members.AsEnumerable())
                            {
                                var existing=book.Drivers.Concat(drivers).FirstOrDefault(x=>x.Id==m.Id);
                                if(existing==null&&book.Drivers.Concat(drivers).Any(x=>x.Display.Equals(m.Display,StringComparison.OrdinalIgnoreCase)))
                                {note.Text="Homonyme à vérifier · "+m.Display+". Utilisez la fiche existante ou précisez le nom dans la variante.";return;}
                                drivers.Add(m);
                                ids.Add(m.Id);
                            }
                            var car=new CsvCar(v.VariantId??CsvId("voiture",project.GuideLayer+v.Name),v.Name,number.Text??"",crew.Mode,ids.ToArray(),team?.Id,v.Category,v.Sponsor);
                            if(!(book.Cars??[]).Any(c=>c.Members.SequenceEqual(car.Members)&&c.Number==car.Number&&c.Team==car.Team&&c.Mode==car.Mode))cars.Add(car);
                        }
                        if(teams.Count==0&&drivers.Count==0){note.Text="Choisissez un équipage ou indiquez une équipe.";return;}
                        var incoming=new CrewBook(drivers.ToArray(),teams.Select(t=>t with{Drivers=t.Drivers.Concat(cars.Where(c=>c.Team==t.Id).SelectMany(c=>c.Members)).Distinct().ToArray()}).ToArray(),cars.ToArray());
                        store(MergeBook(book,incoming));
                        dialog.Close();
                    }
                    catch(Exception ex){note.Text=ex.Message;}
                }
                preview.Children.Add(LiveryRow(CrewButton("Confirmer la récupération",Confirm,true),CrewButton("Annuler",dialog.Close)));
            }
            if(docs.Length>1)body.Children.Add(LiveryRow(docs.Select(d=>CrewButton(d.Title,()=>Show(d))).ToArray()));
            body.Children.Add(preview);
            Show(docs[0]);
            await dialog.ShowDialog(owner);
        }
        catch(Exception ex){warning.Text=ex.Message;}
    }
}
