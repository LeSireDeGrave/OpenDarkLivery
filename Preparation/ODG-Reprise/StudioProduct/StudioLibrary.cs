// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.Platform.Storage;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private async void ShowStudioLibrary(bool refresh=false)
    {
        if(_workshopEditorOpened){ NewWorkshopTab().ShowStudioLibrary(refresh);return; }
        _workshopDraft=null;
        var timing=WorkshopTiming.Begin("models");
        var page=WorkshopPage();
        page.Children.Add(WorkshopHeading("Modèles 3D",36));
        var status=WorkshopSecondary("Lecture de la liste des véhicules…");
        var screen=WorkshopScreen("Modèles 3D",page);
        page.Children.Add(status);
        SetWorkshopScreen(screen);
        await StudioRegistry.EnsureIndex(refresh);
        if(WorkshopStartContent.Content!=screen)return;
        timing?.Mark("index");
        // A simulator alias can refer to an existing local model by its exact key.
        // Such an alias does not certify that the simulator uses the same UVs.
        PersonalModel[] personal;
        try{personal=await System.Threading.Tasks.Task.Run(PersonalModel.List);}
        catch(Exception error){status.Text=error.Message;return;}
        if(WorkshopStartContent.Content!=screen)return;
        var imports=personal.ToDictionary(m=>m.Key);
        var entries=personal.Select(m=>m.Entry).Concat(StudioRegistry.Entries).ToArray();
        var keys=entries.Where(e=>!e.Standalone).Select(e=>e.Key).ToHashSet();
        var models=entries.Where(e=>!e.Standalone || !keys.Contains(e.NativeId))
            .OrderBy(e=>e.Manufacturer).ThenBy(e=>e.Label).ToArray();
        var search=new TextBox { PlaceholderText="Marque ou modèle",Width=250,Name="StudioModelSearch" };
        ComboBox Filter(string title,IEnumerable<string> options)=>new()
        {
            ItemsSource=new[]{title}.Concat(options.Distinct().Order()).ToArray(),SelectedIndex=0,MaxWidth=240
        };
        var make=Filter("Toutes les marques",models.Select(e=>e.Manufacturer));
        var game=Filter("Toutes les provenances",models.Select(e=>e.Simulator));
        string State(StudioVehicle m)=>imports.TryGetValue(m.Key,out var own)
            ? !own.HasUv?"Sans UV":own.Guide==null?"UV non vérifiées":"Gabarit personnel"
            : m.Label.Contains("non calibré",StringComparison.OrdinalIgnoreCase)?"Aperçu non calibré":"Contrôle à l’ouverture";
        var uv=Filter("Tous les états UV",models.Select(State));
        var games=LiveryGames.Profiles.ToArray();
        var simulator=new ComboBox{ItemsSource=new[]{"Tous les catalogues"}.Concat(games.Select(g=>g.Name)).ToArray(),SelectedIndex=0,MaxWidth=240};
        ToolTip.SetTip(simulator,"Correspondance exacte de l’identifiant du véhicule. Les essais personnels restent non vérifiés.");
        Dictionary<string,string>? categories=null;
        string Category(StudioVehicle m)=>categories?.GetValueOrDefault(m.Key)??(imports.ContainsKey(m.Key)?"Essais personnels":
            m.Folder!=null?"Aperçus":"Modèles intégrés");
        var category=Filter("Toutes les catégories",models.Select(Category));
        var favorites=new CheckBox { Content="Favoris" };
        var file=Path.Combine(Studio007Start.State,"studio-favorites-v1.json");
        HashSet<string> saved=[];
        try { if(File.Exists(file))saved=JsonSerializer.Deserialize<HashSet<string>>(File.ReadAllText(file))??[]; }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException)
        { status.Text=ex.Message; }
        page.Children.Add(LiveryRow(WorkshopButton("Importer un modèle 3D…",ImportPersonalModel,true),
            search,make,game,simulator,category,uv,favorites,WorkshopButton("Actualiser",()=>ShowStudioLibrary(true))));
        var list=new ListBox { ItemsPanel=new FuncTemplate<Panel?>(()=>new VirtualizingStackPanel()) };
        page.Children.Add(list);
        var columns=1;
        void FilterModels()
        {
            var sample=WorkshopTiming.Begin("model-filter");
            var terms=(search.Text??"").Split(' ',StringSplitOptions.RemoveEmptyEntries);
            var shown=models.Where(e=>(make.SelectedIndex<=0 || Equals(make.SelectedItem,e.Manufacturer)) &&
                (game.SelectedIndex<=0 || Equals(game.SelectedItem,e.Simulator)) &&
                (categories==null || categories.ContainsKey(e.Key)) &&
                (category.SelectedIndex<=0 || Equals(category.SelectedItem,Category(e))) &&
                (uv.SelectedIndex<=0 || Equals(uv.SelectedItem,State(e))) &&
                (favorites.IsChecked!=true || saved.Contains(e.Key)) &&
                terms.All(t=>e.Label.Contains(t,StringComparison.CurrentCultureIgnoreCase) ||
                    e.Manufacturer.Contains(t,StringComparison.CurrentCultureIgnoreCase))).ToArray();
            list.ItemsSource=shown.Chunk(columns).ToArray();
            status.Text=$"{shown.Length} modèle{(shown.Length>1?"s":"")} · Une association personnelle ne certifie pas la compatibilité avec le jeu.";
            sample?.Complete(new { count=shown.Length });
        }
        list.ItemTemplate=new FuncDataTemplate<StudioVehicle[]>((items,scope)=>
        {
            if(items==null)return null;
            var row=new Grid {ColumnDefinitions=new(string.Join(',',Enumerable.Repeat("*",columns))),ColumnSpacing=10};
            foreach(var (entry,index) in items.Select((e,i)=>(e,i)))
            {
                var own=imports.GetValueOrDefault(entry.Key);
                var button=WorkshopChoice(entry.Label,"vehicle",false,()=>_ = CreateStudio007(entry.Key),
                    own==null?entry.Simulator:"Essai libre · non vérifié\n"+own.Caption,
                    studioThumbnail:own==null?StudioRegistry.Thumbnail(entry.Key):Path.Combine(PersonalModel.Folder(own.Key),"thumbnail.png"),largePreview:true);
                button.Name="Studio007"+entry.Key;
                button.HorizontalAlignment=HorizontalAlignment.Stretch;
                var star=new CheckBox { Content="Favori",IsChecked=saved.Contains(entry.Key) };
                star.IsCheckedChanged+=(_,_)=>{
                    if(star.IsChecked==true)saved.Add(entry.Key);else saved.Remove(entry.Key);
                    try
                    {
                        Directory.CreateDirectory(Studio007Start.State);
                        File.WriteAllText(file+".tmp",JsonSerializer.Serialize(saved));
                        File.Move(file+".tmp",file,true);
                    }
                    catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){status.Text=ex.Message;}
                    if(favorites.IsChecked==true)FilterModels();
                };
                var tile=new StackPanel {Children={button,star}};
                if(own!=null)tile.Children.Add(WorkshopButton("Associer véhicule et gabarit…",()=>BindPersonalModel(own)));
                Grid.SetColumn(tile,index);row.Children.Add(tile);
            }
            return row;
        });
        void Resize()
        {
            list.Height=Math.Max(230,screen.Bounds.Height-230);
            var next=Math.Max(1,(int)(page.Bounds.Width/320));
            if(next!=columns){columns=next;FilterModels();}
        }
        page.SizeChanged+=(_,_)=>Resize();
        screen.SizeChanged+=(_,_)=>Resize();
        search.TextChanged+=(_,_)=>FilterModels();
        make.SelectionChanged+=(_,_)=>FilterModels();
        game.SelectionChanged+=(_,_)=>FilterModels();
        int revision=0;
        simulator.SelectionChanged+=async (_,_)=>{
            var request=++revision;
            var index=simulator.SelectedIndex-1;
            try
            {
                if(index<0)categories=null;
                else
                {
                    var id=games[index].Id;
                    categories=new();
                    FilterModels();
                    status.Text="Lecture du catalogue…";
                    if(id=="ac")await AcGarage.PrepareAsync();
                    var matches=await System.Threading.Tasks.Task.Run(()=>{
                        var byId=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
                        foreach(var group in VehicleCatalog.For(id).Classes)
                            foreach(var car in group.Cars)
                            {
                                byId.TryAdd(car.Id,group.Name);
                                if(car.NativeId!=null)byId.TryAdd(car.NativeId,group.Name);
                            }
                        var result=new Dictionary<string,string>();
                        foreach(var model in models)
                        {
                            var own=imports.GetValueOrDefault(model.Key);
                            if((own?.Game??model.Game)!=id)continue;
                            string? key=own?.Vehicle??(model.Key=="formula"?"formula_k":model.NativeId);
                            if(byId.TryGetValue(key,out var name))result[model.Key]=name;
                        }
                        return result;
                    });
                    if(request!=revision || WorkshopStartContent.Content!=screen)return;
                    categories=matches;
                }
                category.ItemsSource=new[]{"Toutes les catégories"}.Concat(models.Where(m=>categories==null||categories.ContainsKey(m.Key))
                    .Select(Category).Distinct().Order()).ToArray();
                category.SelectedIndex=0;
                FilterModels();
            }
            catch(Exception e){if(request==revision)status.Text=e.Message;}
        };
        category.SelectionChanged+=(_,_)=>FilterModels();
        uv.SelectionChanged+=(_,_)=>FilterModels();
        favorites.IsCheckedChanged+=(_,_)=>FilterModels();
        Resize();
        FilterModels();
        Dispatcher.UIThread.Post(()=>{
            if(WorkshopStartContent.Content==screen)timing?.Complete(new { count=models.Length });
        },DispatcherPriority.Background);
    }

    private async void ImportPersonalModel()
    {
        try
        {
            var file=await PickWorkshopFile("Importer un modèle avec ressources intégrées",new FilePickerFileType("GLB ou glTF autonome"){Patterns=["*.glb","*.gltf"]});
            if(file==null)return;
            var model=await RunLiveryIo(()=>PersonalModel.Import(file));
            await CreateStudio007(model.Key);
        }
        catch(Exception e){await ShowMessage("Import du modèle",e.Message);}
    }

    private async void AddPersonalChoices(StackPanel panel,WorkshopVehicle vehicle)
    {
        try
        {
            var models=await System.Threading.Tasks.Task.Run(PersonalModel.List);
            if(_workshopDraft?.Vehicle!=vehicle)return;
            foreach(var model in models.Where(m=>m.Game==vehicle.Game && !string.IsNullOrEmpty(m.Vehicle) &&
                (m.Vehicle==vehicle.Id || m.Vehicle==vehicle.InstalledId)))
                panel.Children.Add(WorkshopButton("Ouvrir en essai libre · "+model.Name+" · compatibilité non vérifiée",async ()=>{
                    var page=NewWorkshopTab(skipHome:true);
                    await page.CreateStudio007(model.Key);
                }));
        }
        catch(Exception e){panel.Children.Add(WorkshopSecondary(e.Message));}
    }

    private async void BindPersonalModel(PersonalModel model)
    {
        var dialog=new Window{Title=model.Name,Width=570,Height=520,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var games=LiveryGames.Profiles.ToArray();
        var game=new ComboBox{ItemsSource=new[]{"Sans simulateur"}.Concat(games.Select(g=>g.Name)).ToArray(),
            SelectedIndex=Array.FindIndex(games,g=>g.Id==model.Game)+1,HorizontalAlignment=HorizontalAlignment.Stretch};
        var vehicle=new TextBox{Text=model.Vehicle,PlaceholderText="Identifiant du véhicule dans le simulateur"};
        var options=new ComboBox{PlaceholderText="Choisir dans le catalogue",HorizontalAlignment=HorizontalAlignment.Stretch};
        var label=WorkshopSecondary(model.Guide==null?"Aucun gabarit":"Gabarit personnel conservé");
        string? path=null;
        var guides=new ComboBox{PlaceholderText="Choisir dans les gabarits UV",HorizontalAlignment=HorizontalAlignment.Stretch};
        try
        {
            var pngs=await System.Threading.Tasks.Task.Run(UvLibrary.AvailablePng);
            guides.ItemsSource=pngs.Select(p=>new ComboBoxItem{Content=Path.GetFileName(p),Tag=p}).ToArray();
            guides.IsEnabled=pngs.Length>0;
        }
        catch(Exception e){label.Text=e.Message;}
        guides.SelectionChanged+=(_,_)=>{
            if(guides.SelectedItem is ComboBoxItem{Tag:string p}){path=p;label.Text=Path.GetFileName(p);}
        };
        async void LoadCars()
        {
            options.ItemsSource=null;
            var index=game.SelectedIndex-1;
            vehicle.IsEnabled=index>=0;
            if(index<0)return;
            try
            {
                var id=games[index].Id;
                if(id=="ac")await AcGarage.PrepareAsync();
                if(game.SelectedIndex!=index+1)return;
                var cars=VehicleCatalog.For(id).Classes.SelectMany(c=>c.Cars).OrderBy(c=>c.Name).ToArray();
                options.ItemsSource=cars.Select(c=>new ComboBoxItem{Content=c.Name,Tag=c.NativeId??c.Id}).ToArray();
            }
            catch(Exception e){label.Text=e.Message;}
        }
        game.SelectionChanged+=(_,_)=>{vehicle.Text="";LoadCars();};
        options.SelectionChanged+=(_,_)=>{if(options.SelectedItem is ComboBoxItem item)vehicle.Text=item.Tag as string;};
        LoadCars();
        var pick=WorkshopButton("Gabarit PNG…",async ()=>{
            var files=await dialog.StorageProvider.OpenFilePickerAsync(new(){Title="Gabarit UV carré",FileTypeFilter=[new("PNG"){Patterns=["*.png"]}]});
            if(files.FirstOrDefault()?.TryGetLocalPath() is string png){guides.SelectedIndex=-1;path=png;label.Text=Path.GetFileName(png);}
        });
        var save=WorkshopButton("Enregistrer",()=>dialog.Close(true),true);
        dialog.Content=new StackPanel{Margin=new Thickness(20),Spacing=10,Children={
            WorkshopHeading("Association personnelle",22),
            WorkshopSecondary("Pour les prochains ateliers. La compatibilité avec le jeu reste à vérifier."),
            game,options,vehicle,guides,LiveryRow(pick,label),LiveryRow(save,WorkshopButton("Annuler",()=>dialog.Close(false)))}};
        if(!await dialog.ShowDialog<bool>(this))return;
        var selected=game.SelectedIndex>0?games[game.SelectedIndex-1].Id:null;
        var id=selected==null?null:vehicle.Text?.Trim();
        try
        {
            await RunLiveryIo(()=>{
                var associated=model.Associate(selected,string.IsNullOrEmpty(id)?null:id,path);
                if(path!=null)UvLibrary.Scan([path],[]);
                return associated;
            });
            ShowStudioLibrary();
        }
        catch(Exception e){await ShowMessage("Association",e.Message);}
    }
}
