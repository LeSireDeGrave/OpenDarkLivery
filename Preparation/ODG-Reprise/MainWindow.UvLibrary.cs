// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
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
        var page=WorkshopPage();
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
            var list=new ListBox{Height=Math.Max(260,Bounds.Height-360),ItemsPanel=new FuncTemplate<Panel?>(()=>new VirtualizingStackPanel())};
            screen.SizeChanged+=(_,_)=>list.Height=Math.Max(200,screen.Bounds.Height-320);
            page.Children.Add(LiveryRow(search,stars,WorkshopButton("Importer…",async ()=>{
                if(await PickWorkshopFile("Gabarit UV",WorkshopTemplateFiles) is {} path)await LoadUvLibrary([path]);
            }),WorkshopButton("Importer un dossier…",async ()=>{
                if(await PickLiveryDirectory("Dossier des gabarits") is {} path)await LoadUvLibrary([path]);
            }),WorkshopButton("Actualiser les gabarits",ShowWorkshopResourceLibrary),
            WorkshopButton("Rechercher par simulateur",ShowSimulatorTemplates)));
            var directory=folder??data.Sources.FirstOrDefault(Directory.Exists)??Path.GetDirectoryName(data.Items.FirstOrDefault()?.Path);
            var liveries=_recentFiles.Files.FirstOrDefault(f=>f.EndsWith(".odl",StringComparison.OrdinalIgnoreCase)&&File.Exists(f));
            var buttons=LiveryRow();
            if(directory!=null)buttons.Children.Add(WorkshopButton("Ouvrir le dossier des gabarits UV",()=>OpenLiveryFolder(directory)));
            if(liveries!=null)buttons.Children.Add(WorkshopButton("Ouvrir le dossier des livrées",()=>OpenLiveryFolder(Path.GetDirectoryName(liveries)!)));
            page.Children.Add(buttons);
            page.Children.Add(list);
            var groups=data.Items.GroupBy(i=>i.Hash).Select(g=>{
                var file=g.FirstOrDefault(i=>File.Exists(i.Path))??g.First();
                var linked=known.Where(k=>{
                    var key=k.Key.Split('/',3);
                    return key.Length==3 && (k.Value.Guide.Sha256==g.Key || k.Value.Template?.Sha256==g.Key)
                        && WorkshopCatalog.KnownTemplateConflict(WorkshopCatalog.Resolve(key[0],key[1],key[2]),(k.Value.Template??k.Value.Guide).Path)==null;
                }).ToArray();
                return (file,missing:!File.Exists(file.Path),copies:g.Count(),linked);
            }).OrderBy(x=>x.missing).ThenBy(x=>Path.GetFileName(x.file.Path)).ToArray();
            void Filter()
            {
                var text=search.Text?.Trim()??"";
                var rows=groups.Where(g=>(stars.IsChecked!=true||favorites.Contains(g.file.Hash)) &&
                    (SearchContains(g.file.Path,text)||g.linked.Any(v=>SearchContains(v.Key,text)))).ToArray();
                list.ItemsSource=rows.Select(g=>g.file).ToArray();
                status.Text=$"{rows.Length} gabarits distincts · Déposez des fichiers ou des dossiers ici pour les référencer.";
            }
            list.ItemTemplate=new FuncDataTemplate<UvFile>((file,_)=>
            {
                if(file==null)return null;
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
                var use=WorkshopChoice(Path.GetFileName(file.Path),"image",false,()=>BeginWorkshopCreation(false,template:file.Path),
                    g.missing?"Fichier manquant":size+" · "+source,studioThumbnail:!g.missing&&file.Path.EndsWith(".png",StringComparison.OrdinalIgnoreCase)?file.Path:null);
                use.Width=340;use.IsEnabled=!g.missing;
                var details=new StackPanel{Spacing=5,Width=480};
                details.Children.Add(WorkshopSecondary(file.Path+" · "+g.copies+" emplacement(s)"));
                foreach(var pair in g.linked)
                {
                    var parts=pair.Key.Split('/',3);
                    var game=LiveryGames.Profiles.FirstOrDefault(p=>p.Id==parts[0]);
                    if(game==null||parts.Length<3)continue;
                    details.Children.Add(WorkshopButton("Créer pour "+pair.Key,async ()=>{
                        if(game.Id=="ac")await AcGarage.PrepareAsync();
                        if(WorkshopStartContent.Content!=screen)return;
                        var car=WorkshopCatalog.Resolve(parts[0],parts[1],parts[2]);
                        _workshopDraft=new(false){Game=game,Category=car.Category,Vehicle=car,Step=3,
                            PendingTemplate=File.Exists(pair.Value.Guide.Path)?null:file.Path};
                        RenderWorkshopCreation();
                    }));
                }
                return LiveryRow(use,details,star);
            });
            search.TextChanged+=(_,_)=>Filter();
            stars.IsCheckedChanged+=(_,_)=>Filter();
            Filter();
        }
        catch(Exception e){status.Text=e.Message;}
    }
}
