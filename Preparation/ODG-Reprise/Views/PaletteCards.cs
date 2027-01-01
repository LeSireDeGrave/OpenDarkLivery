// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.ViewModels;
using Picker=OpenDarkLivery.Candidate.Views.CompactColorPickerControl;
namespace OpenDarkLivery.Candidate.Views;

public sealed partial class ColorsPanelControl
{

    readonly HashSet<string> _chosen=[];
    readonly StackPanel _cards=new(){Spacing=3},_conflict=new();
    readonly TextBox _find=new(){PlaceholderText="Rechercher un nom ou une catégorie"};
    readonly TextBox _name=new(){PlaceholderText="Nom de la palette"},_category=new(){PlaceholderText="Catégorie"};
    ColorPalette[] _rows=[];
    internal ColorPalette? Current;
    
    readonly Dictionary<string,IBrush> _brushes=[];
    void AttachChip(Button b,string hex,Panel owner)
    {
        var menu=b.ContextMenu??=new ContextMenu();
        void Item(string label,Action run)
        {
            var entry=new MenuItem{Header=label};entry.Click+=(_,_)=>Guard(run);menu.Items.Add(entry);
        }
        Item("Définir comme couleur active",()=>SetInk(hex));
        if(owner==_recent)
        {
            bool pinned=_prefs.Pins.Contains(hex);
            if(pinned)b.BorderThickness=new Thickness(3);
            Item(pinned?"Détacher":"Épingler",()=>{
                if(!_prefs.Pins.Remove(hex))_prefs.Pins.Add(hex);
                _prefs.Save();_recentSignature=null;RefreshDocumentColors();
            });
        }
        if(owner==_documentColors)
        {
            void Mark()=>b.BorderThickness=new Thickness(_chosen.Contains(hex)?4:1);
            Mark();
            Item("Sélectionner ou retirer",()=>{if(!_chosen.Remove(hex))_chosen.Add(hex);Mark();});
        }
    }
    ColorPalette Required()
    {
        if(Current==null)ReloadPersonalPalettes();
        return Current??throw new InvalidOperationException("Choisissez une palette.");
    }
    internal void Create(string[] colors)
    {
        if(colors.Length==0)throw new InvalidOperationException("Sélectionnez des couleurs par clic droit.");
        var id=Guid.NewGuid().ToString("N");
        string name=string.IsNullOrWhiteSpace(_name.Text)?"Ma palette":_name.Text.Trim();
        PaletteStore.Update(rows=>{
            string title=name;
            for(int i=2;rows.Any(x=>x.Name.Equals(title,StringComparison.OrdinalIgnoreCase));i++)title=name+" "+i;
            rows.Insert(0,new(id,title,colors){Category=_category.Text?.Trim()??""});
        });
        _find.Text="";_prefs.Selected=id;Reveal(3,true);
        if(!_attached)ReloadPersonalPalettes(id);
        _prefs.Save();
    }
    internal void Change(Func<ColorPalette,ColorPalette> edit)
    {
        var row=Required();
        PaletteStore.Update(rows=>{
            int i=rows.FindIndex(p=>p.Id==row.Id);
            if(i<0)throw new IOException("Palette absente");
            rows[i]=edit(rows[i]);
        });
        ReloadPersonalPalettes(row.Id);
    }
    internal void EditShades(Action<List<(string Hex,string Name,Guid Id)>> edit)
    {
        Change(p=>{
            var values=p.Colors.Select((c,i)=>(c,p.ShadeNames[i],p.ShadeIds[i])).ToList();
            edit(values);
            return p with{Colors=values.Select(x=>x.Item1).ToArray(),ShadeNames=values.Select(x=>x.Item2).ToArray(),ShadeIds=values.Select(x=>x.Item3).ToArray()};
        });
    }
    internal void Append(string[] colors)
    {
        if(colors.Length==0)throw new InvalidOperationException("Sélectionnez au moins une nuance.");
        EditShades(list=>list.AddRange(colors.Select(x=>(x,"",Guid.NewGuid()))));
    }
    void MoveRow(int d)
    {
        var p=Required();
        PaletteStore.Update(rows=>{
            int i=rows.FindIndex(x=>x.Id==p.Id);
            if(i<0||i+d<0||i+d>=rows.Count)return;
            (rows[i],rows[i+d])=(rows[i+d],rows[i]);
            
        });
        ReloadPersonalPalettes(p.Id);
    }
    Control Library()
    {
        var bulk=Async("Liste HEX","Éditer plusieurs codes ou exporter la collection",()=>ManagePersonalPalettesAsync());
        bulk.Name="ManagePersonalPalettes";
        _personalPalettes.SelectionChanged+=(_,_)=>{
            if(_personalPalettes.SelectedItem is ColorPalette p && p.Id!=Current?.Id)
                Guard(()=>{RenderCards(_rows,p.Id);_prefs.Save();});
        };
        _find.TextChanged+=(_,_)=>{Cards();};
        return new StackPanel{Spacing=4,Children={_find,_cards,_personalPalettes,_personalColors,
            _name,_category,Row(Cmd("+ Créer","Créer avec la couleur active",()=>Create([Ink])),
            Cmd("Renommer","Enregistrer le nom et la catégorie",()=>Change(p=>p with{Name=_name.Text??"",Category=_category.Text?.Trim()??""})),
            Cmd("★","Basculer le favori",()=>Change(p=>p with{Favorite=!p.Favorite})),
            Cmd("↑","Monter",()=>MoveRow(-1)),Cmd("↓","Descendre",()=>MoveRow(1))),
            Row(Cmd("+ Active","Ajouter la couleur active",()=>Append([Ink])),
            Cmd("Dupliquer","Copier la palette",()=>{var p=Required();Create(p.Colors.ToArray());Change(x=>x with{ShadeNames=p.ShadeNames});}),
            Cmd("Supprimer","Supprimer uniquement la palette",()=>{
                var id=Required().Id;Confirm("Supprimer "+Required().Name+" ?",Cmd("Supprimer","Confirmer",()=>{PaletteStore.Delete(id);ReloadPersonalPalettes();_conflict.Children.Clear();}));
            })),Row(Async("Importer","Importer JSON ODL",ImportFile),Async("Exporter","Exporter la palette JSON",ExportFile),bulk),_conflict}};
    }
    void Confirm(string text,params Control[] choices)
    {
        _conflict.Children.Clear();_conflict.Children.Add(Label(text));_conflict.Children.Add(Row(choices));
        _conflict.Children.Add(Cmd("Annuler","Sans modification",()=>_conflict.Children.Clear()));
    }
    async Task ImportFile()
    {
        var files=await TopLevel.GetTopLevel(this)!.StorageProvider.OpenFilePickerAsync(new(){Title="Importer une palette ODL",AllowMultiple=false});
        if(files.FirstOrDefault()?.TryGetLocalPath() is not string path)return;
        var incoming=PersonalPaletteStore.Inspect(path);
        void Merge(bool replace){PaletteStore.Merge(path,replace);_conflict.Children.Clear();_find.Text="";ReloadPersonalPalettes();_message.Text="Import terminé";}
        if(incoming.Any(i=>_rows.Any(p=>p.Name.Equals(i.Name,StringComparison.OrdinalIgnoreCase))))
            Confirm("Noms déjà présents",Cmd("Remplacer","Remplacer les homonymes",()=>Merge(true)),Cmd("Conserver les deux","Ajouter des copies",()=>Merge(false)));
        else Merge(false);
    }
    async Task ExportFile()
    {
        var row=Required();
        var file=await TopLevel.GetTopLevel(this)!.StorageProvider.SaveFilePickerAsync(new(){SuggestedFileName=row.Name+".odlpalette.json"});
        if(file?.TryGetLocalPath() is string path)PaletteStore.ExportOne(path,row);
    }
    void RenderCards(ColorPalette[] rows,string? selected)
    {
        _rows=rows;Current=rows.FirstOrDefault(x=>x.Id==selected)??rows.FirstOrDefault();
        _conflict.Children.Clear();
        _prefs.Selected=Current?.Id;_name.Text=Current?.Name;_category.Text=Current?.Category;
        Cards();
    }
    Button Chip(string hex,string tip,Action click)
    {
        if(_brushes.Count>1024)_brushes.Clear();
        if(!_brushes.TryGetValue(hex,out var brush))_brushes[hex]=brush=Brush.Parse(hex);
        var b=Cmd("",tip,click);b.Background=brush;b.Padding=new Thickness(0);
        DecorateChip(b,hex);return b;
    }
    void Cards()
    {
        _cards.Children.Clear();_personalColors.Children.Clear();
        var filter=_find.Text?.Trim()??"";
        var rows=_rows.Where(p=>filter==""||(p.Name+" "+p.Category).Contains(filter,StringComparison.OrdinalIgnoreCase)).ToArray();
        if(rows.Length>0)_cards.Children.Add(VirtualRows(rows.Length,1,i=>{
            var p=rows[i];
            var b=Cmd("",p.Name,()=>_personalPalettes.SelectedItem=p);
            b.HorizontalAlignment=HorizontalAlignment.Stretch;b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            var strip=new Avalonia.Controls.Primitives.UniformGrid{Rows=1,Height=13};
            foreach(var c in p.Colors.Take(12))strip.Children.Add(new Border{Background=Brush.Parse(c)});
            b.Content=new StackPanel{Spacing=4,Children={Label((Current?.Id==p.Id?"●  ":"")+(p.Favorite?"★ ":"")+p.Name+"  ·  "+p.Category+"  "+p.Colors.Count),strip}};
            return b;
        },196));
        if(Current is {} row)_personalColors.Children.Add(VirtualRows(row.Colors.Count,Columns,i=>Shade(row,i),300));
    }
    internal void MoveShade(int from,int to)
    {
        if(from==to)return;
        var row=Required();
        var id=row.ShadeIds[from];
        void Move(int index)
        {
            Guard(()=>{
                PaletteStore.Update(rows=>{
                    int position=rows.FindIndex(p=>p.Id==row.Id);
                    if(position<0)return;
                    var p=rows[position];var order=Enumerable.Range(0,p.Colors.Count).ToList();
                    int origin=Array.IndexOf(p.ShadeIds,id);
                    if(origin<0)return;
                    order.RemoveAt(origin);order.Insert(Math.Min(index,order.Count),origin);
                    rows[position]=p with{Colors=order.Select(n=>p.Colors[n]).ToArray(),ShadeIds=order.Select(n=>p.ShadeIds[n]).ToArray(),ShadeNames=order.Select(n=>p.ShadeNames[n]).ToArray()};
                });
                ReloadPersonalPalettes(row.Id);
            });
        }
        Doc.History.Push(new UndoableAction("Ordre des nuances",()=>Move(from),()=>Move(to)));
    }
    Control Shade(ColorPalette row,int i)
    {
        string hex=row.Colors[i];
        var b=Chip(hex,row.ShadeNames[i]+" "+hex+" • Clic droit pour modifier",()=>ApplyPaletteColor(hex));

        var name=new TextBox{Text=row.ShadeNames[i],PlaceholderText="Nom facultatif",Width=155};
        var menu=b.ContextMenu!;
        void Option(string text,Action action){var m=new MenuItem{Header=text};m.Click+=(_,_)=>Guard(action);menu.Items.Add(m);}
        Option("Renommer",()=>{
            _conflict.Children.Clear();
            _conflict.Children.Add(name);
            _conflict.Children.Add(Cmd("Valider","Renommer la nuance",()=>{
                if(Current?.Id==row.Id)EditShades(l=>l[i]=(hex,name.Text??"",l[i].Id));
                _conflict.Children.Clear();
            }));
            name.Focus();name.SelectAll();
        });
        Option("Remplacer par la couleur active",()=>EditShades(l=>l[i]=(Ink,l[i].Name,l[i].Id)));
        Option("Dupliquer",()=>EditShades(l=>l.Insert(i+1,(hex,l[i].Name,Guid.NewGuid()))));
        Option("Supprimer",()=>EditShades(l=>l.RemoveAt(i)));
        var copy=new MenuItem{Header="Copier "+hex};copy.Click+=async (_,_)=>{try{await Copy(hex);}catch(Exception e){_message.Text=e.Message;}};menu.Items.Add(copy);
        EnableDrag(b,row,i);
        return Description(b,hex,row.ShadeNames[i]);
    }
}
