// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;
public partial class MainWindow
{
    private bool IsUvLibrary=>WorkshopStart.IsVisible && WorkshopStartContent.Content is Control{Tag:"uv-library"};
    private async Task LoadUvLibrary(string[] paths)
    {
        var page=WorkshopPage(10);
        var screen=WorkshopScreen("Gabarits UV",page);
        screen.Tag="uv-library";
        page.Children.Add(WorkshopHeading("Gabarits UV",36));
        var status=WorkshopSecondary("Lecture de la bibliothèque…");
        page.Children.Add(status);
        SetWorkshopScreen(screen);
        try
        {
            var known=await Task.Run(()=>{
                var entries=_workshopCatalog.KnownVehicles;
                foreach(var key in entries.Keys.Where(key=>key.StartsWith("ams2/",StringComparison.Ordinal)))
                {
                    var parts=key.Split('/',3);
                    if(parts.Length==3 && !entries[key].Prepared)
                        _workshopCatalog.NativeResources(WorkshopCatalog.Resolve(parts[0],parts[1],parts[2]));
                }
                return _workshopCatalog.KnownVehicles;
            });
            var folder=_workshopCatalog.SearchDirectory;
            var data=await Task.Run(()=>UvLibrary.Scan(paths,known.Values.SelectMany(v=>v.Template is { } source ? new[]{v.Guide.Path,source.Path} : new[]{v.Guide.Path})
                .Concat(folder==null?Array.Empty<string>():new[]{folder})));
            if(WorkshopStartContent.Content!=screen)return;
            var search=new TextBox{PlaceholderText="Gabarit, véhicule ou format",Width=280};
            var stars=new CheckBox{Content="Favoris"};
            var favorites=data.Favorites.ToHashSet();
            var list=new ItemsControl{ItemsPanel=new FuncTemplate<Panel?>(()=>new VirtualizingStackPanel())};
            var viewport=new ScrollViewer{Content=list};
            var columns=1;
            var buttons=LiveryRow(search,stars,WorkshopButton("Importer…",async ()=>{
                if(await PickWorkshopFile("Gabarit UV",WorkshopTemplateFiles) is {} path)await LoadUvLibrary([path]);
            }),WorkshopButton("Importer un dossier…",async ()=>{
                if(await PickLiveryDirectory("Dossier des gabarits") is {} path)await LoadUvLibrary([path]);
            }),WorkshopButton("Actualiser",ShowWorkshopResourceLibrary),
            WorkshopButton("Par simulateur",ShowSimulatorTemplates));
            var directory=folder??data.Sources.FirstOrDefault(Directory.Exists)??Path.GetDirectoryName(data.Items.FirstOrDefault()?.Path);
            var liveries=_recentFiles.Files.FirstOrDefault(f=>f.EndsWith(".odl",StringComparison.OrdinalIgnoreCase)&&File.Exists(f));
            if(directory!=null)buttons.Children.Add(WorkshopButton("Ouvrir le dossier des gabarits UV",()=>OpenLiveryFolder(directory)));
            if(liveries!=null)buttons.Children.Add(WorkshopButton("Ouvrir le dossier des livrées",()=>OpenLiveryFolder(Path.GetDirectoryName(liveries)!)));
            page.Children.Add(buttons);
            page.Children.Add(viewport);
            void Fit()
            {
                viewport.Height=Math.Max(180,screen.Bounds.Height-viewport.Bounds.Y-40);
                var count=Math.Max(1,(int)((viewport.Bounds.Width-16)/490));
                if(count==columns)return;
                columns=count;
                Filter();
            }
            var groups=data.Items.GroupBy(i=>i.Hash).Select(g=>{
                var file=g.FirstOrDefault(i=>File.Exists(i.Path))??g.First();
                var linked=known.Where(k=>{
                    var key=k.Key.Split('/',3);
                    return key.Length==3 && (k.Value.Guide.Sha256==g.Key || k.Value.Template?.Sha256==g.Key)
                        && WorkshopCatalog.KnownTemplateConflict(WorkshopCatalog.Resolve(key[0],key[1],key[2]),(k.Value.Template??k.Value.Guide).Path)==null;
                }).ToArray();
                var cars=linked.Select(pair=>{
                    var parts=pair.Key.Split('/',3);
                    return WorkshopCatalog.Resolve(parts[0],parts[1],parts[2]);
                }).ToArray();
                var title=cars.Length==0?Path.GetFileNameWithoutExtension(file.Path).Replace('_',' '):
                    string.Join(" / ",cars.Select(car=>car.Label).Distinct());
                return (file,missing:!File.Exists(file.Path),copies:g.Count(),linked,cars,title);
            }).OrderBy(x=>x.missing).ThenBy(x=>Path.GetFileName(x.file.Path)).ToArray();
            void Filter()
            {
                var text=search.Text?.Trim()??"";
                var rows=groups.Where(g=>(stars.IsChecked!=true||favorites.Contains(g.file.Hash)) &&
                    (SearchContains(g.title,text)||SearchContains(g.file.Path,text)||g.linked.Any(v=>SearchContains(v.Key,text)))).ToArray();
                list.ItemsSource=rows.Select(g=>g.file).Chunk(columns).ToArray();
                status.Text=$"{rows.Length} gabarit{(rows.Length==1?"":"s")}  ·  Déposez ici vos fichiers ou dossiers.";
            }
            Control Tile(UvFile file)
            {
                var g=groups.First(x=>x.file==file);
                var entry=g.linked.FirstOrDefault().Value;
                var source=entry==null ? "Personnel · non vérifié" :
                    (entry.Template?.Sha256==file.Hash ? entry.Template.Source : entry.Guide.Source)
                    + (entry.Prepared ? " · association vérifiée" : " · associé, non vérifié");
                var size=file.Width>0?$"{file.Width} × {file.Height}":"Dimensions à vérifier";
                var star=new CheckBox{Content="Favori",IsChecked=favorites.Contains(file.Hash)};
                star.IsCheckedChanged+=async (_,_)=>{
                    bool on=star.IsChecked==true;
                    try{await Task.Run(()=>UvLibrary.Star(file.Hash,on));if(on)favorites.Add(file.Hash);else favorites.Remove(file.Hash);if(stars.IsChecked==true)Filter();}
                    catch(Exception e){status.Text=e.Message;}
                };
                var format=Path.GetExtension(file.Path).TrimStart('.').ToUpperInvariant();
                var state=g.missing?"Fichier manquant":entry==null?"Personnel":entry.Prepared?"Association vérifiée":"À vérifier";
                var use=WorkshopChoice(g.title,"image",false,()=>BeginWorkshopCreation(false,template:file.Path),
                    $"{format}  ·  {size}  ·  {state}",studioThumbnail:!g.missing&&format=="PNG"?file.Path:null,
                    simulatorIds:g.cars.Select(car=>car.Game));
                use.Margin=default;
                use.IsEnabled=!g.missing;
                ToolTip.SetTip(use,source+"\n"+Path.GetFileName(file.Path)+(g.copies>1?$" · {g.copies} emplacements":""));
                var folderPath=Path.GetDirectoryName(file.Path);
                var open=WorkshopButton("Ouvrir le dossier",()=>OpenLiveryFolder(folderPath!));
                open.IsEnabled=Directory.Exists(folderPath);
                ToolTip.SetTip(open,file.Path);
                var actions=new Grid{ColumnDefinitions=new("*,Auto,Auto"),ColumnSpacing=10};
                var create=new StackPanel{Spacing=4};
                foreach(var (pair,index) in g.linked.Select((pair,i)=>(pair,i)))
                {
                    var parts=pair.Key.Split('/',3);
                    var game=LiveryGames.Profiles.FirstOrDefault(p=>p.Id==parts[0]);
                    if(game==null||parts.Length<3)continue;
                    var car=g.cars[index];
                    var label=g.linked.Length==1?"Créer une livrée":$"Créer · {car.Label} · {game.Name}";
                    create.Children.Add(WorkshopButton(label,async ()=>{
                        if(game.Id=="ac")await AcGarage.PrepareAsync();
                        if(WorkshopStartContent.Content!=screen)return;
                        _workshopDraft=new(false){Game=game,Category=car.Category,Vehicle=car,Step=3,
                            PendingTemplate=File.Exists(pair.Value.Guide.Path)?null:file.Path};
                        RenderWorkshopCreation();
                    }));
                }
                if(create.Children.Count==0)
                    create.Children.Add(WorkshopButton("Créer une livrée",()=>BeginWorkshopCreation(false,template:file.Path)));
                create.IsEnabled=!g.missing;
                Grid.SetColumn(open,1);
                Grid.SetColumn(star,2);
                actions.Children.Add(create);
                actions.Children.Add(open);
                actions.Children.Add(star);
                Grid.SetRow(actions,1);
                return WorkshopPanel(new Grid{RowDefinitions=new("*,Auto"),RowSpacing=8,Children={use,actions}},10);
            }
            list.ItemTemplate=new FuncDataTemplate<UvFile[]>((files,scope)=>{
                var row=new Grid{ColumnDefinitions=new(string.Join(",",Enumerable.Repeat("*",columns))),
                    ColumnSpacing=14,Margin=new Thickness(0,0,12,14)};
                if(files!=null)for(var i=0;i<files.Length;i++){
                    var tile=Tile(files[i]);
                    Grid.SetColumn(tile,i);
                    row.Children.Add(tile);
                }
                return row;
            });
            screen.SizeChanged+=(_,_)=>Fit();
            viewport.SizeChanged+=(_,_)=>Fit();
            buttons.SizeChanged+=(_,_)=>Fit();
            search.TextChanged+=(_,_)=>Filter();
            stars.IsCheckedChanged+=(_,_)=>Filter();
            Filter();
        }
        catch(Exception e){status.Text=e.Message;}
    }
}
