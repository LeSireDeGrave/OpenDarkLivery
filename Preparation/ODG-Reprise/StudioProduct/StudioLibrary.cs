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
            ? !own.HasUv?"Sans UV":own.Guide!=null?"Gabarit personnel":File.Exists(own.Data("uv.png"))?"Gabarit généré":"UV à analyser"
            : m.Label.Contains("non calibré",StringComparison.OrdinalIgnoreCase)?"Aperçu non calibré":"Contrôle à l’ouverture";
        var uv=Filter("Tous les états UV",models.Select(State));
        var games=LiveryGames.Profiles.ToArray();
        var simulator=new ComboBox{ItemsSource=new[]{"Tous les catalogues"}.Concat(games.Select(g=>g.Name)).ToArray(),SelectedIndex=0,MaxWidth=240};
        ToolTip.SetTip(simulator,"Correspondance exacte de l’identifiant du véhicule. Les essais personnels restent non vérifiés.");
        Dictionary<string,string>? categories=null;
        string Category(StudioVehicle m)=>categories?.GetValueOrDefault(m.Key)??(imports.TryGetValue(m.Key,out var user)?(user.Links.Any(x=>x.Enabled)?"Véhicules référencés":"Modèles libres / Hors simulateur"):
            m.Folder!=null?"Aperçus":"Modèles intégrés");
        var category=Filter("Toutes les catégories",models.Select(Category));
        var favorites=new CheckBox { Content="Favoris" };
        var file=Path.Combine(Studio007Start.State,"studio-favorites-v1.json");
        HashSet<string> saved=[];
        try { if(File.Exists(file))saved=JsonSerializer.Deserialize<HashSet<string>>(File.ReadAllText(file))??[]; }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException)
        { status.Text=ex.Message; }
        page.Children.Add(LiveryRow(WorkshopButton("Importer des véhicules",ImportPersonalModel,true),WorkshopButton("Dossier…",async ()=>await ImportVehicles(true)),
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
                var button=WorkshopChoice(entry.Label,"vehicle",false,()=>OpenVehicleEntry(own,entry,simulator.SelectedIndex>0?games[simulator.SelectedIndex-1].Id:null),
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
                if(own!=null){
                    var edit=WorkshopButton("⚙  Fiche véhicule · simulateurs…",()=>BindPersonalModel(own));
                    ToolTip.SetTip(edit,"Identité commune, modèles et profils par jeu");
                    tile.Children.Add(edit);
                }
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
                            if(own!=null){
                                if(own.InGame(id))result[model.Key]=string.IsNullOrWhiteSpace(own.Card?.Category)?"Véhicules référencés":own.Card.Category;
                                continue;
                            }
                            if(model.Game!=id)continue;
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

    private static async System.Threading.Tasks.Task GenerateVehicleThumbnail(PersonalModel model,
        Border preview,System.Threading.CancellationToken cancellation)
    {
        var ready=new System.Threading.Tasks.TaskCompletionSource<byte[]>(System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously);
        preview.Child=RenderProvider.Create(model.Key,message=>{
            var type=message.GetProperty("type").GetString();
            if(type=="thumbnail")ready.TrySetResult(message.GetProperty("png").GetBytesFromBase64());
            if(type=="error")ready.TrySetException(new InvalidDataException(message.GetProperty("message").GetString()));
        },error=>ready.TrySetException(new InvalidDataException(error)));
        try{
            var data=await ready.Task.WaitAsync(TimeSpan.FromSeconds(60),cancellation);
            File.WriteAllBytes(model.Data("thumbnail.png"),data);
        }finally{preview.Child=null;}
    }
    private async void OpenVehicleEntry(PersonalModel? model,StudioVehicle entry,string? game)
    {
        try{
            var link=model?.Links.FirstOrDefault(l=>l.Enabled&&l.Game==game);
            if(link==null){await CreateStudio007(entry.Key);return;}
            var selected=await RunLiveryIo(link.Workspace);
            await CreateStudio007(selected.Key);
        }catch(Exception e){await ShowMessage("Variante technique",e.Message);}
    }
    private async void ImportPersonalModel()=>await ImportVehicles(false);
    private async System.Threading.Tasks.Task ImportVehicles(bool directory)
    {
        try{
            string[] paths;
            if(directory){
                var root=(await StorageProvider.OpenFolderPickerAsync(new(){Title="Dossier de véhicules"})).FirstOrDefault()?.TryGetLocalPath();
                if(root==null)return;
                paths=await System.Threading.Tasks.Task.Run(()=>Directory.EnumerateFiles(root,"*",new EnumerationOptions{RecurseSubdirectories=true,IgnoreInaccessible=true,AttributesToSkip=FileAttributes.ReparsePoint})
                    .Where(p=>Path.GetExtension(p).ToLowerInvariant() is ".glb" or ".gltf" or ".obj").ToArray());
            }else{
                var files=await StorageProvider.OpenFilePickerAsync(new(){Title="Importer des véhicules",AllowMultiple=true,FileTypeFilter=[new("GLB, glTF, OBJ"){Patterns=["*.glb","*.gltf","*.obj"]}]});
                paths=files.Select(f=>f.TryGetLocalPath()).OfType<string>().ToArray();
            }
            if(paths.Length==0)return;
            using var cancel=new System.Threading.CancellationTokenSource();
            var progress=new ProgressBar{Maximum=paths.Length};
            var label=WorkshopSecondary("");
            var log=new TextBox{IsReadOnly=true,AcceptsReturn=true,Height=170};
            var preview=new Border{Width=320,Height=184,IsVisible=paths.Length>1};
            var window=new Window{Title="Importer des véhicules",Width=600,Height=paths.Length>1?590:380,WindowStartupLocation=WindowStartupLocation.CenterOwner};
            var stop=WorkshopButton("Annuler",()=>{if(progress.Value<paths.Length)cancel.Cancel();});
            window.Content=new StackPanel{Spacing=10,Margin=new Thickness(18),Children={progress,label,preview,log,stop}};
            window.Closing+=(_,_)=>{if(stop.IsEnabled && progress.Value<paths.Length)cancel.Cancel();};
            window.Show(this);
            PersonalModel? last=null;
            int ok=0,bad=0,duplicates=0,warnings=0;
            try{
                foreach(var path in paths){
                    cancel.Token.ThrowIfCancellationRequested();
                    label.Text=$"{progress.Value+1} / {paths.Length} · {Path.GetFileName(path)}";
                    try{
                        var hash=await System.Threading.Tasks.Task.Run(()=>PersonalModel.Digest(path));
                        var prior=PersonalModel.List().FirstOrDefault(m=>(m.SourceHash??m.Hash)==hash);
                        int action=1;
                        if(prior!=null){
                            duplicates++;
                            var choice=new Window{Title="Doublon · "+prior.Name,Width=540,Height=180,WindowStartupLocation=WindowStartupLocation.CenterOwner};
                            choice.Content=new StackPanel{Margin=new Thickness(15),Children={
                                WorkshopSecondary("Même fichier source. La mise à jour conserve une copie de la version précédente."),
                                LiveryRow(WorkshopButton("Ignorer",()=>choice.Close(0)),WorkshopButton("Variante",()=>choice.Close(1)),
                                WorkshopButton("Confirmer la mise à jour",()=>choice.Close(2)))}};
                            action=await choice.ShowDialog<int>(window);
                            if(action==0){last=prior;continue;}
                        }
                        var item=await System.Threading.Tasks.Task.Run(()=>PersonalModel.Import(path,true,cancel.Token));
                        if(action==2 && prior!=null)item=item.Replace(prior);
                        last=item;ok++;
                        if(paths.Length>1){
                            try{await GenerateVehicleThumbnail(item,preview,cancel.Token);}
                            catch(Exception error) when(error is not OperationCanceledException){warnings++;log.Text+="Vignette · "+error.Message+Environment.NewLine;}
                        }
                        if(!item.HasUv||item.Atlas?.Ambiguous==true)warnings++;
                        log.Text+=item.Name+" · "+item.Caption+Environment.NewLine;
                    }catch(OperationCanceledException){throw;}
                    catch(Exception ex){bad++;log.Text+=Path.GetFileName(path)+" · "+ex.Message+Environment.NewLine;}
                    finally{progress.Value++;}
                }
            }catch(OperationCanceledException){log.Text+="Import interrompu.";}
            label.Text=$"{ok} importés · {duplicates} doublons · {warnings} avertissements · {bad} échecs";
            if(cancel.IsCancellationRequested&&!window.IsVisible){ShowStudioLibrary();return;}
            if(paths.Length==1 && last!=null){
                window.Close();
                if(ok>0)await EditVehicle(last,false);
                await CreateStudio007(last.Key);
            }else{
                stop.Content="Fermer";progress.Value=paths.Length;
                stop.Click+=(_,_)=>window.Close();
                window.Closed+=(_,_)=>ShowStudioLibrary();
            }
        }catch(Exception e){await ShowMessage("Import des véhicules",e.Message);}
    }
    private async void BindPersonalModel(PersonalModel model){
        try{await EditVehicle(PersonalModel.Read(model.Owner??model.Key),true);}
        catch(Exception ex){await ShowMessage("Fiche véhicule",ex.Message);}
    }
    private async System.Threading.Tasks.Task EditVehicle(PersonalModel model,bool refresh)
    {
        var dialog=new Window{Title="Fiche véhicule · "+model.Name,Width=700,Height=730,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var page=new StackPanel{Spacing=8,Margin=new Thickness(18)};
        var parts=model.Name.Split(' ',2);
        var card=model.Card??new ModelCard(parts.Length>1?parts[0]:"",parts.Last(),"","","","",model.Links);
        TextBox Field(string title,string text,StackPanel? parent=null){
            var box=new TextBox{Text=text,PlaceholderText=title,MinWidth=160,HorizontalAlignment=HorizontalAlignment.Stretch};
            (parent??page).Children.Add(WorkshopSecondary(title));(parent??page).Children.Add(box);return box;
        }
        page.Children.Add(WorkshopHeading("Identité automobile",22));
        var make=Field("Constructeur",card.Make);
        var name=Field("Modèle",card.Model);
        var variant=Field("Variante",card.Variant);
        var year=Field("Année",card.Year);
        var category=Field("Catégorie",card.Category);
        var description=Field("Description",card.Description);
        string? path=null;
        var picture=new Border{Width=320,Height=184,IsVisible=false};
        page.Children.Add(picture);
        page.Children.Add(WorkshopButton("Régénérer la vignette 3D",async ()=>{
            picture.IsVisible=true;
            try{await GenerateVehicleThumbnail(model,picture,default);}
            catch(Exception e){await ShowMessage("Vignette",e.Message);}
            finally{picture.IsVisible=false;}
        }));
        var generated=WorkshopButton("Utiliser les UV du maillage",()=>path="");
        page.Children.Add(generated);
        if(model.Atlas?.Ready==true)page.Children.Add(WorkshopButton("Enregistrer le gabarit UV…",async ()=>{
            try{
                var file=await dialog.StorageProvider.SaveFilePickerAsync(new(){Title="Gabarit UV",SuggestedFileName="guide-uv.png",DefaultExtension="png"});
                if(file?.TryGetLocalPath() is string dest)File.Copy(model.Data("uv.png"),dest,false);
            }catch(Exception e){await ShowMessage("Gabarit",e.Message);}
        }));
        var template=WorkshopButton("Gabarit commun PNG…",async ()=>{
            var file=(await dialog.StorageProvider.OpenFilePickerAsync(new(){FileTypeFilter=[new("PNG"){Patterns=["*.png"]}]})).FirstOrDefault()?.TryGetLocalPath();
            if(file!=null)path=file;
        });
        page.Children.Add(template);
        page.Children.Add(WorkshopHeading("Simulateurs · choix multiples",20));
        page.Children.Add(WorkshopSecondary("Aucune case cochée = Modèles libres / Hors simulateur. Une association ne certifie pas la compatibilité."));
        var readers=new List<Func<ModelTarget>>();
        var models=PersonalModel.List();
        foreach(var game in LiveryGames.Profiles.Where(g=>g.Id!="iracing")){
            var target=model.Links.FirstOrDefault(l=>l.Game==game.Id)??new ModelTarget(game.Id,"",model.Key,"","","","PNG","",game.Id,false);
            var active=new CheckBox{Content=game.Name,IsChecked=target.Enabled};
            page.Children.Add(active);
            var details=new StackPanel{Spacing=4,Margin=new Thickness(18,0,0,4),IsVisible=target.Enabled};
            active.IsCheckedChanged+=(_,_)=>details.IsVisible=active.IsChecked==true;
            page.Children.Add(details);
            details.Children.Add(WorkshopSecondary(target.Enabled?target.Status():"Associé, non vérifié · réglages indépendants"));
            var id=Field("Identifiant interne",target.NativeId,details);
            var select=new ComboBox{ItemsSource=models.Select(m=>m.Name).ToArray(),SelectedIndex=Array.FindIndex(models,m=>m.Key==target.ModelKey)};
            details.Children.Add(WorkshopSecondary("Modèle 3D"));details.Children.Add(select);
            var uv=Field("Gabarit UV PNG (chemin)",target.Template,details);
            details.Children.Add(WorkshopButton("Choisir le gabarit…",async ()=>{
                var file=(await dialog.StorageProvider.OpenFilePickerAsync(new(){FileTypeFilter=[new("PNG"){Patterns=["*.png"]}]})).FirstOrDefault()?.TryGetLocalPath();
                if(file!=null)uv.Text=file;
            }));
            var material=Field("Matériau",target.Materials,details);
            var slots=new ComboBox{PlaceholderText="Matériau du modèle",MaxWidth=530};
            void LoadSlots(){
                if(select.SelectedIndex>=0)slots.ItemsSource=models[select.SelectedIndex].Atlas?.Slots.Where(s=>s.Uv).Select(s=>s.Name).ToArray();
            }
            select.SelectionChanged+=(_,_)=>LoadSlots();
            slots.SelectionChanged+=(_,_)=>{if(slots.SelectedItem is string value)material.Text=value;};
            LoadSlots();details.Children.Add(slots);
            var textures=Field("Texture de référence PNG",target.Textures,details);
            details.Children.Add(WorkshopButton("Utiliser les ressources du matériau",async ()=>{
                try{
                    var selected=models[select.SelectedIndex];
                    if(selected.Atlas==null)throw new InvalidDataException("Ouvrez d’abord le modèle.");
                    var slot=selected.Atlas.Slots.FirstOrDefault(x=>x.Name==material.Text)??selected.Atlas.Current;
                    var space=await RunLiveryIo(()=>selected.Space(slot.Index));
                    if(!space.HasUv)throw new InvalidDataException("UV absentes.");
                    uv.Text=space.Data("uv.png");material.Text=slot.Name;
                }catch(Exception e){await ShowMessage("Ressources",e.Message);}
            }));
            details.Children.Add(WorkshopButton("Choisir la texture PNG…",async ()=>{
                var file=(await dialog.StorageProvider.OpenFilePickerAsync(new(){FileTypeFilter=[new("PNG"){Patterns=["*.png"]}]})).FirstOrDefault()?.TryGetLocalPath();
                if(file!=null)textures.Text=file;
            }));
            var format=Field("Format de texture · PNG ou DDS",target.Format,details);
            var destination=Field("Dossier d’export",target.Destination,details);
            var profile=Field("Profil d’export",target.Profile,details);
            var evidence=Field("Référence du test en jeu (facultatif)",target.Evidence??"",details);
            var attest=new CheckBox{Content="J’ai vérifié cette configuration dans ce jeu"};
            details.Children.Add(attest);
            readers.Add(()=>{
                var current=new ModelTarget(game.Id,id.Text?.Trim()??"",select.SelectedIndex<0?target.ModelKey:models[select.SelectedIndex].Key,
                uv.Text??"",material.Text??"",textures.Text??"",format.Text?.ToUpperInvariant()??"PNG",destination.Text??"",profile.Text??"",active.IsChecked==true);
                var proof=evidence.Text?.Trim();
                if(attest.IsChecked==true&&!string.IsNullOrEmpty(proof))
                    return current with {Evidence=proof,Fingerprint=current.Signature()};
                return current with {Evidence=target.Evidence,Fingerprint=target.Fingerprint};
            });
        }
        var footer=LiveryRow(WorkshopButton("Enregistrer",()=>dialog.Close(true),true),WorkshopButton("Annuler",()=>dialog.Close(false)));
        var dock=new DockPanel();DockPanel.SetDock(footer,Dock.Bottom);dock.Children.Add(footer);dock.Children.Add(new ScrollViewer{Content=page});
        dialog.Content=dock;
        if(!await dialog.ShowDialog<bool>(this))return;
        var links=readers.Select(r=>r()).Concat(model.Links.Where(l=>!LiveryGames.Profiles.Any(g=>g.Id==l.Game))).ToArray();
        var primary=links.FirstOrDefault(l=>l.Enabled);
        var title=string.Join(" ",new[]{make.Text,name.Text,variant.Text}.Where(x=>!string.IsNullOrWhiteSpace(x)));
        var updated=model with {Name=title.Length==0?model.Name:title,Card=new(make.Text??"",name.Text??"",variant.Text??"",year.Text??"",category.Text??"",description.Text??"",links)};
        if(path=="")updated=updated with {Guide=null};
        updated.Associate(primary?.Game,primary?.NativeId,string.IsNullOrEmpty(path)?null:path);
        if(refresh&&!_workshopEditorOpened)ShowStudioLibrary();
    }
    private async void AddPersonalChoices(StackPanel panel,WorkshopVehicle vehicle)
    {
        try
        {
            var models=await System.Threading.Tasks.Task.Run(PersonalModel.List);
            if(_workshopDraft?.Vehicle!=vehicle)return;
            foreach(var model in models.Where(m=>m.Links.Any(l=>l.Enabled&&l.Game==vehicle.Game&&l.NativeId.Length>0&&(l.NativeId==vehicle.Id||l.NativeId==vehicle.InstalledId))))
                panel.Children.Add(WorkshopButton("Ouvrir en essai libre · "+model.Name+" · compatibilité non vérifiée",()=>{
                    var page=NewWorkshopTab(skipHome:true);
                    page.OpenVehicleEntry(model,model.Entry,vehicle.Game);
                }));
        }
        catch(Exception e){panel.Children.Add(WorkshopSecondary(e.Message));}
    }

    private async void ChooseSurface(StudioPane pane)
    {
        try{
            var own=pane.Car.Personal!;
            var atlas=own.Atlas!;
            var dialog=new Window{Title="Matériau et UV",Width=680,Height=440,WindowStartupLocation=WindowStartupLocation.CenterOwner};
            var choices=new ComboBox{HorizontalAlignment=HorizontalAlignment.Stretch,ItemsSource=atlas.Slots.Select(s=>
                $"{s.Index} · {s.Name} · "+(s.Uv?"UV "+s.Channel:"Sans UV")+(s.Protected?" · protégé":"")).ToArray(),
                SelectedIndex=Array.FindIndex(atlas.Slots,s=>s.Index==atlas.Index)};
            var allow=new CheckBox{Content="Autoriser ce matériau classé protégé"};
            var note=WorkshopSecondary("");
            var open=WorkshopButton("Ouvrir cet espace de travail",()=>dialog.Close(true),true);
            void Update(){
                var slot=atlas.Slots[choices.SelectedIndex];
                allow.IsVisible=slot.Protected;
                open.IsEnabled=slot.Uv&&(!slot.Protected||allow.IsChecked==true);
                note.Text=string.Join(", ",slot.Channels)+" · "+slot.Missing+" surfaces sans ce canal · "+
                    (slot.Texture<0?"Couleur du matériau":"Texture "+slot.Texture)+
                    (slot.Index==atlas.Index && atlas.Ambiguous?" · Superpositions UV possibles":"")+
                    (!slot.Uv?" · Préparer des UV séparément dans un éditeur 3D puis réimporter.":"");
            }
            choices.SelectionChanged+=(_,_)=>{allow.IsChecked=false;Update();};
            allow.IsCheckedChanged+=(_,_)=>Update();Update();
            dialog.Content=new StackPanel{Spacing=12,Margin=new Thickness(18),Children={
                WorkshopHeading("Espaces de travail par matériau",20),choices,note,allow,
                WorkshopSecondary("Seule la surface choisie reçoit la décoration. L’original reste intact. Utilisez UV et son curseur pour régler le guide."),
                LiveryRow(open,WorkshopButton("Fermer",()=>dialog.Close(false)))}};
            if(!await dialog.ShowDialog<bool>(this))return;
            var slot=atlas.Slots[choices.SelectedIndex];
            var surface=await RunLiveryIo(()=>own.Space(slot.Index));
            if(!surface.HasUv){await ShowMessage("UV absentes","Aucun triangle UV exploitable. Préparez un autre atlas séparément.");return;}
            if(slot.Protected)File.WriteAllText(surface.Data("editable"),"1");
            await NewWorkshopTab(skipHome:true).CreateStudio007(surface.Key);
        }catch(Exception e){await ShowMessage("Matériau",e.Message);}
    }
    private async void ExportVehicle(StudioPane pane)
    {
        try{
            var own=pane.Car.Personal!;
            var parent=PersonalModel.Read(own.Owner??own.Key);
            var atlas=own.Atlas!;
            if(atlas.Current.Protected&&!File.Exists(own.Data("editable")))throw new InvalidDataException("Matériau protégé.");
            if(!atlas.Ready)throw new InvalidDataException("UV absentes ou inutilisables.");
            var dialog=new Window{Title="Exporter la livrée",Width=630,Height=490,WindowStartupLocation=WindowStartupLocation.CenterOwner};
            var page=new StackPanel{Margin=new Thickness(18),Spacing=10};
            var generic=new CheckBox{Content="Texture générique",IsChecked=true};
            var formats=new ComboBox{ItemsSource=new[]{"PNG","DDS","GLB personnalisé"},SelectedIndex=0};
            page.Children.Add(LiveryRow(generic,formats));
            page.Children.Add(WorkshopHeading("Exports par simulateur",20));
            var selected=new List<(CheckBox Box,ModelTarget Target,LiveryGameProfile Profile)>();
            var participants=PersonalModel.List().SelectMany(m=>m.Links).Where(l=>l.Enabled&&l.ModelKey==parent.Key).ToArray();
            foreach(var link in participants){
                var game=LiveryGames.Profiles.FirstOrDefault(g=>g.Id==link.Game&&g.Id!="iracing");
                if(game==null)continue;
                bool allowed=false;
                try{allowed=game.CanExport && link.ModelKey==parent.Key && link.Profile==game.Id &&
                    link.NativeId.Length>0 && link.Materials==pane.Car.Material && Directory.Exists(link.Destination)
                    && File.Exists(link.Template) && LiveryTextures.ReadPng(File.ReadAllBytes(link.Template),8192).ContentKey==pane.Car.Guide.ContentKey
                    && (link.Textures.Length==0 || File.Exists(link.Textures)&&PersonalModel.Digest(link.Textures)==PersonalModel.Digest(own.Data("original.png")));}
                catch(Exception e) when(e is IOException or InvalidDataException or UnauthorizedAccessException){allowed=false;}
                var box=new CheckBox{Content=game.Name+" · "+link.NativeId+" · "+(allowed?link.Status():"Profil, chemin ou ressources à vérifier"),IsEnabled=allowed};
                page.Children.Add(box);selected.Add((box,link,game));
            }
            page.Children.Add(WorkshopSecondary("Aucune installation automatique. Les exports de jeu exigent un atlas identique, un identifiant et un profil opérationnel. Compatibilité en jeu non vérifiée."));
            page.Children.Add(LiveryRow(WorkshopButton("Exporter",()=>dialog.Close(true),true),WorkshopButton("Annuler",()=>dialog.Close(false))));
            dialog.Content=new ScrollViewer{Content=page};
            if(!await dialog.ShowDialog<bool>(this))return;
            var pixels=StudioPixels(pane.Doc,pane.Car,true);
            var size=pane.Car.Size;
            var results=new List<string>();
            if(generic.IsChecked==true){
                var ext=new[]{"png","dds","glb"}[formats.SelectedIndex];
                var file=await StorageProvider.SaveFilePickerAsync(new(){Title="Export générique",DefaultExtension=ext,
                    SuggestedFileName=string.Concat((parent.Name+"-"+atlas.Index+"-"+pane.Car.Material).Split(Path.GetInvalidFileNameChars()))+"."+ext});
                if(file?.TryGetLocalPath() is string path){
                    if(Path.GetFullPath(path).StartsWith(Path.GetFullPath(PersonalModel.Root)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new IOException("Choisissez une destination hors bibliothèque.");
                    await RunLiveryIo(()=>{WritePersonalTexture(own,path,ext,pixels,size);return true;});
                    results.Add(path);
                }
            }
            foreach(var (box,link,game) in selected.Where(x=>x.Box.IsChecked==true)){
                try{
                    var project=pane.Doc.Livery! with {Game=game.Id,Vehicle=link.NativeId,Model=null,Template=Path.GetFileName(link.Template)};
                    var errors=new List<string>();
                    game.Check(project,null,null,errors);
                    if(errors.Count!=0)throw new InvalidDataException(string.Join(" · ",errors));
                    var files=game.Encode(project,(byte[])pixels.Clone(),null);
                    if(files.Count==0||!files.Keys.Any(k=>Path.GetExtension(k).Equals("."+link.Format,StringComparison.OrdinalIgnoreCase)))throw new InvalidDataException("Format incompatible avec le profil.");
                    var root=Path.Combine(link.Destination,game.Id+"-"+Guid.NewGuid().ToString("N"));
                    foreach(var (name,data) in files){
                        var target=Path.GetFullPath(Path.Combine(root,name));
                        if(!target.StartsWith(root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Chemin invalide");
                        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                        using var stream=new FileStream(target,FileMode.CreateNew);stream.Write(data);
                    }
                    results.Add(root);
                }catch(Exception e){results.Add(game.Name+" · "+e.Message);}
            }
            await ShowMessage("Export",results.Count==0?"Aucune sortie sélectionnée":string.Join(Environment.NewLine,results));
        }catch(Exception e){await ShowMessage("Export",e.Message);}
    }
    private static void WritePersonalTexture(PersonalModel own,string path,string ext,byte[] pixels,int size)
    {
        if(ext=="dds"){DdsTexture.Export(path,size,size,pixels,"R8G8B8A8_UNORM",false,true);return;}
        var bytes=LiveryTextures.EncodePng(size,size,pixels);
        if(ext=="png"){File.WriteAllBytes(path,bytes);return;}
        var info=new System.Diagnostics.ProcessStartInfo(Path.Combine(Studio007Start.Engine,"python","python.exe")){
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardError=true,
            ArgumentList={"-I","-B",Path.Combine(Studio007Start.Root,"vehicle_uv.py"),own.Mesh,path,"export",own.Atlas!.Index.ToString()}};
        using var proc=System.Diagnostics.Process.Start(info)!;
        proc.StandardInput.BaseStream.Write(bytes);proc.StandardInput.Close();
        string error=proc.StandardError.ReadToEnd();proc.WaitForExit();
        if(proc.ExitCode!=0)throw new InvalidDataException(error);
    }
}
