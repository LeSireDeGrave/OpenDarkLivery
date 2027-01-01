// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private readonly WorkshopCatalog _workshopCatalog = new();
    private bool _workshopEditorOpened;
    private WorkshopDraft? _workshopDraft;
    private string? _workshopDesignSourcePath;

    private sealed class WorkshopDraft(bool derive)
    {
        internal bool Derive { get; } = derive;
        internal Entry? FleetRow { get; init; }
        internal Window? Destination { get; init; }
        internal bool ResourcesOnly { get; init; }
        internal string? DeliveryIssue { get; set; }
        internal OdlSnapshot? SourceDesign { get; init; }
        internal string? SourceTitle { get; init; }
        internal string? SourcePath { get; init; }
        internal bool Quick { get; init; }
        internal string? PendingTemplate { get; set; }
        internal int Step { get; set; }
        internal bool Busy { get; set; }
        internal LiveryGameProfile? Game { get; set; }
        internal string? Family { get; set; }
        internal string? Category { get; set; }
        internal WorkshopVehicle? Vehicle { get; set; }
        internal string VehicleSearch { get; set; } = "";
        internal bool SearchAllCategories { get; set; }
        internal string ManufacturerSearch { get; set; } = "";
        internal string ResourceFilter { get; set; } = "Toutes";
        internal Dictionary<string, WorkshopInputs> Entries { get; } = new();
        internal WorkshopInputs Inputs => Entries.TryGetValue(Vehicle!.Key, out var inputs)
            ? inputs : Entries[Vehicle.Key] = new();
    }

    private sealed class WorkshopInputs
    {
        internal string? Guide, Paint, Regions, Protection, Model, Template;
        internal WorkshopAsset? Thumbnail;
        internal WorkshopAsset? CheckedGuide;
        internal string? Title;
        internal string? Design;
        internal string? NativeVehicleId;
        internal AceEvoGarage.SavedCar? EvoCar;
        internal string Source = "Import utilisateur";
        internal string BaseColor = "#FFFFFF";
        internal bool Prepared, ModelConfirmed, ReuseLoaded;
        internal int Customer;
        internal string? ModelGuide;
        internal PsdTemplatePart[]? PsdParts;
        internal LiveryLevels? PsdLevels;
    }

    private static TextBlock WorkshopHeading(string text, double size = 23) => new()
    {
        Text = text, FontSize = size, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap
    };

    private static Button WorkshopButton(string text, Action click, bool major = false)
    {
        var button = LiveryButton(text, click);
        button.Classes.Add("workshop-command");
        if (major) button.Classes.Add("accent");
        return button;
    }

    private static Border WorkshopPanel(Control child, double padding = 24) => new()
    {
        Classes = { "workshop-card" }, Padding = new Thickness(padding), CornerRadius = new CornerRadius(8), Child = child
    };

    private void SetWorkshopScreen(Control content, bool isHome = false)
    {
        if (_workshopDraft?.Destination is {} picker) { picker.Content = content; return; }
#if ODL_STUDIO_PRODUCT
        _opening007?.Cancel();
#endif
        PlaceDocumentTabs(HomeTabHost);
        _refreshLibreCorsaStudioOptions = null;
#if ODL_STUDIO_3D
        _cancelWorkshopOperation?.Invoke();
#endif
        WorkshopStartContent.Content = content;
        MainMenu.IsVisible = !isHome;
        WorkspaceGrid.IsVisible = false;
        WorkshopStart.IsVisible = true;
        RefreshWorkshopTabs();
    }

    private void OnLiveryHome(object? sender, RoutedEventArgs e) => ActivateHome();
    private void OnNewLivery(object? sender, RoutedEventArgs e) => BeginWorkshopCreation(false);

    private async void OnCloseWorkshopProject(object? sender, RoutedEventArgs e) => await CloseCurrentDocumentAsync();

    private void ReturnToEmptyHome()
    {
        DetachWorkshopPreview();
        _finalExportRefresh?.Stop();
        ClearFinalExport();
        ClearCreationReference();
        ReleaseCanvasCaches();
        _thumbnailTimer.Stop();
        _workshopEditorOpened = false;
        _skipWorkshopHome = false;
        _previousWorkshop = null;
        _tabThumbnail?.Dispose();
        _tabThumbnail = null;
        _displayedThumbnail = null;
        ResetTransientEditorState();
        _viewModel?.Document.New();
        _odlSession?.Reset();
        DrawingCanvas.Children.Clear();
        _viewModel?.RecentShapes.Clear();
        _objectBrowser?.RefreshTree();
        _shapeProperties?.Refresh();
        RefreshDocumentBackground();
        RestoreTemplateOrientation(null);
        RetireProjectRecovery();
        _liveryMesh = null;
        _workshopThumbnail = null;
        ShowWorkshopEditorChrome(null);
        ShowWorkshopHome();
        UpdateWindowTitle();
    }

    private async void OnApplyDesignToVehicle(object? sender, RoutedEventArgs e)
    {
        if (!_workshopEditorOpened || _viewModel?.Document is not Document { Livery: null } document
            || !document.Layers.Any(layer => layer.Shapes.Count > 0))
        {
            await OdlMessage("Associer à un véhicule", "Ouvrez un design libre contenant au moins un objet.");
            return;
        }
        if(_odlIoBusy)return;
        try
        {
            EndInlineTextEditing();
            var draft=new WorkshopDraft(true){SourceDesign=OdlGraphMapper.Capture(document),
                SourceTitle=document.Title,SourcePath=OdlSession.CurrentPath};
            var page=NewWorkshopTab(skipHome:true);
            page._workshopDraft=draft;
            page.RenderWorkshopCreation();
        }
        catch(Exception error){await OdlMessage("Associer à un véhicule",error.Message);}
    }

    private void BeginWorkshopCreation(bool derive, LiveryGameProfile? game = null, string? template = null)
    {
        if (_odlIoBusy) return;
        if (!derive && _workshopEditorOpened && IsVisible)
        {
            NewWorkshopTab().BeginWorkshopCreation(false, game, template);
            return;
        }
        if (game is LibreCorsaProfile)
        {
            _workshopDraft = new(derive);
            ShowLibreCorsaCreation(derive);
            return;
        }
        var step = game == null ? 0 : 1;
        _workshopDraft = new(derive) { Game = game, Step = step, PendingTemplate = template };
        RenderWorkshopCreation();
    }

    private void RenderWorkshopCreation()
    {
        var draft = _workshopDraft!;
        if (draft.Step >= 3 && draft.Vehicle != null && draft.Inputs.CheckedGuide is { } checkedGuide
            && !checkedGuide.Matches())
        {
            var stale = draft.Inputs;
            draft.Entries[draft.Vehicle.Key] = new WorkshopInputs
            {
                Title = stale.Title, Design = stale.Design, BaseColor = stale.BaseColor,
                Thumbnail = stale.Thumbnail, Customer = stale.Customer, NativeVehicleId = stale.NativeVehicleId,
                EvoCar = stale.EvoCar
            };
            draft.Step = 3;
        }
        if (draft.Destination != null && draft.Step > 3) draft.Step = 3;
        if (draft.Quick)
        {
            RenderQuickWorkshop(draft);
            return;
        }
        if (draft.Step < 3)
        {
            ShowWorkshopSelection(draft);
            return;
        }
        var shell = WorkshopPage();
        var header = new StackPanel { Spacing = 12 };
        var title = WorkshopHeading(draft.ResourcesOnly ? "Ressources du véhicule" : draft.Destination != null ? "Destination de la livrée" : draft.Derive ? "Associer à un véhicule" : "Créer une livrée", 38);
        title.Focusable = true;
        title.IsTabStop = false;
        header.Children.Add(title);
        if (!draft.ResourcesOnly) header.Children.Add(WorkshopProgress(draft.Step, step =>
        {
            if (!draft.Busy) { draft.Step = step; RenderWorkshopCreation(); }
        }));
        shell.Children.Add(new Border { Classes = { "workshop-wizard" }, Padding = new Thickness(20, 16), Child = header });
        var body = new StackPanel { Spacing = 14 };
        body.Classes.Add("workshop-form");
        var error = LiveryLabel("");
        error.Bind(TextBlock.ForegroundProperty, new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("ErrorBrush"));
        var selection = new StackPanel { Spacing = 7 };
        selection.Children.Add(WorkshopHeading("Votre sélection", 20));
        var gameSelection = WorkshopSecondary("");
        var categorySelection = WorkshopSecondary("");
        var carSelection = WorkshopSecondary("");
        selection.Children.Add(gameSelection);
        selection.Children.Add(categorySelection);
        selection.Children.Add(carSelection);
        void ShowSelection()
        {
            gameSelection.Text = draft.Game == null ? "Jeu à choisir" : $"Jeu · {draft.Game.Name}";
            categorySelection.Text = draft.Vehicle == null ? "Catégorie à choisir" : $"Catégorie · {draft.Vehicle.DisplayCategory}";
            carSelection.Text = draft.Vehicle == null ? "Voiture à choisir" : $"Voiture · {draft.Vehicle.Label}";
        }
        ShowSelection();
        var next = WorkshopButton(draft.ResourcesOnly ? "Enregistrer l’association" : draft.Destination != null ? "Continuer" : draft.Step == 4 ? "Ouvrir l’atelier" : "Continuer", async () =>
        {
            if (draft.Busy) return;
            if (draft.Destination != null) { draft.Destination.Close(true); return; }
            if (draft.Step == 4)
            {
                draft.Busy = true;
                try { await CreateWorkshopDocument(draft, body, error); }
                finally { draft.Busy = false; }
                return;
            }
            draft.Step++;
            RenderWorkshopCreation();
        }, major: true);
        body.Children.Add(WorkshopHeading(draft.Step == 4 ? "Récapitulatif avant création" : WorkshopSteps[draft.Step], 29));
        if (draft.Step == 3)
            BuildWorkshopResources(draft, body, next, error);
        else
            BuildWorkshopBase(draft, body, next);

        body.Children.Add(error);
        var back = WorkshopButton("← Retour", () =>
        {
            if (draft.Busy) return;
            draft.Step--;
            RenderWorkshopCreation();
        });
        back.IsVisible = !draft.ResourcesOnly;
        if (draft.ResourcesOnly && draft.Destination is { } resourceWindow)
        {
            var actions = new StackPanel { Spacing = 8, Children =
            {
                WorkshopHeading(draft.Vehicle!.Label, 25),
                LiveryRow(next, WorkshopButton("Annuler", () => resourceWindow.Close(false)))
            } };
            var dock = new DockPanel { Margin = new Thickness(18) };
            DockPanel.SetDock(actions, Dock.Top);
            dock.Children.Add(actions);
            dock.Children.Add(new ScrollViewer { Content = body });
            resourceWindow.Content = dock;
            return;
        }
        if (draft.Destination is {} picker)
        {
            if (draft.DeliveryIssue != null) body.Children.Insert(0, LiveryLabel(draft.DeliveryIssue));
#if ODL_STUDIO_PRODUCT
            if (_studio007?.Car.Personal is {} personal)
                body.Children.Insert(0, WorkshopButton("Configurer les matériaux et les simulateurs…", async () =>
                {
                    if (draft.Busy) return;
                    draft.Busy = true;
                    try { await EditVehicle(PersonalModel.Read(personal.Owner??personal.Key),false,draft.Game!.Id); }
                    catch (Exception ex) { error.Text=ex.Message; }
                    finally { draft.Busy=false; }
                }));
#endif
            body.Children.Add(LiveryRow(back, WorkshopButton("Annuler", () => picker.Close(false)), next));
        }
        else body.Children.Add(LiveryRow(back, next));
        var card = WorkshopPanel(body);
        var context = WorkshopPanel(selection, 20);
        context.VerticalAlignment = VerticalAlignment.Top;
        var grid = new Grid { ColumnDefinitions = new("*,16,300"), RowDefinitions = new("Auto,Auto") };
        grid.Children.Add(card);
        grid.Children.Add(context);
        void Fit(double width)
        {
            var compact = width < 820;
            Grid.SetColumn(context, compact ? 0 : 2);
            Grid.SetRow(card, compact ? 1 : 0);
            context.Margin = compact ? new Thickness(0, 0, 0, 12) : default;
            grid.ColumnDefinitions[1].Width = new GridLength(compact ? 0 : 16);
            grid.ColumnDefinitions[2].Width = new GridLength(compact ? 0 : Math.Clamp(width * .25, 270, 430));
        }
        grid.SizeChanged += (_, e) => Fit(e.NewSize.Width);
        Fit(Bounds.Width - 250);
        shell.Children.Add(grid);
        SetWorkshopScreen(WorkshopScreen("Véhicules", shell));
        Avalonia.Threading.Dispatcher.UIThread.Post(() => title.Focus(),
            Avalonia.Threading.DispatcherPriority.Loaded);
    }

    private void RenderQuickWorkshop(WorkshopDraft draft)
    {
        var page = WorkshopPage();
        page.MaxWidth = 720;
        var body = new StackPanel { Spacing = 10 };
        page.Children.Add(WorkshopPanel(body));
        body.Children.Add(WorkshopHeading("Nouvel atelier"));
        var cancel = WorkshopButton("Annuler", () => OdlLastOperation = CloseCurrentDocumentAsync());
        if (draft.Step < 3)
        {
            var games = new ComboBox { Name = "QuickWorkshopSimulator", PlaceholderText = "Simulateur", ItemsSource = LiveryGames.Profiles,
                SelectedItem = draft.Game, HorizontalAlignment = HorizontalAlignment.Stretch };
            var vehicles = new AutoCompleteBox { Name = "QuickWorkshopVehicle", PlaceholderText = "Rechercher un véhicule", MinimumPrefixLength = 0,
                FilterMode = AutoCompleteFilterMode.Contains, ValueMemberBinding = new Avalonia.Data.Binding(nameof(WorkshopVehicle.Label)) };
            var next = WorkshopButton("Continuer", () =>
            {
                draft.Vehicle = (WorkshopVehicle)vehicles.SelectedItem!;
                draft.Step = 3;
                RenderWorkshopCreation();
            }, major: true);
            void LoadVehicles()
            {
                draft.Game = games.SelectedItem as LiveryGameProfile;
                vehicles.SelectedItem = null;
                vehicles.Text = "";
                vehicles.IsEnabled = draft.Game != null;
                if (draft.Game is not { } game) return;
                if (game.Id == "ac") AcGarage.Refresh();
                var snapshot = VehicleCatalog.For(game.Id);
                vehicles.ItemsSource = snapshot.Classes.SelectMany(group => group.Cars.Select(car =>
                    WorkshopCatalog.Describe(new CatalogVehicle(snapshot, group, car))))
                    .Concat(_workshopCatalog.KnownVehicles.Keys.Select(key => key.Split('/', 3))
                        .Where(key => key.Length == 3 && key[0] == game.Id)
                        .Select(key => WorkshopCatalog.Resolve(key[0], key[1], key[2])))
                    .DistinctBy(car => car.Key).OrderBy(car => car.Label).ToArray();
            }
            vehicles.SelectionChanged += (_, _) => next.IsEnabled = vehicles.SelectedItem is WorkshopVehicle;
            games.SelectionChanged += (_, _) => LoadVehicles();
            LoadVehicles();
            vehicles.SelectedItem = draft.Vehicle;
            next.IsEnabled = vehicles.SelectedItem is WorkshopVehicle;
            body.Children.Add(games);
            body.Children.Add(vehicles);
            body.Children.Add(LiveryRow(cancel, next));
        }
        else
        {
            body.Children.Add(WorkshopSecondary($"{draft.Game!.Name} · {draft.Vehicle!.Label}"));
            var error = LiveryLabel("");
            var next = WorkshopButton("Ouvrir l’atelier", async () =>
            {
                if (draft.Busy) return;
                draft.Busy = true;
                try { await CreateWorkshopDocument(draft, body, error); }
                finally { draft.Busy = false; }
            }, major: true);
            if (draft.Inputs.Guide == null) BuildWorkshopResources(draft, body, next, error);
            else body.Children.Add(WorkshopSecondary($"Gabarit UV · {Path.GetFileName(draft.Inputs.Guide)}"));
            body.Children.Add(error);
            body.Children.Add(LiveryRow(cancel, WorkshopButton("Changer de véhicule", () =>
            {
                draft.Step = 1;
                RenderWorkshopCreation();
            }), next));
        }
        SetWorkshopScreen(new ScrollViewer { Content = page });
    }

    private static string WorkshopVehicleDetails(WorkshopVehicle car)
    {
        var template = car.Template == null ? "Gabarit à rechercher" : $"Gabarit attendu · {car.Template}";
        if (car.InstalledId != null) template += $"\nIdentifiant LMU · {car.InstalledId}";
        if (car.Width > 0) template += $"\nDimensions du gabarit · {car.Width} × {car.Height} px";
        if (car.Game == "ams2" && Ams2Vehicle.Find(car.Id) is { } body)
            template += $"\nTexture BODY exportée · {body.BodyWidth} × {body.BodyHeight} px";
        return template;
    }

    private void BuildWorkshopResources(WorkshopDraft draft, StackPanel body, Button next, TextBlock error)
    {
        var vehicle = draft.Vehicle!;
        var inputs = draft.Inputs;
        var game = draft.Game!;
        var summary = LiveryLabel("");
        var modelStatus = WorkshopSecondary("");
        var psdPreview = new StackPanel { Spacing = 8 };
        var discovered = Array.Empty<string>();
        var reizaTemplate = ReizaWorkshopTemplate.Supports(vehicle);
#if ODL_STUDIO_PRODUCT
        if(!draft.Derive)AddPersonalChoices(body,vehicle);
#endif
        if (reizaTemplate)
            body.Children.Add(WorkshopButton("Utiliser le gabarit officiel Reiza", async () => await Run(() => UseReizaTemplate()), major: true));
        body.Children.Add(WorkshopButton("Importer un gabarit PSD, XCF ou PNG", async () => await Run(async () =>
        {
            if (await PickWorkshopFile("Gabarit PSD, XCF ou guide PNG", WorkshopTemplateFiles) is not { } path) return;
            if (LayeredArtwork.Supports(path)) await Preview(path);
            else
            {
                SetGuide(path);
                inputs.Template = null;
                RenderWorkshopCreation();
            }
        }), major: !reizaTemplate));
        if (!draft.Quick) body.Children.Add(WorkshopHeading(vehicle.ExportStatus, 19));
        if (!draft.Quick && vehicle.Reference is { } reference)
        {
            var notes = new[] { reference.Car.Manufacturer, reference.Car.Generation, reference.Car.Year?.ToString(), reference.Car.Conditions };
            body.Children.Add(WorkshopSecondary(string.Join(" · ", notes.OfType<string>().Distinct())));
            body.Children.Add(WorkshopSecondary($"Catalogue {reference.Snapshot.Version} · {reference.Snapshot.AsOf}"));
            body.Children.Add(WorkshopButton("Consulter la source du catalogue", () => OpenSource(reference.Source)));
            if (reference.Car.Store != null)
                body.Children.Add(WorkshopButton("Consulter le DLC", () => OpenSource(reference.Car.Store)));
        }
        if (!draft.Quick) body.Children.Add(WorkshopSecondary(WorkshopVehicleDetails(vehicle)));
        var steam = WorkshopCatalog.SteamInstallation(game.Id);
        var installed = game.Id == "ac" ? AcGarage.Current.Root : steam?.Root ?? (game.Id == "iracing" ? game.DetectRoot() : null);
        if (game.Id == "ac" && installed != steam?.Root) steam = null;
        if (!draft.Quick) body.Children.Add(LiveryLabel(steam is { } local
            ? $"Installation Steam détectée · build {local.Build}\n{local.Root}"
            : installed != null ? game.Id == "ac" ? $"Dossier Assetto Corsa sélectionné\n{installed}" : $"Dossier de peintures iRacing détecté\n{installed}"
                : "Installation du jeu non détectée · import local possible."));
        if (game.Id == "acevo")
        {
            var pick = EvoGaragePicker(body, vehicle.Id, inputs.EvoCar?.Id, out _);
            pick.SelectionChanged += (_, _) => inputs.EvoCar = pick.SelectedItem is AceEvoGarage.SavedCar { CanAssociate: true } saved ? saved : null;
            body.Children.Add(WorkshopButton("Ouvrir les gabarits officiels Kunos", () => OpenSource(AceEvoGarage.TemplatesUrl)));
        }
        var results = new StackPanel { Spacing = 8 };
        body.Children.Add(WorkshopHeading("Gabarits détectés", 19));
        body.Children.Add(results);
        body.Children.Add(psdPreview);
        body.Children.Add(summary);
        if (Studio3dEnabled) body.Children.Add(modelStatus);
        void Update()
        {
            next.IsEnabled = inputs.Guide != null;
            var status = WorkshopResourceStatus(inputs);
            summary.Text = inputs.Guide == null ? status + " · Guide UV requis."
                : $"{status} · {Path.GetFileName(inputs.Guide)}\n{inputs.Source}";
            if (inputs.Template != null) summary.Text += $"\nTemplate associé · {Path.GetFileName(inputs.Template)}";
            if (game.Id == "acevo" && inputs.Guide == null)
                summary.Text += "\nOuvrez les gabarits officiels Kunos et importez EXT_Skin.psd depuis le dossier du modèle exact.";
            if (game.Id == "acevo" && inputs.Guide != null)
                summary.Text += inputs.Template != null && AceEvoGarage.MatchesTemplate(vehicle.Id, inputs.Template)
                    ? "\nGabarit Kunos reconnu pour ce modèle. Couleur issue de l’atelier, cartes matérielles facultatives à joindre à l’export."
                    : "\nGuide de travail. Importez EXT_Skin.psd depuis le dossier Kunos du modèle pour activer le paquet natif.";
            modelStatus.Text = inputs.Model == null ? "Modèle 3D · Aucun OBJ associé"
                : "Modèle 3D · " + Path.GetFileName(inputs.Model);
        }
        void SetGuide(string? path, string source = "Import utilisateur")
        {
            using var guard = path == null ? null : File.OpenRead(path);
            if (path != null) LiveryTextures.ReadWorkshopGuide(path, vehicle);
            if (path != null && _workshopCatalog.AssociationConflict(vehicle, path) is { } conflict)
                throw new InvalidDataException(conflict);
            if (path != inputs.Guide)
            {
                inputs.ModelConfirmed = false;
                inputs.ModelGuide = null;
                inputs.Prepared = false;
                inputs.PsdParts = null;
                inputs.PsdLevels = null;
                if (inputs.Template != null) inputs.Regions = inputs.Protection = null;
            }
            inputs.Guide = path;
            inputs.CheckedGuide = path == null ? null : WorkshopAsset.Read(path, source);
            inputs.Source = source;
            Update();
        }

        async Task Run(Func<Task> action)
        {
            try { body.IsEnabled = false; error.Text = ""; await action(); }
            catch (Exception failure) { error.Text = failure.Message; }
            finally { body.IsEnabled = true; Update(); }
        }

        async Task Discover()
        {
            results.Children.Clear();
            results.Children.Add(WorkshopSecondary("Recherche dans les installations et dossiers connus…"));
            var files = await Task.Run(() => WorkshopCatalog.Discover(vehicle, installed, _workshopCatalog.SearchDirectory));
            if (_workshopDraft != draft || draft.Step != 3) return;
            discovered = files;
            results.Children.Clear();
            foreach (var path in files)
            {
                var name = Path.GetFileName(path);
                if (Path.GetExtension(path).Equals(".png", StringComparison.OrdinalIgnoreCase))
                {
                    var (width, height) = WorkshopCatalog.PngDimensions(path);
                    if (vehicle.Game is "lmu" or "acr" && vehicle.Width != 0
                        && (width != vehicle.Width || height != vehicle.Height))
                    {
                        results.Children.Add(LiveryLabel($"Aperçu {width} × {height} px · Le guide complet est requis."));
                        continue;
                    }
                    results.Children.Add(WorkshopSecondary($"{name} · PNG · {width} × {height} px"));
                    results.Children.Add(WorkshopButton("Choisir " + name, () =>
                    {
                        var officialRally = IsInstalledRallyBody(path, width, height);
                        SetGuide(path, officialRally ? "505 Games / Supernova Games Studios · gabarit Body installé par Steam"
                            : "Dossier de ressources · PNG");
                        inputs.Prepared = officialRally;
                        inputs.Template = null;
                        RenderWorkshopCreation();
                    }));
                    continue;
                }
                var detected = new StackPanel { Spacing = 5 };
                var format = Path.GetExtension(path)[1..].ToUpperInvariant();
                detected.Children.Add(WorkshopSecondary($"{name} · {format} · {Path.GetDirectoryName(path)}"));
                detected.Children.Add(WorkshopButton($"Aperçu et import du {format}", async () => await Run(() => Preview(path)),
                    major: vehicle.IsPorscheRsr));
                results.Children.Add(WorkshopPanel(detected, 9));
                if (format == "PSD" && (vehicle.IsCorvette || vehicle.IsMercedes) && WorkshopPsd.GimpConsole() != null)
                    results.Children.Add(WorkshopButton(vehicle.IsCorvette
                        ? "Préparer le gabarit Corvette" : "Préparer le gabarit Mercedes", async () => await Run(async () =>
                    {
                        summary.Text = "Préparation du guide, des protections et des régions…";
                        var ready = await WorkshopPsd.Prepare(vehicle, path);
                        SetGuide(ready.Guide, vehicle.IsCorvette
                            ? "Studio 397 · calque Body_UV du PSD WEC" : "Reiza · calque UV du PSD BODY");
                        inputs.Regions = ready.Regions;
                        inputs.Protection = ready.Protection;
                        inputs.Template = path;
                        inputs.Prepared = vehicle.IsCorvette || WorkshopAsset.Read(path, "PSD").Sha256 == Ams2Vehicle.Find(vehicle.Id)?.OfficialPsdHash;
                        RenderWorkshopCreation();
                    }), major: true));
            }
            if (files.Length == 0 && inputs.Guide == null) results.Children.Add(LiveryLabel("Aucun gabarit exact dans les dossiers connus."));
        }

        body.Children.Add(LiveryRow(
            WorkshopButton("Chercher dans un dossier…", async () => await Run(async () =>
            {
                if (await PickLiveryDirectory("Dossier des gabarits de véhicules") is not { } path) return;
                _workshopCatalog.SetSearchDirectory(path);
                await Discover();
            }))));
        if (WorkshopCatalog.OfficialSource(game.Id) is { } official)
            body.Children.Add(WorkshopButton("Documentation officielle ↗", async () => await Run(async () =>
            {
                if (!await Launcher.LaunchUriAsync(official)) throw new IOException("Impossible d’ouvrir la documentation.");
            })));
        if (WorkshopCatalog.Download(vehicle) is { } download)
            body.Children.Add(WorkshopButton(reizaTemplate ? "Ouvrir le téléchargement Reiza ↗" : "Télécharger le gabarit officiel ↗",
                async () => await Run(async () =>
            {
                if (!await Launcher.LaunchUriAsync(download)) throw new IOException("Impossible d’ouvrir le téléchargement.");
            })));
        else if (game.Id == "iracing")
            body.Children.Add(WorkshopButton("Consulter les gabarits officiels iRacing ↗", async () => await Run(async () =>
            {
                if (!await Launcher.LaunchUriAsync(new Uri("https://support.iracing.com/support/solutions/articles/31000157675-templates-to-all-iracing-cars-helmet-and-suits")))
                    throw new IOException("Impossible d’ouvrir les gabarits officiels.");
            })));

        var details = new StackPanel { Spacing = 6 };
        if (reizaTemplate)
            details.Children.Add(WorkshopButton("Importer une archive Reiza locale…", async () => await Run(async () =>
            {
                if (await PickWorkshopFile("Archive officielle du véhicule Reiza", ReizaWorkshopArchiveFiles) is { } path)
                    await UseReizaTemplate(path);
            })));
        if (game.Id == "lmu")
            Resource("Carte des matériaux", inputs.Regions, LiveryPngOrTga, value => inputs.Regions = value);
        if (game.Id is "lmu" or "ams2")
        Resource("Éléments protégés", inputs.Protection, LiveryPng, value =>
        {
            inputs.Protection = value;
            inputs.PsdParts = null;
        });
        if (Studio3dEnabled && game.Id == "iracing")
            body.Children.Add(WorkshopSecondary("Commencez sur le guide UV. Un modèle autorisé peut être associé dans le Studio après comparaison des atlas."));
        else if (Studio3dEnabled) Resource("Modèle 3D OBJ", inputs.Model, ObjWorkshopFiles, value =>
        {
            inputs.Model = value;
            inputs.ModelConfirmed = false;
            inputs.ModelGuide = null;
        });
        var thumbnail = WorkshopSecondary(ThumbnailSummary());
        details.Children.Add(thumbnail);
        details.Children.Add(WorkshopButton("Associer une vignette de la voiture…", async () => await Run(async () =>
        {
            if (await PickWorkshopFile("Image de la voiture que vous êtes autorisé à utiliser", WorkshopThumbnailFiles) is not { } path)
                return;
            if (new FileInfo(path).Length > 4 * 1024 * 1024)
                throw new InvalidDataException("Choisissez une vignette PNG ou JPEG de 4 Mo maximum.");
            using var stream = File.OpenRead(path);
            using var image = Avalonia.Media.Imaging.Bitmap.DecodeToWidth(stream, 300);
            inputs.Thumbnail = WorkshopAsset.Read(path, "Image de véhicule importée par l’utilisateur");
            thumbnail.Text = ThumbnailSummary();
        })));
        if (Studio3dEnabled && inputs.Model != null)
        {
            var confirmation = new CheckBox { IsChecked = inputs.ModelConfirmed,
                Content = LiveryLabel("Je suis autorisé à utiliser cet OBJ et j’ai vérifié sa correspondance avec le guide UV.") };
            details.Children.Add(confirmation);
            confirmation.IsCheckedChanged += (_, _) => { inputs.ModelConfirmed = confirmation.IsChecked == true; Update(); };
        }
        else if (Studio3dEnabled) details.Children.Add(LiveryLabel("Sans OBJ compatible, l'atelier s'ouvre en UV 2D."));
        if (!draft.Quick) body.Children.Add(new Expander { Header = reizaTemplate ? "Options avancées · archive Reiza et ressources"
                : Studio3dEnabled ? "Ajouter des ressources · matériaux, protections, OBJ et vignette"
                : "Ajouter des ressources · matériaux, protections et vignette",
            IsExpanded = (game.Id == "lmu" && inputs.Guide == null) || Studio3dEnabled && inputs.Model != null,
            Content = details });
        Update();
        _ = Run(async () =>
        {
            if (draft.PendingTemplate is { } pending)
            {
                draft.PendingTemplate = null;
                if (_workshopCatalog.AssociationConflict(vehicle, pending) is { } conflict)
                    throw new InvalidDataException(conflict);
                if(LayeredArtwork.Supports(pending))await Preview(pending);
                else
                {
                    SetGuide(pending,"Bibliothèque UV personnelle");
                    inputs.Template=null;
                    RenderWorkshopCreation();
                }
                return;
            }
            if (!inputs.ReuseLoaded)
            {
                inputs.ReuseLoaded = true;
                summary.Text = "Vérification du guide UV…";
                var entry = await Task.Run(() => _workshopCatalog.ResolveGuide(vehicle, installed));
                if (_workshopDraft != draft || draft.Step != 3 || draft.Vehicle != vehicle) return;
                if (entry != null && inputs.Guide == null)
                {
                    inputs.Guide = entry.Guide.Path;
                    inputs.CheckedGuide = entry.Guide;
                    inputs.Source = entry.Guide.Source;
                    inputs.Prepared = entry.Prepared || IsInstalledRallyBody(entry.Guide.Path, entry.Width, entry.Height);
                    inputs.Regions = await MatchingPath(entry.Regions);
                    inputs.Protection = await MatchingPath(entry.Protection);
                    inputs.Paint = await MatchingPath(entry.Paint);
                    inputs.Template = await MatchingPath(entry.Template);
                    inputs.Model = game.Id == "iracing" ? null : await MatchingPath(entry.Model);
                    inputs.ModelConfirmed = inputs.Model != null;
                    inputs.ModelGuide = entry.GuideContentKey;
                    inputs.Thumbnail ??= entry.Thumbnail;
                    inputs.NativeVehicleId ??= entry.PaintFolder;
                    inputs.PsdParts = entry.PsdParts?.Where(part => File.Exists(part.Path)).ToArray();
                    inputs.PsdLevels = entry.PsdLevels;
                    if (_workshopDraft == draft && draft.Step == 3 && draft.Vehicle == vehicle) RenderWorkshopCreation();
                    return;
                }
            }
            await Discover();
        });
        static Task<string?> MatchingPath(WorkshopAsset? asset) =>
            Task.Run(() => asset?.Matches() == true ? asset.Path : null);
        bool IsInstalledRallyBody(string path, int width, int height) =>
            game.Id == "acr" && installed != null && vehicle.Width > 0 && vehicle.Height > 0
            && (width, height) == (vehicle.Width, vehicle.Height)
            && string.Equals(Path.GetFullPath(path),
                Path.GetFullPath(Path.Combine(installed, "acr", "Content", "LiveryTemplates", vehicle.Id, vehicle.Template + ".png")),
                StringComparison.OrdinalIgnoreCase);
        Task OpenPrepared()
        {
            if (draft.Destination is {} picker) { picker.Close(true); return Task.CompletedTask; }
            if (draft.Quick || vehicle.Game != "ac") return CreateWorkshopDocument(draft, body, error);
            draft.Step = 4;
            RenderWorkshopCreation();
            return Task.CompletedTask;
        }
        Task Preview(string path) => Path.GetExtension(path).Equals(".xcf", StringComparison.OrdinalIgnoreCase)
            ? ShowXcfTemplatePreview(draft, psdPreview, path, Run, (prepared, companions) => Associate(path, prepared, companions),
                OpenPrepared)
            : ShowPsdTemplatePreview(draft, psdPreview, path, discovered, Run, (prepared, companions) => Associate(path, prepared, companions),
                OpenPrepared);
        async Task UseReizaTemplate(string? archive = null)
        {
            error.Text = "Récupération du gabarit Reiza et lecture du filaire officiel…";
            var known = inputs.Template ?? _workshopCatalog.Find(vehicle)?.Template?.Path;
            var (path, prepared) = await Task.Run(() => ReizaWorkshopTemplate.PrepareAsync(vehicle, known, archive));
            if (_workshopDraft != draft || draft.Step != 3) return;
            psdPreview.Children.Clear();
            Associate(path, prepared, []);
            inputs.Source = $"PSD officiel Reiza vérifié · {Path.GetFileName(path)}";
            inputs.Prepared = true;
            error.Text = "";
            if (!draft.Quick) draft.Step = 4;
            RenderWorkshopCreation();
        }
        void Associate(string path, PsdTemplateResult prepared, TemplateCompanion[] companions)
        {
            var format = Path.GetExtension(path)[1..].ToUpperInvariant();
            SetGuide(prepared.Guide, $"Calques du {format} · {Path.GetFileName(path)}");
            inputs.Template = path;
            inputs.PsdLevels = prepared.Levels;
            inputs.Prepared = prepared.TemplatePrepared || vehicle.IsPorscheRsr && prepared.Levels != null;
            inputs.Regions = companions.FirstOrDefault(item => item.Kind == "Carte matériaux TGA")?.Path
                ?? prepared.Regions ?? inputs.Regions;
            inputs.Paint = companions.FirstOrDefault(item => item.Kind == "Peinture de départ TGA")?.Path;
            var customProtection = companions.FirstOrDefault(item => item.Kind == "Protection locale PNG");
            inputs.Protection = customProtection?.Path ?? prepared.Protection;
            inputs.PsdParts = customProtection == null ? prepared.Parts : null;
        }
        string ThumbnailSummary() => inputs.Thumbnail == null
            ? "Vignette de galerie facultative · PNG ou JPEG"
            : $"Vignette de galerie · {Path.GetFileName(inputs.Thumbnail.Path)}";
        void Resource(string label, string? current, FilePickerFileType filter, Action<string?> apply)
        {
            details.Children.Add(LiveryLabel($"{label} · {(current == null ? "facultatif" : Path.GetFileName(current))}"));
            var choose = WorkshopButton("Choisir " + label.ToLowerInvariant() + "…", async () => await Run(async () =>
            {
                if (await PickWorkshopFile(label, filter) is not { } path) return;
                apply(path);
                RenderWorkshopCreation();
            }));
            details.Children.Add(current == null ? choose : LiveryRow(choose, WorkshopButton("Retirer", () =>
            {
                apply(null);
                RenderWorkshopCreation();
            })));
        }
        async void OpenSource(string link)
        {
            try
            {
                if (Uri.TryCreate(link, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
                    && await Launcher.LaunchUriAsync(uri)) return;
            }
            catch (Exception failure) when (failure is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            error.Text = "La source du catalogue n’a pas pu être ouverte.";
        }
    }

    private string WorkshopResourceStatus(WorkshopInputs inputs)
    {
        if (inputs.Guide == null) return "Ressources à importer";
        if (!Studio3dEnabled) return "Guide UV prêt";
        if (inputs.Model == null) return "UV seulement · Aucun modèle 3D associé";
        if (!inputs.ModelConfirmed) return "Guide UV prêt · Autorisation et correspondance de l’OBJ à confirmer";
        return inputs.ModelGuide != null
            ? "UV + 3D · Association enregistrée, empreintes vérifiées"
            : "Guide UV prêt · OBJ autorisé et UV confirmés par vos soins, lecture à l’ouverture";
    }

    private static readonly FilePickerFileType ObjWorkshopFiles = new("Wavefront OBJ avec UV") { Patterns = ["*.obj"] };
    private static readonly FilePickerFileType WorkshopTemplateFiles = new("Template PSD, XCF ou guide PNG")
        { Patterns = ["*.psd", "*.xcf", "*.png"] };
    private static readonly FilePickerFileType ReizaWorkshopArchiveFiles = new("Archive officielle Reiza")
        { Patterns = ["*.rar", "*.zip"] };
    private static readonly FilePickerFileType WorkshopThumbnailFiles = new("Image PNG ou JPEG")
        { Patterns = ["*.png", "*.jpg", "*.jpeg"] };

    private async Task<string?> PickWorkshopFile(string title, FilePickerFileType filter)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new() { Title = title, FileTypeFilter = [filter] });
        return files.Count == 1 ? files[0].TryGetLocalPath() : null;
    }

    private void BuildWorkshopBase(WorkshopDraft draft, StackPanel body, Button next)
    {
        var inputs = draft.Inputs;
        var game = draft.Game!;
        var recap = new StackPanel { Spacing = 6 };
        recap.Children.Add(WorkshopHeading(WorkshopResourceStatus(inputs), 19));
        recap.Children.Add(WorkshopSecondary(WorkshopVehicleDetails(draft.Vehicle!)));
        if (inputs.Template != null)
            recap.Children.Add(WorkshopSecondary($"Template associé · {Path.GetFileName(inputs.Template)}"));
        recap.Children.Add(WorkshopSecondary($"Guide UV · {Path.GetFileName(inputs.Guide)}"));
        recap.Children.Add(WorkshopSecondary(inputs.Source));
        if (inputs.Protection != null) recap.Children.Add(WorkshopSecondary("Calque de protections inclus"));
        if (inputs.Regions != null) recap.Children.Add(WorkshopSecondary("Carte des matériaux incluse"));
        if (Studio3dEnabled && inputs.Model != null) recap.Children.Add(WorkshopSecondary($"Modèle OBJ · {Path.GetFileName(inputs.Model)}"));
        body.Children.Add(WorkshopPanel(recap, 14));
        var title = LiveryField(body, "Nom du projet", inputs.Title ?? (draft.Derive
            ? (draft.SourceTitle??((Document)_viewModel!.Document).Title) + " · " + draft.Vehicle!.Label : draft.Vehicle!.Label));
        void TitleChanged() { inputs.Title = title.Text; next.IsEnabled = !string.IsNullOrWhiteSpace(title.Text); }
        title.TextChanged += (_, _) => TitleChanged();
        TitleChanged();
        if (draft.Derive)
            body.Children.Add(LiveryLabel("Le design est copié et centré dans l’atlas UV en conservant ses proportions. Les objets restent éditables."));
        else
        {
            var design = WorkshopSecondary(inputs.Design == null ? "Base unie, prête à décorer." : Path.GetFileName(inputs.Design));
            body.Children.Add(design);
            body.Children.Add(LiveryRow(WorkshopButton("Reprendre un design .odl…", async () =>
            {
                if (await PickOdlPathAsync(false, null) is not { } path) return;
                inputs.Design = path;
                design.Text = Path.GetFileName(path);
            }), WorkshopButton("Partir d’un DDS…", async () =>
            {
                if (await PickWorkshopFile("Texture DDS du véhicule sélectionné", DdsFiles) is not { } path) return;
                inputs.Design=path;
                inputs.Paint=null;
                RenderWorkshopCreation();
            }), WorkshopButton("Partir d’une base unie", () =>
            {
                inputs.Design = null;
                inputs.Paint = null;
                RenderWorkshopCreation();
            })));
        }
        if (!draft.Derive)
        {
            var baseColor = new OpenDarkLivery.Candidate.Views.CompactColorPickerControl { ColorHex = inputs.BaseColor };
            baseColor.SetCaption("Couleur de base à l’export");
            body.Children.Add(baseColor);
            baseColor.PropertyChanged += (_, _) => inputs.BaseColor = baseColor.ColorHex;
        }
        if (game.Id == "ac" && !draft.Derive && AcGarage.Current.Cars.TryGetValue(draft.Vehicle!.Id, out var ac))
            AddAcPaintChoice(body, inputs, ac);
        if (game.Id == "lmu")
        {
            var paint = LiveryLabel(inputs.Paint == null ? "Aucune peinture de départ." : Path.GetFileName(inputs.Paint));
            body.Children.Add(LiveryRow(WorkshopButton("Importer une peinture de départ…", async () =>
            {
                if (await PickWorkshopFile("Peinture de départ", LiveryPngOrTga) is not { } path) return;
                inputs.Paint = path;
                paint.Text = Path.GetFileName(path);
            }), WorkshopButton("Utiliser la base unie", () => { inputs.Paint = null; paint.Text = "Aucune peinture de départ."; })));
            body.Children.Add(paint);
        }
        if (game.Id == "iracing")
        {
            if (draft.Vehicle!.Reference?.Car.NativeId is { } knownFolder)
                inputs.NativeVehicleId = knownFolder;
            else
            {
                var folder = LiveryField(body, "Identifiant du véhicule dans iRacing", inputs.NativeVehicleId ?? "");
                folder.TextChanged += (_, _) => inputs.NativeVehicleId = folder.Text?.Trim();
            }
            var customer = new NumericUpDown { Minimum = 0, Maximum = int.MaxValue, Value = inputs.Customer, FormatString = "0" };
            body.Children.Add(LiveryLabel("Identifiant client iRacing"));
            body.Children.Add(customer);
            customer.ValueChanged += (_, _) => inputs.Customer = (int)(customer.Value ?? 0);
        }
        if (!inputs.Prepared && game.Id != "acevo")
        {
            var ready = new CheckBox { IsChecked = inputs.Prepared, Content = LiveryLabel(game.Id == "lmu"
                ? "J’ai vérifié les niveaux et les protections du template. ODL exclut le masque de la peinture."
                : game.Id == "ac" ? "Le guide correspond à la carrosserie de cette voiture."
                : "Le guide correspond au template officiel de la voiture.") };
            ready.IsCheckedChanged += (_, _) => inputs.Prepared = ready.IsChecked == true;
            body.Children.Add(ready);
        }
    }

    private async Task CreateWorkshopDocument(WorkshopDraft draft, StackPanel body, TextBlock error)
    {
        if (_odlIoBusy || _viewModel?.Document is not Document current) return;
        var options = draft.Inputs;
        var vehicle = draft.Vehicle!;
        var step = draft.Step;
        try
        {
            body.IsEnabled = false;
            error.Text = "Préparation des ressources du véhicule…";
            var templateSource = options.Template ?? options.Guide!;
            if (_workshopCatalog.AssociationConflict(vehicle, templateSource) is { } conflict)
                throw new InvalidDataException(conflict);
            var studio = Studio3dEnabled;
            var resources = await Task.Run(() =>
            {
                if (options.Template is { } psd && Path.GetExtension(psd).Equals(".psd", StringComparison.OrdinalIgnoreCase))
                {
                    WorkshopCatalog.ValidateLmuPsd(vehicle, psd);
                    if (vehicle.Game == "acevo") AceEvoGarage.ValidateTemplate(vehicle.Id, psd);
                }
                return ReadWorkshopResources(vehicle, options, studio);
            });
            if (_workshopDraft != draft || draft.Step != step) return;
            var designPath = draft.Derive ? draft.SourcePath : options.Design;
            Document? design = null;
            if (options.Design != null)
            {
                design = DdsPath(options.Design) ? await Task.Run(()=>ReadDdsDocument(options.Design))
                    : (await OdlSession.PrepareOpenAsync(options.Design)).Project.Document;
                if (design.Livery != null)
                    throw new InvalidDataException("Choisissez un design libre. Une livrée de véhicule utilise son propre atlas UV.");
            }
            if (!await ConfirmDiscardChangesAsync()) { error.Text = ""; return; }
            if (_workshopDraft != draft || draft.Step != step) return;
            if (draft.Derive) design = OdlGraphMapper.Restore(draft.SourceDesign??OdlGraphMapper.Capture(current));
            var derived = design ?? new Document();
            var designArtwork = derived.LayeredSource;
            var (guide, paint, regions, protection, mesh, entry) = resources;
            if (KnownLiveryTexture.Warning(paint, vehicle.Game, vehicle.Id, vehicle.Category) is { } textureWarning)
                await ShowMessage("Gabarit de la peinture de départ", textureWarning);
            if (_workshopDraft != draft || draft.Step != step) return;
            if (!Studio3dEnabled) mesh = null;
            if (derived.LayeredSource == null && options.Template is { } layeredTemplate && LayeredArtwork.Supports(layeredTemplate))
            {
                var format = Path.GetExtension(layeredTemplate).Equals(".xcf", StringComparison.OrdinalIgnoreCase) ? "XCF" : "PSD";
                derived.LayeredSource = new(format, guide.Width, guide.Height,
                    [$"Guide UV et références techniques issus de {Path.GetFileName(layeredTemplate)}."]);
            }
            derived.Title = string.IsNullOrWhiteSpace(options.Title) ? vehicle.Label : options.Title.Trim();
            var checkPlacement=design!=null && (Math.Abs(derived.PageBounds.Width-guide.WidthMm)>.000001 ||
                Math.Abs(derived.PageBounds.Height-guide.HeightMm)>.000001);
            PlaceWorkshopDesign(derived, guide, design != null, designArtwork);
            if (design == null && vehicle.IsPorscheRsr && options.PsdParts?.Length > 0)
            {
                derived.ActiveLayer.Name = "Bandes";
                foreach (var name in new[] { "Logos", "Textes", "Numéros" }) derived.AddLayer(new Layer(name));
            }
            else if (design == null) derived.ActiveLayer.Name = "Décoration";
            var guideLayer = AddTechnicalImage(derived, guide, vehicle.IsPorscheRsr && options.PsdParts?.Length > 0
                ? "Guide UV · Wireframe" : "Guide UV", true);
            derived.Layers.Move(derived.Layers.IndexOf(guideLayer), 0);
            if (paint != null)
            {
                var initial = AddTechnicalImage(derived, paint, "Peinture de départ", true);
                derived.Layers.Move(derived.Layers.IndexOf(initial), 1);
            }
            var regionLayer = regions == null ? null : AddTechnicalImage(derived, regions, "Régions de matériaux", false);
            var protectedLayer = protection == null ? null : AddTechnicalImage(derived, protection,
                "Éléments protégés", designArtwork == null);
            var templateLayers = new List<Guid>();
            foreach (var part in options.PsdParts ?? [])
            {
                var pixels = await Task.Run(() => LiveryTextures.ReadPng(part.Path).Compact());
                var point = new Core.Point((part.Left + pixels.Width * .5) * 25.4 / ImagePixels.FallbackDpi,
                    (part.Top + pixels.Height * .5) * 25.4 / ImagePixels.FallbackDpi);
                var layer = new Layer(part.Name) { IsLocked = true, IsVisible = false };
                layer.AddShape(new ImageShape(pixels, point, name: part.Name) { IsLocked = true });
                derived.AddLayer(layer);
                templateLayers.Add(layer.Id);
            }
            var model = mesh != null ? new LiveryModel(Path.GetFileName(options.Model!), mesh.Sha256, true) : null;
            var projectVehicleId = vehicle.Game == "iracing" && !string.IsNullOrWhiteSpace(options.NativeVehicleId)
                ? options.NativeVehicleId : vehicle.Id;
            var templateName = vehicle.Game is "lmu" or "ams2" or "ac" ? Path.GetFileName(templateSource)
                : vehicle.Template ?? Path.GetFileNameWithoutExtension(options.Guide!);
            AceEvoTarget? evo = null;
            if (vehicle.Game == "acevo" && options.Template is { } evoPsd && AceEvoGarage.MatchesTemplate(vehicle.Id, evoPsd)
                && AceEvoGarage.NativeId(vehicle.Id) is { } native)
            {
                var car = options.EvoCar is { CanAssociate: true } saved && saved.Model == native ? saved : null;
                evo = new(native, guide.ContentKey, car?.Id, car?.Profile);
                derived.LayeredSource ??= new("PSD", guide.Width, guide.Height, [$"Guide UV importé de {templateName}/EXT_Skin.psd."]);
            }
            derived.Livery = new(vehicle.Game, projectVehicleId, vehicle.Category, templateName, guide.Width, guide.Height,
                guideLayer.Id, regionLayer?.Id, protectedLayer?.Id, options.Prepared, [], model, [],
                guide.ContentKey, regions?.ContentKey, protection?.ContentKey, CustomerId: options.Customer,
                BaseColor: options.BaseColor, Levels: vehicle.Game == "acevo" ? null : options.PsdLevels,
                TemplateLayers: templateLayers.Count > 0 ? templateLayers.ToArray() : null, AceEvo: evo,
                OfficialTemplateHash: vehicle.Game == "ams2" && entry.Template?.Sha256 is { } templateHash
                    && Ams2Vehicle.Find(vehicle.Id)?.OfficialPsdHash == templateHash ? templateHash : null);
            derived.Livery.Validate();
            if (!draft.Derive) ShapeEditPolicy.LockInitialArtwork(derived);
            if (design == null && paint == null)
            {
                var project = derived.Livery;
                var coverage = derived.Layers.FirstOrDefault(layer => project.IsTechnical(layer.Id)
                    && layer.Name == NativeWorkshopPsd.BodyPaintMaskName)?.Shapes.SingleOrDefault() as ImageShape;
                var mask = coverage?.AvailablePixels is { } maskPixels ? PaintMask.FromTemplate(maskPixels, project) : null;
                if (mask != null) mask = BasePaint.ExcludeProtection(mask, protection);
                ApplyPaintEdit(derived, project, mask != null && BasePaint.IsLimited(mask) ? mask : PaintMask.Free(project),
                    VectorColor.Parse(options.BaseColor), null, recordHistory: false);
            }
            if (_workshopDraft != draft || draft.Step != step) return;
            var preserveModel = !Studio3dEnabled;
            await Task.Run(() => _workshopCatalog.Save(vehicle, entry, preserveModel));
            if (_workshopDraft != draft || draft.Step != step) return;
            OdlSession.Reset();
            current.AdoptOdl(derived, null);
            _fleetPending=draft.FleetRow is {} row?(row,current.OdlId):null;
            _liveryMesh = mesh;
            _liveryMeshDocument = current.OdlId;
            current.History.InvalidateSavePoint();
            current.NotifyModified();
            RefreshOpenedDocument();
            _workshopDesignSourcePath = designPath;
            CanvasViewport.CancelPendingImportedFit();
            RefreshDocumentBackground();
            if(checkPlacement && _workshopFooterContext!=null)
                _workshopFooterContext.Text="Le gabarit a changé. Vérifiez le placement des motifs.";
        }
        catch (Exception failure)
        {
            if (_workshopDraft == draft && draft.Vehicle == vehicle && options.CheckedGuide?.Matches() == false)
                RenderWorkshopCreation();
            else error.Text = failure.Message;
        }
        finally { body.IsEnabled = true; }
    }

    private static void PlaceWorkshopDesign(Document document, ImagePixels guide, bool derive, LayeredSource? designArtwork)
    {
        var oldPage = document.PageBounds;
        var page = new ShapeBounds(0, 0, guide.WidthMm, guide.HeightMm);
        document.PageBounds = page;
        if (!derive) return;

        document.SetOdlMetadata(Guid.NewGuid(), DateTime.Now, DateTime.Now);
        var visible = document.Layers.Where(layer => layer.IsVisible).SelectMany(layer => layer.Shapes)
            .Where(shape => shape.IsVisible).Select(shape => shape.GetWorldBounds()).ToArray();
        var bounds = visible.Length == 0 ? oldPage : new ShapeBounds(visible.Min(b => b.MinX), visible.Min(b => b.MinY),
            visible.Max(b => b.MaxX), visible.Max(b => b.MaxY));
        var fullTexture=visible.Length==1 && document.Layers.SelectMany(l=>l.Shapes).OfType<ImageShape>()
            .Any(i=>i.IsVisible && i.SourceFormat==DocumentFormat.Dds && i.GetWorldBounds()==oldPage);
        var scale = (fullTexture?1:.80) * Math.Min(page.Width / Math.Max(1, bounds.Width), page.Height / Math.Max(1, bounds.Height));
        var usesSameGrid = (designArtwork==null || designArtwork.Width == guide.Width && designArtwork.Height == guide.Height)
            && Math.Abs(page.Width - oldPage.Width) < 1e-6 && Math.Abs(page.Height - oldPage.Height) < 1e-6;
        var transform = usesSameGrid
            ? DocumentAffine.Translation(page.MinX - oldPage.MinX, page.MinY - oldPage.MinY)
            : DocumentAffine.Translation(page.CenterX, page.CenterY) * DocumentAffine.Scale(scale, scale)
                * DocumentAffine.Translation(-bounds.CenterX, -bounds.CenterY);
        foreach (var shape in document.Layers.SelectMany(layer => layer.Shapes))
            shape.DocumentTransform = transform * shape.DocumentTransform;
        foreach (var axis in document.Guides)
        {
            var point = transform.Apply(axis.Line.Origin);
            axis.PositionMm = axis.Coordinate(point.X, point.Y);
        }
    }

    private static (ImagePixels Guide, ImagePixels? Paint, ImagePixels? Regions, ImagePixels? Protection,
        LiveryObjMesh? Mesh, WorkshopResources Entry) ReadWorkshopResources(WorkshopVehicle vehicle, WorkshopInputs options, bool studio)
    {
        if (options.Guide == null) throw new InvalidDataException("Un guide UV est requis.");
        using var guard = File.OpenRead(options.Guide);
        var asset = WorkshopAsset.Read(options.Guide, options.Source);
        if (options.CheckedGuide is { } verified && verified.Sha256 != asset.Sha256)
            throw new InvalidDataException("Le guide UV a changé. Vérifiez à nouveau les ressources.");
        var compact = options.Template is { } template && LayeredArtwork.Supports(template);
        ImagePixels Texture(ImagePixels pixels) => compact ? pixels.Compact() : pixels;
        var guide = Texture(LiveryTextures.ReadWorkshopGuide(asset.Path, vehicle));
        var matchingModelGuide = options.ModelGuide == null || options.ModelGuide == guide.ContentKey;

        WorkshopAsset? Record(string? path)
        {
            if (path == null) return null;
            var fromTemplate = options.Template != null
                && (path == options.Template || Path.GetDirectoryName(path) == Path.GetDirectoryName(options.Guide));
            return WorkshopAsset.Read(path, fromTemplate ? options.Source : "Import utilisateur");
        }
        var paintAsset = Record(options.Paint);
        var regionAsset = Record(options.Regions ?? (options.PsdParts == null ? CompanionRegion(options.Paint) : null));
        var protectionAsset = Record(options.Protection);
        WorkshopAsset? modelAsset = null;
        LiveryObjMesh? mesh = null;
        if (studio && options.ModelConfirmed && matchingModelGuide)
        {
            try
            {
                modelAsset = Record(options.Model);
                if (modelAsset != null) mesh = LiveryObjMesh.Read(modelAsset.Path);
                if (mesh?.Sha256 != modelAsset?.Sha256) { modelAsset = null; mesh = null; }
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException
                or ArgumentException or FormatException)
            { modelAsset = null; mesh = null; }
        }
        var paint = paintAsset == null ? null : Texture(vehicle.Game == "ac"
            ? AcTexture.Edit(paintAsset.Path, guide.Width, guide.Height) : LiveryTextures.ReadReference(paintAsset.Path));
        var regions = regionAsset == null ? null : Texture(LiveryTextures.ReadReference(regionAsset.Path));
        var protection = protectionAsset == null ? null : Texture(LiveryTextures.ReadPng(protectionAsset.Path));
        if (new[] { paint, regions, protection }.Any(image => image != null
            && (image.Width != guide.Width || image.Height != guide.Height)))
            throw new InvalidDataException(KnownLiveryTexture.Warning(paint, vehicle.Game, vehicle.Id, vehicle.Category)
                ?? "La peinture, les régions et les protections doivent avoir les dimensions du guide.");
        if (regions != null && vehicle.Game == "lmu" && LiveryTextures.FirstInvalidLmuRegionPixel(regions) >= 0)
            throw new InvalidDataException("La carte de matériaux LMU doit respecter les cinq couleurs opaques.");
        return (guide, paint, regions, protection, mesh, new(asset, guide.ContentKey, guide.Width, guide.Height,
            paintAsset, regionAsset, protectionAsset, modelAsset, options.Prepared, Record(options.Template), options.Thumbnail,
            options.NativeVehicleId, options.PsdParts, options.PsdLevels));
    }
}
