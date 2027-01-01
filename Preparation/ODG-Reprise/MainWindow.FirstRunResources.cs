// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private sealed partial class FirstRunWindow
    {
        private readonly Dictionary<string,string> resourceErrors = new();
#if ODL_STUDIO_PRODUCT
        private PersonalModel[]? models;
#endif
        private int? ModelCount
        {
            get
            {
#if ODL_STUDIO_PRODUCT
                return models?.Length;
#else
                return null;
#endif
            }
        }
        private async void Count() => await Run(RefreshCounts);
        private async Task RefreshCounts(CancellationToken token)
        {
            var pending=games.Where(g=>selected.Contains(g.Id) && valid.Contains(g.Id) && !inventories.ContainsKey(g.Id)).ToArray();
            int done=0;
            Meter(0,pending.Length);
            foreach(var game in pending)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    inventories[game.Id]=await Task.Run(()=>FirstRunInventory.Read(game.Id,roots[game.Id],token),token);
                    resourceErrors.Remove(game.Id);
                }
                catch(Exception e) when(e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
                { resourceErrors[game.Id]="Problem"; }
                Meter(++done,pending.Length);
            }
#if ODL_STUDIO_PRODUCT
            if(models==null)
            {
                Meter();
                models=await Task.Run(()=>PersonalModel.List().Where(m=>File.Exists(m.Mesh)).ToArray(),token);
            }
#endif
            message.Text="";
        }

        private string Number(int? number) => number?.ToString() ?? T("Unknown");
        private string Stats(string id)
        {
            var inv=inventories.GetValueOrDefault(id);
            var count=Number(inv?.Vehicles)+" "+T("Vehicles")+"   ·   "+Number(inv?.Guides.Length)+" "+T("Templates");
            if(inv?.Installed is {} installed) count+="   ·   "+installed+" "+T("Installed");
            return count;
        }
        private void ResourcesPage()
        {
            body.Children.Add(LiveryLabel(T("ResourceHint")));
            foreach(var game in games.Where(g=>selected.Contains(g.Id)))
            {
                var panel=new StackPanel {Spacing=7};
                panel.Children.Add(Identity(game));
                panel.Children.Add(LiveryLabel(Stats(game.Id)));
                if(resourceErrors.ContainsKey(game.Id))panel.Children.Add(LiveryLabel(T("Problem")));
                if(inventories.GetValueOrDefault(game.Id) is {Vehicles:>0} inv)
                {
                    panel.Children.Add(new ProgressBar {Minimum=0, Maximum=inv.Vehicles,Value=inv.Covered,Height=5});
                    panel.Children.Add(LiveryLabel($"{inv.Covered} / {inv.Vehicles}  ·  "+T("Covered")));
                }
                panel.Children.Add(ActionButton("Complete",()=>{details=details==game.Id?null:game.Id;Render();}));
                if(details==game.Id)ResourceActions(game,panel);
                body.Children.Add(Card(panel,12));
            }
            if(selected.Count==0)
            {
                body.Children.Add(LiveryLabel(T("FreeHint")));
                body.Children.Add(LiveryRow(ActionButton("Import",async()=>await PickGuides(false)),
                    ActionButton("Folder",async()=>await PickGuides(true))));
            }
#if ODL_STUDIO_PRODUCT
            body.Children.Add(WorkshopHeading(T("Personal"),18));
            body.Children.Add(LiveryRow(ActionButton("ImportModel",async()=>await ImportModels(false)),
                ActionButton("Folder",async()=>await ImportModels(true)),ActionButton("Library",()=>Leave("models"))));
            body.Children.Add(LiveryLabel(T("UVHint")));
#endif
        }
        private readonly Dictionary<string,WorkshopVehicle> choicesByGame = new();
        private void GuideStatus(LiveryGameProfile game, StackPanel panel, FirstRunInventory inventory)
        {
            var choice = new ComboBox { ItemsSource=inventory.Catalog, MaxWidth=430,
                SelectedItem=inventory.Catalog.FirstOrDefault(v=>v.Key==choicesByGame.GetValueOrDefault(game.Id)?.Key)
                    ?? inventory.Catalog.FirstOrDefault() };
            var status=LiveryLabel("");
            void UpdateStatus()
            {
                if(choice.SelectedItem is not WorkshopVehicle car)return;
                choicesByGame[game.Id]=car;
                status.Text=T("Found")+" · "+game.Name+" · "+car.Label+" · "+(inventory.Identified.Contains(car.Key)
                    ? T("Unverified") : T(WorkshopCatalog.Download(car)!=null || game.Id=="pmr" ? "GetGuide" : "NeedImport"));
            }
            choice.SelectionChanged+=(_,_)=>{message.Text="";UpdateStatus();};
            UpdateStatus();
            panel.Children.Add(LiveryRow(choice,ActionButton("Verify",async ()=>{
                if(choice.SelectedItem is not WorkshopVehicle car)return;
                await Run(async token=>{
                    var root=roots[game.Id];
                    var workshop=new WorkshopCatalog();
                    var guide=await Task.Run(()=>workshop.ResolveGuide(car,root,inventory.Garage),token);
                    token.ThrowIfCancellationRequested();
                    message.Text=car.Label+" · "+(guide==null ? T("Associate") :
                        $"{T("Available")} · {guide.Width} × {guide.Height} · "+T("Unverified"));
                    if(game.Id=="pmr" && PmrLivery.MissingRequirement(car.Id,root) is {} requirement)
                        message.Text+=" · "+requirement;
                });
            })));
            panel.Children.Add(status);
        }

        private void ResourceActions(LiveryGameProfile game,StackPanel panel)
        {
            if(inventories.GetValueOrDefault(game.Id) is {Vehicles:>0} inventory)
                GuideStatus(game,panel,inventory);
            if(language=="fr")panel.Children.Add(LiveryLabel(LiveryGuideInstructions.For(game.Id).Template));
            var row=LiveryRow(ActionButton("Refresh",()=>{inventories.Remove(game.Id);Count();}),
                ActionButton("Import",async()=>await PickGuides(false)),ActionButton("Folder",async()=>await PickGuides(true)));
            if(WorkshopCatalog.OfficialSource(game.Id) is {} source)
            {
                var official=ActionButton("Source",async()=>await Run(async _=>{
                    if(!await Launcher.LaunchUriAsync(source))message.Text=T("Problem");
                }));
                ToolTip.SetTip(official,source.Host);row.Children.Add(official);
            }
            if (roots.TryGetValue(game.Id,out var folder))
                row.Children.Add(ActionButton("OpenFolder",()=>host.OpenLiveryFolder(folder)));
            panel.Children.Add(row);
            if(game.Id=="pmr")
            {
                panel.Children.Add(LiveryRow(WorkshopButton("AusV8 · Straight4 ↗",async ()=>
                    await Run(async _=>{if(!await Launcher.LaunchUriAsync(PmrLivery.AusV8Source))message.Text=T("Problem");})),
                    ActionButton("ImportZip",async ()=>{
                        var files=await StorageProvider.OpenFilePickerAsync(new(){Title=T("ImportZip"),
                            FileTypeFilter=[new("AusV8"){Patterns=["*.zip"]}]});
                        if(files.FirstOrDefault()?.TryGetLocalPath() is not {} path)return;
                        await Run(async token=>{
                            try { await Task.Run(()=>PmrLivery.ImportModel(path),token); message.Text="AusV8 · "+T("Available"); }
                            catch(InvalidDataException e){ message.Text=e.Message; }
                        });
                    })));
            }
            DragDrop.SetAllowDrop(panel,true);
            panel.AddHandler(DragDrop.DropEvent,async (_,e)=>{
                e.Handled=true;
                var files=e.DataTransfer.TryGetFiles()?.Select(f=>f.TryGetLocalPath()).OfType<string>().ToArray();
                if(files is {Length:>0})await ImportGuides(files);
            });
            if(inventories.GetValueOrDefault(game.Id)?.Official is {Length:>0} officialVehicles)
            {
                if(game.Id=="acevo")
                {
                    var car=new ComboBox { ItemsSource=officialVehicles,SelectedIndex=0,MaxWidth=440 };
                    panel.Children.Add(LiveryRow(car,ActionButton("KunosFolder",async()=>{
                        if(car.SelectedItem is WorkshopVehicle choice && AceEvoGarage.OfficialFolder(choice.Id) is {} folderUri)
                            await Run(async _=>{if(!await Launcher.LaunchUriAsync(folderUri))message.Text=T("Problem");});
                    })));
                    return;
                }
                var choices=new ListBox { ItemsSource=officialVehicles,SelectionMode=SelectionMode.Multiple,MaxHeight=130 };
                panel.Children.Add(LiveryLabel("Reiza · "+T("OfficialHint")));
                panel.Children.Add(choices);
                panel.Children.Add(LiveryRow(ActionButton("Download",async()=>{
                    var targets=choices.SelectedItems?.OfType<WorkshopVehicle>().ToArray()??[];
                    if(targets.Length==0)return;
                    var localGuides=inventories[game.Id].Guides;
                    await Run(async token=>{
                        Meter(0,targets.Length);
                        for(int i=0;i<targets.Length;i++)
                        {
                            var vehicle=targets[i];
                            var known=localGuides.FirstOrDefault(p=>Path.GetExtension(p).Equals(".psd",StringComparison.OrdinalIgnoreCase)
                                && WorkshopCatalog.MatchesTemplate(vehicle,Path.GetFileNameWithoutExtension(p)));
                            await Task.Run(()=>ReizaWorkshopTemplate.PrepareAsync(vehicle,known,cancellationToken:token),token);
                            inventories.Remove(game.Id);
                            Meter(i+1,targets.Length);
                        }
                        await RefreshCounts(token);
                    });
                }),ActionButton("Archive",async()=>{
                    if(choices.SelectedItems?.Count!=1 || choices.SelectedItem is not WorkshopVehicle vehicle)return;
                    var files=await StorageProvider.OpenFilePickerAsync(new(){Title=T("Archive"),FileTypeFilter=[new("Reiza"){Patterns=["*.rar"]}]});
                    if(files.FirstOrDefault()?.TryGetLocalPath() is not {} path)return;
                    await Run(async token=>{
                        await Task.Run(()=>ReizaWorkshopTemplate.PrepareAsync(vehicle,null,path,token),token);
                        inventories.Remove(game.Id);await RefreshCounts(token);
                    });
                })));
            }
        }
        private async Task PickGuides(bool folder)
        {
            string[] paths;
            if(folder) paths=(await StorageProvider.OpenFolderPickerAsync(new(){Title=T("Folder")})).Select(f=>f.TryGetLocalPath()).OfType<string>().ToArray();
            else paths=(await StorageProvider.OpenFilePickerAsync(new(){Title=T("Import"),AllowMultiple=true,
                FileTypeFilter=[WorkshopTemplateFiles]})).Select(f=>f.TryGetLocalPath()).OfType<string>().ToArray();
            if(paths.Length>0)await ImportGuides(paths);
        }
        private async Task ImportGuides(string[] paths) => await Run(async token=>{
            var result=await Task.Run(()=>UvLibrary.Scan(paths,[],token,importsOnly:true),token);
            inventories.Clear();
            await RefreshCounts(token);
            var available=await Task.Run(()=>result.Items.Count(i=>File.Exists(i.Path)),token);
            message.Text=T("Library")+" · "+available+" "+T("Templates");
        });
#if ODL_STUDIO_PRODUCT
        private async Task ImportModels(bool folder)
        {
            string[] paths;
            if(folder)
            {
                var root=(await StorageProvider.OpenFolderPickerAsync(new(){Title=T("Personal")})).FirstOrDefault()?.TryGetLocalPath();
                if(root==null)return;
                await Run(async token=>{
                    var found=await Task.Run(()=>Directory.EnumerateFiles(root,"*",new EnumerationOptions{RecurseSubdirectories=true,
                        AttributesToSkip=FileAttributes.ReparsePoint,IgnoreInaccessible=true}).Where(p=>{
                            token.ThrowIfCancellationRequested();
                            return Path.GetExtension(p).ToLowerInvariant() is ".obj" or ".glb" or ".gltf";
                        }).ToArray(),token);
                    await AddModels(found,token);
                });
                return;
            }
            paths=(await StorageProvider.OpenFilePickerAsync(new(){Title=T("Personal"),AllowMultiple=true,
                FileTypeFilter=[new("OBJ · GLB · glTF"){Patterns=["*.glb","*.gltf","*.obj"]}]})).Select(f=>f.TryGetLocalPath()).OfType<string>().ToArray();
            if(paths.Length>0)await Run(token=>AddModels(paths,token));
        }
        private async Task AddModels(string[] paths,CancellationToken token)
        {
            Meter(0,paths.Length);
            for(int i=0;i<paths.Length;i++)
            {
                token.ThrowIfCancellationRequested();
                var path=paths[i];
                var model=await Task.Run(()=>PersonalModel.Import(path,cancel:token),token);
                models=[..(models??[]).Where(m=>m.Key!=model.Key),model];
                Meter(i+1,paths.Length);
            }
            message.Text=T("UVHint");
        }
#endif
        private void SummaryPage()
        {
            var results=selected.Select(id=>inventories.GetValueOrDefault(id)).OfType<FirstRunInventory>().ToArray();
            bool complete=results.Length==selected.Count;
            var metrics=new UniformGrid {Columns=4};
            foreach(var (label,value) in new (string,int?)[]{("Games",selected.Count),
                ("Vehicles",complete?results.Sum(r=>r.Vehicles):null),
                ("Templates",complete?results.SelectMany(r=>r.Guides).Distinct(UvLibrary.PathIdentity).Count():null),
                ("Models",ModelCount)})
            {
                metrics.Children.Add(Card(new StackPanel {Children={WorkshopHeading(Number(value),24),LiveryLabel(T(label))}},8));
            }
            body.Children.Add(metrics);
            body.Children.Add(LiveryLabel(T("Unverified")));
            foreach(var game in games.Where(g=>selected.Contains(g.Id)))
            {
                var info=inventories.GetValueOrDefault(game.Id);
                var line=Stats(game.Id)+"\n"+Number(info==null?null:info.Vehicles-info.Covered)+" "+T("Missing");
#if ODL_STUDIO_PRODUCT
                line+="   ·   "+Number(models?.Count(m=>m.InGame(game.Id)))+" "+T("Models");
#endif
                body.Children.Add(Card(new StackPanel {Spacing=4,Children={Identity(game),LiveryLabel(line)}},10));
            }
            if(selected.Count==0)body.Children.Add(LiveryLabel(T("FreeHint")));
            body.Children.Add(LiveryRow(ActionButton("Create",()=>Leave("create"),selected.Count>0),
                ActionButton("Free",()=>Leave("free"),selected.Count==0),ActionButton("Discover",()=>Leave("help"))));
        }
    }
}
