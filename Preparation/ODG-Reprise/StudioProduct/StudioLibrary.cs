// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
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
    internal async void ShowStudioLibrary(bool refresh=false)
    {
        if(_workshopEditorOpened){ NewWorkshopTab().ShowStudioLibrary(refresh);return; }
        _workshopDraft=null;
        var timing=WorkshopTiming.Begin("models");
        var page=WorkshopPage();
        var community=WorkshopButton("⇩  "+AutoMeshJob.T("communityOpen"),ImportCommunity);
        community.Name="CommunityCatalog";
        ToolTip.SetTip(community,AutoMeshJob.T("communityTip"));
        var heading=LiveryRow(WorkshopHeading("Modèles 3D",36),community,ContributionButton());
        page.Children.Add(heading);
        var experimental=WorkshopSecondary(AutoMeshJob.T("communityNotice"));
        experimental.TextWrapping=Avalonia.Media.TextWrapping.Wrap;
        page.Children.Add(experimental);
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
        var actions=new CardActions(this,"models",()=>ShowStudioLibrary());

        foreach(var reference in personal.Where(m=>m.RegistryKey!=null))imports[reference.RegistryKey!]=reference;
        var entries=personal.Where(m=>m.RegistryKey==null).Select(m=>m.Entry).Concat(StudioRegistry.Entries).ToArray();
        var models=StudioRegistry.DistinctSources(entries)
            .OrderBy(e=>e.Manufacturer).ThenBy(e=>e.Label).ToArray();

        if(models.Length==0){
            page.Children.Clear();
            WelcomeToStudio(page);
            timing?.Complete(new { count=0 });
            return;
        }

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
        var verification=Filter("Toutes les compatibilités",new[]{"Non associé","Non vérifié","Partiel","Vérifié par l’utilisateur"});
        var statuses=new Dictionary<ModelTarget,ModelCompatibility>();
        ModelCompatibility Status(ModelTarget link){
            if(!statuses.TryGetValue(link,out var value))statuses[link]=value=link.Compatibility();
            return value;
        }
        bool Matches(StudioVehicle vehicle){
            if(verification.SelectedIndex<=0)return true;
            if(!imports.TryGetValue(vehicle.Key,out var user))return verification.SelectedIndex==2;
            var links=user.Links.Where(l=>l.Enabled&&(simulator.SelectedIndex<=0||games[simulator.SelectedIndex-1].Id==l.Game)).ToArray();
            if(links.Length==0)return verification.SelectedIndex==1;
            var selected=FilterCompatibility(verification.SelectedIndex);
            return links.Any(l=>Status(l)==selected);
        }
        var favorites=new CheckBox { Content="Favoris" };
        var file=Path.Combine(Studio007Start.State,"studio-favorites-v1.json");
        HashSet<string> saved=[];
        try { if(File.Exists(file))saved=JsonSerializer.Deserialize<HashSet<string>>(File.ReadAllText(file))??[]; }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException)
        { status.Text=ex.Message; }
        var filters=LiveryRow(
            WorkshopButton("◈  "+AutoMeshJob.T("nativeTitle"),()=>ShowNativeLibrary(),true),



            WorkshopButton(AutoMeshJob.T("communityModel"),ImportPersonalModel,true),WorkshopButton("Dossier…",async ()=>await ImportVehicles(true)),
            search,make,game,simulator,category,uv,verification,favorites,WorkshopButton("Actualiser",()=>ShowStudioLibrary(true)));
        actions.RestoreButton(filters);page.Children.Add(filters);
        actions.CanDelete=k=>imports.TryGetValue(k,out var item)&&item.RegistryKey==null;
        actions.Forget=ids=>{
            saved.ExceptWith(ids);
            Directory.CreateDirectory(Studio007Start.State);
            File.WriteAllText(file,JsonSerializer.Serialize(saved));
        };
        actions.Dependencies=async ids=>{
            if(ids.Any(k=>!imports.ContainsKey(k)||imports[k].RegistryKey!=null))return "Modèle partagé ou intégré. Seul le retrait de la bibliothèque est disponible.";
            var open=_workshops.Pages.Select(w=>(w._viewModel?.Document as Core.Document)?.Livery).ToArray();
            if(open.Any(l=>l!=null&&ids.Any(k=>l.Vehicle==k||l.Model?.Path==imports[k].Mesh)))
                return "Modèle utilisé par un projet ouvert. Les fichiers seront conservés.";
            if(_workshopCatalog.KnownVehicles.Values.Any(v=>v.Model!=null&&ids.Any(k=>v.Model.Sha256.Equals(imports[k].Hash,StringComparison.OrdinalIgnoreCase))))
                return "Modèle utilisé par un véhicule de l’atelier.";
            var projects=_recentFiles.Files.ToArray();
            var directory=_workshopCatalog.ProjectDirectory;
            return await System.Threading.Tasks.Task.Run(()=>CheckModelUse(ids,projects,directory));
        };
        actions.DeleteOwned=ids=>DeleteOwnedModels(ids);
        var list=new ListBox { ItemsPanel=new FuncTemplate<Panel?>(()=>new VirtualizingStackPanel()) };
        page.Children.Add(list);
        var columns=1;
        void FilterModels()
        {
            var sample=WorkshopTiming.Begin("model-filter");
            var terms=(search.Text??"").Split(' ',StringSplitOptions.RemoveEmptyEntries);
            var shown=models.Where(e=>!actions.Get(e.Key).Hidden && (make.SelectedIndex<=0 || Equals(make.SelectedItem,e.Manufacturer)) &&
                (game.SelectedIndex<=0 || Equals(game.SelectedItem,e.Simulator)) &&
                (categories==null || categories.ContainsKey(e.Key)) &&
                (category.SelectedIndex<=0 || Equals(category.SelectedItem,Category(e))) &&
                (uv.SelectedIndex<=0 || Equals(uv.SelectedItem,State(e))) &&
                Matches(e) && (favorites.IsChecked!=true || saved.Contains(e.Key)) &&
                terms.All(t=>(actions.Get(e.Key).Name??e.Label).Contains(t,StringComparison.CurrentCultureIgnoreCase) || Category(e).Contains(t,StringComparison.CurrentCultureIgnoreCase) || (imports.TryGetValue(e.Key,out var hit)&&hit.Card?.Category.Contains(t,StringComparison.CurrentCultureIgnoreCase)==true) ||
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
                var profile=games.FirstOrDefault(g=>g.Id==entry.Game);
                var provenance=profile!=null && (profile.Name==entry.Simulator || profile.Name.StartsWith(entry.Simulator+" (",StringComparison.Ordinal))
                    ? null : entry.Simulator;
                void Open()=>OpenVehicleEntry(own,entry,simulator.SelectedIndex>0?games[simulator.SelectedIndex-1].Id:null);
                var button=WorkshopChoice(actions.Get(entry.Key).Name??entry.Label,"vehicle",false,Open,
                    own==null?provenance:"Essai libre · non vérifié\n"+own.Caption,
                    studioThumbnail:PhotoSession.Thumbnail(entry.Key,own==null||own.RegistryKey!=null?StudioRegistry.Thumbnail(entry.Key):Path.Combine(PersonalModel.Folder(own.Key),"thumbnail.png")),largePreview:true,
                    simulatorIds:own==null?[entry.Game]:own.Links.Where(link=>link.Enabled).Select(link=>link.Game));
                button.Name="Studio007"+entry.Key;
                button.HorizontalAlignment=HorizontalAlignment.Stretch;
                var star=CardActions.Favorite(saved.Contains(entry.Key));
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
                var tile=new StackPanel {Children={button}};
                if(GeneratedPreview(own))tile.Children.Add(PreviewPurpose());
                var tools=actions.Tools(tile,entry.Key,entry.Label,own!=null?PersonalModel.Folder(own.Key):entry.Folder??Studio007Start.Pack,Open,
                    own==null?null:()=>BindPersonalModel(own),own==null?null:value=>PersonalModel.Rename(own.Key,value),
                    ()=>saved.Contains(entry.Key),()=>star.IsChecked=star.IsChecked!=true,entry.Provenance);
                tile.Children.Add(LiveryRow(star,tools,WorkshopButton("Showroom",()=>OpenPhotoRoom(entry))));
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
            list.Height=Math.Max(230,screen.Bounds.Height-page.Margin.Top-page.Margin.Bottom-
                heading.Bounds.Height-experimental.Bounds.Height-status.Bounds.Height-filters.Bounds.Height-4*page.Spacing);
            var next=Math.Max(1,(int)(page.Bounds.Width/320));
            if(next!=columns){columns=next;FilterModels();}
        }
        page.SizeChanged+=(_,_)=>Resize();
        filters.SizeChanged+=(_,_)=>Resize();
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
        verification.SelectionChanged+=(_,_)=>FilterModels();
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
    private static string? CheckModelUse(string[] keys,string[] recent,string? library)
    {
        try{
            var models=keys.Select(PersonalModel.Read).ToArray();
            foreach(var model in models){
                if(model.Owner!=null||model.Links.Any(l=>l.Enabled))
                    return "Association véhicule active. Retirez les associations avant toute suppression de fichiers.";
                _=OwnedFiles(model);
            }
            foreach(var other in PersonalModel.List()){
                if(other.Links.Any(l=>keys.Contains(l.ModelKey)&&!keys.Contains(other.Key)))
                    return "Modèle lié à la fiche "+other.Name;
                if(other.Links.Any(l=>models.Any(m=>new[]{l.Template,l.Textures}.Any(p=>p.Length>0&&Path.GetFullPath(p).StartsWith(PersonalModel.Folder(m.Key)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)))))
                    return "Ressource utilisée par "+other.Name;
            }
            foreach(var root in models.Select(m=>Path.GetDirectoryName(PersonalModel.Folder(m.Key))!).Distinct())
                foreach(var sub in Directory.EnumerateDirectories(root,"perso-*")){
                    var path=Path.Combine(sub,"model.json");
                    if(!File.Exists(path))continue;
                    var child=JsonSerializer.Deserialize<PersonalModel>(File.ReadAllText(path));
                    if(child?.Owner is string parent&&keys.Contains(parent))return "Des espaces de matériau ou variantes utilisent encore ce modèle.";
                }
            var paths=recent.Where(p=>p.EndsWith(".odl",StringComparison.OrdinalIgnoreCase)&&File.Exists(p));
            if(Directory.Exists(library))paths=paths.Concat(Directory.EnumerateFiles(library,"*.odl",new EnumerationOptions{RecurseSubdirectories=true,IgnoreInaccessible=false,AttributesToSkip=FileAttributes.ReparsePoint}));
            foreach(var path in paths.Distinct()){
                using var archive=System.IO.Compression.ZipFile.OpenRead(path);
                using var reader=new StreamReader((archive.GetEntry("document.json")??throw new InvalidDataException()).Open());
                var text=reader.ReadToEnd();
                if(keys.Any(k=>text.Contains(k,StringComparison.OrdinalIgnoreCase))||models.Any(m=>text.Contains(m.Hash,StringComparison.OrdinalIgnoreCase)))
                    return "Modèle utilisé par "+Path.GetFileName(path);
            }
            return null;
        }catch(Exception e){return "Impossible de garantir la suppression des copies. "+e.Message;}
    }

    private static ModelCompatibility FilterCompatibility(int index)=>index switch{
        2=>ModelCompatibility.Unverified,3=>ModelCompatibility.Partial,4=>ModelCompatibility.Verified,_=>ModelCompatibility.Unassociated};

    private static void CheckModelDirectory(string path)
    {
        for(var dir=new DirectoryInfo(path);dir!=null;dir=dir.Parent)
            if(dir.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("Dossier lié. Les fichiers sont conservés.");
    }

    private static void DeleteOwnedModels(IEnumerable<string> keys)
    {
        var staged=new List<(string Original,string Stage,string[] Files)>();
        string? backup=null;
        bool prepared=false;
        try{
            foreach(var key in keys.Distinct()){
                var original=PersonalModel.Folder(key);
                CheckModelDirectory(original);
                var files=OwnedFiles(PersonalModel.Read(key)).Select(p=>Path.GetRelativePath(original,p)).ToArray();
                var stage=Path.Combine(Path.GetDirectoryName(original)!,"retrait-"+key+"-"+Guid.NewGuid().ToString("N"));
                Directory.Move(original,stage);
                staged.Add((original,stage,files));
            }
            if(staged.Count==0)return;
            backup=staged[0].Stage+".zip";
            using(var zip=ZipFile.Open(backup,ZipArchiveMode.Create))
                foreach(var item in staged)
                    foreach(var relative in item.Files)
                        zip.CreateEntryFromFile(Path.Combine(item.Stage,relative),Path.GetFileName(item.Original)+"/"+relative.Replace('\\','/'),CompressionLevel.NoCompression);
            prepared=true;
            foreach(var item in staged){
                foreach(var relative in item.Files)File.Delete(Path.Combine(item.Stage,relative));
                Directory.Delete(Path.Combine(item.Stage,"assets"));
                Directory.Delete(item.Stage);
            }
            File.Delete(backup);
        }catch(Exception error){
            if(prepared)throw new IOException("Suppression interrompue. Copie intégrale récupérable dans "+backup,error);
            var failures=new List<string>();
            foreach(var item in Enumerable.Reverse(staged)){
                try{Directory.Move(item.Stage,item.Original);}
                catch(IOException){failures.Add(item.Stage);}
                catch(UnauthorizedAccessException){failures.Add(item.Stage);}
            }
            if(failures.Count>0)throw new IOException("Dossiers à remettre en place : "+string.Join(", ",failures),error);
            if(backup!=null&&File.Exists(backup))File.Delete(backup);
            throw;
        }
    }

    private static string[] OwnedFiles(PersonalModel model)
    {
        var root=PersonalModel.Folder(model.Key);
        CheckModelDirectory(root);
        if(model.Owner!=null||model.RegistryKey!=null||model.SourceHash==null||!PersonalModel.IsPersonal(model.Key))
            throw new IOException("Propriété du modèle non confirmée.");
        var files=new List<string>();
        foreach(var item in new DirectoryInfo(root).EnumerateFileSystemInfos()){
            if(item.Attributes.HasFlag(FileAttributes.ReparsePoint))throw new IOException("Ressource liée.");
            if(item is DirectoryInfo dir&&item.Name=="assets"){
                var mesh=dir.EnumerateFileSystemInfos().Single();
                if(mesh is not FileInfo||mesh.Name!="model.glb"||mesh.Attributes.HasFlag(FileAttributes.ReparsePoint)||PersonalModel.Digest(mesh.FullName)!=model.Hash)
                    throw new IOException("Maillage partagé ou modifié.");
                files.Add(mesh.FullName);
            }else if(item is FileInfo && (item.Name is "model.json" or "faces.json" or "uv.json" or "original.png" or "thumbnail.png"
                or "uv.png" or "mask.png" or "overlap.png" or "triangles.bin" or "triangles.png" or "editable" ||
                item.Name==model.Guide+".png"||System.Text.RegularExpressions.Regex.IsMatch(item.Name,@"^category--?[0-9]+[.]txt$")||
                item.Name.StartsWith("source.",StringComparison.Ordinal)&&PersonalModel.Digest(item.FullName)==model.SourceHash))
                files.Add(item.FullName);
            else throw new IOException("Fichier non identifié dans le dossier du modèle.");
        }
        if(!files.Contains(model.Mesh))throw new IOException("Maillage absent.");
        return files.OrderBy(f=>Path.GetFileName(f)=="model.json").ToArray();
    }

    private async void OpenVehicleEntry(PersonalModel? model,StudioVehicle entry,string? game,ModelTarget? requested=null)
    {
        try{
            var resolved=model==null?Array.Empty<ModelTarget>():await RunLiveryIo(()=>model.ResolveLinks(game));
            var matches=resolved.Where(l=>l.Enabled&&(game==null||l.Game==game)).ToArray();
            if(requested!=null)requested=matches.FirstOrDefault(l=>l.NativeId==requested.NativeId&&l.Variant==requested.Variant&&l.Materials==requested.Materials)
                ??matches.FirstOrDefault(l=>l.NativeId==requested.NativeId&&l.Variant==requested.Variant)??requested;
            if(matches.Any(t=>t.Template.Length>0))matches=matches.Where(t=>t.Template.Length>0||t.Materials.Length>0).ToArray();
            var link=requested??matches.FirstOrDefault();
            if(requested==null&&matches.Length>1){
                var picker=new Window{Title="Choisir la carrosserie · essai expérimental",Width=540,Height=360};
                var items=new StackPanel{Spacing=6,Margin=new Thickness(14)};
                foreach(var option in matches)
                    items.Children.Add(WorkshopButton($"{option.Game} · {option.NativeId} · {option.Variant} · {option.Materials}",()=>picker.Close(option)));
                picker.Content=new ScrollViewer{Content=items};
                link=await picker.ShowDialog<ModelTarget?>(this);
                if(link==null)return;
            }
            if(model==null||link==null&&model.RegistryKey!=null){await CreateStudio007(model?.RegistryKey??entry.Key);return;}
            var candidates=await RunLiveryIo(()=>model.Ranked(link));
            var declared=link?.DeclaredChannel is int channel
                ?candidates.FirstOrDefault(s=>s.Name==link.Materials&&s.EditableBody&&s.Channels.Contains("TEXCOORD_"+channel))
                :null;
            var best=declared??candidates.FirstOrDefault(s=>s.Name==link?.Materials&&s.ClassifiedBody)??candidates[0];
            bool safe=declared!=null||best.ClassifiedBody;
            PersonalModel selected;
            try{selected=safe?await RunLiveryIo(()=>model.OpenSurface(link,best)):model;}
            catch(Exception error){
                await ShowMessage("Essai libre sans gabarit · compatibilité non vérifiée",error.Message);
                selected=safe?await RunLiveryIo(()=>model.Space(best.Index)):model;
            }
            await CreateStudio007(selected.Key,null,link);
            if(_studio007 is {} pane&&pane.Car.Key==selected.Key){
                pane.Association=link;
                var verified=safe&&link!=null&&link.Materials==best.Name;
                var proof=verified?await RunLiveryIo(()=>UvState(link!)+" · Jeu · "+link!.Status()):"UV du jeu et compatibilité en jeu non vérifiées · aperçu expérimental";
                pane.DescribeSurface(best.Summary+" · "+proof);
                if(!safe||best.Confidence!="validée"&&!verified&&(best.Confidence!="élevée"||candidates.Skip(1).Any(s=>s.ClassifiedBody&&s.Score>=best.Score-8)))
                    ChooseSurface(pane,best.Index);
            }
        }catch(Exception e){await ShowMessage("Variante technique",e.Message);}
    }
    private async void ImportCommunity()
    {
        var title=AutoMeshJob.T("communityOpen");
        try{
            var file=(await StorageProvider.OpenFilePickerAsync(new(){Title=title,
                FileTypeFilter=[new("OpenDarkLivery-3D-Library"){Patterns=["*.odl3d.json"]}]})).FirstOrDefault()?.TryGetLocalPath();
            if(file==null)return;
            using var cancel=new System.Threading.CancellationTokenSource();
            var dialog=new Window{Title=title,Width=480,Height=165,WindowStartupLocation=WindowStartupLocation.CenterOwner};
            var stop=WorkshopButton(AutoMeshJob.T("cancel"),()=>cancel.Cancel());
            dialog.Content=new StackPanel{Spacing=12,Margin=new Thickness(16),Children={
                WorkshopSecondary(Path.GetFileName(file)),new ProgressBar{IsIndeterminate=true},stop}};
            dialog.Closing+=(_,_)=>cancel.Cancel();
            _=dialog.ShowDialog(DesktopFrame);
            string[] results;
            try{results=await System.Threading.Tasks.Task.Run(()=>CommunityCatalog.Import(file,cancel.Token));}
            finally{if(dialog.IsVisible)dialog.Close();ShowStudioLibrary(true);}
            await ShowMessage(title,results.Length==0?AutoMeshJob.T("nativeMissing"):
                $"✓ {results.Count(x=>x.StartsWith('✓'))}    = {results.Count(x=>x.StartsWith('='))}    × {results.Count(x=>x.StartsWith('×'))}\n"+
                string.Join("\n",results.OrderByDescending(x=>x.StartsWith('×')).Take(10)));
        }
        catch(OperationCanceledException){ }
        catch(Exception ex){await ShowMessage(title,ex.Message);}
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
                var savedModel=PersonalModel.Read(last.Key);
                OpenVehicleEntry(savedModel,savedModel.Entry,null);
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
    private async System.Threading.Tasks.Task EditVehicle(PersonalModel model,bool refresh,string? focusGame=null,WorkshopVehicle? requestedVehicle=null)
    {
        var resolved=await System.Threading.Tasks.Task.Run(()=>model.ResolveLinks(focusGame));
        if(requestedVehicle!=null&&!resolved.Any(t=>t.Game==requestedVehicle.Game&&t.Enabled&&
            (t.NativeId==requestedVehicle.Id||t.NativeId==requestedVehicle.InstalledId))){
            var vehicle=requestedVehicle;
            var id=vehicle.InstalledId??vehicle.Id;
            var choice=VehicleChoice.Options(vehicle.Game).FirstOrDefault(c=>c.Id==id||c.Id==vehicle.Id)
                ??new VehicleChoice(vehicle.Game,vehicle.Id,vehicle.Label,vehicle.DisplayCategory,null);
            var proposed=choice.Apply(new ModelTarget(vehicle.Game,id,model.Key,"","","","","",vehicle.Game));
            var slot=await RunLiveryIo(()=>model.Ranked(proposed).FirstOrDefault(s=>s.ClassifiedBody));
            if(slot!=null)proposed=PersonalModel.Complete(proposed with{Materials=slot.Name},slot);
            resolved=[..resolved.Where(t=>t.Game!=vehicle.Game||t.Enabled),proposed];
        }
        var dialog=new Window{Title="Fiche véhicule · "+model.Name,Width=700,Height=730,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var page=new StackPanel{Spacing=8,Margin=new Thickness(18)};
        var parts=model.Name.Split(' ',2);
        var card=model.Card??new ModelCard(parts.Length>1?parts[0]:"",parts.Last(),"","","","",model.Links);
        TextBox Field(string title,string text,StackPanel? parent=null){
            var box=new TextBox{Text=text,PlaceholderText=title,MinWidth=160,HorizontalAlignment=HorizontalAlignment.Stretch};
            (parent??page).Children.Add(WorkshopSecondary(title));(parent??page).Children.Add(box);return box;
        }
        page.Children.Add(WorkshopHeading("Identité automobile",22));
        if(model.Credit is {} credit){
            var attribution=WorkshopSecondary(credit.Label);
            attribution.TextWrapping=Avalonia.Media.TextWrapping.Wrap;
            page.Children.Add(attribution);
        }
        if(GeneratedPreview(model))page.Children.Add(PreviewPurpose());
        var make=Field("Constructeur",card.Make);
        var name=Field("Modèle",card.Model);
        var variant=Field("Variante",card.Variant);
        var year=Field("Année",card.Year);
        var category=Field("Catégorie",card.Category);
        var description=Field("Description",card.Description);
        string? path=null;
        string? commonSource=model.CommonSource;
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
        async System.Threading.Tasks.Task<string?> FromLibrary(string game,string vehicle){
            var known=_workshopCatalog.KnownVehicles;
            var files=known.SelectMany(v=>v.Value.Template is {} t?new[]{t.Path,v.Value.Guide.Path}:new[]{v.Value.Guide.Path}).ToArray();
            var preferred=known.Where(v=>v.Key.StartsWith(game+"/")&&v.Key.EndsWith("/"+vehicle))
                .SelectMany(v=>new[]{v.Value.Template?.Path,v.Value.Guide.Path}).ToHashSet();
            var data=await RunLiveryIo(()=>UvLibrary.Scan([],files));
            var uvCards=new CardActions(this,"uv",ShowWorkshopResourceLibrary);
            var paths=data.Items.Where(i=>!uvCards.Get(i.Hash).Hidden&&File.Exists(i.Path)).OrderByDescending(i=>preferred.Contains(i.Path))
                .ThenByDescending(i=>data.Favorites.Contains(i.Hash)).ToArray();
            var picker=new Window{Title="Bibliothèque UV",Width=680,Height=460,WindowStartupLocation=WindowStartupLocation.CenterOwner};
            var filter=new TextBox{PlaceholderText="Rechercher un gabarit ou un véhicule"};
            var list=new ListBox();
            void Update()=>list.ItemsSource=paths.Where(x=>uvCards.MatchesName(x.Hash,filter.Text??"")||SearchContains(x.Path,filter.Text??"")).Select(x=>x.Path).ToArray();
            filter.TextChanged+=(_,_)=>Update();Update();
            var body=new DockPanel{Margin=new Thickness(12)};
            var ok=WorkshopButton("Sélectionner",()=>{if(list.SelectedItem is string choice)picker.Close(choice);},true);
            DockPanel.SetDock(filter,Dock.Top);DockPanel.SetDock(ok,Dock.Bottom);
            body.Children.Add(filter);body.Children.Add(ok);body.Children.Add(list);picker.Content=body;
            return await picker.ShowDialog<string?>(dialog);
        }
        var commonLabel=WorkshopSecondary(model.CommonSource??"UV du maillage ou gabarit associé");
        var template=WorkshopButton("Gabarit commun…",async ()=>{
            if(await StudioArtwork.Pick(dialog) is string file)commonLabel.Text=path=file;
        });
        page.Children.Add(LiveryRow(template,WorkshopButton("Bibliothèque UV…",async ()=>{
            try{if(await FromLibrary(model.Game??"",model.Vehicle??"") is string file)commonLabel.Text=path=file;}
            catch(Exception e){await ShowMessage("Bibliothèque UV",e.Message);}
        })));
        page.Children.Add(commonLabel);
        generated.Click+=(_,_)=>commonLabel.Text="UV du maillage";
        page.Children.Add(WorkshopHeading("Simulateurs · choix multiples",20));
        page.Children.Add(WorkshopSecondary("Aucune case cochée = Modèles libres / Hors simulateur. Une association ne certifie pas la compatibilité."));
        if(focusGame!=null){
            page.Children.Clear();
            page.Children.Add(WorkshopHeading("Configuration de la destination",20));
        }
        var readers=new List<Func<ModelTarget>>();
        var models=PersonalModel.List();
        foreach(var game in LiveryGames.Profiles.Where(g=>g.Id!="iracing")){
            ModelTarget Empty()=>new(game.Id,"",model.Key,"","","","PNG","",game.Id,false,Variant:card.Variant);
            var section=new StackPanel{Spacing=6};
            page.Children.Add(section);
            foreach(var existing in resolved.Where(l=>l.Game==game.Id).DefaultIfEmpty(Empty()))AddTarget(existing);
            if(focusGame==null||focusGame==game.Id)
                page.Children.Add(WorkshopButton("+ Association · "+game.Name,()=>AddTarget(Empty() with{Enabled=true})));
            void AddTarget(ModelTarget target){
            if(focusGame!=null&&focusGame!=game.Id){readers.Add(()=>target);return;}
            var active=new CheckBox{Content=game.Name,IsChecked=target.Enabled||(focusGame==game.Id&&!model.Links.Any(l=>l.Game==game.Id&&l.Enabled))};
            section.Children.Add(active);
            var details=new StackPanel{Spacing=4,Margin=new Thickness(18,0,0,4),IsVisible=active.IsChecked==true};
            active.IsCheckedChanged+=(_,_)=>details.IsVisible=active.IsChecked==true;
            section.Children.Add(details);
            details.Children.Add(WorkshopSecondary(target.Enabled?target.Status():"Associé, non vérifié · réglages indépendants"));
            var id=Field("Identifiant interne",target.NativeId,details);
            var select=new ComboBox{ItemsSource=models.Select(m=>m.Name).ToArray(),SelectedIndex=Array.FindIndex(models,m=>m.Key==target.ModelKey)};
            details.Children.Add(WorkshopSecondary("Modèle 3D"));details.Children.Add(select);
            var version=Field("Variante de la livrée",target.Variant,details);
            var uv=Field("Gabarit UV",target.Template,details);
            details.Children.Add(LiveryRow(WorkshopButton("Parcourir…",async ()=>{
                if(await StudioArtwork.Pick(dialog) is string file)uv.Text=file;
            }),WorkshopButton("Sélectionner dans la bibliothèque UV",async ()=>{
                try{if(await FromLibrary(game.Id,id.Text??"") is string file)uv.Text=file;}
                catch(Exception e){await ShowMessage("Bibliothèque UV",e.Message);}
            })));
            var summary=WorkshopSecondary("Compatibilité UV à vérifier");
            details.Children.Add(summary);
            async void Dimensions(){
                var file=uv.Text??"";
                if(file.Length==0){summary.Text="Compatibilité UV à vérifier";return;}
                try{
                    var size=await System.Threading.Tasks.Task.Run(()=>LayeredArtwork.Supports(file)||file.EndsWith(".png",StringComparison.OrdinalIgnoreCase)
                        ?UvLibrary.Dimensions(file):UvLibrary.Dimensions(StudioArtwork.View(file,null,true)));
                    if(file==uv.Text)summary.Text=$"{Path.GetExtension(file).TrimStart('.').ToUpperInvariant()} · {size.Width} × {size.Height} · Source conservée · Compatibilité UV à vérifier";
                }catch(Exception e){if(file==uv.Text)summary.Text=e.Message;}
            }
            uv.LostFocus+=(_,_)=>Dimensions();
            uv.TextChanged+=(_,_)=>{if(!uv.IsFocused)Dimensions();};
            Dimensions();
            var material=Field("Matériau",target.Materials,details);
            var slots=new ComboBox{PlaceholderText="Matériau du modèle",MaxWidth=530};
            void LoadSlots(){
                if(select.SelectedIndex>=0)slots.ItemsSource=models[select.SelectedIndex].Atlas?.Slots.Where(s=>s.EditableBody).Select(s=>s.Name).ToArray();
            }
            select.SelectionChanged+=(_,_)=>LoadSlots();
            slots.SelectionChanged+=(_,_)=>{if(slots.SelectedItem is string value)material.Text=value;};
            LoadSlots();details.Children.Add(slots);
            var textures=Field("Texture de référence",target.Textures,details);
            details.Children.Add(WorkshopButton("Utiliser les ressources du matériau",async ()=>{
                try{
                    var selected=models[select.SelectedIndex];
                    if(selected.Atlas==null)throw new InvalidDataException("Ouvrez d’abord le modèle.");
                    var slot=selected.Atlas.Slots.FirstOrDefault(x=>x.Name==material.Text)??selected.Atlas.Current;
                    if(!slot.EditableBody)throw new InvalidDataException("Sélectionnez un matériau de carrosserie.");
                    var space=await RunLiveryIo(()=>selected.Space(slot.Index));
                    if(!space.HasUv)throw new InvalidDataException("UV absentes.");
                    uv.Text=space.Data("uv.png");material.Text=slot.Name;
                }catch(Exception e){await ShowMessage("Ressources",e.Message);}
            }));
            details.Children.Add(WorkshopButton("Choisir la texture…",async ()=>{
                if(await StudioArtwork.Pick(dialog) is string file)textures.Text=file;
            }));
            var format=Field("Format de texture",target.Format,details);
            var destination=Field("Dossier d’export",target.Destination,details);
            var profile=Field("Profil d’export",target.Profile,details);
            var evidence=Field("Référence du test en jeu (facultatif)",target.Evidence??"",details);
            var attest=new CheckBox{Content="J’ai vérifié cette configuration dans ce jeu"};
            details.Children.Add(attest);
            var binding=target.Binding;
            var searchVehicle=new TextBox{PlaceholderText="Rechercher dans le catalogue par nom ou identifiant"};
            var candidates=new ComboBox{PlaceholderText="Choisir le véhicule du catalogue",MaxWidth=550};
            var status=WorkshopSecondary("");
            string Describe(VehicleBinding? b)=>b==null?"Choisissez un véhicule pour récupérer ses données techniques.":
                $"{b.Label} · {b.Category} · "+(b.Width>0?$"{b.Width} × {b.Height}":"Résolution inconnue")+$" · {b.Codec} · {b.Output} · {b.Channel}"+
                (b.Key==null?" · Vérification du tracé UV requise":" · Contrôle UV requis");
            status.Text=Describe(binding);
            VehicleChoice[]? options=null;
            VehicleChoice[] shown=[];
            void Suggest(){
                var words=(searchVehicle.Text??"").Trim().Split(' ',StringSplitOptions.RemoveEmptyEntries);
                var hints=System.Text.RegularExpressions.Regex.Split(model.Name+" "+card.Make+" "+card.Model,@"[^\p{L}\p{N}]+")
                    .Where(x=>x.Length>=2).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                shown=(options??[]).Where(x=>words.All(t=>(x.Label+" "+x.Id+" "+x.Category).Contains(t,StringComparison.OrdinalIgnoreCase)))
                    .OrderByDescending(x=>x.Id==id.Text).ThenByDescending(x=>hints.Count(h=>x.Label.Contains(h,StringComparison.OrdinalIgnoreCase)))
                    .ThenByDescending(x=>x.Entry!=null).Take(100).ToArray();
                candidates.ItemsSource=shown.Select(x=>x.Label+" · "+x.Id+(x.Entry!=null?" · UV":"")).ToArray();
                candidates.SelectedIndex=-1;
            }
            void ResetStatus()=>status.Text=Describe(binding);
            select.SelectionChanged+=(_,_)=>ResetStatus();
            foreach(var input in new[]{id,uv,material,profile,format,textures})input.TextChanged+=(_,_)=>ResetStatus();
            async void LoadChoices(){
                if(options!=null||active.IsChecked!=true)return;
                try{
                    await StudioRegistry.EnsureIndex();
                    if(game.Id=="ac")await AcGarage.PrepareAsync();
                    options=await System.Threading.Tasks.Task.Run(()=>VehicleChoice.Options(game.Id));
                    Suggest();
                }catch(Exception e){status.Text=e.Message;}
            }
            searchVehicle.TextChanged+=(_,_)=>Suggest();
            active.IsCheckedChanged+=(_,_)=>LoadChoices();
            candidates.SelectionChanged+=(_,_)=>{
                var index=candidates.SelectedIndex;
                if(index<0||index>=shown.Length)return;
                try{
                    var choice=shown[index].Apply(target);
                    if(select.SelectedIndex>=0){
                        var vehicleModel=models[select.SelectedIndex];
                        var candidate=vehicleModel.Ranked(target).FirstOrDefault(s=>s.ClassifiedBody&&s.Confidence is "validée" or "élevée");
                        if(candidate!=null)choice=PersonalModel.Complete(choice with{Materials=candidate.Name},candidate);
                    }
                    binding=choice.Binding;
                    id.Text=choice.NativeId;profile.Text=choice.Profile;material.Text=choice.Materials;
                    uv.Text=choice.Template;format.Text=choice.Format;textures.Text="";
                    evidence.Text="";attest.IsChecked=false;
                    status.Text=Describe(binding);
                }catch(Exception e){status.Text=e.Message;}
            };
            var lastProof=target.UvProof;
            var lastMatch=target.UvMatch;
            var verify=WorkshopButton("Vérifier les UV",async ()=>{
                try{
                    var proposed=ReadLink();
                    status.Text="Comparaison du maillage et des UV…";
                    var result=await System.Threading.Tasks.Task.Run(()=>CheckUvLink(proposed));
                    lastProof=result.UvProof;lastMatch=result.UvMatch;
                    status.Text=UvState(result);
                }catch(Exception e){status.Text=e.Message;}
            });
            var browse=WorkshopButton("Choisir le dossier d’export",async ()=>{
                var folder=(await dialog.StorageProvider.OpenFolderPickerAsync(new(){AllowMultiple=false})).FirstOrDefault();
                if(folder?.TryGetLocalPath() is string dir)destination.Text=dir;
            });
            details.Children.Insert(1,new StackPanel{Spacing=5,Children={searchVehicle,candidates,status,LiveryRow(verify,browse)}});
            LoadChoices();
            ModelTarget ReadLink(){
                var current=new ModelTarget(game.Id,id.Text?.Trim()??"",select.SelectedIndex<0?target.ModelKey:models[select.SelectedIndex].Key,
                uv.Text??"",material.Text??"",textures.Text??"",format.Text?.ToUpperInvariant()??"PNG",destination.Text??"",profile.Text??"",active.IsChecked==true,Binding:binding,Variant:version.Text??"",UvProof:lastProof,UvMatch:lastMatch);
                if(current.ModelKey==target.ModelKey&&current.Materials==target.Materials&&current.NativeId==target.NativeId&&current.Variant==target.Variant)
                    current=current with{DeclaredChannel=target.DeclaredChannel};
                var proof=evidence.Text?.Trim();
                if(attest.IsChecked==true&&!string.IsNullOrEmpty(proof))
                    return current with {Evidence=proof,Fingerprint=current.Signature()};
                return current with {Evidence=target.Evidence,Fingerprint=target.Fingerprint};
            }
            readers.Add(ReadLink);
            }
        }
        var footer=LiveryRow(WorkshopButton("Enregistrer",async ()=>{
            try{
                var configs=readers.Select(read=>read()).Where(t=>t.Enabled&&(focusGame==null||t.Game==focusGame)).ToArray();
                if(configs.GroupBy(t=>(t.Game,t.NativeId,t.ModelKey,t.Variant,t.Materials)).Any(g=>g.Count()>1))
                    throw new InvalidDataException("Deux associations identiques. Précisez la variante ou le matériau.");
                var common=path;
                if(path!=null)commonSource=path.Length==0?null:path;
                await RunLiveryIo(()=>{
                    foreach(var t in configs){
                        if(t.Template.Length>0)StudioArtwork.View(t.Template,t,true);
                        if(t.Textures.Length>0)StudioArtwork.View(t.Textures,t,false);
                    }
                    if(!string.IsNullOrEmpty(common)){
                        var size=model.Atlas?.Dimensions;
                        common=StudioArtwork.View(common,null,true,size?[0]??0,size?[1]??0);
                    }
                    return true;
                });
                path=common;dialog.Close(true);
            }catch(Exception e){await ShowMessage("Ressource de la fiche",e.Message);}
        },true),WorkshopButton("Annuler",()=>dialog.Close(false)));
        var dock=new DockPanel();DockPanel.SetDock(footer,Dock.Bottom);dock.Children.Add(footer);dock.Children.Add(new ScrollViewer{Content=page});
        dialog.Content=dock;
        if(!await dialog.ShowDialog<bool>(_workshopDraft?.Destination ?? this))return;
        var links=readers.Select(r=>r()).Where(t=>focusGame==null||t.Game==focusGame)
            .Concat(model.Links.Where(l=>focusGame!=null?l.Game!=focusGame:!LiveryGames.Profiles.Any(g=>g.Id==l.Game))).Distinct().ToArray();
        var primary=links.FirstOrDefault(l=>l.Enabled);
        var title=string.Join(" ",new[]{make.Text,name.Text,variant.Text}.Where(x=>!string.IsNullOrWhiteSpace(x)));
        var updated=model with {Name=title.Length==0?model.Name:title,Card=new(make.Text??"",name.Text??"",variant.Text??"",year.Text??"",category.Text??"",description.Text??"",links)};
        if(path=="")updated=updated with {Guide=null};
        if(focusGame!=null)updated=model with {Card=card with {Targets=links}};
        updated=updated with{CommonSource=commonSource};
        updated.Associate(primary?.Game,primary?.NativeId,string.IsNullOrEmpty(path)?null:path);
        if(refresh&&!_workshopEditorOpened)ShowStudioLibrary();
    }
    private async void AddPersonalChoices(StackPanel panel,WorkshopVehicle vehicle)
    {
        try
        {
            var models=await System.Threading.Tasks.Task.Run(PersonalModel.List);
            if(_workshopDraft?.Vehicle!=vehicle)return;
            foreach(var model in models)
            if(model.Links.Any(l=>l.Enabled&&l.Game==vehicle.Game&&(l.NativeId==vehicle.Id||l.NativeId==vehicle.InstalledId)))
            foreach(var match in (await System.Threading.Tasks.Task.Run(()=>model.ResolveLinks(vehicle.Game))).Where(l=>l.Enabled&&l.Game==vehicle.Game&&l.NativeId.Length>0&&(l.NativeId==vehicle.Id||l.NativeId==vehicle.InstalledId)))
                panel.Children.Add(WorkshopButton("Ouvrir en essai libre · "+model.Name+" · "+match.Variant+" · "+match.Materials+" · compatibilité non vérifiée",()=>{
                    var page=NewWorkshopTab(skipHome:true);
                    page.OpenVehicleEntry(model,model.Entry,vehicle.Game,match);
                }));
        }
        catch(Exception e){panel.Children.Add(WorkshopSecondary(e.Message));}
    }

    private async void ChooseSurface(StudioPane pane,int? requested=null)
    {
        try{
            var own=await pane.SurfaceSource();
            var parent=own.Parent;
            var association=pane.Association??parent.Links.FirstOrDefault(t=>t.Enabled&&t.Game==own.Game&&t.NativeId==own.Vehicle&&t.Variant==(own.ActiveVariant??"")&&t.Materials==own.Atlas!.Current.Name);
            var atlas=own.Atlas! with{Slots=own.Ranked(association)};
            bool picking=pane.SurfacePicking;
            var dialog=new Window{Title="Matériau et UV",Width=740,Height=640,WindowStartupLocation=WindowStartupLocation.CenterOwner};
            string Caption(ModelSlot s)=>$"{s.Category} ({s.Confidence}) · {s.Index} · {s.Name} · "+(s.Uv?"UV "+s.Channel:"Sans UV")+(s.Protected?" · protégé":"");
            var captions=new System.Collections.ObjectModel.ObservableCollection<string>(atlas.Slots.Select(Caption));
            var choices=new ComboBox{HorizontalAlignment=HorizontalAlignment.Stretch,ItemsSource=captions,
                SelectedIndex=Array.FindIndex(atlas.Slots,s=>s.Index==(requested??atlas.Index))};
            var search=new TextBox{PlaceholderText="Recherche par nom"};
            search.TextChanged+=(_,_)=>{
                int match=Array.FindIndex(atlas.Slots,x=>x.Name.Contains(search.Text??"",StringComparison.CurrentCultureIgnoreCase));
                if(match>=0)choices.SelectedIndex=match;
            };
            var isolate=new CheckBox{Content="Isoler ce matériau en 3D"};
            var hide=new CheckBox{Content="Masquer en 3D"};
            var groups=new[]{"Non déterminé","Carrosserie","Aérodynamique","Vitrages","Phares et feux","Roues et pneumatiques","Carbone","Intérieur","Éléments techniques"}
                .Concat(atlas.Slots.Select(s=>s.Category).OfType<string>()).Distinct().ToArray();
            var group=new ComboBox{ItemsSource=groups};
            var channel=new ComboBox{MinWidth=160};
            string ClassFile()=>parent.Data("category-"+atlas.Slots[choices.SelectedIndex].Index+".txt");
            void Isolate()=>pane.Host.Post(new{op="materialView",hide=hide.IsChecked==true,slot=isolate.IsChecked==true||hide.IsChecked==true?(int?)atlas.Slots[choices.SelectedIndex].Index:null});
            hide.IsCheckedChanged+=(_,_)=>{if(hide.IsChecked==true)isolate.IsChecked=false;Isolate();};
            isolate.IsCheckedChanged+=(_,_)=>{if(isolate.IsChecked==true)hide.IsChecked=false;Isolate();};
            dialog.Closed+=(_,_)=>{pane.Host.Post(new{op="materialView",slot=(int?)null});pane.MarkSurface(picking);};
            var allow=new CheckBox{Content="Autoriser ce matériau classé protégé"};
            var note=WorkshopSecondary("");
            var open=WorkshopButton("Ouvrir cet espace de travail",()=>dialog.Close(true),true);
            void Update(){
                var slot=atlas.Slots[choices.SelectedIndex];
                group.SelectedIndex=Math.Max(0,Array.IndexOf(groups,slot.Category));
                channel.ItemsSource=slot.Channels;
                channel.SelectedIndex=slot.Channels.Length==0?-1:Math.Max(0,Array.IndexOf(slot.Channels,"TEXCOORD_"+slot.Channel));
                if(pane.Ready)pane.MarkSurface(true,slot.Index);
                allow.IsVisible=slot.Protected;
                open.IsEnabled=slot.Channels.Length>0&&(!slot.Protected||allow.IsChecked==true);
                note.Text=slot.Summary+" · "+slot.Exposure+" % des vues · "+string.Join(" × ",slot.Pixels??[])+" px · "+string.Join(", ",slot.Channels)+" · "+slot.Missing+" surfaces sans ce canal · "+
                    (slot.Texture<0?"Couleur du matériau":"Texture "+slot.Texture)+
                    (slot.Index==atlas.Index && atlas.Ambiguous?" · Superpositions UV possibles":"")+
                    (!slot.Uv?" · Préparer des UV séparément dans un éditeur 3D puis réimporter.":"");
            }
            var assign=WorkshopButton("Enregistrer la catégorie",()=>{
                try{
                    File.WriteAllText(ClassFile(),groups[group.SelectedIndex]);
                    var current=atlas.Slots[choices.SelectedIndex];
                    atlas.Slots[choices.SelectedIndex]=own.Atlas!.Slots.Single(x=>x.Index==current.Index);
                    if(atlas.Slots[choices.SelectedIndex].ClassifiedBody)
                        File.WriteAllText(parent.Preference(association),current.Index.ToString());
                    var index=choices.SelectedIndex;
                    captions[index]=Caption(atlas.Slots[index]);
                    choices.SelectedIndex=index;
                    Update();
                }
                catch(Exception e){_=ShowMessage("Catégorie",e.Message);}
            });
            choices.SelectionChanged+=(_,_)=>{if(choices.SelectedIndex<0)return;allow.IsChecked=false;Update();Isolate();};
            allow.IsCheckedChanged+=(_,_)=>Update();Update();
            dialog.Opened+=async (_,_)=>{
                for(int n=0;n<150&&dialog.IsVisible&&!pane.Ready;n++)await System.Threading.Tasks.Task.Delay(100);
                if(dialog.IsVisible&&pane.Ready)pane.MarkSurface(true,atlas.Slots[choices.SelectedIndex].Index);
            };
            var toggle=WorkshopButton("Ajouter ou retirer de la sélection",()=>{
                int index=atlas.Slots[choices.SelectedIndex].Index;
                if(!pane.Surfaces.Add(index))pane.Surfaces.Remove(index);
                pane.FocusSlot=index;picking=true;pane.MarkSurface(true);
            });
            dialog.Content=new StackPanel{Spacing=12,Margin=new Thickness(18),Children={
                WorkshopHeading("Espaces de travail par matériau",20),search,choices,LiveryRow(group,assign),LiveryRow(channel,toggle),note,LiveryRow(isolate,hide),allow,
                WorkshopSecondary("Seule la surface choisie reçoit la décoration. L’original reste intact. Utilisez UV et son curseur pour régler le guide."),
                LiveryRow(open,WorkshopButton("Fermer",()=>dialog.Close(false)))}};
            if(!await dialog.ShowDialog<bool>(this))return;
            var slot=atlas.Slots[choices.SelectedIndex];
            var uv=int.Parse(((string)channel.SelectedItem!)[9..]);
            var target=parent.ResolveLinks(association?.Game).FirstOrDefault(t=>association!=null&&t.Enabled&&t.Game==association.Game&&t.NativeId==association.NativeId&&t.Variant==association.Variant&&t.Materials==slot.Name)??association;
            var surface=await RunLiveryIo(()=>parent.OpenSurface(target,slot,target?.DeclaredChannel==null&&uv==parent.Atlas!.Slots.Single(x=>x.Index==slot.Index).Channel?null:uv));
            if(!surface.HasUv){await ShowMessage("UV absentes","Aucun triangle UV exploitable. Préparez un autre atlas séparément.");return;}
            if(slot.Protected||!atlas.Slots.Any(s=>s.ClassifiedBody))File.WriteAllText(surface.Data("editable"),"1");
            var previous=_workshops.Pages.FirstOrDefault(x=>x._studio007 is {} other&&other.Settings.Session==pane.Settings.Session&&other.Car.Key==surface.Key);
            if(previous!=null){SelectTab(previous);if(previous!=this)previous._studio007?.CopyView(pane);return;}
            CaptureMaterials(pane);
            var page=NewWorkshopTab(skipHome:true);
            await page.CreateStudio007(surface.Key,pane.Car.Islands==null||pane.Car.Islands.Atlas.Index==slot.Index?null:pane,target);
            if(page._studio007 is {} next){
                next.Association=target;
                next.Surfaces.UnionWith(pane.Surfaces);
                next.DescribeSurface(slot.Name+" · UV "+uv+" · "+(target!=null&&target.Materials==slot.Name&&uv==slot.Channel?UvState(target)+" · "+target.Status():"Aperçu expérimental · UV du jeu et compatibilité en jeu non vérifiées"));
            }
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
            var dialog=new Window{Title="Exporter la livrée",Width=860,Height=650,WindowStartupLocation=WindowStartupLocation.CenterOwner};
            CaptureMaterials(pane);
            var page=new StackPanel{Margin=new Thickness(18),Spacing=10};
            var generic=new CheckBox{Content="Texture générique",IsChecked=true};
            var formats=new ComboBox{ItemsSource=new[]{"PNG","DDS","GLB personnalisé"},SelectedIndex=0};
            page.Children.Add(LiveryRow(generic,formats));
            var dds=new ComboBox{ItemsSource=DdsTexture.Outputs,SelectedIndex=0};
            var mips=new CheckBox{Content="Mipmaps"};
            var options=LiveryRow(dds,mips);options.IsVisible=false;
            formats.SelectionChanged+=(_,_)=>options.IsVisible=formats.SelectedIndex==1;
            page.Children.Add(options);
            var slots=new Dictionary<int,CheckBox>();
            foreach(var slot in atlas.Slots.Where(x=>x.Index==atlas.Index||pane.Settings.Materials?.ContainsKey(x.Index)==true)){
                var choice=new CheckBox{Content=slot.Name,IsChecked=true};
                slots.Add(slot.Index,choice);page.Children.Add(choice);
            }
            page.Children.Add(LiveryRow(WorkshopButton("Tous les matériaux",()=>{foreach(var x in slots.Values)x.IsChecked=true;}),
                WorkshopButton("Courant",()=>{foreach(var x in slots)x.Value.IsChecked=x.Key==atlas.Index;})));
            page.Children.Add(WorkshopHeading("Exports par simulateur",20));
            var selected=new List<(CheckBox Box,ModelTarget Target,LiveryGameProfile Profile)>();
            (PersonalModel model,string game)? configure=null;
            ModelTarget? nativeExport=null;
            var participants=PersonalModel.List().SelectMany(m=>(m.Key==parent.Key?parent.ResolveLinks():m.Links).Where(l=>l.Enabled&&l.ModelKey==parent.Key&&(own.ActiveVariant==null||l.Variant==own.ActiveVariant)).Select(l=>(model:m,link:l))).ToArray();
            foreach(var (record,link) in participants){
                var game=LiveryGames.Profiles.FirstOrDefault(g=>g.Id==link.Game&&g.Id!="iracing");
                if(game==null)continue;
                if(link.Binding is {} native&&(native.Key==null||native.Width!=pane.Car.Size||native.Height!=pane.Car.Height)){
                    var dimensions=link.Binding.Width>0&&native.Height>0?$"{link.Binding.Width} × {link.Binding.Height}":"dimensions à déterminer";
                    page.Children.Add(WorkshopSecondary($"{game.Name} · {link.Binding.Label} · {link.Variant} · {link.Materials} · {link.Binding.Channel} · {link.Format} · {dimensions} · {link.Binding.Output}"));
                    page.Children.Add(WorkshopSecondary($"{Path.GetFileName(link.Template)} · {UvState(link)}"));
                    page.Children.Add(LiveryRow(WorkshopButton("Vérifier et exporter",()=>{nativeExport=link;dialog.Close(false);}),
                        WorkshopButton("Configurer",()=>{configure=(record,game.Id);dialog.Close(false);})));
                    continue;
                }
                var errors=new List<string>();
                if(!Directory.Exists(link.Destination))errors.Add("Choisir un dossier existant.");
                try{
                    if(link.Textures.Length>0&&PersonalModel.Digest(StudioArtwork.View(link.Textures,link,false))!=PersonalModel.Digest(own.Data("original.png")))
                        errors.Add("Ouvrir la variante de texture correspondante.");
                    if(link.Binding==null)errors.Add("Associer un véhicule du catalogue.");
                    else{
                        var checkedProfile=await RunLiveryIo(()=>VehicleChoice.Verify(link,own));
                        if(checkedProfile.Size!=pane.Car.Size||checkedProfile.Height!=pane.Car.Height)errors.Add("Résolution de l’atelier incompatible.");
                    }
                }catch(Exception e){errors.Add(e.Message);}
                var box=new CheckBox{Content=game.Name+" · "+link.NativeId+" · "+(errors.Count==0?"UV concordantes, jeu non vérifié":"Indisponible"),IsEnabled=errors.Count==0};
                page.Children.Add(LiveryRow(box,WorkshopButton("Configurer",()=>{configure=(record,game.Id);dialog.Close(false);})));
                var b=link.Binding;
                page.Children.Add(WorkshopSecondary($"{b?.Label} · {link.Profile} · {link.Format} {b?.Codec} · {link.Materials} · {b?.Width} × {b?.Height} · {link.Destination}"));
                if(errors.Count>0)page.Children.Add(WorkshopSecondary(string.Join(" ",errors)));
                selected.Add((box,link,game));
            }
            page.Children.Add(WorkshopButton("Configurer les simulateurs",()=>{configure=(parent,"");dialog.Close(false);}));
            if(selected.Count!=0)page.Children.Add(LiveryRow(WorkshopButton("Tous les jeux compatibles",()=>{foreach(var x in selected)x.Box.IsChecked=x.Box.IsEnabled;}),
                WorkshopButton("Aucun jeu",()=>{foreach(var x in selected)x.Box.IsChecked=false;})));
            page.Children.Add(WorkshopSecondary("Le profil du jeu vérifie les UV et les ressources avant la livraison. L’export générique reste disponible."));
            page.Children.Add(LiveryRow(WorkshopButton("Exporter",()=>dialog.Close(true),true),WorkshopButton("Annuler",()=>dialog.Close(false))));
            dialog.Content=new ScrollViewer{Content=page};







            if(!await dialog.ShowDialog<bool>(this)){
                if(nativeExport!=null){StartDelivery(LiveryDeliveryIntent.Export,false,PersonalModel.VehicleFor(nativeExport));return;}
                if(configure is {} action){
                    await EditVehicle(action.model,false,action.game==""?null:action.game);
                    ExportVehicle(pane);
                }
                return;
            }
            var pixels=StudioPixels(pane.Doc,pane.Car,true);
            var results=new List<string>();
            if(generic.IsChecked==true){
                var ext=new[]{"png","dds","glb"}[formats.SelectedIndex];
                var file=await StorageProvider.SaveFilePickerAsync(new(){Title="Export générique",DefaultExtension=ext,
                    SuggestedFileName=string.Concat((parent.Name+"-"+atlas.Index+"-"+pane.Car.Material).Split(Path.GetInvalidFileNameChars()))+"."+ext});
                if(file?.TryGetLocalPath() is string path){
                    if(Path.GetFullPath(path).StartsWith(Path.GetFullPath(PersonalModel.Root)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new IOException("Choisissez une destination hors bibliothèque.");
                    var picked=slots.Where(x=>x.Value.IsChecked==true).Select(x=>x.Key).ToArray();
                    if(picked.Length==0)throw new InvalidDataException("Sélectionnez un matériau.");
                    var maps=CollectMaterials(pane,picked);
                    string codec=DdsTexture.Outputs[dds.SelectedIndex];bool levels=mips.IsChecked==true;
                    await RunLiveryIo(()=>{
                        if(ext=="glb"){WriteVehicleGlb(own,path,maps);results.Add(path);}
                        else foreach(var (index,map) in maps){
                            string dest=maps.Count==1?path:Path.Combine(Path.GetDirectoryName(path)!,Path.GetFileNameWithoutExtension(path)+"-"+index+"."+ext);
                            if(File.Exists(dest))throw new IOException("Fichier existant · "+dest);
                            if(ext=="dds")DdsTexture.Export(dest,map.W,map.H,map.Data,codec,levels,false);
                            else WritePersonalTexture(own,dest,ext,map.Data,map.W);
                            results.Add(dest);
                        }
                        return true;
                    });
                }
            }
            foreach(var (box,link,game) in selected.Where(x=>x.Box.IsChecked==true)){
                try{
                    results.Add(await VehicleChoice.Export(link,own,pixels));
                }catch(Exception e){results.Add(game.Name+" · "+e.Message);}
            }
            await ShowMessage("Export",results.Count==0?"Aucune sortie sélectionnée":string.Join(Environment.NewLine,results));
        }catch(Exception e){await ShowMessage("Export",e.Message);}
    }
    private static void WritePersonalTexture(PersonalModel own,string path,string ext,byte[] pixels,int size)
    {
        int height=pixels.Length/4/size;
        if(ext=="dds"){DdsTexture.Export(path,size,height,pixels,"R8G8B8A8_UNORM",false,false);return;}
        if(ext=="png"){File.WriteAllBytes(path,LiveryTextures.EncodePng(size,height,pixels));return;}
        WriteVehicleGlb(own,path,new(){[own.Atlas!.Index]=(size,height,pixels)});
    }
}
