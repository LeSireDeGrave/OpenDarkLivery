// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private sealed class Shipment(Entry row)
    {
        internal readonly Entry Row=row;
        internal string? Root,Choice,Error,Receipt;
        internal string Destination="",Stamp="",Prefix="";
        internal string[] Options=[];
        internal bool Included=true,Occupied,Replace;
        internal string Key=>Destination+(Row.Game=="ams2"?"#"+Choice:"");
        internal bool Ready=>Included&&Error==null&&Receipt==null&&(!Occupied||Replace);
        internal string State=>Receipt??Error??(!Included?"Ignoré":Occupied?Replace?"À remplacer":"Occupé · ignoré":"Prêt");
    }

    private string? DistributionRoot(LiveryGameProfile profile)=>profile switch
    {
        PmrProfile=>PmrLivery.Mods,
        AssettoCorsaEvoProfile=>EvoGarageRoot(),
        Automobilista2Profile=>_ams2Root??profile.DetectRoot(),
        LeMansUltimateProfile=>WorkshopCatalog.InstalledRoot(profile)??profile.DetectRoot(),
        _=>profile.DetectRoot()
    };

    // Resolve the destination again immediately before transfer. Never reuse a previous
    // approval when either the source or the files being replaced have changed.
    private async Task InspectShipment(Shipment item,CrewBook book,bool commit=false)
    {
        var row=item.Row;
        if(row.File==null)throw new IOException("Sans livrée");
        var modified=File.GetLastWriteTimeUtc(row.File);
        var (doc,p,v)=await LoadEntry(row,book);
        var profile=LiveryGames.Get(p);
        if(!profile.CanInstall)throw new IOException(profile.Status);
        var root=item.Root??=DistributionRoot(profile);
        if(!Directory.Exists(root))throw new IOException("Dossier manquant");
        var identity=PackageIdentity(doc,v);
        string title="ODL-"+row.Number+"-"+row.Id.ToString("N")[..8];
        string dest,folder;
        Dictionary<string,string?>? before;
        string? build=null;
        RallyDelivery.Target? rally=null;
        AceEvoDelivery.DestinationChoice? evo=null;
        AcGarage.Skin? skin=null;
        var occupied=false;
        switch(profile)
        {
            case LeMansUltimateProfile:
                dest=folder=profile.Destination(root,p);
                before=LiveryDelivery.Inspect(dest,LeMansUltimateProfile.Pair);
                EnsureLmuClosed();
                break;
            case PmrProfile:
                PmrLivery.CheckMods(root);
                folder=root;
                dest=Path.Combine(root,$"PMR1_odl_{identity:N}.zip");
                before=LiveryDelivery.Inspect(root,[Path.GetFileName(dest)]);
                break;
            case AssettoCorsaRallyProfile:
                folder=profile.Destination(root,p);
                rally=RallyDelivery.Inspect(folder,doc.OdlId,p.Vehicle,v.Name);
                dest=rally.Path;before=rally.Files;
                RallyDelivery.EnsureGameClosed();
                break;
            case AssettoCorsaProfile:
                AcGarage.CheckRoot(root);
                if(!string.Equals(root,AcGarage.Current.Root,StringComparison.OrdinalIgnoreCase))AcGarage.Refresh(root);
                var car=AcGarage.Current.Require(p.Vehicle);
                var body=profile.TextureNames(p).SingleOrDefault()??throw new IOException("Carrosserie à définir dans l’assistant AC.");
                var skins=AcGarage.Skins(car).Where(s=>s.Dds.Contains(body,StringComparer.OrdinalIgnoreCase)).ToArray();
                var slug=AcTexture.Slug(title);
                item.Options=[slug,..skins.Select(s=>s.Id).Where(x=>!x.Equals(slug,StringComparison.OrdinalIgnoreCase))];
                item.Choice??=slug;
                skin=skins.FirstOrDefault(x=>x.Id.Equals(item.Choice,StringComparison.OrdinalIgnoreCase));
                if(skin==null&&item.Choice!=slug)throw new IOException("Emplacement AC indisponible");
                dest=folder=skin?.Folder??Path.Combine(car.Skins,slug);
                if(skin==null&&Path.Exists(dest))throw new IOException("Dossier incompatible");
                before=skin==null?null:LiveryDelivery.Inspect(dest,[body]);
                LiveryProcessGuard.EnsureClosed("Assetto Corsa",AcDelivery.Processes);
                break;
            case AssettoCorsaEvoProfile:
                var saves=AceEvoGarage.Read(root).Where(c=>c.CanAssociate&&c.Model==AceEvoGarage.NativeId(p.Vehicle)).ToArray();
                item.Options=saves.Select(c=>c.Id.ToString()).ToArray();
                item.Choice??=p.AceEvo?.CarGuid?.ToString();
                if(item.Choice==null&&saves.Length==1)item.Choice=item.Options[0];
                var saved=saves.SingleOrDefault(c=>c.Id.ToString()==item.Choice)??throw new IOException("Sélectionnez une voiture sauvegardée compatible.");
                evo=AceEvoDelivery.Select(root,saved,identity,title,true);
                p=p with{AceEvo=evo.Target(p.GuideHash)};
                dest=folder=evo.Snapshot.Destination;before=evo.Snapshot.Files;
                if(AceEvoDelivery.IsRunning())throw new IOException("Fermez Assetto Corsa EVO.");
                break;
            case Automobilista2Profile {Car:{} ams}:
                build=Ams2SlotCatalog.ReadBuild(root);
                var slots=Ams2SlotCatalog.Read(root,ams,p.Ams2ObservedSlot);
                item.Options=slots.Select(s=>s.Id.ToString()).ToArray();
                item.Choice??=p.Ams2Slot?.ToString();
                var slot=slots.FirstOrDefault(s=>s.Id.ToString()==item.Choice)??throw new IOException("Choisissez un slot compatible.");
                p=p with{Ams2Slot=slot.Id,Ams2ObservedSlot=p.Ams2Slot==slot.Id?p.Ams2ObservedSlot:null};
                dest=folder=profile.Destination(root,p);
                var custom=Ams2Overrides.ReadCustomSlots(dest,ams);
                occupied=custom.ContainsKey(slot.Id);
                before=LiveryDelivery.Inspect(dest,[Ams2Overrides.InstallationNames(slot.Id,ams)[0]]);
                before["slot"]=custom.GetValueOrDefault(slot.Id);
                Ams2SlotCatalog.EnsureGameClosed();
                break;
            default:throw new IOException("Profil indisponible");
        }
        occupied|=before?.Values.Any(x=>x!=null)==true;
        string Signature()=>System.Text.Json.JsonSerializer.Serialize(new{dest,item.Choice,before,build,evo?.SaveHash,
            Source=File.GetLastWriteTimeUtc(row.File!)});
        var stamp=Signature();
        if(modified!=File.GetLastWriteTimeUtc(row.File))throw new IOException("Projet modifié. Revérifiez.");
        if(!commit)
        {
            var errors=CheckLivery(doc,p,profile,out _,out _,v);
            if(errors.Count!=0)throw new IOException(string.Join(" ",errors));
            if(item.Stamp!=stamp)item.Replace=false;
            item.Stamp=stamp;item.Occupied=occupied;item.Destination=dest;
            return;
        }
        if(!item.Ready||stamp!=item.Stamp||occupied&&!item.Replace)throw new IOException("Destination ou projet modifié. Revérifiez.");
        var (files,patch)=await EncodeTeamMember(doc,p,profile,v,null,root,install:true);
        if(stamp!=Signature())throw new IOException("Le projet a changé.");
        switch(profile)
        {
            case LeMansUltimateProfile:
                EnsureLmuClosed();
                if(before!.Any(x=>LiveryDelivery.Fingerprint(Path.Combine(dest,x.Key))!=x.Value))throw new IOException("Showroom modifié.");
                LmuDirectDelivery.Install(dest,files,LmuDirectDelivery.BackupStore);
                LiveryDelivery.VerifyExport(dest,files);
                break;
            case PmrProfile:
                PmrLivery.CheckMods(root);
                if(files.Single().Key!=Path.GetFileName(dest))throw new IOException("Nom du paquet incohérent.");
                LiveryDelivery.Install(root,files,before!);
                LiveryDelivery.VerifyExport(root,files);
                break;
            case AssettoCorsaRallyProfile:
                RallyDelivery.PreserveWindow(rally!,files,false);
                RallyDelivery.Commit(folder,rally!,files);
                break;
            case AssettoCorsaProfile:
                var ac=AcDelivery.Prepare(AcGarage.Current.Require(p.Vehicle),skin,title,profile.TextureNames(p).Single(),files,null);
                if(ac.Folder!=dest||before?.Any(x=>ac.Before?.GetValueOrDefault(x.Key)!=x.Value)==true)throw new IOException("Livrée AC modifiée.");
                ac.Install();
                break;
            case AssettoCorsaEvoProfile:
                evo!.Check(root);
                LiveryGuideTransfer.VerifyEvo(root,p.AceEvo!,identity,title,files);
                AceEvoDelivery.Install(root,title,evo.Snapshot,p.AceEvo!,files);
                break;
            case Automobilista2Profile {Car:{} ams}:
                int id=p.Ams2Slot!.Value;
                var transfer=Ams2Overrides.Prepare(dest,id,files["body.dds"],files.GetValueOrDefault(Ams2Preview.ExportName),ams,p.Ams2ObservedSlot);
                if(!item.Replace&&transfer.PreviousBody!=null||before!.Any(x=>x.Value!=(x.Key=="slot"?
                    Ams2Overrides.ReadCustomSlots(dest,ams).GetValueOrDefault(id):transfer.Expected.GetValueOrDefault(x.Key))))
                    throw new IOException("Slot modifié. Revérifiez.");
                LiveryGuideTransfer.VerifyPrepared(dest,transfer);
                await CommitAms2Transfer(root,build!,ams,p,id,dest,transfer,patch);
                break;
        }
        item.Receipt="Installé";
    }

    private static string PackPart(string value)
    {
        var clean=new string(value.Select(c=>Path.GetInvalidFileNameChars().Contains(c)?'-':c).Take(85).ToArray()).Trim(' ','.');
        return clean.Length==0?"ODL":clean;
    }
    private static void PackFolders(Shipment[] items)
    {
        var used=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var item in items)
        {
            var e=item.Row;
            var stem=PackPart(LiveryGames.Get(e.Game).Name)+"/"+PackPart(e.Car.Label)+"/N° "+PackPart(e.Number);
            item.Prefix=stem;
            for(int i=2;!used.Add(item.Prefix);i++)item.Prefix=stem+" ("+i+")";
        }
    }
    private static string PackGuide(string game)=>game switch
    {
        "lmu"=>"Fermez le jeu. Sauvegardez UserData/Liveries puis copiez les deux TGA d’une seule voiture. Actualisez le showroom avant de passer à la suivante.",
        "ams2"=>"Dans ODL, ouvrez la livrée reçue et choisissez un slot compatible avec la version installée. Conservez votre XML existant.",
        "ac"=>"Créez un sous-dossier distinct dans content/cars/<modèle>/skins et copiez-y la texture de carrosserie.",
        "acr"=>"Utilisez l’assistant de livrée reçue Rally pour le modèle correspondant. Conservez ensemble les cartes et le manifeste.",
        "acevo"=>"Importez le dossier dans ODL et associez votre propre voiture sauvegardée. L’identifiant du pack est neutre.",
        "pmr"=>"Copiez le ZIP interne intact dans Documents/My Games/ProjectMotorRacing/mods puis activez le mod local.",
        _=>throw new IOException("Profil inconnu")
    };
    private async Task WritePack(string target,Shipment[] items,CrewBook book,Action<string> progress)
    {
        if(items.Length==0||Path.Exists(target))throw new IOException("Choisissez un nom d’archive disponible.");
        var temp=target+"."+Guid.NewGuid().ToString("N")+".tmp";
        var hashes=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using(var zip=ZipFile.Open(temp,ZipArchiveMode.Create))
            {
                void Add(string name,byte[] bytes)
                {
                    hashes.Add(name,Convert.ToHexString(SHA256.HashData(bytes)));
                    using var output=zip.CreateEntry(name,CompressionLevel.Fastest).Open();
                    output.Write(bytes);
                }
                var instructions=new StringBuilder("OpenDarkLivery · Installation\r\nFermez le simulateur et sauvegardez les livrées existantes.\r\n");
                foreach(var group in items.GroupBy(x=>x.Row.Game))
                {
                    instructions.AppendLine().AppendLine(LiveryGames.Get(group.Key).Name).AppendLine(PackGuide(group.Key));
                    foreach(var item in group)
                    {
                        progress(item.Prefix);
                        var (doc,p,v)=await LoadEntry(item.Row,book);
                        if(p.Game=="ams2")p=p with{Ams2Slot=null,Ams2ObservedSlot=null};
                        if(p.Game=="acevo")p=p with{AceEvo=new(AceEvoGarage.NativeId(p.Vehicle)??throw new IOException("Modèle EVO inconnu"),p.GuideHash,Guid.NewGuid(),"ODL")};
                        var (files,_)=await EncodeTeamMember(doc,p,LiveryGames.Get(p),v,null,null,portable:true,packId:item.Row.Id);
                        if(v.DisplayName != null) instructions.AppendLine(item.Prefix+" · "+v.LiveryName.ReplaceLineEndings(" "));
                        await Task.Run(()=>{
                            foreach(var (name,bytes) in files)
                            {
                                if(Path.GetFileName(name)!=name||!new[]{".dds",".png",".tga",".json",".zip",".xml"}.Contains(Path.GetExtension(name),StringComparer.OrdinalIgnoreCase))
                                    throw new IOException("Fichier hors profil refusé.");
                                Add(item.Prefix+"/"+name,bytes);
                            }
                        });
                    }
                }
                Add("Installation.txt",Encoding.UTF8.GetBytes(instructions.ToString()));
            }
            await Task.Run(()=>{
                using var zip=ZipFile.OpenRead(temp);
                foreach(var entry in zip.Entries)
                {
                    using var data=entry.Open();
                    if(!hashes.Remove(entry.FullName,out var expected)||Convert.ToHexString(SHA256.HashData(data))!=expected)
                        throw new IOException("Relecture impossible · "+entry.FullName);
                }
                if(hashes.Count!=0)throw new IOException("Archive incomplète.");
            });
            File.Move(temp,target,false);
        }
        finally{File.Delete(temp);}
    }

    private async void OpenFleetDistribution(Window owner,CrewBook book,Entry[] selection,bool pack)
    {
        try{await DistributionDialog(owner,book,selection.Select(e=>new Shipment(e)).ToArray(),pack);}
        catch(Exception ex){await OdlMessage("Distribution de l’écurie",ex.Message);}
    }

    private async Task DistributionDialog(Window owner,CrewBook book,Shipment[] items,bool pack,string? directory=null)
    {
        var team=book.Teams.Single(t=>t.Id==items[0].Row.Team);
        var win=LiveryDialog("Production et distribution de l’écurie",out _);
        win.Width=1230;win.Height=795;win.MinWidth=720;win.MinHeight=540;
        var name=new TextBox{Text=PackPart(team.Name),Width=260,MaxLength=100,Name="PackName"};
        var destination=LiveryLabel(directory??"Choisissez un dossier");
        var status=LiveryLabel("");
        var count=LiveryLabel("");
        var top=new StackPanel{Spacing=6};
        var middle=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};
        var bottom=new StackPanel{Spacing=6};
        Grid.SetRow(middle,1);Grid.SetRow(bottom,2);
        var layout=new Grid{Margin=new Thickness(22),RowDefinitions=new("Auto,*,Auto"),RowSpacing=12,Children={top,middle,bottom}};
        win.Content=layout;
        bool busy=false,checkedOnce=false;
        win.Closing+=(_,e)=>{if(busy)e.Cancel=true;};
        Shipment[] Selected()=>items.Where(x=>x.Included).ToArray();
        Shipment[] Targets()=>items.Where(x=>x.Ready).DistinctBy(x=>x.Key,StringComparer.OrdinalIgnoreCase).ToArray();
        string Archive()
        {
            var value=name.Text?.Trim()??"";
            if(value.EndsWith(".zip",StringComparison.OrdinalIgnoreCase))value=value[..^4];
            if(value.Length==0||value!=PackPart(value))throw new IOException("Nom d’archive invalide ou trop long.");
            if(!Directory.Exists(directory))throw new IOException("Choisissez le dossier du pack.");
            var file=Path.Combine(directory,value+".zip");
            if(Path.Exists(file))throw new IOException("Ce nom existe déjà. Choisissez un autre nom.");
            return file;
        }
        async Task Run(Func<Task> action)
        {
            if(busy)return;
            busy=true;layout.IsEnabled=false;
            try{await action();}
            catch(Exception e){status.Text=e.Message;}
            finally{busy=false;layout.IsEnabled=true;}
        }
        async Task Verify()
        {
            await Run(async ()=>{
                foreach(var item in items.Where(i=>i.Receipt==null))
                {
                    status.Text="Vérification · "+item.Row.Car.Label;
                    item.Error=null;item.Options=[];item.Destination="";item.Occupied=false;
                    try{await InspectShipment(item,book);}
                    catch(Exception ex){item.Error=ex.Message;item.Replace=false;}
                }
                checkedOnce=true;
                Render();
            });
        }
        async Task Confirm()
        {
            var set=pack?Selected():Targets();
            if(set.Length==0){status.Text="Aucun engagement disponible.";return;}
            var path=pack?Archive():"";
            var prompt=LiveryDialog(pack?"Confirmer le pack ZIP":"Confirmer l’installation",out var summary);
            summary.Children.Add(WorkshopHeading(pack?$"Créer le pack de {set.Length} livrées ?":
                $"Installer {set.Length} livrées dont {set.Count(i=>i.Occupied)} remplacement(s) ?",18));
            if(pack)summary.Children.Add(LiveryLabel(path));
            else summary.Children.Add(LiveryLabel($"{items.Length-set.Length} hors installation. Les remplacements indiqués ci-dessous seront sauvegardés par les assistants."));
            summary.Children.Add(LiveryRow(CrewButton(pack?"Créer le ZIP":set.Any(i=>i.Occupied)?"Installer et remplacer":"Installer",
                ()=>prompt.Close(true),true),CrewButton("Annuler",()=>prompt.Close(false))));
            foreach(var s in set)
                summary.Children.Add(WorkshopPanel(LiveryLabel(pack?s.Prefix:
                    $"{(s.Occupied?"REMPLACER":"Installer")} · {s.Row.Number} · {s.Row.Title}\n{s.Destination} {s.Choice}"),9));
            if(!await prompt.ShowDialog<bool>(win))return;
            if(pack)
            {
                await WritePack(path,set,book,text=>status.Text="Création · "+text);
                status.Text=$"Archive vérifiée · {set.Length} livrées · {path}";
                return;
            }
            foreach(var duplicate in items.Where(i=>i.Ready&&!set.Contains(i)))
                duplicate.Error="Même destination · revérifiez avant de remplacer";
            foreach(var s in set)
            {
                status.Text="Installation · "+s.Row.Car.Label;
                try{await InspectShipment(s,book,true);}
                catch(Exception ex){s.Error=ex.Message;s.Replace=false;}
            }
            Render();
            status.Text=$"{set.Count(s=>s.Receipt!=null)} installation(s) réussie(s) · {set.Count(s=>s.Error!=null)} échec(s) · {items.Length-set.Length} hors installation";
        }
        async void Change(bool zip)
        {
            pack=zip;
            Render();
            if(!pack&&!checkedOnce)await Verify();
        }
        void Render()
        {
            foreach(var c in new Control[]{name,destination,count})
                if(c.Parent is Panel parent)parent.Children.Remove(c);
            top.Children.Clear();bottom.Children.Clear();middle.Content=null;
            var selected=Selected();
            PackFolders(selected);
            top.Children.Add(WorkshopSecondary("Gestion des pilotes et équipes  ›  Écuries  ›  "+team.Name));
            top.Children.Add(WorkshopHeading("Production et distribution de l’écurie",21));
            var install=CrewButton("Installer la sélection",()=>Change(false),!pack);
            var zip=CrewButton("Créer un pack ZIP",()=>Change(true),pack);
            zip.Name="PackTab";
            top.Children.Add(LiveryRow(install,zip));
            var banner=LiveryRow(WorkshopHeading(team.Name,17),LiveryLabel($"{selected.Length} véhicules sélectionnés · {selected.Select(i=>i.Row.Game).Distinct().Count()} simulateurs"));
            if(team.Logo!=null)banner.Children.Insert(0,CrewIcon(team.Logo,52));
            top.Children.Add(WorkshopPanel(banner,10));
            if(pack)
            {
                top.Children.Add(LiveryRow(LiveryLabel("Nom du pack"),name,LiveryLabel(".zip"),CrewButton("Dossier de destination…",async ()=>{
                    await Run(async ()=>{if(await PickLiveryDirectory(win,"Dossier du pack",directory) is {} dir)destination.Text=directory=dir;});
                }),destination));
            }
            top.Children.Add(WorkshopHeading(pack?"Véhicules du pack":"Vérification des destinations",16));
            var table=new StackPanel{Spacing=5,MinWidth=pack?535:1125};
            Grid Line(params Control[] cells)
            {
                var line=new Grid{ColumnDefinitions=new(pack?"38,66,156,235":"38,66,145,203,220,170,205"),ColumnSpacing=7};
                for(int c=0;c<cells.Length;c++)
                {
                    Grid.SetColumn(cells[c],c);cells[c].VerticalAlignment=VerticalAlignment.Center;
                    line.Children.Add(cells[c]);
                }
                return line;
            }
            var all=new CheckBox{IsChecked=selected.Length==items.Length};
            all.IsCheckedChanged+=(_,_)=>{foreach(var i in items)i.Included=all.IsChecked==true;Render();};
            Control[] headers=[all,WorkshopHeading("N°",13),WorkshopHeading("Simulateur",13),WorkshopHeading("Véhicule / livrée",13)];
            if(!pack)headers=[..headers,WorkshopHeading("Destination",13),WorkshopHeading("État",13),WorkshopHeading("Action",13)];
            table.Children.Add(WorkshopPanel(Line(headers),8));
            var targets=Targets();
            foreach(var item in items)
            {
                var e=item.Row;
                var check=new CheckBox{IsChecked=item.Included};
                check.IsCheckedChanged+=(_,_)=>{item.Included=check.IsChecked==true;Render();};
                Control[] cells=[check,LiveryRow(new Border{Background=Avalonia.Media.Brush.Parse(e.Color),Width=8,Height=24},LiveryLabel(e.Number)),
                    LiveryLabel(LiveryGames.Get(e.Game).Name),new StackPanel{Children={WorkshopHeading(e.Car.Label,14),WorkshopSecondary(e.Title)}}];
                if(!pack)
                {
                    var duplicate=item.Ready&&!targets.Contains(item);
                    var state=LiveryLabel(duplicate?"Déjà ciblé · ignoré":item.State);
                    state.FontWeight=Avalonia.Media.FontWeight.SemiBold;
                    var actions=new StackPanel{Spacing=4};
                    var path=LiveryLabel(item.Destination==""?"Dossier à vérifier":e.Game switch
                    {
                        "ams2"=>"Custom Liveries · slot "+item.Choice,
                        "lmu"=>"Showroom · UserData/Liveries",
                        "pmr"=>"ProjectMotorRacing / mods",
                        "acr"=>"Liveries / "+e.Vehicle,
                        "acevo"=>"ExternalLiveries / "+Path.GetFileName(item.Destination),
                        _=>"Skins / "+Path.GetFileName(item.Destination)
                    });
                    ToolTip.SetTip(path,item.Destination==""?item.Root:item.Destination);
                    var choose=CrewButton(item.Error!=null?"Configurer…":"Dossier…",async ()=>{
                        await Run(async ()=>{
                            if(await PickLiveryDirectory(win,"Dossier · "+LiveryGames.Get(e.Game).Name,item.Root) is not {} dir)return;
                            foreach(var s in items.Where(s=>s.Row.Game==e.Game&&s.Receipt==null))
                            {s.Root=dir;s.Choice=null;s.Replace=false;}
                        });
                        await Verify();
                    });
                    if(item.Receipt==null)
                    {
                        if(item.Occupied)
                        {
                            var replace=CrewButton(item.Replace?"Ignorer":"Remplacer…",()=>{item.Replace=!item.Replace;Render();});
                            actions.Children.Add(LiveryRow(replace,choose));
                        }
                        else actions.Children.Add(choose);
                        if(item.Options.Length>0)
                        {
                            var slot=FleetList(item.Options.Select(x=>e.Game=="ams2"?"Slot "+x:x),Array.IndexOf(item.Options,item.Choice),198);
                            slot.PlaceholderText="Autre emplacement";
                            slot.SelectionChanged+=async (_,_)=>{
                                if(slot.SelectedIndex<0)return;
                                item.Choice=item.Options[slot.SelectedIndex];item.Replace=false;await Verify();
                            };
                            actions.Children.Add(slot);
                        }
                    }
                    cells=[..cells,path,state,actions];
                }
                table.Children.Add(WorkshopPanel(Line(cells),8));
            }
            var scroll=new ScrollViewer{Content=table,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto};
            if(pack)
            {
                var tree=new TreeView();
                var archive=new TreeViewItem{Header=(name.Text??"")+".zip",IsExpanded=true};
                tree.Items.Add(archive);archive.Items.Add("Installation.txt");
                foreach(var game in selected.GroupBy(i=>i.Prefix.Split('/')[0]))
                {
                    var branch=new TreeViewItem{Header=game.Key,IsExpanded=true};archive.Items.Add(branch);
                    foreach(var car in game.GroupBy(i=>i.Prefix.Split('/')[1]))
                    {
                        var model=new TreeViewItem{Header=car.Key,IsExpanded=true};branch.Items.Add(model);
                        foreach(var i in car)model.Items.Add(i.Prefix.Split('/')[2]);
                    }
                }
                var preview=new Grid{RowDefinitions=new("Auto,*"),Children={WorkshopHeading("Contenu de l’archive",16),tree}};
                Grid.SetRow(tree,1);
                var frame=WorkshopPanel(preview,12);Grid.SetColumn(frame,1);
                middle.Content=new Grid{ColumnDefinitions=new("1.45*,*"),ColumnSpacing=12,Children={scroll,frame}};
                name.Tag=archive;
            }
            else middle.Content=scroll;
            status.Text=pack?"Instructions incluses · seuls les fichiers de livrée générés sont ajoutés. Les éléments peints restent visibles.":
                "Une seule installation par destination. Décochez une ligne ou changez d’emplacement pour résoudre un doublon.";
            count.Text=pack?$"{selected.Length} livrées":$"{targets.Length} à installer · {items.Count(i=>i.Receipt!=null)} installés · {items.Count(i=>i.Error!=null)} à vérifier · {items.Count(i=>i.Error==null&&i.Receipt==null)-targets.Length} ignorés";
            var prepare=CrewButton(pack?"Préparer le ZIP":"Préparer l’installation",async ()=>await Run(Confirm),true);
            prepare.IsEnabled=pack?selected.Length>0:targets.Length>0;
            prepare.Name="PrepareDistribution";
            var verify=CrewButton("Revérifier",async ()=>await Verify());verify.Name="RecheckDistribution";verify.IsVisible=!pack;
            bottom.Children.Add(status);
            bottom.Children.Add(LiveryRow(count,verify,prepare,CrewButton("Fermer",win.Close)));
        }
        name.TextChanged+=(_,_)=>{if(name.Tag is TreeViewItem root)root.Header=name.Text+".zip";};
        Render();
        var closed=win.ShowDialog(owner);
        if(!pack)await Verify();
        await closed;
    }
}
