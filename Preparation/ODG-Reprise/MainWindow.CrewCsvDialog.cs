// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private void ProjectCsv(Window owner,TextBlock warning,List<LiveryVariant> variants,Action<List<LiveryVariant>> apply)
    {
        try
        {
            var path=Path.Combine(PersonalLibrary.Root,"equipages-v1.json");
            var stamp=File.GetLastWriteTimeUtc(path);
            var book=File.Exists(path)?CrewBook.Load(path):new CrewBook([],[]);
            OpenCsv(owner,warning,book,next=>{
                if(stamp!=File.GetLastWriteTimeUtc(path))throw new IOException("Bibliothèque modifiée. Rouvrez l’outil CSV.");
                next.Store(path,true);
                stamp=File.GetLastWriteTimeUtc(path);
            },variants,apply);
        }
        catch(Exception e){warning.Text=e.Message;}
    }

    private static async void OpenCsv(Window owner,TextBlock warning,CrewBook book,Action<CrewBook> store,
        List<LiveryVariant>? variants,Action<List<LiveryVariant>>? apply,bool importNow=false)
    {
        var dialog=LiveryDialog("Équipages · CSV",out var body);
        dialog.Width=805;
        var status=LiveryLabel("");
        var content=new StackPanel{Spacing=8};
        var source=WorkshopSecondary("");
        void Reset()
        {
            content.Children.Clear();
            status.Text="";
            source.Text=book.Link is {} l?(File.Exists(l.File)?"CSV lié · ":"CSV indisponible · ")+l.File:"Bibliothèque personnelle · aucune liaison";
        }
        void Save(CrewBook next)
        {
            try
            {
                store(next);
                book=next;
                Reset();
                status.Text="Bibliothèque enregistrée. Les projets restent inchangés.";
            }
            catch(Exception e){status.Text=e.Message;}
        }
        async void Import(bool link,bool refresh)
        {
            Reset();
            try
            {
                string? path=refresh?book.Link?.File:null;
                if(refresh&&path==null)throw new IOException("Choisissez d’abord Lier.");
                if(path==null)
                {
                    var files=await dialog.StorageProvider.OpenFilePickerAsync(new(){FileTypeFilter=[new("CSV"){Patterns=["*.csv"]}]});
                    if(files.FirstOrDefault()?.TryGetLocalPath() is not {} file)return;
                    path=file;
                }
                var table=ReadCsv(path);
                var previous=link&&book.Link is {} stored&&stored.Headers.SequenceEqual(table.Headers)?book.Link:null;
                var map=previous?.Mapping.ToArray()??table.Headers.Select(h=>CsvKeys.FirstOrDefault(k=>k.Equals(h.Trim(),StringComparison.OrdinalIgnoreCase))??"").ToArray();
                content.Children.Add(WorkshopHeading($"{Path.GetFileName(path)} · {table.Rows.Count} lignes · séparateur « {table.Separator} »",15));
                var preview=new StackPanel{Orientation=Avalonia.Layout.Orientation.Horizontal,Spacing=18};
                content.Children.Add(new ScrollViewer{HorizontalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                    VerticalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,Content=preview});
                void Preview()
                {
                    preview.Children.Clear();
                    string[] priority=["nom_affichage","numero_voiture","equipe","variante","mode","role","pays","prenom","nom"];
                    foreach(var i in Enumerable.Range(0,map.Length).OrderBy(i=>Array.IndexOf(priority,map[i]) is >=0 and var rank?rank:priority.Length))
                    {
                        var column=new StackPanel{Spacing=3,MaxWidth=190};
                        foreach(var row in table.Rows.Take(4).Prepend(table.Headers))
                        {
                            var cell=new TextBlock{Text=row[i].Replace('\r',' ').Replace('\n',' '),FontSize=13,Height=19,
                                TextTrimming=Avalonia.Media.TextTrimming.CharacterEllipsis};
                            if(row==table.Headers)cell.FontWeight=Avalonia.Media.FontWeight.SemiBold;
                            ToolTip.SetTip(cell,row[i]);
                            column.Children.Add(cell);
                        }
                        preview.Children.Add(column);
                    }
                }
                var result=new StackPanel{Spacing=6};
                var mappings=new WrapPanel();
                var options=CsvKeys.Prepend("Ignorer").ToArray();
                for(int i=0;i<map.Length;i++)
                {
                    int n=i;
                    var choice=new ComboBox{Width=165,ItemsSource=options,SelectedIndex=Array.IndexOf(CsvKeys,map[i])+1};
                    choice.SelectionChanged+=(_,_)=>{map[n]=choice.SelectedIndex>0?CsvKeys[choice.SelectedIndex-1]:"";result.Children.Clear();status.Text="Vérifiez les correspondances.";};
                    mappings.Children.Add(new StackPanel{Width=177,Children={LiveryLabel(table.Headers[i]),choice}});
                }
                var area=new ScrollViewer{Content=mappings,MaxHeight=165,IsVisible=map.Contains("")};
                void Review()
                {
                    Preview();
                    result.Children.Clear();
                    try
                    {
                        if(map.Where(m=>m!="").GroupBy(m=>m).Any(g=>g.Count()>1))throw new IOException("Une colonne ODL est associée deux fois.");
                        var notes=new List<string>();
                        var next=PrepareCsv(book,table,map,link?path:null,refresh||previous!=null&&!File.Exists(previous.File),notes);
                        if(link&&!refresh&&book.Link is {} old&&path!=old.File)notes.Insert(0,"La liaison remplacera celle de "+old.File);
                        status.Text=notes.Count switch{0=>"Aucune différence.",1=>"Un changement ou avis · aucune suppression",_=>$"{notes.Count} changements ou avis · aucune suppression"};
                        result.Children.Add(new ScrollViewer{MaxHeight=150,Content=LiveryLabel(string.Join("\n",notes))});
                        result.Children.Add(LiveryRow(CrewButton(refresh?"Confirmer l’actualisation":link?"Confirmer la liaison":"Confirmer l’import",()=>Save(next),true),
                            CrewButton("Ignorer",Reset)));
                    }
                    catch(Exception e){status.Text=e.Message;}
                }
                content.Children.Add(LiveryRow(CrewButton("Correspondance des colonnes",()=>area.IsVisible=!area.IsVisible),CrewButton("Vérifier",Review)));
                content.Children.Add(area);
                content.Children.Add(result);
                Review();
            }
            catch(Exception e){status.Text=e.Message;}
        }
        async void Export(IEnumerable<LiveryVariant> items,bool pilots=false)
        {
            try
            {
                var entries=items.ToArray();
                if(entries.Length==0)throw new IOException("Aucun membre sélectionné.");
                var file=await dialog.StorageProvider.SaveFilePickerAsync(new(){SuggestedFileName="Equipages.csv",DefaultExtension="csv"});
                if(file?.TryGetLocalPath() is not {} path)return;
                WriteCsv(path,entries,pilots);
                status.Text="CSV enregistré. Pour transmettre les images personnelles, utilisez aussi le JSON.";
            }
            catch(Exception e){status.Text=e.Message;}
        }
        void ExportDrivers(TeamCard? team)
        {
            Export(book.Drivers.Where(d=>team==null||team.Drivers.Contains(d.Id)).Select(d=>
                new LiveryVariant(d.Display,d.Display,"",d.Country,"",team?.Category??"",Crew:new(CrewMode.Solo,[d],team))),true);
        }
        void Teams()
        {
            Reset();
            foreach(var team in book.Teams)
                content.Children.Add(CrewButton(team.Name,()=>ExportDrivers(team)));
            if(book.Teams.Length==0)status.Text="Aucune équipe enregistrée.";
        }
        void SelectCars(bool generate)
        {
            Reset();
            var items=new List<LiveryVariant>();
            if(generate||variants==null)
            {
                foreach(var c in book.Cars??[])
                {
                    var current=variants?.Find(v=>v.VariantId==c.Id);
                    if(current?.Detached==true){content.Children.Add(LiveryLabel(current.Name+" · dissociée, protégée"));continue;}
                    items.Add(CsvVariant(book,c,current));
                }
            }
            else items.AddRange(variants);
            if(items.Count==0){status.Text="Aucun équipage disponible.";return;}
            var list=new ListBox{MaxHeight=280,SelectionMode=SelectionMode.Multiple|SelectionMode.Toggle};
            list.ItemsSource=items.Select(v=>{
                var old=variants?.Find(x=>x.VariantId==v.VariantId);
                var prefix=!generate?"":old==null?"Créer · ":"Actualiser "+old.Name+" ("+old.Number+") → ";
                return prefix+v.Name+" · "+v.Number+" · "+string.Join(" / ",CrewIdentity.From(v).Members.Select(d=>d.Display));
            }).ToArray();
            content.Children.Add(LiveryLabel(generate?"Livrée maître · choisissez les identités à créer ou remplacer. Les personnalisations graphiques restent intactes.":"Choisissez un ou plusieurs équipages."));
            content.Children.Add(list);
            int[]? confirmed=null;
            var changes=LiveryLabel("");
            content.Children.Add(changes);
            void Confirm()
            {
                var indices=list.Selection.SelectedIndexes.ToArray();
                var selected=indices.Select(i=>items[i]).ToList();
                if(!generate){Export(selected);return;}
                if(selected.Count==0){status.Text="Choisissez au moins un équipage.";return;}
                var updated=variants!.ToList();
                if(confirmed==null||!confirmed.SequenceEqual(indices))
                {
                    var differences=new List<string>();
                    foreach(var next in selected)
                    {
                        var old=updated.Find(v=>v.VariantId==next.VariantId);
                        if(old==null)continue;
                        string Identity(LiveryVariant v)=>string.Join(" · ",v.Name,v.Number,
                            string.Join(" / ",CrewIdentity.From(v).Members.Select(m=>m.Display+" "+m.Country)),
                            v.Crew?.Team?.Name,v.Category,v.Sponsor);
                        if(old!=next)differences.Add(Identity(old)+" → "+Identity(next));
                    }
                    if(differences.Count>0)
                    {
                        confirmed=indices;
                        changes.Text="Vérifiez les identités, équipes et sponsors remplacés. Cliquez à nouveau sur Préparer les variantes pour confirmer.\n"+
                            string.Join("\n",differences);
                        return;
                    }
                }
                foreach(var v in selected)
                {
                    int i=updated.FindIndex(old=>old.VariantId==v.VariantId);
                    if(i<0)updated.Add(v);else updated[i]=v;
                }
                if(updated.GroupBy(v=>v.Name,StringComparer.OrdinalIgnoreCase).Any(g=>g.Count()>1))
                {status.Text="Noms de variantes en double. Précisez la colonne variante.";return;}
                apply!(updated);
                dialog.Close();
            }
            content.Children.Add(LiveryRow(CrewButton("Tout sélectionner",list.SelectAll),
                CrewButton(generate?"Préparer les variantes":"Exporter la sélection",Confirm,true),CrewButton("Annuler",Reset)));
        }
        body.Children.Add(WorkshopHeading("Bibliothèque personnelle",16));
        body.Children.Add(source);
        body.Children.Add(LiveryRow(CrewButton("Importer…",()=>Import(false,false)),CrewButton("Lier…",()=>Import(true,false)),
            CrewButton("Actualiser",()=>Import(true,true)),CrewButton("Retirer le lien",()=>Save(book with{Link=null}))));
        body.Children.Add(WorkshopHeading("Exporter en CSV",15));
        var exports=LiveryRow(CrewButton("Pilotes",()=>ExportDrivers(null)),CrewButton("Équipe…",Teams),
            CrewButton(variants==null?"Équipages…":"Variantes…",()=>SelectCars(false)));
        if(variants!=null)exports.Children.Add(CrewButton("Tout le projet",()=>Export(variants)));
        body.Children.Add(exports);
        if(variants!=null)body.Children.Add(CrewButton("Livrée maître · Générer ou actualiser les variantes…",()=>SelectCars(true),true));
        body.Children.Add(status);
        body.Children.Add(content);
        body.Children.Add(CrewButton("Fermer",dialog.Close));
        Reset();
        try{
            if(importNow)dialog.Opened+=(_,_)=>Import(false,false);
            await dialog.ShowDialog(owner);
        }
        catch(Exception e){warning.Text=e.Message;}
    }
}
