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

    internal Func<IShape[]> Selection=()=>[];
    internal Action<IShape[]> SelectUsers=_=>{};
    Document Doc=>(Document)_document();
    readonly TextBox _inkName=new(){PlaceholderText="Nom de la couleur"};
    readonly StackPanel _links=new(){Spacing=3},_deletion=new();
    readonly TextBlock _binding=new(){TextWrapping=TextWrapping.Wrap};
    readonly TextBox _from=new(){PlaceholderText="HEX source"},_to=new(){PlaceholderText="HEX destination"};
    readonly ComboBox _scope=new(){ItemsSource=new[]{"Sélection actuelle","Calque actif","Groupe sélectionné","Document entier"},SelectedIndex=0,HorizontalAlignment=HorizontalAlignment.Stretch};
    readonly CheckBox[] _options=new[]{"Remplissages","Contours","Points de dégradés","Inclure les objets masqués","Inclure les objets verrouillés","Conserver les indépendantes","Lier les éléments remplacés"}
        .Select((s,i)=>new CheckBox{Content=s,IsChecked=i<3,MinHeight=25}).ToArray();
    readonly TextBlock _count=new(){TextWrapping=TextWrapping.Wrap};
    Guid _activeId;
    string? _linkSignature;
    Document? _counted;
    long _countedAt=-1;
    Dictionary<Guid,int> _usage=[];
    GlobalInk ActiveLink()=>Doc.GlobalColors.FirstOrDefault(c=>c.Id==_activeId)??throw new InvalidOperationException("Choisissez une couleur liée.");
    InkSlot[] Targets()
    {
        int channel=Target switch{PaletteTarget.Fill=>InkSlot.Fill,PaletteTarget.Stroke=>InkSlot.Stroke,_=>_properties.ActiveStop};
        var selected=Selection().SelectMany(GroupHierarchy.Leaves).ToHashSet();
        return Doc.Layers.Where(l=>!l.IsLocked).SelectMany(l=>LinkedInks.Slots(l.Shapes,true,false))
            .Where(s=>selected.Contains(s.Shape)&&s.Channel==channel&&(channel!=InkSlot.Fill||s.Shape.VisualStyle.FillGradient==null)).ToArray();
    }
    void Choose(GlobalInk ink)
    {
        _activeId=ink.Id;_inkName.Text=ink.Name;SetInk(ink.Hex);_linkSignature=null;RefreshLinks();
    }
    internal void MakeLinks(IEnumerable<string> hexes,bool apply=false)
    {
        var items=hexes.Select((hex,i)=>GlobalInk.New(i==0?_inkName.Text??"":hex,hex)).ToArray();
        if(items.Length==0)return;
        var targets=apply?Targets():[];
        LinkedInks.Commit(Doc,"Créer des couleurs liées",[..Doc.GlobalColors,..items],targets,items[0],activate:apply);
        Choose(items[0]);Reveal(7,true);_prefs.Save();
    }
    internal void BindInk(GlobalInk? ink,bool independent=false)
    {
        var slots=Targets();
        if(slots.Length==0){_message.Text="Sélectionnez une cible compatible et déverrouillée.";return;}
        _message.Text="";
        LinkedInks.Commit(Doc,independent?"Appliquer une couleur":ink==null?"Dissocier":"Lier une couleur",Doc.GlobalColors,slots,
            independent?null:ink,independent?VectorColor.Parse(ink!.Hex):null,activate:ink!=null);
        RefreshLinks();
    }
    void DeleteInk()
    {
        var ink=ActiveLink();
        var remaining=Doc.GlobalColors.Where(x=>x.Id!=ink.Id).ToArray();
        InkSlot[] Uses()=>LinkedInks.All(Doc).Where(s=>s.Read().Key?.Id==ink.Id).ToArray();
        void Remove(GlobalInk? other){
            if(Doc.GlobalColors.SingleOrDefault(x=>x.Id==ink.Id)!=ink)return;
            LinkedInks.Commit(Doc,"Supprimer une couleur liée",Doc.GlobalColors.Where(x=>x.Id!=ink.Id).ToArray(),Uses(),other);
            _deletion.Children.Clear();RefreshLinks();
        }
        if(Uses().Length==0){Remove(null);return;}
        _deletion.Children.Clear();_deletion.Children.Add(Label("Supprimer "+ink.Name+" ?"));
        if(remaining.Length>0){
            var replace=new ComboBox{ItemsSource=remaining.Select(i=>i.Name+" "+i.Hex).ToArray(),SelectedIndex=0,HorizontalAlignment=HorizontalAlignment.Stretch};
            _deletion.Children.Add(replace);
            _deletion.Children.Add(Cmd("Remplacer","Rediriger les liaisons",()=>Remove(Doc.GlobalColors.Single(x=>x.Id==remaining[replace.SelectedIndex].Id))));
        }
        _deletion.Children.Add(Row(Cmd("Dissocier","Garder les valeurs",()=>Remove(null)),Cmd("Annuler","Conserver la couleur",()=>_deletion.Children.Clear())));
    }
    void SelectLinked()
    {
        var id=ActiveLink().Id;
        SelectUsers(Doc.Layers.SelectMany(l=>l.Shapes).Where(root=>LinkedInks.Slots([root]).Any(s=>s.Read().Key?.Id==id)).ToArray());
    }
    void RefreshLinks()
    {
        if(!_attached||_document() is not Document doc)return;
        if(doc.InkWarning!=null)_message.Text=doc.InkWarning;
        if(doc.GlobalColors.Length==0){_links.Children.Clear();_binding.Text="";_linkSignature=null;_activeId=Guid.Empty;return;}
        var picked=Selection().SelectMany(GroupHierarchy.Leaves).ToArray();
        _binding.Text=string.Join(" · ",LinkedInks.Slots(picked).Where(s=>s.Read().Key!=null)
            .Select(s=>"🔗 "+(s.Channel==InkSlot.Background?"Arrière-plan":s.Channel==-2?"Fond":s.Channel==-1?"Contour":"Point "+(s.Channel+1))+" "+s.Read().Key!.Name).Distinct());
        if(!_prefs.Open[7])return;
        if(!doc.GlobalColors.Any(c=>c.Id==_activeId)){_activeId=doc.GlobalColors[0].Id;_inkName.Text=doc.GlobalColors[0].Name;}
        if(_counted!=doc||_countedAt!=doc.InkRevision){
            _counted=doc;_countedAt=doc.InkRevision;
            _usage=LinkedInks.All(doc).Select(s=>s.Read().Key).OfType<InkKey>().GroupBy(k=>k.Id).ToDictionary(g=>g.Key,g=>g.Count());
        }
        var counts=_usage;
        string signature=_activeId+string.Join("|",doc.GlobalColors.Select(i=>i.ToString()+counts.GetValueOrDefault(i.Id)));
        if(_linkSignature==signature)return;
        _linkSignature=signature;_links.Children.Clear();
        var entries=doc.GlobalColors;
        _links.Children.Add(VirtualRows(entries.Length,1,i=>{
            var ink=entries[i];var c=VectorColor.Parse(ink.Hex);var hsv=Picker.ToHsv(c);
            var chip=Chip(ink.Hex,ink.Name+" "+ink.Hex,()=>Choose(ink));
            var bar=new DockPanel();
            DockPanel.SetDock(chip,Dock.Left);bar.Children.Add(chip);
            var title=Cmd("",$"RVB {c.R} {c.G} {c.B} • TSV {hsv.Hue:F0}° {hsv.Saturation:P0} {hsv.Value:P0} • Alpha {c.A}",()=>Choose(ink));
            title.HorizontalAlignment=HorizontalAlignment.Stretch;
            title.Content=new TextBlock{Text=$"{(_activeId==ink.Id?"● ":"")}🔗 {ink.Name}\n{ink.Hex}   × {counts.GetValueOrDefault(ink.Id)}"+(_prefs.Mode==2?"   α "+c.A:""),TextTrimming=TextTrimming.CharacterEllipsis};
            bar.Children.Add(title);return bar;
        },250));
    }
    InkSlot[] Matches()=>VectorColor.TryParse(_from.Text,out var color)?LinkedInks.Matches(Doc,Selection(),_scope.SelectedIndex,color,
        On(0),On(1),On(2),On(3),On(4),On(5)):[];
    bool On(int index)=>_options[index].IsChecked==true;
    void PreviewReplacement()
    {
        if(!_attached||!VectorColor.TryParse(_from.Text,out _)){_count.Text="Choisissez la couleur source";return;}
        var slots=Matches();_count.Text=$"{slots.Select(s=>s.Shape.Id).Distinct().Count()} objets · {slots.Length} propriétés";
    }
    void Replace()
    {
        var slots=Matches();if(slots.Length==0)return;
        var color=VectorColor.Parse(_to.Text??"");
        var ink=On(6)?GlobalInk.New(_inkName.Text??"",color.ToHex()):null;
        LinkedInks.Commit(Doc,"Remplacer une couleur",ink==null?Doc.GlobalColors:[..Doc.GlobalColors,ink],slots,ink,color);
        PreviewReplacement();RefreshLinks();
    }
    Control LinkedPanel()
    {
        _inkName.Name="LinkedColorName";_from.Name="ReplaceSource";_to.Name="ReplaceDestination";_scope.Name="ReplaceScope";
        var replace=new StackPanel{Spacing=3,IsVisible=false};
        replace.Children.Add(_from);replace.Children.Add(Cmd("Source ← active","Utiliser la couleur active",()=>_from.Text=Ink));
        replace.Children.Add(_to);replace.Children.Add(Cmd("Destination ← active","Utiliser la couleur active",()=>_to.Text=Ink));
        replace.Children.Add(_scope);
        foreach(var option in _options){replace.Children.Add(option);option.IsCheckedChanged+=(_,_)=>PreviewReplacement();}
        _from.TextChanged+=(_,_)=>PreviewReplacement();_scope.SelectionChanged+=(_,_)=>PreviewReplacement();
        replace.Children.Add(_count);replace.Children.Add(Cmd("Remplacer","Une seule étape dans l’historique",Replace));
        return new StackPanel{Spacing=3,Children={_links,_inkName,_activePreview,
            Row(Cmd("+ Créer","Depuis la couleur active",()=>MakeLinks([Ink])),
                Cmd("Modifier","Actualiser toutes les liaisons avec la couleur active",()=>LinkedInks.Edit(Doc,ActiveLink() with{Hex=Ink})),
                Cmd("Renommer","Enregistrer le nom",()=>{if(!string.IsNullOrWhiteSpace(_inkName.Text))LinkedInks.Edit(Doc,ActiveLink() with{Name=_inkName.Text.Trim()});}),
                Cmd("Dupliquer","Nouvel identifiant",()=>{_inkName.Text=ActiveLink().Name+" · copie";MakeLinks([ActiveLink().Hex]);})),
            Row(Cmd("Appliquer","Valeur indépendante",()=>BindInk(ActiveLink(),true)),Cmd("🔗 Lier","Lier la cible active",()=>BindInk(ActiveLink())),
                Cmd("Dissocier","Garder la couleur effective",()=>BindInk(null)),Cmd("Sélectionner","Objets utilisant cette liaison",SelectLinked),
                Cmd("Supprimer","Supprimer la couleur",DeleteInk)),_deletion,
            Cmd("Remplacer une couleur","Remplacement par valeur",()=>{replace.IsVisible=!replace.IsVisible;_from.Text??=Ink;PreviewReplacement();}),replace}};
    }
    readonly TextBlock _activePreview=new(){TextWrapping=TextWrapping.Wrap};
}
