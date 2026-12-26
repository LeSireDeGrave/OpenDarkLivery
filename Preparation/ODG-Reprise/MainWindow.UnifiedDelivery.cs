// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private bool _deliveryBusy;
    private Document? _deliveryOwner, _deliveryCopy;
    private Document? DeliveryDocument => _deliveryOwner == null ? _viewModel?.Document as Document :
        _viewModel?.Document == _deliveryOwner ? _deliveryCopy ?? _deliveryOwner : null;
    private string DeliveryMaterial
    {
        get
        {
#if ODL_STUDIO_PRODUCT
            if (_studio007 is {} studio && studio.Doc == _deliveryOwner) return studio.Car.Material;
#endif
            return "";
        }
    }

    private DeliveryBinding[] SavedDestinations(Document doc) =>
        LiveryGuideJournal.Destinations(doc.OdlId,doc.Livery!,DeliveryMaterial);

    private void ShowDestinationGames(WorkshopDraft draft)
    {
        var window=draft.Destination!;
        var cards=new Avalonia.Controls.Primitives.UniformGrid { Columns=3, Rows=2 };
        foreach(var game in LiveryGames.Profiles)
        {
            var card=WorkshopGameCard(game,draft.Game?.Id==game.Id,()=>
            {
                if (draft.Game?.Id!=game.Id)
                {
                    draft.Vehicle=null;
                    draft.Category=draft.Family=null;
                    draft.VehicleSearch=draft.ManufacturerSearch="";
                    draft.SearchAllCategories=false;
                }
                draft.Game=game;
                draft.Step=1;
                RenderWorkshopCreation();
            },_=>{},delivery:true);
            card.Name="WorkshopGame_"+game.Id;
            cards.Children.Add(card);
        }
        var cancel=WorkshopButton("Annuler",()=>window.Close(false));
        cancel.IsCancel=true;
        cancel.HorizontalAlignment=Avalonia.Layout.HorizontalAlignment.Right;
        cancel.Margin=new(5,0);
        var title=WorkshopHeading("Choisissez le simulateur de destination",21);
        title.Margin=new(5,0);
        window.Content=new ScrollViewer { Content=new StackPanel { Margin=new(17,18),Spacing=13,
            Children={title,cards,cancel} } };
        if (window.IsVisible) Views.WindowUx.FitToWorkArea(window,this,preferred:new Avalonia.Size(758,438));
    }

    private static WorkshopVehicle? NativeVehicle(LiveryProject p) =>
        LiveryGames.Profiles.Any(x=>x.Id==p.Game) ? WorkshopCatalog.Resolve(p.Game,p.VehicleClass,p.Vehicle) : null;

    private async Task<WorkshopDraft?> PickDelivery(WorkshopVehicle? car,bool back)
    {
        var old = _workshopDraft;
        var picker = new Window { Title="Installer ma livrée",Width=back?1080:758,Height=back?750:438,
            WindowStartupLocation=WindowStartupLocation.CenterOwner };
        picker.KeyDown += (_,e)=> { if(e.Key==Key.Escape && !e.Handled) picker.Close(false); };
        var draft = new WorkshopDraft(true) { Destination=picker, Game=car==null?null:LiveryGames.Get(car.Game),
            Vehicle=car, Family=car?.Reference?.Class.Family, Category=car?.Reference?.Class.Id??car?.Category,
            Step=back && car!=null?2:0 };
        try
        {
            _workshopDraft=draft;
            RenderWorkshopCreation();
            Views.WindowUx.Prepare(picker,false);
            return await picker.ShowDialog<bool>(this) && draft.Vehicle!=null ? draft : null;
        }
        finally { _workshopDraft=old; }
    }

    private async void StartDelivery(LiveryDeliveryIntent intent,bool change,WorkshopVehicle? explicitVehicle=null)
    {
        if (_deliveryBusy || _odlIoBusy || _viewModel?.Document is not Document {Livery:{} source} doc) return;
        _deliveryBusy=true;
        _deliveryOwner=doc;
        try
        {
            EndInlineTextEditing();
            EndImagePreview(true);
#if ODL_STUDIO_PRODUCT
            if (explicitVehicle==null && source.Game=="studio3d" && intent==LiveryDeliveryIntent.Export && _studio007 is {} pane)
            {
                if (pane.Car.Personal!=null) ExportVehicle(pane);
                else pane.ExportFromFooter();
                return;
            }
#endif
            if (!change && LiveryGames.CanOpenDelivery(source))
            {
                await OpenLiveryDeliveryCore(intent);
                return;
            }
            var saved=SavedDestinations(doc);
            var prior=saved.FirstOrDefault();
            var vehicle=explicitVehicle??(prior!=null ? WorkshopCatalog.Resolve(prior.Game,prior.Category,prior.Vehicle) : NativeVehicle(source));
#if ODL_STUDIO_PRODUCT
            if(explicitVehicle==null&&source.Game=="studio3d"&&_studio007 is {} editorPane){
                if(source.Model?.Islands?.Destination is {} context&&LiveryGames.Profiles.Any(x=>x.Id==context.Game))
                    vehicle=WorkshopCatalog.Resolve(context.Game,context.Category,context.Vehicle);
                else if(editorPane.Association is {} associated)
                    vehicle=PersonalModel.VehicleFor(associated);
            }
#endif
#if ODL_STUDIO_PRODUCT
            if(source.Game=="studio3d"&&vehicle!=null)await StudioRegistry.EnsureIndex();
            if (source.Game=="studio3d" && vehicle==null && _studio007 is {} active)
            {
                await StudioRegistry.EnsureIndex();
                var entry=StudioRegistry.Find(active.Car.Key);
                var own=active.Car.Personal;
                var links=own==null ? Array.Empty<ModelTarget>() : own.Parent.ResolveLinks()
                    .Where(x=>x.Enabled && x.Materials==active.Car.Material && x.NativeId.Length>0).ToArray();
                if (links.Length==1) vehicle=PersonalModel.VehicleFor(links[0]);
                if (entry is {Standalone:false} && LiveryGames.Profiles.Any(x=>x.Id==entry.Game))
                    vehicle=VehicleCatalog.For(entry.Game).Classes.SelectMany(c=>c.Cars
                        .Where(x=>(x.NativeId??x.Id)==entry.NativeId)
                        .Select(x=>WorkshopCatalog.Describe(new(VehicleCatalog.For(entry.Game),c,x))))
                        .FirstOrDefault();
            }
#endif
            bool back=false;
            bool select=change || vehicle==null;
            string? picked=null;
            WorkshopInputs? inputs=null;
            bool attempted=false;
            while (DeliveryDocument==doc && doc.Livery==source)
            {
                if (select)
                {
                    if (await PickDelivery(vehicle,back) is not {} draft) return;
                    vehicle=draft.Vehicle!;
                    select=false;
                    inputs=null;
                    picked=null;
                    attempted=false;
                }
                if (vehicle==null || DeliveryDocument!=doc || doc.Livery!=source) return;
                if (vehicle.Key==NativeVehicle(source)?.Key)
                {
                    await OpenLiveryDeliveryCore(intent);
                    return;
                }
                var binding=saved.FirstOrDefault(x=>x.Game==vehicle.Game && x.Category==vehicle.Category && x.Vehicle==vehicle.Id);
                try
                {
                    CreationHint("Préparation de la carrosserie et vérification des UV…");
                    inputs??=await RunLiveryIo(()=>ResolveDeliveryInputs(vehicle,source,binding,picked));
                    var prepared=await PrepareDestination(doc,source,vehicle,inputs,
                        binding?.Resources.Guide.Path==inputs.Guide && picked==null ? binding : null);
                    if (DeliveryDocument!=doc || doc.Livery!=source) return;
                    _deliveryCopy=prepared.Copy;
                    try { LiveryGuideJournal.SaveDestination(doc.OdlId,source,prepared.Binding); }
                    catch (IOException error) { CreationHint(error.Message); }
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException)
                {
                    CreationHint("");
                    bool canLink=false;
#if ODL_STUDIO_PRODUCT
                    canLink=_studio007?.Car.Personal!=null;
#endif
                    var fix=await DeliveryBlock(vehicle,inputs,ex.Message,canLink,attempted);
                    if (fix==DeliveryFix.Back) { select=true;back=true;continue; }
                    if (fix==DeliveryFix.Template)
                    {
                        picked=await PickWorkshopFile("Gabarit de "+vehicle.Label,WorkshopTemplateFiles);
                        if (picked==null) return;
                        inputs=null;
                        attempted=true;
                        continue;
                    }
#if ODL_STUDIO_PRODUCT
                    if (fix==DeliveryFix.Material && _studio007?.Car.Personal is {} model)
                    {
                        await EditVehicle(model.Parent,false,vehicle.Game,vehicle);
                        inputs=null;
                        attempted=true;
                        continue;
                    }
                    if (fix==DeliveryFix.Export && _studio007 is {} editor)
                    {
                        if (editor.Car.Personal!=null) ExportVehicle(editor);
                        else editor.ExportFromFooter();
                        return;
                    }
#endif
                    if (fix==DeliveryFix.Export) await SaveLiveryTexture(doc,source,LiveryGames.Get(source),null);
                    return;
                }
                CreationHint("Ressources chargées. Le profil du jeu vérifie les conditions d’installation.");
                await OpenLiveryDeliveryCore(intent);
                return;
            }
        }
        catch (Exception ex) { await ShowMessage("Livraison",ex.Message); }
        finally { _deliveryCopy=null; _deliveryOwner=null; _deliveryBusy=false; }
    }

    private WorkshopInputs ResolveDeliveryInputs(WorkshopVehicle car, LiveryProject source, DeliveryBinding? saved, string? picked)
    {
        WorkshopResources? registered=_workshopCatalog.ResolveGuide(car,
            car.Game=="ac"?AcGarage.Current.Root:WorkshopCatalog.InstalledRoot(LiveryGames.Get(car.Game)));
        if (picked==null)
        {
            foreach (var r in new[]{saved?.Resources,registered}.OfType<WorkshopResources>().Distinct())
            {
                try
                {
                    if(car.Game=="ams2"&&Ams2Vehicle.Find(car.Id) is {} expectedBody&&(r.Width,r.Height)!=expectedBody.AtlasSize)continue;
                    if (r.Prepared) return RestoreInputs(r);
                    // The atlas can be identified even when its technical maps are not qualified.
                    if (car.Game=="lmu" && (r.Width!=source.Width || r.Height!=source.Height) &&
                        r.Template is {} psd && WorkshopCatalog.IsInstalledLmuTemplate(car,psd.Path))
                        return RestoreInputs(r);
                }
                catch (IOException) { }
                catch (InvalidDataException) { }
            }
        }
        var game=LiveryGames.Get(car.Game);
        var root=car.Game=="ac"?AcGarage.Current.Root:WorkshopCatalog.InstalledRoot(game);
        string? linked=null;
#if ODL_STUDIO_PRODUCT
        if(_studio007?.Car.Personal is {} scoped&&source.Game=="studio3d"){
            var offered=scoped.Parent.ResolveLinks(car.Game).Where(t=>t.Enabled&&t.Game==car.Game&&
                (t.NativeId==car.Id||t.NativeId==car.InstalledId)&&t.Variant==(source.Model?.Islands?.Destination?.Variant??scoped.ActiveVariant??"")&&File.Exists(t.Template)).Select(t=>t.Template).Distinct().ToArray();
            if(offered.Length==1)linked=offered[0];
        }
#endif
        var candidates=picked!=null ? new[]{picked} :
            new[]{linked,registered?.Template?.Path,registered?.Guide.Path}.OfType<string>()
            .Concat(WorkshopCatalog.Discover(car,root,_workshopCatalog.SearchDirectory))
            .Distinct(StringComparer.OrdinalIgnoreCase).Where(File.Exists).ToArray();
        string? reason=null;
        foreach(var path in candidates)
        {
            try
            {
                if (_workshopCatalog.AssociationConflict(car,path) is {} conflict) { reason=conflict;continue; }
                bool psd=Path.GetExtension(path).Equals(".psd",StringComparison.OrdinalIgnoreCase);
                var body=car.Game=="ams2"?Ams2Vehicle.Find(car.Id):null;
                bool exact=car.Game switch
                {
                    "lmu"=>psd && WorkshopCatalog.IsInstalledLmuTemplate(car,path),
                    "ams2"=>psd && body?.OfficialPsdHash is {} digest && WorkshopAsset.Read(path,"Reiza").Sha256==digest,
                    "acevo"=>psd && AceEvoGarage.MatchesTemplate(car.Id,path),
                    _=>LiveryInstallationPreflight.IsVerifiedReference(car,source,path,registered)
                };
                if (!exact) continue;
                if (psd)
                {
                    if (car.Game=="acevo") AceEvoGarage.ValidateTemplate(car.Id,path);
                    var prepared=NativeWorkshopPsd.Prepare(car,path,body?.OfficialGuideScene);
                    return new() {Guide=prepared.Guide,Template=path,Source=game.Name,
                        Prepared=prepared.TemplatePrepared || car.Game is "acevo" or "ac" || car.Game=="ams2"&&body?.OfficialPsdHash!=null&&body.OfficialGuideScene==null ||
                            car.IsPorscheRsr && prepared.Levels!=null,
                        PsdLevels=prepared.Levels,Regions=prepared.Regions,Protection=prepared.Protection};
                }
                if (Path.GetExtension(path).Equals(".png",StringComparison.OrdinalIgnoreCase))
                    return new(){Guide=path,Source=game.Name,Prepared=true};
            }
            catch(Exception ex) when(ex is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException)
            { reason=ex.Message; }
        }
        throw new InvalidDataException(reason ?? $"Le guide de carrosserie de {car.Label} est nécessaire pour placer la peinture sur les bonnes surfaces. Sélectionnez son gabarit d’origine.");
    }

    private enum DeliveryFix { Cancel, Back, Template, Material, Export }
    private async Task<DeliveryFix> DeliveryBlock(WorkshopVehicle car, WorkshopInputs? inputs, string diagnostic,
        bool materialPossible,bool alreadyTried)
    {
        var game=LiveryGames.Get(car.Game);
        var page=new Ams2Page(this,car.Label,game.Name,"Destination");
        page.Step(0);
        var file=inputs?.Template??inputs?.Guide;
        var known=file!=null;
        var atlas=diagnostic.Contains("UV",StringComparison.OrdinalIgnoreCase) || diagnostic.Contains("matériau",StringComparison.OrdinalIgnoreCase);
        var action=!known ? DeliveryFix.Template : atlas && materialPossible && !alreadyTried ? DeliveryFix.Material :
            !atlas && !alreadyTried ? DeliveryFix.Template : DeliveryFix.Export;
        var text=action switch
        {
            DeliveryFix.Material=>"Associez la texture de carrosserie au véhicule pour comparer les UV. Votre création reste ouverte.",
            DeliveryFix.Export when atlas=>"ODL ne peut pas placer cette peinture sur la carrosserie du jeu de façon fiable. Vous pouvez conserver la texture à sa taille d’origine.",
            DeliveryFix.Export=>"Les ressources disponibles ne permettent pas cette installation. Vous pouvez exporter la texture d’origine.",
            _=>diagnostic
        };
        if (known)
            page.Content.Children.Add(Ams2Page.Line("car",LiveryLabel("Gabarit détecté · "+Path.GetFileName(file))));
        page.Content.Children.Add(WorkshopHeading(known && atlas?"Peinture et carrosserie à faire correspondre":"Préparer la carrosserie",18));
        page.Content.Children.Add(LiveryLabel(text));
        if (atlas && action==DeliveryFix.Export) page.Content.Children.Add(LiveryLabel(diagnostic));
        page.Details(LiveryLabel($"{game.Name} · {car.Id}\n{file}\n{DeliveryMaterial}\n{diagnostic}\nInstallation non autorisée · rendu en jeu non vérifié"));
        var result=DeliveryFix.Cancel;
        void End(DeliveryFix value){result=value;page.Dialog.Close(false);}
        page.Back.Click+=(_,_)=>End(DeliveryFix.Back);
        page.Next.Content=action switch
        {
            DeliveryFix.Material=>"Associer la carrosserie…",
            DeliveryFix.Template=>"Choisir le gabarit…",
            _=>"Exporter la texture…"
        };
        page.Next.Click+=(_,_)=>End(action);
        if(materialPossible&&action!=DeliveryFix.Material)page.Content.Children.Add(WorkshopButton("Configurer la carrosserie",()=>End(DeliveryFix.Material)));
        if(materialPossible&&action!=DeliveryFix.Export)page.Content.Children.Add(WorkshopButton("Export générique",()=>End(DeliveryFix.Export)));
        page.Manual=()=>End(DeliveryFix.Template);
        if (action==DeliveryFix.Export && atlas)
        {
            // A manual file selection cannot fix incompatible UVs.
            page.Actions.Children[1].IsVisible=false;
        }
        await page.Dialog.ShowDialog<bool>(this);
        return result;
    }

    private static WorkshopInputs RestoreInputs(WorkshopResources? r)
    {
        if (r==null || !r.Guide.Matches() || r.Template?.Matches()==false ||
            r.Regions?.Matches()==false || r.Protection?.Matches()==false)
            throw new InvalidDataException("Gabarit ou carte technique absent ou modifié. Réassociez les fichiers.");
        LiveryTextures.ReadWorkshopGuide(r.Guide.Path, false);
        return new() {Guide=r.Guide.Path, Template=r.Template?.Path, Regions=r.Regions?.Path,
            CheckedGuide=r.Guide, PsdParts=r.PsdParts,
            Protection=r.Protection?.Path, Source=r.Guide.Source, Prepared=r.Prepared, PsdLevels=r.PsdLevels};
    }

    private static void CheckDeliveryAtlas(LiveryProject source, WorkshopResources entry, bool matched)
    {
        if (!matched && (source.Width!=entry.Width || source.Height!=entry.Height || entry.GuideContentKey!=source.GuideHash))
            throw new InvalidDataException($"Atlas UV incompatible ou non vérifié. Création {source.Width} × {source.Height}, destination {entry.Width} × {entry.Height}. Une dimension identique ne prouve pas la correspondance des UV.");
    }

#if ODL_STUDIO_PRODUCT
    // A material may be open in a sibling editor or stored in the project's atlas set.
    // Always use the current editor first, without changing its selection or saving it.
    private (Document Doc, StudioProfile Profile) DeliverySurface(StudioPane pane, WorkshopVehicle vehicle)
    {
        if (pane.Car.Personal is not {} own) return (pane.Doc,pane.Car);
        var parent=PersonalModel.Read(own.Owner??own.Key);
        var context=pane.Settings.Destination;
        var variant=context?.Game==vehicle.Game?context.Variant:own.ActiveVariant;
        var links=parent.ResolveLinks(vehicle.Game).Where(x=>x.Enabled && x.ModelKey==parent.Key && x.Game==vehicle.Game && (variant==null||x.Variant==variant) &&
            (x.NativeId==vehicle.Id || x.NativeId==vehicle.InstalledId)).ToArray();
        var materials=links.Select(x=>x.Materials).Where(x=>x.Length>0).Distinct().ToArray();
        if(materials.Contains(pane.Car.Material))materials=[pane.Car.Material];
        var siblings=_workshops.Pages.Select(w=>w._studio007).OfType<StudioPane>()
            .Where(s=>s.Car.Sha==pane.Car.Sha && s.Settings.Session==pane.Settings.Session && s!=pane).ToArray();
        var others=pane.Settings.Materials?.Keys.Any(i=>i!=own.Atlas?.Index)==true || siblings.Length!=0;
        if (materials.Length>1 || others && (materials.Length!=1 || string.IsNullOrWhiteSpace(materials[0])))
            throw new InvalidDataException("Carrosserie non résolue. Associez la texture BODY dans la fiche du véhicule. Si plusieurs surfaces sont requises, utilisez l’export multimatériau.");
        if (materials.Length==0 || materials[0]==pane.Car.Material) return (pane.Doc,pane.Car);
        var slot=own.Atlas?.Slots.SingleOrDefault(x=>x.Name==materials[0] && x.Uv);
        if (slot!=null)
        {
            var live=siblings.SingleOrDefault(s=>s.Car.Material==slot.Name && s.Car.Personal?.Atlas?.Index==slot.Index);
            if (live!=null) return (live.Doc,live.Car);
            if (pane.Settings.Materials?.TryGetValue(slot.Index,out var bytes)==true)
            {
                using var buffer=new MemoryStream(bytes,false);
                var stored=OdlArchive.Read(buffer).Document;
                if (stored.Livery is {} project && PersonalModel.IsPersonal(project.Vehicle))
                {
                    var profile=new StudioProfile(project.Vehicle);
                    profile.Validate(stored);
                    if (profile.Sha==pane.Car.Sha && profile.Material==slot.Name && profile.Personal?.Atlas?.Index==slot.Index)
                        return (stored,profile);
                }
            }
        }
        throw new InvalidDataException("Ouvrez le matériau de carrosserie associé au profil avant de reprendre l’installation.");
    }
#endif

    private async Task<(Document Copy,DeliveryBinding Binding)> PrepareDestination(Document doc,LiveryProject source,
        WorkshopVehicle car,WorkshopInputs options,DeliveryBinding? saved)
    {
        var template=options.Template??options.Guide!;
        var resources=await RunLiveryIo(() =>
        {
            if (_workshopCatalog.AssociationConflict(car,template) is {} conflict) throw new InvalidDataException(conflict);
            return ReadWorkshopResources(car,options,false);
        });
        var (guide,_,regions,guard,_,entry)=resources;
        bool matched=false;
        var surface=doc;
        var atlasProject=source;
        var bodyMaterial=DeliveryMaterial;
#if ODL_STUDIO_PRODUCT
        StudioProfile? renderer=null,transferProfile=null;
        if (source.Game=="studio3d" && _studio007 is {} active && active.Doc==doc)
        {
            (surface,renderer)=DeliverySurface(active,car);
            atlasProject=surface.Livery!;
            bodyMaterial=renderer.Material;
            if (saved?.BodyMaterial is {} priorMaterial && priorMaterial!=bodyMaterial)
                throw new InvalidDataException("Le matériau de carrosserie a changé. Vérifiez la nouvelle association.");
        }
#endif
        if (LiveryTextures.TechnicalImage(surface,atlasProject.GuideLayer,atlasProject.GuideHash)==null || !IsLiveryPageAligned(surface,atlasProject))
            throw new InvalidDataException("Rétablissez le guide UV verrouillé et son cadre d’origine.");
#if ODL_STUDIO_PRODUCT
        if (source.Game=="studio3d")
        {
            var pane=_studio007 ?? throw new InvalidDataException("Rouvrez le modèle et son matériau dans le Studio.");
            if (pane.Doc!=doc || pane.Car.Sha!=source.Model?.Sha256) throw new InvalidDataException("Modèle actif différent.");
            var key=StudioKey(car);
            if (renderer==null || renderer.Sha!=atlasProject.Model?.Sha256) throw new InvalidDataException("Matériau indisponible.");
            if (renderer.Personal is {} own)
            {
                var atlas=own.Atlas;
                if (atlas is not { Ready:true } || atlas.Current.Missing!=0 ||
                    atlas.Current.Protected && !File.Exists(own.Data("editable")))
                    throw new InvalidDataException("Vérifiez le canal UV et le matériau modifiable dans la fiche du modèle.");
                var links=own.Parent.ResolveLinks(car.Game).Where(x=>x.Enabled && x.Game==car.Game &&
                    (x.NativeId==car.Id || x.NativeId==car.InstalledId)).ToArray();
                var variant=source.Model?.Islands?.Destination is {} destination&&destination.Game==car.Game?destination.Variant:own.ActiveVariant;
                var matching=links.Where(x=>x.Materials==renderer.Material&&(variant==null||x.Variant==variant)).ToArray();
                if(matching.Length>1)throw new InvalidDataException("Ouvrez la variante de livrée souhaitée dans la bibliothèque 3D.");
                var link=matching.SingleOrDefault();
                if(link==null&&links.Length==0&&source.Model?.Islands?.Destination is {} storedTarget&&storedTarget.Game==car.Game&&
                    storedTarget.Profile==car.Game&&storedTarget.Vehicle==car.Id&&storedTarget.Body==renderer.Material&&storedTarget.Channel==atlas.Current.Channel)
                    link=own.Recover(storedTarget);
                if (link==null && key!=null && StudioRegistry.Find(key) is {Standalone:false} exact &&
                    exact.Game==car.Game && (exact.NativeId==car.Id || exact.NativeId==car.InstalledId))
                {
                    var candidate=new VehicleChoice(car.Game,exact.NativeId,car.Label,car.Category,exact)
                        .Apply(new(car.Game,exact.NativeId,own.Owner??own.Key,"","","","","",car.Game));
                    link=candidate with{Materials=renderer.Material};
                }
                if (link!=null && (link.ModelKey!=(own.Owner??own.Key) || link.Textures.Length>0 &&
                    PersonalModel.Digest(StudioArtwork.View(link.Textures,link,false))!=PersonalModel.Digest(own.Data("original.png"))))
                    throw new InvalidDataException("La variante de texture ne correspond plus au modèle associé.");
                if(link==null||link.Profile!=car.Game)throw new InvalidDataException("Aucune association UV active pour "+renderer.Material+" et "+car.Label+". Configurez la carrosserie.");
                if(key!=null&&StudioRegistry.Find(key) is {Standalone:false} reference){
                    var nativeLink=new VehicleChoice(car.Game,reference.NativeId,car.Label,car.Category,reference).Apply(link) with{Materials=renderer.Material};
                    var verified=await RunLiveryIo(()=>VehicleChoice.Validate(nativeLink,own));
                    if(verified.Guide.ContentKey==guide.ContentKey){
                        transferProfile=verified;
                        matched=true;
                    }
                }
                if(!matched)matched=await RunLiveryIo(()=>VehicleChoice.MatchesWire(own,guide));
                if(!matched)throw new InvalidDataException($"{renderer.Material} · TEXCOORD_{atlas.Current.Channel} · {atlasProject.Width} × {atlasProject.Height}. Le tracé UV ne concorde pas avec le guide {car.Game} {guide.Width} × {guide.Height}. Aucun maillage de référence qualifié pour le transfert. La carrosserie reste éditable et l’export générique disponible.");
            }
            else if (key!=pane.Car.Key) throw new InvalidDataException("Ce véhicule ne correspond pas au maillage du catalogue.");
        }
#endif
        CheckDeliveryAtlas(atlasProject,entry,matched);
        if (!entry.Prepared && (_workshopCatalog.Find(car) is not { Prepared:true } registered ||
            registered.GuideContentKey!=entry.GuideContentKey))
            throw new InvalidDataException("Gabarit non identifié pour "+car.Label+". Importez sa référence officielle.");
        if (doc!=DeliveryDocument || doc.Livery!=source) throw new InvalidOperationException("Le projet a changé. Relancez la livraison.");
        var copy=new Document {Title=doc.Title,PageBounds=new ShapeBounds(0,0,guide.Width*25.4/ImagePixels.FallbackDpi,guide.Height*25.4/ImagePixels.FallbackDpi)};
        copy.SetOdlMetadata(doc.OdlId,DateTime.Now,DateTime.Now);
        var guideLayer=AddTechnicalImage(copy,guide,"Guide UV",false);
        var regionLayer=regions==null?null:AddTechnicalImage(copy,regions,"Régions de matériaux",false);
        var guardLayer=guard==null?null:AddTechnicalImage(copy,guard,"Éléments protégés",false);
        var name=car.Game is "lmu" or "ams2" or "ac" ? Path.GetFileName(template) : car.Template??Path.GetFileNameWithoutExtension(template);
        var evo=saved?.Evo;
        if (car.Game=="acevo" && AceEvoGarage.MatchesTemplate(car.Id,template) && AceEvoGarage.NativeId(car.Id) is {} native)
            evo=new(native,guide.ContentKey,options.EvoCar?.Id??evo?.CarGuid,options.EvoCar?.Profile??evo?.Profile);
        var target=new LiveryProject(car.Game,car.Id,car.Category,name,guide.Width,guide.Height,guideLayer.Id,regionLayer?.Id,
            guardLayer?.Id,entry.Prepared,[],null,[],guide.ContentKey,regions?.ContentKey,guard?.ContentKey,
            BaseColor:source.BaseColor,Levels:car.Game=="acevo"?null:entry.PsdLevels,AceEvo:evo,Identity:source.Identity,
            OfficialTemplateHash:car.Game=="ams2" && Ams2Vehicle.Find(car.Id)?.OfficialPsdHash==entry.Template?.Sha256 ? entry.Template?.Sha256 : null);
        copy.Livery=target;
        target.Validate();
        var profile=LiveryGames.Get(target);
        var size=profile.OutputSize(target);
        var files=profile.TextureNames(target);
        if (saved!=null && (saved.Width!=size.Width || saved.Height!=size.Height || !saved.Outputs.SequenceEqual(files)))
            throw new InvalidDataException("Le profil de sortie a changé. Vérifiez ses ressources.");
        byte[] rgba;
#if ODL_STUDIO_PRODUCT
        if (_studio007 is {} studio && studio.Doc==doc)
        {
            if (surface==doc) await SyncSources(studio);
            rgba=StudioPixels(surface,renderer!,true);
        }
        else
#endif
            rgba=CaptureLiveryPaint(doc,source,null,source.Width,source.Height,preserveAlpha:true);
        var pixels=ImagePixels.TakeRgba(atlasProject.Width,atlasProject.Height,rgba,96,96,ImageDpiOrigin.Fallback,ImageDpiOrigin.Fallback,ImageOrientation.Normal);
#if ODL_STUDIO_PRODUCT
        if(transferProfile!=null&&renderer?.Personal is {} modelSource){
            var mapped=await RunLiveryIo(()=>VehicleChoice.Compare(modelSource,transferProfile,LiveryTextures.EncodePng(atlasProject.Width,atlasProject.Height,rgba)));
            if(mapped!=null){pixels=mapped;CreationHint("Transfert UV par triangles homologues sur la copie de livraison.");}
        }
        if(matched&&(pixels.Width!=guide.Width||pixels.Height!=guide.Height)){
            pixels=LiveryTextures.Reduce(pixels,guide.Width,guide.Height);
            CreationHint($"Atlas UV vérifié · adaptation à {guide.Width} × {guide.Height} sur la copie de livraison.");
        }
#endif
        var layer=AddTechnicalImage(copy,pixels,"Décoration",true);
        ((ImageShape)layer.Shapes[0]).Resize(copy.PageBounds.Width,copy.PageBounds.Height);
        return (copy,new(car.Game,car.Category,car.Id,DeliveryMaterial,entry,size.Width,size.Height,files,evo,bodyMaterial));
    }
}
