// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private sealed record UvAssociation(PersonalModel Owner,ModelTarget Target)
    {
        internal string Caption=>$"{Owner.Name} · {Target.Game} · {Target.NativeId} · {Target.Variant} · {Target.Materials}";
    }

    private static string UvState(ModelTarget t)=>t.UvProof!=null&&t.UvProof==t.Signature()&&t.UvMatch is bool match
        ?match?"Compatibilité UV vérifiée":"Incompatibilité UV détectée"
        :"Modèle 3D associé · non vérifié";

    private static ModelTarget CheckUvLink(ModelTarget t)
    {
        var model=PersonalModel.Read(t.ModelKey);
        model.Classify();
        var slot=model.Atlas?.Slots.SingleOrDefault(x=>x.Name==t.Materials)
            ??throw new InvalidDataException("Choisissez le matériau dans la fiche 3D.");
        t=PersonalModel.Complete(t,slot);
        var proof=t.Signature()??throw new InvalidDataException("Complétez la fiche du véhicule avant le contrôle UV.");
        try{
            var workspace=model.Space(slot.Index);
            if(t.Binding?.Key==null){
                var vehicle=PersonalModel.VehicleFor(t);
                var registered=new WorkshopCatalog().Find(vehicle);
                var official=t.Game switch{
                    "lmu"=>WorkshopCatalog.IsInstalledLmuTemplate(vehicle,t.Template),
                    "ams2"=>Ams2Vehicle.Find(vehicle.Id)?.OfficialPsdHash is {} sha&&WorkshopAsset.Read(t.Template,"Reiza").Sha256==sha,
                    _=>false
                };
                var path=official?NativeWorkshopPsd.Prepare(vehicle,t.Template,t.Game=="ams2"?Ams2Vehicle.Find(vehicle.Id)?.OfficialGuideScene:null).Guide:
                    registered is {Prepared:true}&&registered.Guide.Matches()&&
                    (registered.Guide.Path==t.Template||registered.Template is {} asset&&asset.Path==t.Template&&asset.Matches())?registered.Guide.Path:
                    throw new InvalidDataException("Aucun guide officiel authentifié pour cette association. Configurez le gabarit du simulateur.");
                var wire=LiveryTextures.ReadPng(File.ReadAllBytes(path),8192);
                if(!VehicleChoice.MatchesWire(workspace,wire))
                    throw new InvalidDataException($"{slot.Name} · TEXCOORD_{slot.Channel} · tracé différent ou incomplet face au guide {wire.Width} × {wire.Height}. Un maillage de référence correspondant est nécessaire au transfert UV. Export générique disponible.");
            }else VehicleChoice.Verify(t,workspace);
            return t with{UvProof=proof,UvMatch=true};
        }catch(InvalidDataException e) when(e.Message.Contains("UV, géométrie ou hiérarchie différentes")||
            e.Message.StartsWith("Dimensions incompatibles avec la texture du profil")||
            e.Message.StartsWith("Guide différent du profil officiel")){
            return t with{UvProof=proof,UvMatch=false};
        }
    }

    private static void SaveUvLink(PersonalModel owner,ModelTarget? before,ModelTarget after)
    {
        var live=PersonalModel.Read(owner.Key);
        if(!live.Links.SequenceEqual(owner.Links))throw new IOException("Fiche modifiée. Actualisez la bibliothèque.");
        var links=live.Links.ToList();
        if(before==null)links.Add(after);
        else{
            var at=links.IndexOf(before);
            if(at<0)throw new IOException("Association modifiée.");
            links[at]=after;
        }
        var card=live.Card??new ModelCard("",live.Name,"","","","",[]);
        var first=links.FirstOrDefault(x=>x.Enabled);
        (live with{Card=card with{Targets=links.ToArray()},Game=first?.Game,Vehicle=first?.NativeId}).Save();
    }

    private async Task AssociateUv(UvFile file,WorkshopVehicle[] cars,PersonalModel[] models,bool import)
    {
        if(!File.Exists(file.Path))throw new FileNotFoundException("Gabarit absent.");
        await StudioRegistry.EnsureIndex();
        bool Match(string game,string id)=>cars.Any(c=>c.Game==game&&(c.Id==id||c.InstalledId==id));
        var candidates=new List<(string Label,PersonalModel? Model,StudioVehicle? Entry,bool Priority)>();
        if(import){
            var pick=await StorageProvider.OpenFilePickerAsync(new(){Title="Importer et associer un modèle 3D",
                FileTypeFilter=[new("GLB, glTF, OBJ"){Patterns=["*.glb","*.gltf","*.obj"]}]});
            if(pick.FirstOrDefault()?.TryGetLocalPath() is not string path)return;
            var added=await RunLiveryIo(()=>PersonalModel.Import(path,duplicate:false));
            candidates.Add((added.Name,added,null,false));
        }else{
            var cards=new CardActions(this,"models",()=>ShowStudioLibrary());
            foreach(var model in models.Where(m=>!cards.Get(m.RegistryKey??m.Key).Hidden))
                candidates.Add((model.Name,model,null,model.Links.Any(l=>l.Enabled&&Match(l.Game,l.NativeId))));
            foreach(var e in StudioRegistry.Entries.Where(e=>!cards.Get(e.Key).Hidden&&!models.Any(m=>m.RegistryKey==e.Key)))
                candidates.Add((e.Label,null,e,Match(e.Game,e.NativeId)));
        }
        var options=candidates.OrderByDescending(c=>c.Priority).ThenByDescending(c=>c.Model!=null).ThenBy(c=>c.Label).ToArray();
        if(options.Length==0)throw new InvalidDataException("Importez un modèle 3D.");
        var dialog=new Window{Title="Associer un modèle 3D",Width=640,SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var picker=new ComboBox{ItemsSource=options.Select(c=>(c.Priority?"Même véhicule · ":"")+c.Label+
            (c.Model!=null?" · personnel":" · "+c.Entry!.Simulator)).ToArray(),SelectedIndex=0};
        var scope=new ComboBox();
        var variant=new TextBox{PlaceholderText="Variante (facultatif)"};
        var native=new TextBox{PlaceholderText="Identifiant du véhicule"};
        var material=new ComboBox{PlaceholderText="Matériau du modèle"};
        var gameOptions=LiveryGames.Profiles.Where(g=>g.Id!="iracing").ToArray();
        var scopes=new List<(string Game,string Id,string Label,ModelTarget? Target)>();
        ModelSlot[] slots=[];
        void RefreshScope(){
            if(scope.SelectedIndex<0||scope.SelectedIndex>=scopes.Count)return;
            var item=scopes[scope.SelectedIndex];
            native.Text=item.Id;
            variant.Text=item.Target?.Variant??options[picker.SelectedIndex].Model?.Card?.Variant??"";
            var found=Array.FindIndex(slots,s=>s.Name==item.Target?.Materials);
            material.SelectedIndex=found>=0?found:slots.Length>0?0:-1;
        }
        void RefreshModel(){
            if(picker.SelectedIndex<0)return;
            var option=options[picker.SelectedIndex];
            var atlas=option.Model?.Atlas;
            slots=atlas?.Slots.Where(s=>s.Uv&&!s.Technical&&!s.Protected).OrderByDescending(s=>s.Index==atlas.Index).ToArray()??[];
            material.ItemsSource=slots.Select(s=>s.Name).ToArray();
            material.IsVisible=option.Model!=null;
            scopes.Clear();
            foreach(var t in option.Model?.Links??[])
                if(t.Enabled&&Match(t.Game,t.NativeId))scopes.Add((t.Game,t.NativeId,t.Game+" · "+t.NativeId+" · "+t.Variant+" · "+t.Materials,t));
            foreach(var car in cars)scopes.Add((car.Game,car.InstalledId??car.Id,car.Game+" · "+car.Label,null));
            foreach(var t in option.Model?.Links??[])
                if(t.Enabled&&!Match(t.Game,t.NativeId))scopes.Add((t.Game,t.NativeId,t.Game+" · "+t.NativeId+" · "+t.Variant+" · "+t.Materials,t));
            if(option.Entry is {} entry&&gameOptions.Any(g=>g.Id==entry.Game))scopes.Add((entry.Game,entry.NativeId,entry.Simulator+" · "+entry.Label,null));
            foreach(var game in gameOptions)scopes.Add((game.Id,"",game.Name+" · saisie manuelle",null));
            scope.ItemsSource=scopes.Select(s=>s.Label).ToArray();scope.SelectedIndex=0;RefreshScope();
        }
        scope.SelectionChanged+=(_,_)=>RefreshScope();
        picker.SelectionChanged+=(_,_)=>RefreshModel();
        RefreshModel();
        var note=WorkshopSecondary("Aperçu expérimental · le gabarit reste la référence 2D.");
        var save=WorkshopButton("Associer",()=>{if(string.IsNullOrWhiteSpace(native.Text))note.Text="Indiquez le véhicule.";else dialog.Close(true);},true);
        dialog.Content=new StackPanel{Spacing=8,Margin=new Thickness(18),Children={WorkshopHeading(Path.GetFileName(file.Path),17),
            WorkshopSecondary("Modèle 3D"),picker,WorkshopSecondary("Simulateur et véhicule"),scope,native,variant,material,note,
            LiveryRow(save,WorkshopButton("Annuler",()=>dialog.Close(false)))}};
        if(!await dialog.ShowDialog<bool>(this))return;
        var chosen=options[picker.SelectedIndex];
        var selected=scopes[scope.SelectedIndex];
        var id=native.Text!.Trim();
        var version=variant.Text?.Trim()??"";
        var surface=material.SelectedItem as string;
        var owner=chosen.Model??await RunLiveryIo(()=>PersonalModel.Reference(chosen.Entry!));
        surface??=owner.Atlas?.Slots.FirstOrDefault(s=>s.Uv&&!s.Technical&&!s.Protected)?.Name??"";
        var prior=owner.Links.SingleOrDefault(t=>t.Game==selected.Game&&t.NativeId==id&&t.ModelKey==owner.Key&&t.Variant==version&&t.Materials==surface);
        if(prior!=null&&prior.Template.Length>0&&prior.Template!=file.Path&&
            !await ConfirmAsync("Remplacer le gabarit ?",prior.Template,"Remplacer"))return;
        var next=await RunLiveryIo(()=>{
            var target=prior??new ModelTarget(selected.Game,id,owner.Key,"",surface,"","PNG","",selected.Game,Variant:version);
            if(target.Binding==null){
                var choice=VehicleChoice.Options(selected.Game).FirstOrDefault(c=>c.Id==id);
                if(choice!=null){
                    var defaults=choice.Apply(target);
                    target=target with{Binding=defaults.Binding,Format=defaults.Format};
                }
            }
            if(prior?.Template==file.Path&&prior.Enabled)return prior;
            return PersonalModel.Complete(target with{Template=file.Path,Enabled=true,UvProof=null,UvMatch=null},owner.Atlas?.Slots.FirstOrDefault(s=>s.Name==surface));
        });
        SaveUvLink(owner,prior,next);
    }

    private void UvCommands(Control card,StackPanel create,UvFile file,WorkshopVehicle[] cars,PersonalModel[] models,UvAssociation[] links)
    {
        var menu=card.ContextMenu!;
        async Task<UvAssociation?> Pick(){
            if(links.Length<=1)return links.FirstOrDefault();
            var dialog=new Window{Title="Choisir une association",Width=650,Height=360};
            var panel=new StackPanel{Spacing=6,Margin=new Thickness(14)};
            foreach(var link in links)panel.Children.Add(WorkshopButton(link.Caption,()=>dialog.Close(link)));
            dialog.Content=new ScrollViewer{Content=panel};
            return await dialog.ShowDialog<UvAssociation?>(this);
        }
        void Command(string name,Func<Task> run,bool enabled=true){
            var item=new MenuItem{Header=name,IsEnabled=enabled};
            item.Click+=async (_,_)=>{
                try{await run();if(IsUvLibrary)await LoadUvLibrary([]);}
                catch(Exception e){await ShowMessage(name,e.Message);}
            };
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        Command("Associer un modèle 3D existant",()=>AssociateUv(file,cars,models,false));
        Command("Importer et associer un modèle 3D",()=>AssociateUv(file,cars,models,true));
        Command("Vérifier la compatibilité UV",async ()=>{
            if(await Pick() is not {} link)return;
            await StudioRegistry.EnsureIndex();
            var next=await RunLiveryIo(()=>CheckUvLink(link.Target));
            SaveUvLink(link.Owner,link.Target,next);
            await ShowMessage("Compatibilité UV",UvState(next));
        },links.Length>0);
        Command("Modifier l’association 3D",async ()=>{
            if(await Pick() is {} link)await EditVehicle(link.Owner,false,link.Target.Game);
        },links.Length>0);
        Command("Dissocier le modèle 3D",async ()=>{
            if(await Pick() is {} link&&await ConfirmAsync("Dissocier le modèle 3D ?",link.Caption+" — Fichiers et projets conservés.","Dissocier"))
                SaveUvLink(link.Owner,link.Target,link.Target with{Template="",UvProof=null,UvMatch=null,Evidence=null,Fingerprint=null});
        },links.Length>0);
        if(links.Length==0)return;
        create.Children.Add(WorkshopButton("Créer dans le Studio 3D",async ()=>{
            if(await Pick() is {} link)NewWorkshopTab(skipHome:true).OpenVehicleEntry(link.Owner,link.Owner.Entry,link.Target.Game,link.Target);
        }));
    }
}
