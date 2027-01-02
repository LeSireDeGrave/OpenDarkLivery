// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    // A view over the existing stores. No vehicle files or additional index are created here.
    private sealed record ManagedModel(PersonalModel? Personal, StudioVehicle Entry, ModelTarget? Target = null);
    private sealed record ManagedVehicle(WorkshopVehicle Vehicle, WorkshopResources? Resources,
        ManagedModel[] Models, string Make, string Variant, string? Picture, bool Catalogued)
    {
        internal string[] Games => (Catalogued ? new[] { Vehicle.Game } : Array.Empty<string>())
            .Concat(Models.SelectMany(m => m.Personal?.Links.Where(l => l.Enabled).Select(l => l.Game)
                ?? Array.Empty<string>())).Distinct().ToArray();
        internal bool HasGuide => Resources != null && File.Exists(Resources.Guide.Path)
            || Models.Any(m => ModelGuide(m) != null);
        internal bool HasModel => Models.Any(ModelPresent) || Resources?.Model is { } model && File.Exists(model.Path);
        internal string Uv => HasGuide ? "Gabarit présent · contrôle à l’ouverture" : "Gabarit à associer";
        internal string Compatibility => Models.Any(m => m.Target?.UvProof != null)
            ? "Compatibilité UV : preuve à consulter" : "Compatibilité UV non vérifiée";
    }

    private string _vehicleSearch = "", _vehicleGame = "Tous les simulateurs", _vehicleMake = "Toutes les marques",
        _vehicleCategory = "Toutes les catégories", _vehicleResources = "Toutes les ressources";

    private async Task<ManagedVehicle[]> ReadManagedVehicles()
    {
        await Task.WhenAll(StudioRegistry.EnsureIndex(), AcGarage.PrepareAsync());
        return await Task.Run(() =>
        {
            var known = _workshopCatalog.KnownVehicles;
            var personal = PersonalModel.List().Where(m => m.Owner == null).ToArray();
            var registry = StudioRegistry.DistinctSources(StudioRegistry.Entries);
            var result = new List<ManagedVehicle>();
            var used = new HashSet<string>();
            var usedPersonal = new HashSet<string>();
            var cars = LiveryGames.Profiles.SelectMany(game =>
                VehicleCatalog.For(game.Id).Classes.SelectMany(group => group.Cars.Select(car =>
                    WorkshopCatalog.Resolve(game.Id, group.Id, car.Id))))
                .Concat(known.Keys.Select(key => key.Split('/', 3)).Where(p => p.Length == 3
                    && LiveryGames.Profiles.Any(g => g.Id == p[0])).Select(p => WorkshopCatalog.Resolve(p[0], p[1], p[2])))
                .DistinctBy(car => car.Key).ToArray();
            foreach (var car in cars)
            {
                bool Match(ModelTarget link) => link.Enabled && link.Game == car.Game
                    && (link.NativeId == car.Id || link.NativeId == car.InstalledId || link.NativeId == car.Reference?.Car.NativeId);
                var models = new List<ManagedModel>();
                foreach (var own in personal)
                foreach (var link in own.Links.Where(Match))
                {
                    models.Add(new(own, ManagedEntry(own), link));
                    usedPersonal.Add(own.Key);
                    if (own.RegistryKey != null) used.Add(own.RegistryKey);
                }
                if (StudioKey(car) is { } key && registry.FirstOrDefault(e => e.Key == key) is { } entry)
                {
                    used.Add(key);
                    var own = personal.FirstOrDefault(p => p.RegistryKey == key);
                    if (own != null) usedPersonal.Add(own.Key);
                    if (!models.Any(m => m.Entry.Key == key || m.Personal?.RegistryKey == key))
                        models.Add(new(own, entry));
                }
                var resources = WorkshopCatalog.Find(car, known);
                var first = models.FirstOrDefault();
                var picture = resources?.Thumbnail is { } thumb && File.Exists(thumb.Path) ? thumb.Path : ModelPicture(first);
                result.Add(new(car, resources, models.ToArray(), car.Reference?.Car.Manufacturer ?? first?.Entry.Manufacturer ?? "Non renseignée",
                    car.Reference?.Car.Generation ?? first?.Personal?.Card?.Variant ?? "", picture, true));
            }
            foreach (var entry in registry.Where(e => !used.Contains(e.Key)))
            {
                var own = personal.FirstOrDefault(p => p.RegistryKey == entry.Key);
                if (own != null) usedPersonal.Add(own.Key);
                AddLocal(new(own, entry));
            }
            foreach (var own in personal.Where(m => !usedPersonal.Contains(m.Key))) AddLocal(new(own, ManagedEntry(own)));
            return result.OrderBy(v => v.Make).ThenBy(v => v.Vehicle.Label).ThenBy(v => v.Vehicle.Game).ToArray();

            void AddLocal(ManagedModel model)
            {
                var vehicle = new WorkshopVehicle("studio3d", "Modèles locaux", model.Entry.Key, model.Personal?.Name ?? model.Entry.Label);
                result.Add(new(vehicle, WorkshopCatalog.Find(vehicle, known), [model], model.Personal?.Card?.Make ?? model.Entry.Manufacturer,
                    model.Personal?.Card?.Variant ?? "", ModelPicture(model), false));
            }
        });
    }

    private static string? ModelPicture(ManagedModel? model) => model == null ? null
        : model.Personal is { RegistryKey: null } own ? Path.Combine(PersonalModel.Folder(own.Key), "thumbnail.png")
        : StudioRegistry.Thumbnail(model.Personal?.RegistryKey ?? model.Entry.Key);

    private static StudioVehicle ManagedEntry(PersonalModel model)
    {
        try { return model.Entry; }
        catch (Exception error) when (error is IOException or InvalidOperationException or ArgumentException)
        { return new(model.Key, "personal", "Mes imports", model.Key, model.Name, model.Card?.Make ?? "Personnel", null, "Ressource à retrouver", null, true); }
    }

    private static bool ModelPresent(ManagedModel model)
    {
        try
        {
            return model.Personal != null ? File.Exists(model.Personal.Mesh)
                : File.Exists(Path.Combine(Studio007Start.Pack, model.Entry.Asset(StudioRegistry.ReadProfile(model.Entry).GetProperty("mesh").GetString()!)));
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or ArgumentException) { return false; }
    }

    private static string? ModelGuide(ManagedModel model)
    {
        var candidates = new[] { model.Target?.Template, model.Personal?.Template,
            model.Personal?.Data("uv.png"), StudioRegistry.ImagePath(model.Entry, "guide") };
        return candidates.FirstOrDefault(p => !string.IsNullOrEmpty(p) && File.Exists(p));
    }

    private static string ManagedOutput(ManagedVehicle item)
    {
        if (!item.Catalogued) return "Export / installation : association simulateur requise";
        var profile = item.Vehicle.Game == "ams2" ? new Automobilista2Profile(Ams2Vehicle.Find(item.Vehicle.Id)) : LiveryGames.Get(item.Vehicle.Game);
        var native = item.Vehicle.Game != "ams2" || item.Vehicle.HasAms2Export;
        return "Export : " + (profile.CanExport && native ? "profil disponible" : "profil à configurer")
            + " · Installation : " + (profile.CanInstall && native ? "à préparer dans l’assistant" : "à configurer");
    }

    private async void ShowVehicleManager(string? selected = null)
    {
        if (_workshopEditorOpened) { NewWorkshopTab().ShowVehicleManager(selected); return; }
        _workshopDraft = null;
        var page = WorkshopPage(12);
        var heading = WorkshopHeading("Véhicules", 34);
        var status = WorkshopSecondary("Lecture du parc automobile…");
        page.Children.Add(heading);
        page.Children.Add(status);
        var screen = WorkshopScreen("Véhicules", page);
        screen.Tag = "vehicle-manager";
        SetWorkshopScreen(screen);
        try
        {
            var inventory = await ReadManagedVehicles();
            if (WorkshopStartContent.Content != screen) return;
            if (selected != null && inventory.FirstOrDefault(v => v.Vehicle.Key == selected) is { } chosen)
            { ShowManagedVehicle(chosen); return; }
            var search = new TextBox { Name = "VehicleManagerSearch", PlaceholderText = "Rechercher une voiture, une variante…", Text = _vehicleSearch, MinWidth = 250 };
            LibraryFilterActions.AttachClear(search, "VehicleManagerClearSearch", "Effacer la recherche");
            ComboBox Filter(string name, string all, IEnumerable<string> values, string previous)
            {
                var items = new[] { all }.Concat(values.Where(v => !string.IsNullOrWhiteSpace(v)).Distinct().Order()).ToArray();
                var box = new ComboBox { Name = name, ItemsSource = items, SelectedItem = items.Contains(previous) ? previous : all, MinWidth = 180, MaxWidth = 260 };
                AutomationProperties.SetName(box, all);
                return box;
            }
            var game = Filter("VehicleManagerGame", "Tous les simulateurs", LiveryGames.Profiles.Select(g => g.Name).Append("Sans simulateur associé"), _vehicleGame);
            var make = Filter("VehicleManagerMake", "Toutes les marques", inventory.Select(v => v.Make), _vehicleMake);
            var category = Filter("VehicleManagerCategory", "Toutes les catégories", inventory.Select(v => v.Vehicle.DisplayCategory), _vehicleCategory);
            var resource = Filter("VehicleManagerResources", "Toutes les ressources", ["Gabarit présent", "Gabarit manquant", "Modèle 3D présent", "Modèle 3D manquant", "Association à configurer"], _vehicleResources);
            var reset = LibraryFilterActions.Reset("VehicleManagerReset");
            var filters = LiveryRow(search, game, make, category, resource, reset,
                WorkshopButton("Actualiser", () => ShowVehicleManager()));
            page.Children.Insert(1, filters);
            var deck = new VehicleRows { Name = "VehicleManagerGallery" };
            var lookup = inventory.ToDictionary(v => v.Vehicle.Key);
            deck.CreateCard = car =>
            {
                var item = lookup[car.Key];
                var detail = item.Make + " · " + car.DisplayCategory + (item.Variant.Length > 0 ? " · " + item.Variant : "")
                    + "\n" + item.Uv + "\n" + (item.HasModel ? "Modèle 3D présent" : "Modèle 3D à associer")
                    + "\n" + item.Compatibility + "\n" + ManagedOutput(item);
                var card = WorkshopChoice(car.Label, "vehicle", false, () => ShowManagedVehicle(item), detail,
                    studioThumbnail: item.Picture, largePreview: true, simulatorIds: item.Games);
                card.Name = "VehicleManagerCard";
                card.MinHeight = 350;
                return card;
            };
            page.Children.Add(deck);
            void Fit() => deck.Height = deck.MaxHeight = Math.Max(240, Bounds.Height - filters.Bounds.Height - heading.Bounds.Height - status.Bounds.Height - 175);
            screen.SizeChanged += (_, _) => Fit();
            filters.SizeChanged += (_, _) => Fit();
            void Apply()
            {
                _vehicleSearch = search.Text ?? ""; _vehicleGame = game.SelectedItem as string ?? "Tous les simulateurs";
                _vehicleMake = make.SelectedItem as string ?? "Toutes les marques"; _vehicleCategory = category.SelectedItem as string ?? "Toutes les catégories";
                _vehicleResources = resource.SelectedItem as string ?? "Toutes les ressources";
                reset.IsEnabled = _vehicleSearch.Length != 0 || game.SelectedIndex > 0 || make.SelectedIndex > 0
                    || category.SelectedIndex > 0 || resource.SelectedIndex > 0;
                var gameId = LiveryGames.Profiles.FirstOrDefault(g => g.Name == _vehicleGame)?.Id;
                var terms = _vehicleSearch.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                var shown = inventory.Where(v => terms.All(t => SearchContains(v.Vehicle.Label + " " + v.Make + " " + v.Variant + " " + v.Vehicle.Id, t))
                    && (gameId == null || v.Games.Contains(gameId))
                    && (_vehicleGame != "Sans simulateur associé" || v.Games.Length == 0)
                    && (make.SelectedIndex == 0 || v.Make == _vehicleMake)
                    && (category.SelectedIndex == 0 || v.Vehicle.DisplayCategory == _vehicleCategory)
                    && (_vehicleResources switch { "Gabarit présent" => v.HasGuide, "Gabarit manquant" => !v.HasGuide,
                        "Modèle 3D présent" => v.HasModel, "Modèle 3D manquant" => !v.HasModel,
                        "Association à configurer" => !v.HasGuide || !v.Catalogued, _ => true })).ToArray();
                deck.ShowCars(shown.Select(v => v.Vehicle).ToArray(), null);
                status.Text = $"{shown.Length} référence(s) sur {inventory.Length} · Références par simulateur et modèles locaux · Une ressource présente ne prouve pas sa compatibilité.";
                Fit();
            }
            reset.Click += (_, _) =>
            {
                search.Clear();
                game.SelectedIndex = make.SelectedIndex = category.SelectedIndex = resource.SelectedIndex = 0;
            };
            search.TextChanged += (_, _) => Apply();
            foreach (var box in new[] { game, make, category, resource }) box.SelectionChanged += (_, _) => Apply();
            Apply();
        }
        catch (Exception error) { if (WorkshopStartContent.Content == screen) status.Text = error.Message; }
    }

    private void ShowManagedVehicle(ManagedVehicle item)
    {
        _workshopDraft = null;
        var car = item.Vehicle;
        var page = WorkshopPage(12);
        var status = WorkshopSecondary("");
        var title = WorkshopHeading(car.Label, 30);
        var create2d = WorkshopButton("Créer une livrée 2D", () => CreateManaged2d(item), true);
        if (!item.Catalogued) ToolTip.SetTip(create2d, "Créer sur le guide du modèle. L’export en jeu exige une association de simulateur vérifiée.");
        var create3d = WorkshopButton("Créer une livrée 3D", async () => await Run(async () =>
        {
            if(await TryNativeVehicle(car,false))return;
            if (await PickManagedModel(PreferredModels(item,true), "Choisir le modèle 3D") is { } model)
                NewWorkshopTab(skipHome: true).OpenVehicleEntry(model.Personal, model.Entry, item.Catalogued ? car.Game : null, model.Target);
        }));
        create3d.IsEnabled = item.Models.Any(ModelPresent) || car.Game=="ac" &&
            WorkshopCatalog.InstalledRoot(LiveryGames.Get("ac")) is {} root && NativeAdapter.AcNative.Profiles(root).Any(p=>p.Id==car.Id);
        var photo = WorkshopButton("Showroom", async () => await Run(async () =>
        {
            if(await TryNativeVehicle(car,true))return;
            if (await PickManagedModel(PreferredModels(item,false), "Showroom") is { } model)
                OpenPhotoRoom(model.Entry);
        }));
        photo.IsEnabled = create3d.IsEnabled;
        page.Children.Add(LiveryRow(WorkshopButton("← Parc automobile", () => ShowVehicleManager()), create2d, create3d, photo));
        page.Children.Add(title);
        page.Children.Add(SimulatorIdentity(item.Games, false));



        if(item.Models.Any(m=>GeneratedPreview(m.Personal)))page.Children.Add(PreviewPurpose());
        page.Children.Add(status);
        var tabs = new TabControl { Name = "VehicleManagerDetails" };
        var facts = new StackPanel { Spacing = 10, Margin = new Thickness(12) };
        void Fact(string label, string? value) { if (!string.IsNullOrWhiteSpace(value)) facts.Children.Add(WorkshopSecondary(label + " · " + value)); }
        Fact("Marque", item.Make); Fact("Modèle", car.Reference?.Car.Model ?? car.Label);
        Fact("Catégorie", car.DisplayCategory); Fact("Variante / génération", item.Variant);
        Fact("Année", car.Reference?.Car.Year?.ToString() ?? item.Models.FirstOrDefault()?.Personal?.Card?.Year);
        Fact("Identifiant", car.InstalledId ?? car.Id); Fact("Conditions", car.Reference?.Car.Conditions);
        Fact("Description", item.Models.FirstOrDefault()?.Personal?.Card?.Description);
        Fact("Gabarit attendu", car.Template);
        if (item.Resources is { } dimensions) Fact("Dimensions du guide associé", $"{dimensions.Width} × {dimensions.Height} px");
        Fact("Export et installation", ManagedOutput(item));
        facts.Children.Add(WorkshopSecondary("Seules les caractéristiques disponibles dans les catalogues et fiches existants sont présentées. La compatibilité en jeu reste distincte de la présence des ressources."));
        var resources = new StackPanel { Spacing = 12, Margin = new Thickness(12) };
        var guideStatus = WorkshopSecondary(item.Uv);
        resources.Children.Add(WorkshopHeading("Gabarits UV", 21));
        resources.Children.Add(guideStatus);
        if (item.Resources is { } entry)
        {
            Asset("Source", entry.Template ?? entry.Guide);
            if (entry.Template != null) Asset("Guide extrait", entry.Guide);
            if (entry.Regions != null) Asset("Matériaux", entry.Regions);
            if (entry.Protection != null) Asset("Protections", entry.Protection);
        }
        foreach (var path in item.Models.Select(m => m.Target?.Template).OfType<string>().Where(p => p.Length > 0).Distinct())
            resources.Children.Add(WorkshopSecondary("Gabarit du modèle · " + path));
        var editUv = WorkshopButton(item.HasGuide ? "Configurer les gabarits associés…" : "Importer un gabarit manquant…",
            async () => await Run(async () => { await EditManagedResources(item); ShowVehicleManager(car.Key); }));
        resources.Children.Add(editUv);
        resources.Children.Add(WorkshopHeading("Modèles 3D", 21));
        if (!item.HasModel) resources.Children.Add(WorkshopSecondary("Aucun modèle associé à cette référence."));
        if (item.Resources?.Model is { } mesh) Asset("Modèle enregistré", mesh);
        foreach (var model in item.Models)
        {
            resources.Children.Add(WorkshopSecondary(model.Personal?.Name ?? model.Entry.Label));
            resources.Children.Add(WorkshopSecondary(model.Target == null ? "Modèle présent · UV du simulateur non vérifiées" : UvState(model.Target)));
            resources.Children.Add(WorkshopButton("Consulter ce modèle 3D", () =>
                NewWorkshopTab(skipHome: true).OpenVehicleEntry(model.Personal, model.Entry, item.Catalogued ? car.Game : null, model.Target)));
        }
        resources.Children.Add(WorkshopButton("Associer un modèle 3D existant…", async () => await Run(async () =>
        {
            await StudioRegistry.EnsureIndex();
            var models = PersonalModel.List().Where(m => m.Owner == null).ToArray();
            var options = models.Select(m => new ManagedModel(m, ManagedEntry(m))).Concat(StudioRegistry.DistinctSources(StudioRegistry.Entries)
                .Where(e => !models.Any(m => m.RegistryKey == e.Key)).Select(e => new ManagedModel(null, e))).ToArray();
            if (await PickManagedModel(options, "Associer un modèle existant") is not { } chosen) return;
            var owner = chosen.Personal ?? await RunLiveryIo(() => PersonalModel.Reference(chosen.Entry));
            await EditVehicle(owner, false, item.Catalogued ? car.Game : null, item.Catalogued ? car : null);
            ShowVehicleManager(car.Key);
        })));
        foreach (var model in item.Models.Where(m => m.Target != null))
            resources.Children.Add(WorkshopButton("Vérifier la compatibilité UV · " + (model.Personal?.Name ?? model.Entry.Label), async () => await Run(async () =>
            {
                var result = await RunLiveryIo(() => CheckUvLink(model.Target!));
                SaveUvLink(model.Personal!, model.Target, result);
                ShowVehicleManager(car.Key);
            })));
        var associations = new StackPanel { Spacing = 12, Margin = new Thickness(12) };
        associations.Children.Add(WorkshopSecondary("Les liens ci-dessous sont les associations enregistrées des modèles. Un modèle partagé ne certifie pas des atlas identiques entre simulateurs."));
        if (item.Catalogued) associations.Children.Add(WorkshopPanel(new StackPanel { Spacing = 8, Children =
        {
            SimulatorIdentity([car.Game], false), WorkshopHeading(car.Label, 19), WorkshopSecondary(car.DisplayCategory),
            WorkshopSecondary(item.Uv), WorkshopSecondary(ManagedOutput(item))
        } }, 14));
        foreach (var model in item.Models.DistinctBy(m => m.Personal?.Key ?? m.Entry.Key))
        {
            foreach (var link in model.Personal?.Links.Where(l => l.Enabled) ?? [])
            {
                var stack = new StackPanel { Spacing = 6 };
                stack.Children.Add(SimulatorIdentity([link.Game], false));
                stack.Children.Add(WorkshopHeading(link.NativeId + (link.Variant.Length > 0 ? " · " + link.Variant : ""), 18));
                stack.Children.Add(WorkshopSecondary(link.Materials + " · " + UvState(link)));
                // Signature verification is performed only for the displayed vehicle, never for the whole park.
                stack.Children.Add(WorkshopSecondary(link.Status()));
                stack.Children.Add(WorkshopButton("Configurer cette association…", async () => await Run(async () =>
                { await EditVehicle(PersonalModel.Read(model.Personal!.Key), false, link.Game); ShowVehicleManager(car.Key); })));
                associations.Children.Add(WorkshopPanel(stack, 14));
            }
            if (model.Personal == null || !model.Personal.Links.Any(l => l.Enabled))
                associations.Children.Add(WorkshopButton("Configurer les simulateurs · " + model.Entry.Label, async () => await Run(async () =>
                {
                    var owner = model.Personal ?? await RunLiveryIo(() => PersonalModel.Reference(model.Entry));
                    await EditVehicle(owner, false, item.Catalogued ? car.Game : null, item.Catalogued ? car : null);
                    ShowVehicleManager(car.Key);
                })));
        }
        tabs.Items.Add(new TabItem { Header = "Caractéristiques", Content = new ScrollViewer { Content = facts } });
        tabs.Items.Add(new TabItem { Header = "Ressources", Content = new ScrollViewer { Content = resources } });
        tabs.Items.Add(new TabItem { Header = "Associations", Content = new ScrollViewer { Content = associations } });
        page.Children.Add(tabs);
        var screen = WorkshopScreen("Véhicules", page);
        screen.Tag = "vehicle-details";
        void Fit() => tabs.Height = Math.Max(260, Bounds.Height - title.Bounds.Height - 255);
        screen.SizeChanged += (_, _) => Fit();
        SetWorkshopScreen(screen);
        Fit();
        if (item.Resources is { } checkedEntry) _ = ValidateGuide(checkedEntry);

        async Task Run(Func<Task> action)
        {
            page.IsEnabled = false;
            try { await action(); }
            catch (Exception error) { status.Text = error.Message; }
            finally { page.IsEnabled = true; }
        }
        void Asset(string label, WorkshopAsset asset)
        {
            resources.Children.Add(WorkshopSecondary(label + " · " + asset.Path));
            var open = WorkshopButton("Ouvrir le dossier · " + label, () => OpenLiveryFolder(Path.GetDirectoryName(asset.Path)!));
            open.IsEnabled = Directory.Exists(Path.GetDirectoryName(asset.Path));
            resources.Children.Add(open);
        }
        async Task ValidateGuide(WorkshopResources checkedEntry)
        {
            try
            {
                var valid = await RunLiveryIo(() => checkedEntry.Guide.Matches()
                    && LiveryTextures.ReadWorkshopGuide(checkedEntry.Guide.Path, car).ContentKey == checkedEntry.GuideContentKey);
                if (WorkshopStartContent.Content == screen) guideStatus.Text = valid
                    ? "Guide UV validé · contenu et dimensions contrôlés. La compatibilité 3D et en jeu reste indépendante."
                    : "Guide modifié ou absent · association à corriger.";
            }
            catch (Exception error) { if (WorkshopStartContent.Content == screen) guideStatus.Text = error.Message; }
        }
    }

    private void CreateManaged2d(ManagedVehicle item)
    {
        var car = item.Vehicle;
        var target = NewWorkshopTab(skipHome: true);
        target._workshopDraft = new(false) { Game = LiveryGames.Get(car.Game), Category = car.Category, Vehicle = car, Step = 3,
            PendingTemplate = item.Resources == null ? item.Models.Select(m => item.Catalogued ? m.Target?.Template : ModelGuide(m))
                .FirstOrDefault(p => !string.IsNullOrEmpty(p) && File.Exists(p)) : null };
        target.RenderWorkshopCreation();
    }

    private async Task<ManagedModel?> PickManagedModel(ManagedModel[] options, string title)
    {
        if (options.Length == 0) throw new InvalidDataException("Aucun modèle disponible dans la bibliothèque.");
        if (options.Length == 1) return options[0];
        var dialog = new Window { Title = title, Width = 700, Height = 530, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var search = new TextBox { PlaceholderText = "Rechercher un modèle", Margin = new Thickness(0, 0, 0, 10) };
        LibraryFilterActions.AttachClear(search,"ModelAssociationClear","Effacer la recherche de modèle");
        var list = new ListBox();
        ManagedModel[] shown = [];
        void Filter()
        {
            shown = options.Where(m => SearchContains(m.Personal?.Name ?? m.Entry.Label, search.Text ?? "")).OrderBy(m => m.Entry.Label).ToArray();
            list.ItemsSource = shown.Select(m => (m.Personal?.Name ?? m.Entry.Label) + " · " + m.Entry.Simulator + (m.Target == null ? "" : " · " + m.Target.Materials)).ToArray();
            list.SelectedIndex = shown.Length > 0 ? 0 : -1;
        }
        search.TextChanged += (_, _) => Filter();
        var buttons = LiveryRow(WorkshopButton("Sélectionner", () => { if (list.SelectedIndex >= 0) dialog.Close(shown[list.SelectedIndex]); }, true), WorkshopButton("Annuler", () => dialog.Close()));
        var body = new DockPanel { Margin = new Thickness(16), LastChildFill = true };
        DockPanel.SetDock(search, Dock.Top); DockPanel.SetDock(buttons, Dock.Bottom);
        body.Children.Add(search); body.Children.Add(buttons); body.Children.Add(list);
        dialog.Content = body; Filter();
        return await dialog.ShowDialog<ManagedModel?>(this);
    }

    private async Task EditManagedResources(ManagedVehicle item)
    {
        var previous = _workshopDraft;
        var dialog = new Window { Title = "Ressources · " + item.Vehicle.Label, Width = 1120, Height = 820, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var draft = new WorkshopDraft(false) { ResourcesOnly = true, Destination = dialog, Game = LiveryGames.Get(item.Vehicle.Game),
            Category = item.Vehicle.Category, Vehicle = item.Vehicle, Step = 3 };
        _workshopDraft = draft;
        try
        {
            RenderWorkshopCreation();
            if (!await dialog.ShowDialog<bool>(this)) return;
            var input = draft.Inputs;
            var entry = await RunLiveryIo(() =>
            {
                if (_workshopCatalog.AssociationConflict(item.Vehicle, input.Template ?? input.Guide ?? "") is { } conflict)
                    throw new InvalidDataException(conflict);
                return ReadWorkshopResources(item.Vehicle, input, false).Entry;
            });
            await RunLiveryIo(() =>
            {
                var previousGuide = item.Resources;
                var linked = previousGuide == null ? Array.Empty<ManagedModel>() : item.Models.Where(m => m.Personal != null && m.Target != null
                    && (m.Target.Template == previousGuide.Guide.Path || m.Target.Template == previousGuide.Template?.Path)
                    && (previousGuide.GuideContentKey != entry.GuideContentKey || previousGuide.Template?.Sha256 != entry.Template?.Sha256)).ToArray();
                foreach (var model in linked)
                    if (!PersonalModel.Read(model.Personal!.Key).Links.Contains(model.Target!))
                        throw new IOException("Une association a changé. Actualisez la fiche avant de la modifier.");
                _workshopCatalog.Save(item.Vehicle, entry, preserveModel: true);
                foreach (var model in linked)
                {
                    var target = model.Target!;
                    var path = target.Template == previousGuide!.Template?.Path ? entry.Template?.Path ?? entry.Guide.Path : entry.Guide.Path;
                    SaveUvLink(PersonalModel.Read(model.Personal!.Key), target, target with
                    { Template = path, UvProof = null, UvMatch = null, Fingerprint = null, Evidence = null });
                }
                UvLibrary.Scan([], new[] { entry.Guide.Path, entry.Template?.Path }.OfType<string>().ToArray());
                return true;
            });
        }
        finally { _workshopDraft = previous; }
    }
}
