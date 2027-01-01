// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private sealed record CardInfo(string? Name=null,string? Notes=null,bool Favorite=false,bool Hidden=false,string? RemovedLabel=null);
    private sealed class CardActions(MainWindow owner,string library,Action refresh)
    {
        private string Store=>Path.Combine(CandidatePaths.DataDirectory,"cards-"+library+"-v1.json");
        private readonly HashSet<string> selection=[];
        private readonly Dictionary<string,string> labels=new();
        private readonly Dictionary<string,CardInfo> cards=Read(library);
        private static Dictionary<string,CardInfo> Read(string category){
            var file=Path.Combine(CandidatePaths.DataDirectory,"cards-"+category+"-v1.json");
            if(!File.Exists(file))return new();
            try{return JsonSerializer.Deserialize<Dictionary<string,CardInfo>>(File.ReadAllText(file))??new();}
            catch(Exception e){System.Diagnostics.Trace.TraceWarning(e.Message);return new();}
        }
        internal CardInfo Get(string key)=>cards.GetValueOrDefault(key)??new();
        internal bool MatchesName(string key,string query)=>SearchContains(Get(key).Name??"",query);
        private void SetHidden(string[] ids,bool hidden){
            foreach(var key in ids){
                cards[key]=Get(key) with{Hidden=hidden,RemovedLabel=hidden?labels.GetValueOrDefault(key):null};
                selection.Remove(key);
            }
            Save();refresh();
        }
        private void Save(){
            Directory.CreateDirectory(CandidatePaths.DataDirectory);
            var temp=Store+"."+Guid.NewGuid().ToString("N");
            try{File.WriteAllText(temp,JsonSerializer.Serialize(cards));File.Move(temp,Store,true);}
            finally{if(File.Exists(temp))File.Delete(temp);}
        }
        internal static CheckBox Favorite(bool value){
            var star=new CheckBox{Content="★ Favori",IsChecked=value};
            ToolTip.SetTip(star,"Ajouter ou retirer cette carte du filtre Favoris");
            return star;
        }
        private readonly TextBlock count=WorkshopSecondary("Sélection : 0");
        internal void RestoreButton(Panel panel){
            ToolTip.SetTip(count,"Nombre de cartes sélectionnées, y compris celles masquées par le filtre");
            panel.Children.Add(count);
            if(cards.Values.Any(c=>c.Hidden))panel.Children.Add(WorkshopButton("Réafficher les éléments retirés",async ()=>{
                try{
                    var hidden=cards.Where(pair=>pair.Value.Hidden).ToArray();
                    var picker=new Window{Title="Réafficher les éléments retirés",Width=540,Height=420,WindowStartupLocation=WindowStartupLocation.CenterOwner};
                    var rows=new StackPanel{Spacing=8,Margin=new Thickness(14)};
                    rows.Children.Add(WorkshopButton("Tout réafficher",()=>picker.Close(hidden.Select(p=>p.Key).ToArray())));
                    foreach(var (key,card) in hidden){
                        var label=card.Name??card.RemovedLabel??Path.GetFileName(key);
                        var restore=WorkshopButton(label,()=>picker.Close(new[]{key}));
                        ToolTip.SetTip(restore,key);
                        rows.Children.Add(restore);
                    }
                    picker.Content=new ScrollViewer{Content=rows};
                    if(await picker.ShowDialog<string[]?>(owner) is not {} keys)return;
                    SetHidden(keys,false);
                }catch(Exception e){await owner.ShowMessage("Bibliothèque",e.Message);}
            }));
        }
        internal Func<string[],Task<string?>>? Dependencies;
        internal Action<string[]>? DeleteOwned;
        internal Action<string[]>? Forget;
        internal Func<string,bool>? CanDelete;
        private async Task Remove(string[] ids){
            var notice=Dependencies==null?null:await Dependencies(ids);
            var dialog=new Window{Title="Supprimer de la bibliothèque",Width=540,SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner};
            var panel=new StackPanel{Spacing=10,Margin=new Thickness(18)};
            panel.Children.Add(WorkshopHeading($"{ids.Length} élément(s) sélectionné(s)",18));
            panel.Children.Add(WorkshopSecondary(notice??"Les fichiers sources, les ressources partagées et les jeux sont conservés."));
            panel.Children.Add(WorkshopButton("Retirer de la bibliothèque · conserver les fichiers",()=>dialog.Close(1)));
            if(notice==null&&DeleteOwned!=null&&ids.All(k=>CanDelete?.Invoke(k)==true)){
                panel.Children.Add(WorkshopSecondary("Contrôle des projets ouverts, récents et de la bibliothèque. Vérifiez aussi vos projets conservés ailleurs."));
                var confirm=new CheckBox{Content="Je confirme la suppression définitive des copies ODL"};
                var erase=WorkshopButton("Supprimer définitivement les ressources importées",()=>dialog.Close(2));
                erase.IsEnabled=false;
                confirm.IsCheckedChanged+=(_,_)=>erase.IsEnabled=confirm.IsChecked==true;
                panel.Children.Add(confirm);panel.Children.Add(erase);
            }
            panel.Children.Add(WorkshopButton("Annuler",()=>dialog.Close(0)));
            dialog.Content=panel;
            int mode=await dialog.ShowDialog<int>(owner);
            if(mode==0)return;
            if(mode==2){
                if(Dependencies!=null&&await Dependencies(ids) is {} conflict)throw new IOException(conflict);
                DeleteOwned!(ids);
            }
            if(mode==1){SetHidden(ids,true);return;}
            foreach(var key in ids){cards.Remove(key);selection.Remove(key);}
            Save();Forget?.Invoke(ids);refresh();
        }
        internal Control Tools(Control card,string key,string title,string? folder,Action open,
            Action? edit=null,Action<string>? rename=null,Func<bool>? starred=null,Action? toggle=null,string? detail=null){
            labels[key]=title;
            var menu=LibraryMenu(card);
            MenuItem Add(string text,Action action)=>LibraryCommand(menu,text,action);
            async void Edit(bool notes){
                try{
                    var dialog=new Window{Title=notes?"Modifier la fiche":"Renommer",Width=500,SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner};
                    var box=new TextBox{Text=notes?Get(key).Notes:Get(key).Name??title,AcceptsReturn=notes,MinHeight=notes?90:32,PlaceholderText=notes?"Notes personnelles":"Nom"};
                    dialog.Content=new StackPanel{Spacing=10,Margin=new Thickness(16),Children={WorkshopHeading(title,17),
                        WorkshopSecondary(detail??folder??""),box,WorkshopButton("Enregistrer",()=>dialog.Close(true),true)}};
                    if(!await dialog.ShowDialog<bool>(owner))return;
                    string value=box.Text?.Trim()??"";
                    if(notes)cards[key]=Get(key) with{Notes=value};
                    else if(value.Length==0)return;
                    else if(rename!=null)rename(value);
                    else cards[key]=Get(key) with{Name=value};
                    Save();refresh();
                }catch(Exception e){await owner.ShowMessage("Bibliothèque",e.Message);}
            }
            Add("Ouvrir",open);
            Add("Renommer",()=>Edit(false));
            Add("Modifier la fiche",edit??(()=>Edit(true)));
            Add("Ouvrir le dossier",()=>owner.OpenLiveryFolder(folder!)).IsEnabled=Directory.Exists(folder);
            var fav=Add("",async ()=>{
                try{
                    if(toggle!=null)toggle();
                    else{cards[key]=Get(key) with{Favorite=!Get(key).Favorite};Save();refresh();}
                }catch(Exception e){await owner.ShowMessage("Favoris",e.Message);}
            });
            var check=new CheckBox{Content="Sélectionner",IsChecked=selection.Contains(key)};
            ToolTip.SetTip(check,"Sélectionner pour une suppression groupée");
            check.IsCheckedChanged+=(_,_)=>{if(check.IsChecked==true)selection.Add(key);else selection.Remove(key);count.Text=$"Sélection : {selection.Count}";};
            var remove=Add("",async ()=>{
                try{await Remove(selection.Contains(key)?selection.ToArray():[key]);}
                catch(Exception e){await owner.ShowMessage("Suppression impossible",e.Message);refresh();}
            });
            menu.Opened+=(_,_)=>{
                fav.Header=(starred?.Invoke()??Get(key).Favorite)?"Retirer des favoris":"Ajouter aux favoris";
                remove.Header=selection.Contains(key)&&selection.Count>1?$"Supprimer la sélection ({selection.Count})…":"Supprimer…";
            };
            return LiveryRow(check,LibraryMore(card,title));
        }
    }

    private static ContextMenu LibraryMenu(Control card)=>card.ContextMenu??=new ContextMenu();
    private static MenuItem LibraryCommand(ContextMenu menu,string text,Action action)
    {
        var item=new MenuItem{Header=text};
        item.Click+=(_,_)=>action();
        menu.Items.Add(item);
        return item;
    }
    private static Button LibraryMore(Control card,string title)
    {
        var more=WorkshopButton("…",()=>LibraryMenu(card).Open(card));
        ToolTip.SetTip(more,"Actions · "+title);
        return more;
    }
}
