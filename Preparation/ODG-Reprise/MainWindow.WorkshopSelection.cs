// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private WorkshopTiming? _simulatorTiming;
    private void ShowWorkshopSelection(WorkshopDraft draft)
    {
        if (draft.Destination != null && draft.Step==0)
        {
            ShowDestinationGames(draft);
            return;
        }
        if (draft.Destination is { IsVisible:true } win && win.Width<1000)
            WindowUx.FitToWorkArea(win,this,preferred:new Size(1080,750));
        var inventory=draft.Game?.Id=="ac"?AcGarage.PrepareAsync():Task.CompletedTask;
#if ODL_STUDIO_PRODUCT
        // Warm only metadata while the user is choosing a simulator. No mesh or atlas is decoded here.
        if (draft.Game == null)
        {
            _ = StudioRegistry.EnsureIndex();
            _ = AcGarage.PrepareAsync();
        }
        if(draft.Game!=null)inventory=Task.WhenAll(inventory,StudioRegistry.EnsureIndex());
#endif
        if(!inventory.IsCompletedSuccessfully)
        {
            var loading=WorkshopScreen("Véhicules",WorkshopSecondary("Lecture de la liste des véhicules…"));
            SetWorkshopScreen(loading);
            ContinueAfterIndex();
            return;
            async void ContinueAfterIndex()
            {
                try{await inventory;}
                catch(Exception error)
                {
                    if(ReferenceEquals(draft.Destination?.Content ?? WorkshopStartContent.Content,loading))
                    {
                        _simulatorTiming=null;
                        draft.Game=null;
                        draft.Step=0;
                        RenderWorkshopCreation();
                        await ShowMessage("Catalogue",error.Message);
                    }
                    return;
                }
                if(ReferenceEquals(draft.Destination?.Content ?? WorkshopStartContent.Content,loading) && _workshopDraft==draft && draft.Step<3)
                    RenderWorkshopCreation();
            }
        }
        var timing=WorkshopTiming.Begin("catalog");
        var change=_simulatorTiming;
        _simulatorTiming=null;
        var page = WorkshopPage();
        page.MaxWidth = 1848;
        if (draft.Destination==null)
        {
        var header = new StackPanel { Spacing = 5 };
        header.Children.Add(WorkshopHeading(draft.Destination != null ? "Destination de la livrée" : draft.Derive ? "Associer à un véhicule" : "Créer une livrée", 36));
        header.Children.Add(WorkshopSecondary("Choisissez le jeu, la catégorie et la voiture pour ouvrir ses ressources."));
        page.Children.Add(new Border { Classes = { "workshop-wizard" }, Padding = new Thickness(20, 15), Child = header });

        }
        else
        {
            var back=WorkshopButton("← Simulateurs",()=>{draft.Step=0;RenderWorkshopCreation();});
            page.Children.Add(LiveryRow(back,WorkshopHeading(draft.Game!.Name,21)));
        }
        var known = _workshopCatalog.KnownVehicles;
        var local = known.Keys.Select(key => key.Split('/', 3))
            .Where(key => key.Length == 3 && key[0] == draft.Game?.Id)
            .Select(key => WorkshopCatalog.Resolve(key[0], key[1], key[2])).ToArray();
        var (gameDeck, games) = WorkshopDeck(205, 6, maxWidth: 1820);
        if (draft.Destination==null)
        {
        var refreshGameLogos = new List<Action>();
        var manageLogos = WorkshopButton("Logos locaux…",
            () => ShowWorkshopGameLogos(draft.Game, () => refreshGameLogos.ForEach(refresh => refresh())));
        var gameHeading = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 10 };
        gameHeading.Children.Add(WorkshopHeading("Jeu", 23));
        Grid.SetColumn(manageLogos, 1);
        gameHeading.Children.Add(manageLogos);
        var gameSection = WorkshopPanel(new StackPanel { Spacing = 10, Children = { gameHeading, gameDeck } }, 14);
        gameSection.Classes.Add("workshop-selection-section");
        page.Children.Add(gameSection);
        foreach (var game in LiveryGames.Profiles)
        {
            var card = WorkshopGameCard(game, draft.Game == game, () =>
            {
                _simulatorTiming=WorkshopTiming.Begin("simulator-change");
                if (draft.Game != game)
                {
                    draft.Game = game;
                    draft.Family = null;
                    draft.Category = null;
                    draft.Vehicle = null;
                    draft.VehicleSearch = "";
                    draft.SearchAllCategories = false;
                    draft.ManufacturerSearch = "";
                    draft.ResourceFilter = "Toutes";
                }
                draft.Step = 1;
                RenderWorkshopCreation();
            }, refreshGameLogos.Add);
            card.Name="WorkshopGame_"+game.Id;
            var help = WorkshopButton(GuideCaption, () => OpenLiveryGuide(game.Id));
            AutomationProperties.SetName(help, $"{GuideCaption} · {game.Name}");
            games.Children.Add(new StackPanel { Spacing = 4, Children = { card, help } });
        }

        }
        Control? categoryFocus = null;
        Control? vehicleFocus = null;
        if (draft.Game is { } selectedGame)
        {
#if ODL_INTEGRATION_007C
            var snapshot = StudioCatalog(VehicleCatalog.For(selectedGame.Id));
            timing?.Mark("catalog");
            if(selectedGame.Id=="ac" && draft.Category==null)draft.SearchAllCategories=true;
#else
            var snapshot = VehicleCatalog.For(selectedGame.Id);
#endif
            var allGroups = snapshot.Classes;
            var families = allGroups.Select(group => group.Family).OfType<string>().Distinct().ToArray();
            if (families.Length > 1)
            {
                var (familyDeck, familyCards) = WorkshopDeck(178, 9);
                foreach (var family in families.OrderBy(family => family))
                {
                    var familyCard = WorkshopChoice(family, "layers", draft.Family == family, () =>
                    {
                        if (draft.Family != family)
                        {
                            draft.Family = family;
                            draft.Category = null;
                            draft.Vehicle = null;
                        }
                        draft.Step = 1;
                        RenderWorkshopCreation();
                    }, Count(allGroups.Count(group => group.Family == family), "classe"), compact: true);
                    familyCards.Children.Add(familyCard);
                    categoryFocus ??= familyCard;
                }
                AddSection("Famille de catégories", familyDeck);
            }
            var categories = allGroups.Where(group => families.Length <= 1 || group.Family == draft.Family).ToArray();
            var (categoryDeck, categoryCards) = WorkshopDeck(178, Math.Clamp(categories.Length, 1, 14));
            var categorySection = new StackPanel { Spacing = 8, Children = { categoryDeck } };
            Control? firstCategory = null;
            foreach (var category in categories)
            {
                var card = WorkshopChoice(category.Name, "layers", draft.Category == category.Id,
                    () => ChooseCategory(category.Id), Count(category.Cars.Length, "voiture"), compact: true);
                categoryCards.Children.Add(card);
                firstCategory ??= card;
                if (draft.Category == category.Id) firstCategory = card;
            }
            if (categories.Length > 0)
            {
                AddSection(draft.Destination==null?"2   Catégorie":"Catégorie", categorySection);
                categoryFocus = firstCategory;
            }

            var allCars = allGroups.SelectMany(group => group.Cars.Select(car =>
                WorkshopCatalog.Describe(new CatalogVehicle(snapshot, group, car))))
                .Concat(local.Where(car => car.Reference == null)).DistinctBy(car => car.Key).ToArray();
            var gallery = new StackPanel { Spacing = 8 };
            var vehicleDeck = new VehicleRows();
            var result = WorkshopSecondary("");
            AutomationProperties.SetLiveSetting(result, AutomationLiveSetting.Polite);
            var search = WorkshopSelectionField("Rechercher un modèle ou un identifiant", draft.VehicleSearch);
            var brand = WorkshopSelectionField("Filtrer par marque", draft.ManufacturerSearch);
            brand.Width = 205;
            var allCategories = new CheckBox
            {
                Content = "Toutes les catégories", IsChecked = draft.SearchAllCategories,
                VerticalAlignment = VerticalAlignment.Center
            };
            gallery.Children.Add(LiveryRow(search, brand, allCategories));
            var availability = new WrapPanel();
            if (draft.Destination==null) gallery.Children.Add(availability);
            gallery.Children.Add(result);
            gallery.Children.Add(vehicleDeck);
            AceEvoGarage.SavedCar[] evoCars = [];
            ComboBox? evoPicker = null;
            if (selectedGame.Id == "acevo" && draft.Destination==null)
            {
                var garage = new StackPanel { Spacing = 8 };
                var selection = EvoGaragePicker(garage, null, null, out var vehicles);
                evoPicker = selection;
                evoCars = vehicles;
                var open = WorkshopButton("Ouvrir les ressources de cette voiture", () =>
                {
                    if (selection.SelectedItem is not AceEvoGarage.SavedCar { CanAssociate: true } saved
                        || AceEvoGarage.Vehicle(saved.Model) is not { } car) return;
                    if (!draft.Entries.TryGetValue(car.Key, out var inputs))
                        draft.Entries[car.Key] = inputs = new WorkshopInputs();
                    inputs.EvoCar = saved;
                    ChooseCar(car);
                });
                open.IsEnabled = false;
                selection.SelectionChanged += (_, _) =>
                    open.IsEnabled = selection.SelectedItem is AceEvoGarage.SavedCar { CanAssociate: true } saved
                        && AceEvoGarage.Vehicle(saved.Model) != null;
                garage.Children.Add(open);
                AddSection("Garage Assetto Corsa EVO", garage);
            }
            AddSection(draft.Destination==null?"3   Voiture":"Voiture", gallery);

            var roots = WorkshopCatalog.InstalledRoot(selectedGame);
            timing?.Mark("simulator");
            var searchFolder = _workshopCatalog.SearchDirectory;
            var models = Studio3dEnabled ? _workshopCatalog.KnownModels : null;
            var preparedModels = Studio3dEnabled ? _workshopCatalog.KnownPreparedModels : null;
            if (!Studio3dEnabled && draft.ResourceFilter == "Modèle 3D associé") draft.ResourceFilter = "Toutes";
            var presence = allCars.ToDictionary(car => car.Key, car =>
            {
#if ODL_INTEGRATION_007C
                if(draft.Destination!=null)return (HasUv:known.ContainsKey(car.Key),HasModel:false,HasUvQualification:false,HasSurfaceMatch:false);
                if(StudioKey(car)!=null)return (HasUv:true,HasModel:true,HasUvQualification:true,HasSurfaceMatch:true);
                var assets = known.GetValueOrDefault(car.Key);
#else
                var assets = known.GetValueOrDefault(car.Key);
#endif
                var hasGuide = assets != null && File.Exists(assets.Guide.Path);
                var foundTemplate = hasGuide || car.Template != null
                    && WorkshopCatalog.Discover(car, roots, searchFolder).Length > 0;
                var model = assets == null || models == null ? null : assets.Model ?? WorkshopCatalog.UniqueModel(models, car, assets.GuideContentKey);
                var match = assets == null ? null : preparedModels?.GetValueOrDefault(
                    WorkshopCatalog.VehicleAtlasKey(car, assets.GuideContentKey, assets.Width, assets.Height));
                var prepared = _workshopCatalog.IsPreparedModelAvailable(match);
                return (HasUv: foundTemplate, HasModel: prepared || hasGuide && model != null && File.Exists(model.Path),
                    HasUvQualification: prepared && match?.UvQualification != null,
                    HasSurfaceMatch: prepared && match?.SurfaceMatch != null);
            });

            void UpdateAvailability()
            {
                availability.Children.Clear();
                if (draft.Destination!=null) return;
                foreach (var filter in new[] { "Toutes", "UV détecté", "Modèle 3D associé", "Ressources à importer", "Atelier 2D" })
                {
#if ODL_INTEGRATION_007C
                    if (!Studio3dEnabled && filter == "Modèle 3D associé" && selectedGame.Id!="ac") continue;
#else
                    if (!Studio3dEnabled && filter == "Modèle 3D associé") continue;
#endif
                    var button = WorkshopButton(filter, () =>
                    {
                        draft.ResourceFilter = filter;
                        vehicleDeck.InvalidateCars();
                        FilterVehicles();
                        foreach (var item in availability.Children.OfType<Button>())
                            item.Classes.Set("accent", Equals(item.Content, filter));
                    }, major: filter == draft.ResourceFilter);
                    button.Margin = new Thickness(0, 0, 8, 4);
                    availability.Children.Add(button);
                }
            }
            var catalogActions=new CardActions(this,"vehicles",()=>RenderWorkshopCreation());
            void FilterVehicles()
            {
                var filtering=WorkshopTiming.Begin("filter");
                draft.VehicleSearch = search.Text ?? "";
                draft.ManufacturerSearch = brand.Text ?? "";
                draft.SearchAllCategories = allCategories.IsChecked == true;
                var terms = draft.VehicleSearch.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                var make = draft.ManufacturerSearch.Trim();
                var shown = allCars.Where(car=>!catalogActions.Get(car.Key).Hidden).OrderByDescending(car=>catalogActions.Get(car.Key).Favorite).Where(car =>
                {
                    var files = presence[car.Key];
                    return (draft.SearchAllCategories || car.Reference?.Class.Id == draft.Category && draft.Category != null)
                        && MatchesWorkshopSearch(car, terms,catalogActions.Get(car.Key).Name) && SearchContains(car.Reference?.Car.Manufacturer ?? "", make)
                        && (draft.ResourceFilter switch
                        {
                            "UV détecté" => files.HasUv,
                            "Modèle 3D associé" => files.HasModel,
                            "Ressources à importer" => !files.HasUv,
                            _ => true
                        });
                }).ToArray();
                filtering?.Mark("filtered");
                vehicleDeck.ShowCars(shown,draft.Vehicle?.Key);
                result.Text = draft.Category == null && !draft.SearchAllCategories
                    ? "Choisissez une catégorie ou activez la recherche dans toutes les catégories."
                    : shown.Length == 0 ? "Aucune voiture trouvée" : Count(shown.Length, "voiture");
                vehicleFocus = shown.Length==0 ? search : vehicleDeck;
                Dispatcher.UIThread.Post(()=>filtering?.Complete(new { count=shown.Length }),DispatcherPriority.Background);
            }
            ToggleButton MakeCard(WorkshopVehicle car)
            {
                var files = presence[car.Key];
                var info=catalogActions.Get(car.Key);
                var name=(info.Favorite?"★ ":"")+(info.Name??car.Label);
                ToggleButton Managed(ToggleButton target,Action open,string? location=null){
                    var folder=location??Path.GetDirectoryName(known.GetValueOrDefault(car.Key)?.Guide.Path)??_workshopCatalog.SearchDirectory;
                    var tools=catalogActions.Tools(target,car.Key,car.Label,folder,open,detail:car.DisplayCategory+" · "+car.Id);
                    var content=target.Content as Control;
                    target.Content=null;
                    var stack=new StackPanel();
                    if(content!=null)stack.Children.Add(content);
                    stack.Children.Add(tools);
                    target.Content=stack;
                    return target;
                }
#if ODL_INTEGRATION_007C
                if(!draft.Derive && draft.PendingTemplate==null && draft.ResourceFilter!="Atelier 2D" && StudioKey(car) is { } studioKey){
                    var file=
#if ODL_STUDIO_PRODUCT
                        StudioRegistry.Thumbnail(studioKey);
#else
                        System.IO.Path.Combine(Studio007Start.Pack,studioKey+"-thumb.png");
#endif
                    var studioCard=WorkshopChoice(name,"vehicle",false,()=>{_workshopDraft=null;_ = CreateStudio007(studioKey);},
#if ODL_STUDIO_PRODUCT
                        StudioRegistry.Caption(studioKey),studioThumbnail:file, simulatorIds:[car.Game]);
#else
                        car.Reference?.Car.Manufacturer+" · Assetto Corsa · Édition 3D",studioThumbnail:file);
#endif
                    studioCard.Name="Studio007"+studioKey;
#if ODL_STUDIO_PRODUCT
                    var fromDds=new MenuItem{Header="Partir d’un DDS…"};
                    fromDds.Click+=async (_,_)=>{
                        if(await PickWorkshopFile("Texture DDS · "+car.Label,DdsFiles) is not { } path || _workshopDraft!=draft)return;
                        _workshopDraft=null;
                        await CreateStudio007(studioKey);
                        if(_studio007?.Car.Key==studioKey)await ImportFilesAsync([path],true);
                    };
                    studioCard.ContextMenu=new ContextMenu{Items={fromDds}};
                    ToolTip.SetTip(studioCard,car.Label+" · Clic droit pour partir d’un DDS");
#endif
                    return Managed(studioCard,()=>{_workshopDraft=null;_ = CreateStudio007(studioKey);},Path.GetDirectoryName(file));
                }
#endif
                var detail = car.DisplayCategory + " · " + (files.HasUvQualification ? "Modèle 3D · UV Match contrôlé"
                    : files.HasSurfaceMatch ? "Modèle 3D · transfert UV mesuré"
                    : files.HasModel ? "Modèle 3D associé · recette UV non qualifiée"
                    : files.HasUv ? "Gabarit détecté · à vérifier" : "Guide à importer");
                var thumb = draft.Entries.GetValueOrDefault(car.Key)?.Thumbnail ?? known.GetValueOrDefault(car.Key)?.Thumbnail;
                var card = WorkshopChoice(name, "vehicle", car.Key == draft.Vehicle?.Key, () => ChooseCar(car),
                    draft.Destination!=null ? car.DisplayCategory : detail + "\n" + (selectedGame.Id == "acevo" ? AceEvoGarage.CatalogStatus(car.Id, evoCars) : car.ExportStatus), thumb, simulatorIds:[car.Game]);
#if ODL_INTEGRATION_007C
                if(draft.Destination==null && card.Content is StackPanel items)items.Children.Add(WorkshopSecondary(files.HasModel?"Aperçu 3D associé":"2D"));
#endif
                return Managed(card,()=>ChooseCar(car));
            }
            search.TextChanged += (_, _) => FilterVehicles();
            brand.TextChanged += (_, _) => FilterVehicles();
            allCategories.IsCheckedChanged += (_, _) => FilterVehicles();
            if (evoPicker != null)
            {
                var picker = evoPicker;
                picker.PropertyChanged += (_, change) =>
                {
                    if (change.Property != ItemsControl.ItemsSourceProperty) return;
                    evoCars = picker.Items.OfType<AceEvoGarage.SavedCar>().ToArray();
                    vehicleDeck.InvalidateCars();
                    FilterVehicles();
                };
            }
            search.KeyDown += (_, e) =>
            {
                if (e.Key is Key.Down or Key.Enter && vehicleFocus==vehicleDeck && vehicleDeck.FocusCar()) e.Handled = true;
            };
            vehicleDeck.CreateCard=MakeCard;
            UpdateAvailability();
            catalogActions.RestoreButton(availability);
            FilterVehicles();
            var provenance = snapshot.CoverageNote == null ? "" : " · " + snapshot.CoverageNote;
            var source = WorkshopSecondary($"{snapshot.Version} · {snapshot.AsOf} · {Count(allGroups.Length, "catégorie")} · "
                + Count(allGroups.Sum(group => group.Cars.Length), "entrée") + provenance);
            if (draft.Destination==null) page.Children.Add(source);
            if (selectedGame.Id == "ac")
            {
                var rescan = WorkshopButton("Actualiser les voitures", async () =>
                {
                    try
                    {
#if ODL_STUDIO_PRODUCT
                        await StudioRegistry.EnsureIndex(force:true);
#endif
                        await RunLiveryIo(()=>{AcGarage.Refresh(AcGarage.Current.Root);return true;});
                        if(_workshopDraft==draft && draft.Game==selectedGame)RenderWorkshopCreation();
                    }
                    catch(Exception error){await ShowMessage("Catalogue",error.Message);}
                });
                page.Children.Add(LiveryRow(rescan, WorkshopButton("Choisir le dossier du jeu…", async () =>
                {
                    if (await PickLiveryDirectory("Dossier d’Assetto Corsa (2014)") is not { } root) return;
                    try
                    {
                        AcGarage.CheckRoot(root);
                        await RunLiveryIo(()=>{AcGarage.Refresh(root);return true;});
                        if(_workshopDraft!=draft || draft.Game!=selectedGame)return;
                        draft.Vehicle = null;
                        draft.Category = null;
                        RenderWorkshopCreation();
                    }
                    catch (Exception ex) { await ShowMessage(selectedGame.Name, ex.Message); }
                })));
            }
            if (draft.Destination==null && selectedGame.Id is ("iracing" or "acevo"))
            {
                var extras = new StackPanel { Spacing = 8 };
                var category = WorkshopSelectionField("Catégorie du véhicule", "");
                var id = WorkshopSelectionField("Identifiant exact de la voiture", "");
                void OpenCustomCar() => ChooseCar(WorkshopCatalog.Resolve(selectedGame.Id, category.Text!.Trim(), id.Text!.Trim()));
                var open = WorkshopButton("Ouvrir les ressources", OpenCustomCar);
                void UpdateCustom() => open.IsEnabled = !string.IsNullOrWhiteSpace(category.Text) && !string.IsNullOrWhiteSpace(id.Text);
                category.TextChanged += (_, _) => UpdateCustom();
                id.TextChanged += (_, _) => UpdateCustom();
                UpdateCustom();
                extras.Children.Add(LiveryRow(category, id, open));
                page.Children.Add(new Expander { Header = "Ajouter un véhicule hors catalogue", Content = extras });
            }
        }
        page.Children.Add(WorkshopButton("Annuler", () =>
        {
            if (draft.Destination is {} picker) picker.Close(false);
            else if (_workshopEditorOpened) ResumeWorkshopEditor();
            else ShowWorkshopHome();
        }));
        var view = WorkshopScreen("Véhicules", page);
        SetWorkshopScreen(view);
        Dispatcher.UIThread.Post(()=>{
            if(!ReferenceEquals(draft.Destination?.Content ?? WorkshopStartContent.Content,view))return;
            change?.Complete(new {game=draft.Game?.Id});
            timing?.Complete(new {game=draft.Game?.Id});
        },DispatcherPriority.Background);
        Control? FocusTarget() => draft.Step switch
        {
            2 => vehicleFocus,
            1 => categoryFocus,
            _ => DeckChoices(games).FirstOrDefault(card => card.IsChecked == true)
                ?? DeckChoices(games).FirstOrDefault()
        };
        Dispatcher.UIThread.Post(() =>
        {
            if (!ReferenceEquals(draft.Destination?.Content ?? WorkshopStartContent.Content, view) || FocusTarget() is not { } focus) return;
            focus.BringIntoView();
            if(focus is VehicleRows rows)rows.FocusCar();
            else focus.Focus(NavigationMethod.Tab);
            Dispatcher.UIThread.Post(() =>
            {
                if (ReferenceEquals(draft.Destination?.Content ?? WorkshopStartContent.Content, view) && FocusManager?.GetFocusedElement() == null)
                    FocusTarget()?.Focus(NavigationMethod.Tab);
            }, DispatcherPriority.Background);
        }, DispatcherPriority.Loaded);

        void AddSection(string title, Control content)
        {
            var section = new StackPanel { Spacing = 10, Children = { WorkshopHeading(title, 23), content } };
            var panel = WorkshopPanel(section, 14);
            panel.Classes.Add("workshop-selection-section");
            page.Children.Add(panel);
        }

        void ChooseCategory(string category)
        {
            if (draft.Category != category)
            {
                draft.Category = category;
                draft.Vehicle = null;
                draft.VehicleSearch = "";
                draft.SearchAllCategories = false;
            }
            draft.Step = 2;
            RenderWorkshopCreation();
        }

        void ChooseCar(WorkshopVehicle car)
        {
            if (draft.Vehicle?.Key != car.Key) draft.DeliveryIssue = null;
            draft.Category = car.Reference?.Class.Id ?? car.Category;
            draft.Family = car.Reference?.Class.Family;
            draft.Vehicle = car;
            draft.Step = 3;
            if (draft.Destination is {} destination)
            {
                destination.Close(true);
                return;
            }
            RenderWorkshopCreation();
        }
    }

    private static bool MatchesWorkshopSearch(WorkshopVehicle car, IEnumerable<string> terms,string? customName=null)
    {
        var words = $"{customName} {car.Label} {car.Id} {car.DisplayCategory} {car.Reference?.Car.Model}";
        return terms.All(term => SearchContains(words, term));
    }

    private static bool SearchContains(string text, string query) => CultureInfo.InvariantCulture.CompareInfo.IndexOf(text, query,
        CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;

    private static string Count(int count, string unit) => $"{count} {unit}{(count == 1 ? "" : "s")}";

    private static TextBox WorkshopSelectionField(string label, string value)
    {
        var field = new TextBox { PlaceholderText = label, Text = value, Width = 340, FontSize = 16, MaxLength = 128, MinHeight = 42 };
        AutomationProperties.SetName(field, label);
        return field;
    }

    private static IEnumerable<ToggleButton> DeckChoices(Panel grid) => grid.Children
        .Select(child => child is StackPanel entry ? entry.Children.OfType<ToggleButton>().FirstOrDefault() : child as ToggleButton)
        .OfType<ToggleButton>();

    private static (Grid Host, UniformGrid Cards) WorkshopDeck(double targetWidth, int maxColumns, double? maxWidth = null)
    {
        var grid = new UniformGrid { HorizontalAlignment = HorizontalAlignment.Left };
        var host = new Grid { Children = { grid } };
        host.SizeChanged += (_, e) =>
        {
            grid.Width = Math.Min(e.NewSize.Width, maxWidth ?? targetWidth * maxColumns);
            grid.Columns = Math.Clamp((int)(e.NewSize.Width / targetWidth), 1, maxColumns);
        };
        grid.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            var cards = DeckChoices(grid).Where(card => card.IsEnabled).ToArray();
            if (e.Source is not ToggleButton current) return;
            var index = Array.IndexOf(cards, current);
            if (index < 0) return;
            var next = e.Key switch
            {
                Key.Left => index - 1, Key.Right => index + 1, Key.Up => index - grid.Columns,
                Key.Down => index + grid.Columns, Key.Home => 0, Key.End => cards.Length - 1, _ => -1
            };
            if (next >= 0 && next < cards.Length) e.Handled = cards[next].Focus(NavigationMethod.Directional);
        });
        return (host, grid);
    }

    private static readonly System.Threading.SemaphoreSlim ThumbnailSlots=new(3);
    private static ToggleButton WorkshopChoice(string label, string icon, bool selected, Action choose,
        string? detail = null, WorkshopAsset? thumbnail = null, bool compact = false,string? studioThumbnail=null,
        bool largePreview=false, System.Collections.Generic.IEnumerable<string>? simulatorIds=null)
    {
        var caption = new StackPanel { Spacing = 3 };
        if (simulatorIds != null) caption.Children.Add(SimulatorIdentity(simulatorIds, icon == "image"));
        caption.Children.Add(WorkshopHeading(label, compact ? 15 : 17));
        if (detail != null) caption.Children.Add(WorkshopSecondary(detail));
        var pictogram = new OpenDarkIcon
        {
            Key = icon, Width = compact ? 20 : 28, Height = compact ? 20 : 28,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        var image = new Image { Height = largePreview?148:58, Stretch = Stretch.Uniform,
            HorizontalAlignment = largePreview?HorizontalAlignment.Center:HorizontalAlignment.Left };
        if(largePreview)pictogram.Height=148;
        image.IsVisible = false;
        Control content;
        if (compact)
        {
            var row = new Grid { ColumnDefinitions = new("28,*"), Children = { pictogram, caption } };
            Grid.SetColumn(caption, 1);
            content = row;
        }
        else if (icon == "image" && simulatorIds != null)
        {
            caption.Spacing = 6;
            var face = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 10 };
            face.Children.Add(caption);
            if (studioThumbnail != null)
            {
                image.Width = image.Height = 76;
                Grid.SetColumn(image, 1);
                face.Children.Add(image);
            }
            content = face;
        }
        else content = new StackPanel { Spacing = 6, Children = { pictogram, image, caption } };
        var card = new ToggleButton
        {
            Classes = { "workshop-choice" }, IsChecked = selected, Content = content, VerticalAlignment = VerticalAlignment.Stretch
        };
        if (compact) card.Classes.Add("workshop-compact-choice");
        AutomationProperties.SetName(card, label);
        if (detail != null) AutomationProperties.SetHelpText(card, detail);
        card.Click += (_, _) => choose();
        if (thumbnail != null || studioThumbnail!=null)
        {
            System.Threading.CancellationTokenSource? active=null;
            card.AttachedToVisualTree += async (_, _) =>
            {
                using var request=new System.Threading.CancellationTokenSource();
                active=request;
                try
                {
                    await ThumbnailSlots.WaitAsync(request.Token);
                    Bitmap? decoded;
                    try
                    {
                        decoded=await System.Threading.Tasks.Task.Run(()=>
                        {
                            if(thumbnail!=null && !thumbnail.Matches())return null;
                            using var stream=File.OpenRead(studioThumbnail??thumbnail!.Path);
                            return Bitmap.DecodeToWidth(stream,300);
                        },request.Token);
                    }
                    finally { ThumbnailSlots.Release(); }
                    if(decoded==null)return;
                    if(request.IsCancellationRequested){decoded.Dispose();return;}
                    image.Source=decoded;
                    image.IsVisible = true;
                    pictogram.IsVisible = false;
                }
                catch(OperationCanceledException) when(request.IsCancellationRequested) { }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException
                    or InvalidOperationException or NotSupportedException) { }
                finally { if(active==request)active=null; }
            };
            card.DetachedFromVisualTree += (_, _) =>
            {
                active?.Cancel();
                (image.Source as Bitmap)?.Dispose();
                image.Source = null;
                image.IsVisible = false;
                pictogram.IsVisible = true;
            };
        }
        return card;
    }

}
