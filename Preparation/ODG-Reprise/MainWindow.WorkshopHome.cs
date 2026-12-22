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
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;
using Rectangle = Avalonia.Controls.Shapes.Rectangle;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private static readonly string[] WorkshopSteps = ["Jeu", "Catégorie", "Voiture", "Ressources", "Atelier"];

    private Control CreateWorkshopNavigation(string active, bool compact = false)
    {
        var menu = new StackPanel { Spacing = 8, Margin = new Thickness(compact ? 5 : 12, 22, compact ? 5 : 12, 18) };
        var artwork = new Rectangle
        {
            Width = compact ? 40 : 156,
            Height = compact ? 16 : 52
        };
        artwork.Bind(Rectangle.FillProperty, new DynamicResourceExtension(compact ? "WorkshopBrandCompact" : "WorkshopBrandFull"));
        AutomationProperties.SetName(artwork, "ODL — Livery Studio");
        var brand = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, compact ? 6 : 16),
            Padding = compact ? new Thickness(2, 5) : new Thickness(6, 8),
            CornerRadius = new CornerRadius(5),
            Child = artwork
        };
        brand.Bind(Border.BackgroundProperty, new DynamicResourceExtension("WorkshopBrandBacking"));
        menu.Children.Add(brand);

        Add("Accueil", "globe", ShowWorkshopHome);
        Add("Bibliothèque", "library", ShowWorkshopLibrary);
        Add("Pilotes et équipes", "finish-flag", ShowCrewHome);
        Add("Récents", "list", ShowWorkshopRecent);
        Add("Véhicules", "vehicle", () => BeginWorkshopCreation(false));
        Add("Gabarits UV", "image", ShowWorkshopResourceLibrary);
#if ODL_STUDIO_PRODUCT
        Add("Modèles 3D", "vehicle", ()=>ShowStudioLibrary());
#endif
        if (_workshopEditorOpened) Add("Atelier", "palette", ResumeWorkshopEditor);
        var border = new Border { Classes = { "workshop-rail" }, Child = new ScrollViewer { Content = menu } };
        return border;

        void Add(string label, string icon, Action click)
        {
            var button = WorkshopButton(label, click, major: label == active);
            button.Classes.Add("workshop-nav");
            var strip = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 9 };
            strip.Children.Add(new OpenDarkIcon { Key = icon, Width = 18, Height = 18 });
            if (compact) button.Padding = new Thickness(10);
            else strip.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
            button.Content = strip;
            AutomationProperties.SetName(button, label);
            ToolTip.SetTip(button, label);
            menu.Children.Add(button);
        }
    }

    private Control WorkshopScreen(string active, Control page)
    {
        var frame = new Grid { ColumnDefinitions = new("210,*") };
        var nav = new ContentControl();
        var scroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = page
        };
        if (_workshopDraft?.Destination != null) return scroll;
        frame.Children.Add(nav);
        Grid.SetColumn(scroll, 1);
        frame.Children.Add(scroll);
        bool? wasCompact = null;
        void Fit(double width)
        {
            var compact = width is > 0 and < 1024;
            if (compact != wasCompact)
            {
                wasCompact = compact;
                nav.Content = CreateWorkshopNavigation(active, compact);
            }
            frame.ColumnDefinitions[0].Width = new GridLength(compact ? 56 : Math.Clamp(width * .11, 196, 248));
        }
        frame.SizeChanged += (_, e) => Fit(e.NewSize.Width);
        Fit(Bounds.Width);
        return frame;
    }

    private StackPanel WorkshopPage(double spacing = 16) => new()
    {
        Margin = new Thickness(22, 20), Spacing = spacing,
        HorizontalAlignment = HorizontalAlignment.Stretch
    };

    private static TextBlock WorkshopSecondary(string text)
    {
        var label = LiveryLabel(text);
        label.FontSize = 15;
        label.Bind(TextBlock.ForegroundProperty, new DynamicResourceExtension("SecondaryTextBrush"));
        return label;
    }

    private static Control WorkshopProgress(int? active = null, Action<int>? navigate = null)
    {
        var strip = new WrapPanel { Orientation = Orientation.Horizontal };
        for (var i = 0; i < WorkshopSteps.Length; i++)
        {
            var index = i;
            var label = $"{i + 1}   {WorkshopSteps[i]}";
            if (navigate != null && i < active)
            {
                var step = WorkshopButton(label, () => navigate(index));
                step.Margin = new Thickness(0, 0, 6, 4);
                strip.Children.Add(step);
            }
            else
            {
                var item = new Border
                {
                    Padding = new Thickness(12, 9), Margin = new Thickness(0, 0, 6, 4),
                    CornerRadius = new CornerRadius(5), Child = WorkshopHeading(label, 15)
                };
                if (active == i) item.Classes.Add("workshop-current-step");
                strip.Children.Add(item);
            }
            if (i != WorkshopSteps.Length - 1)
            {
                var arrow = WorkshopSecondary("›");
                arrow.Margin = new Thickness(0, 10, 8, 3);
                strip.Children.Add(arrow);
            }
        }
        return strip;
    }

    private void ShowWorkshopHome()
    {
        if (!_workshopEditorOpened && _workshopDraft != null &&
            _workshops.Pages.FirstOrDefault(p => p != this && p.IsHomePage) is { } home)
        {
            _previousWorkshop = home;
            OdlLastOperation = CloseCurrentDocumentAsync();
            return;
        }
        _workshopDraft = null;
        if (!_workshopEditorOpened) _skipWorkshopHome = false;
        var page = WorkshopPage();
        var heading = new StackPanel { Spacing = 4 };
        heading.Children.Add(WorkshopHeading("Atelier de création de livrées", 17));
        heading.Children.Add(WorkshopHeading("OpenDarkLivery", 45));
        var received = WorkshopButton("J’ai une livrée", async () => await OpenReceivedLivery());
        received.Name = "ReceivedLivery";
        var receivedLabel = new TextBlock { Text = "J’ai une livrée", VerticalAlignment = VerticalAlignment.Center };
        receivedLabel.Bind(TextBlock.ForegroundProperty, new DynamicResourceExtension("PrimaryTextBrush"));
        received.Content = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 7, Children =
            {
                new OpenDarkIcon { Key = "import", Width = 17, Height = 17 },
                receivedLabel
            }
        };
        AutomationProperties.SetName(received, "J’ai une livrée");
        ToolTip.SetTip(received, "LMU · customskin.tga, régions ou ZIP. AMS2 · DDS, XML ou ZIP. Rally · ZIP, livery.json ou carrosserie. AC EVO · ZIP, external_livery.json ou EXT_Skin_C.png. Assetto Corsa 2014 · ZIP, ui_skin.json ou DDS reconnu. PMR · ZIP natif de livrée. Dépôt du dossier pour LMU, Rally, EVO et AC 2014.");
        received.HorizontalAlignment = HorizontalAlignment.Right;
        received.VerticalAlignment = VerticalAlignment.Center;
        var banner = new Grid { ColumnDefinitions = new("*,Auto"), RowDefinitions = new("Auto,Auto") };
        Grid.SetColumn(received, 1);
        banner.Children.Add(heading);
        banner.Children.Add(received);
        banner.SizeChanged += (_, e) =>
        {
            var wrap = e.NewSize.Width < 620;
            Grid.SetColumn(received, wrap ? 0 : 1);
            Grid.SetRow(received, wrap ? 1 : 0);
        };
        page.Children.Add(new Border { Child = banner, Classes = { "workshop-hero" }, Padding = new Thickness(24, 20) });

        var body = new Grid { ColumnDefinitions = new("*,16,326"), RowDefinitions = new("Auto,Auto") };
        var main = new StackPanel { Spacing = 13 };
        var cards = new UniformGrid { Columns = 3, Classes = { "workshop-home-main" } };
        cards.Children.Add(ActionCard("Créer une livrée", "Sélectionnez un véhicule et son gabarit pour commencer votre création.",
            "shapes", () => BeginWorkshopCreation(false), true));
        cards.Children.Add(ActionCard("Créer un design libre", "Dessinez un motif vectoriel que vous pourrez appliquer à une voiture.",
            "path", async () => await (_workshopEditorOpened ? NewWorkshopTab() : this).NewProjectAsync()));
        cards.Children.Add(ActionCard("Ouvrir un projet ou une texture", "Reprenez un projet ODL, une texture DDS ou un dessin PSD ou XCF.",
            "import", async () => await OpenWorkshopPicker()));
        main.Children.Add(cards);
        var advancedHeading = WorkshopHeading("Création avancée et importation", 14);
        advancedHeading.Margin = new Thickness(0, 0, 0, 3);
#if ODL_INTEGRATION_007A
        AddStudio007Cards(main);
#endif
        main.Children.Add(advancedHeading);
        var advancedCards = new List<Button>();
#if ODL_STUDIO_PRODUCT
        advancedCards.Add(HomeCard("Importer des véhicules", "cube",
            async () => await (_workshopEditorOpened ? NewWorkshopTab() : this).ImportVehicles(false), "OBJ, GLB, glTF"));
#endif
#if ODL_STUDIO_3D
        if (Studio3dEnabled) advancedCards.AddRange([
#if !ODL_STUDIO_PRODUCT
            HomeCard("Importer un modèle 3D", "cube", async () => await ChooseStudioModel(), "OBJ, GLB, glTF"),
#endif
            HomeCard("AutoMesh", "scan", async () => await ReconstructFromStandaloneUv(), "Reconstruire en 3D"),
            HomeCard("Model Finder", "search", async () =>
            {
                if (await FindVehicleModel() is { } asset)
                    await ShowStudioModelBinding(asset.Path, null, null, null, asset);
            }, "Banques de modèles"),
            HomeCard("ODL Connect", "arrows-opposite", async () => await ShowConnectAsync(), "Import Blender")]);
#endif
        advancedCards.Add(HomeCard("Importer un gabarit", "landscape", async () =>
            {
                if (await PickWorkshopFile("Ouvrir un PSD ou XCF", LayeredFiles) is { } source)
                    await OpenLayeredArtworkAsync(source);
            }, "PSD / XCF"));
        main.Children.Add(HomeCardRow("workshop-home-advanced", advancedCards.ToArray()));

        var steps = new Grid { Classes = { "workshop-home-steps" }, ColumnDefinitions = new("Auto,*,Auto,*,Auto,*,Auto,*,Auto") };
        for (var i = 0; i < WorkshopSteps.Length; i++)
        {
            var step = new TextBlock { Text = $"{i + 1}. {WorkshopSteps[i]}", FontSize = 14 };
            Grid.SetColumn(step, 2 * i);
            steps.Children.Add(step);
        }
        main.Children.Add(new Border
        {
            Classes = { "workshop-home-guide" },
            Child = new StackPanel { Spacing = 12, Children = { WorkshopHeading("Parcours guidé", 16), steps } }
        });

        var collections = new UniformGrid { Columns = 2 };
        var recent = new StackPanel { Spacing = 7 };
        recent.Children.Add(WorkshopHeading("Projets récents", 20));
        WorkshopTiming.Startup?.Mark("recentsStart");
        AddWorkshopRecents(recent, 3);
        WorkshopTiming.Startup?.Mark("recentsEnd");
        recent.Children.Add(WorkshopButton("Voir tous les récents", ShowWorkshopRecent));
        var games = new StackPanel { Spacing = 7 };
        games.Children.Add(WorkshopHeading("Bibliothèque des jeux", 20));
        var gameCards = new UniformGrid { Columns = 2 };
        WorkshopTiming.Startup?.Mark("gamesStart");
        foreach (var game in LiveryGames.Profiles)
        {
            var entry = WorkshopButton(game.Name, () => BeginWorkshopCreation(false, game));
            entry.Classes.Add("workshop-game");
            entry.Margin = new Thickness(0, 0, 5, 5);
            ToolTip.SetTip(entry, game.Status);
            gameCards.Children.Add(entry);
        }
        games.Children.Add(gameCards);
        WorkshopTiming.Startup?.Mark("gamesEnd");
        collections.Children.Add(WorkshopPanel(recent, 13));
        var gamesCard = WorkshopPanel(games, 13);
        gamesCard.Margin = new Thickness(7, 0, 0, 0);
        collections.Children.Add(gamesCard);
        main.Children.Add(collections);
        body.Children.Add(main);

        var help = new StackPanel { Spacing = 12 };
        help.Children.Add(WorkshopHeading("Créer une livrée", 20));
        help.Children.Add(WorkshopSecondary("Choisissez un véhicule. ODL recherche les gabarits et associations déjà connus."));
        help.Children.Add(new Separator());
        help.Children.Add(WorkshopHeading("Disponibilité des ressources", 15));
        if (Studio3dEnabled) AddStatus("UV + 3D compatible", "Le guide et le modèle autorisé sont associés et vérifiés.");
        AddStatus(Studio3dEnabled ? "UV seulement" : "Gabarit UV", "Le gabarit permet de dessiner et de préparer l'export.");
        AddStatus("Ressources à importer", "Un guide PNG compatible est requis.");
        help.Children.Add(WorkshopButton("Démarrer la création", () => BeginWorkshopCreation(false), true));
        if (_workshopEditorOpened) help.Children.Add(WorkshopButton("Revenir au projet en cours", ResumeWorkshopEditor));
        help.Children.Add(WorkshopButton(WindowUx.Text("Extensions.Title"), () => OpenPluginManager()));
        var context = WorkshopPanel(help, 15);
        Grid.SetColumn(context, 2);
        body.Children.Add(context);
        page.Children.Add(body);
        body.SizeChanged += (_, e) =>
        {
            var width = e.NewSize.Width;
            var narrow = width < 1010;
            Grid.SetRow(context, narrow ? 1 : 0);
            Grid.SetColumn(context, narrow ? 0 : 2);
            context.Margin = narrow ? new Thickness(0, 12, 0, 0) : default;
            body.ColumnDefinitions[1].Width = new GridLength(narrow ? 0 : 16);
            var contextWidth = narrow ? 0 : Math.Clamp(width * .23, 300, 435);
            body.ColumnDefinitions[2].Width = new GridLength(contextWidth);
            var mainWidth = width - contextWidth;
            cards.Columns = mainWidth < 650 ? 1 : 3;
            collections.Columns = mainWidth < 620 ? 1 : 2;
        };
        SetWorkshopScreen(WorkshopScreen("Accueil", page), isHome: true);

        void AddStatus(string title, string detail)
        {
            help.Children.Add(new StackPanel { Spacing = 3, Children = { WorkshopHeading(title, 13), WorkshopSecondary(detail) } });
        }
    }

    private static Button ActionCard(string title, string detail, string icon, Action click, bool major = false)
    {
        var card = WorkshopButton(title, click, major);
        card.Classes.Add("workshop-action");
        card.Margin = new Thickness(0, 0, 8, 0);
        card.Content = new StackPanel
        {
            Spacing = 6, Children =
            {
                new OpenDarkIcon { Key = icon, Width = 28, Height = 28, HorizontalAlignment = HorizontalAlignment.Left },
                WorkshopHeading(title, 22), new TextBlock { Text = detail, FontSize = 16, TextWrapping = Avalonia.Media.TextWrapping.Wrap }
            }
        };
        AutomationProperties.SetName(card, title);
        return card;
    }

    private static Grid HomeCardRow(string style, params Button[] cards)
    {
        var row = new Grid { Classes = { style }, ColumnSpacing = 8, RowSpacing = 8 };
        foreach (var card in cards) row.Children.Add(card);
        var columns = 0;
        Fit(cards.Length);
        row.SizeChanged += (_, e) => Fit(Math.Clamp((int)(e.NewSize.Width + 8) / 128, 1, cards.Length));
        return row;

        void Fit(int count)
        {
            if (count == columns) return;
            columns = count;
            row.ColumnDefinitions.Clear();
            row.RowDefinitions.Clear();
            for (var i = 0; i < columns; i++) row.ColumnDefinitions.Add(new(GridLength.Star));
            for (var i = 0; i < (cards.Length + columns - 1) / columns; i++) row.RowDefinitions.Add(new(GridLength.Star));
            for (var i = 0; i < cards.Length; i++)
            {
                Grid.SetColumn(cards[i], i % columns);
                Grid.SetRow(cards[i], i / columns);
            }
        }
    }

    private static Button HomeCard(string title, string icon, Action click, string detail)
    {
        var card = LiveryButton(title, click);
        card.Classes.Add("workshop-home-card");
        card.Classes.Add("advanced");
        var heading = WorkshopHeading(title, 14);
        heading.TextAlignment = TextAlignment.Center;
        heading.LineHeight = 20;
        var face = new StackPanel { Spacing = 9, IsHitTestVisible = false };
        face.Children.Add(new OpenDarkIcon
        {
            Key = icon, Width = 22, Height = 22,
            HorizontalAlignment = HorizontalAlignment.Center
        });
        face.Children.Add(heading);
        var description = WorkshopSecondary(detail);
        description.FontSize = 14;
        description.LineHeight = 18;
        description.TextAlignment = TextAlignment.Center;
        face.Children.Add(description);
        AutomationProperties.SetHelpText(card, detail);
        card.Content = face;
        AutomationProperties.SetName(card, title);
        return card;
    }

    private async Task OpenWorkshopPicker()
    {
        await OpenProjectAsync();
    }

    private void AddWorkshopRecents(Panel panel, int limit)
    {
        var files = _recentFiles.Files.Where(path => string.Equals(Path.GetExtension(path), ".odl", StringComparison.OrdinalIgnoreCase)
            && File.Exists(path)).Take(limit).ToArray();
        foreach (var path in files)
        {
            var name = Path.GetFileNameWithoutExtension(path);
            var button = WorkshopButton(name, async () => await OpenOdlProjectAsync(path));
            button.Classes.Add("workshop-entry");
            var row = new Grid { ColumnDefinitions = new("28,*") };
            row.Children.Add(new OpenDarkIcon { Key = "list", Width = 19, Height = 19, VerticalAlignment = VerticalAlignment.Center });
            var info = new StackPanel { Spacing = 2 };
            info.Children.Add(WorkshopHeading(name, 14));
            var changedAt = File.GetLastWriteTime(path);
            info.Children.Add(WorkshopSecondary("Projet .odl · " + changedAt.ToString("g", CultureInfo.CurrentCulture)));
            Grid.SetColumn(info, 1);
            row.Children.Add(info);
            button.Content = row;
            AutomationProperties.SetName(button, name);
            ToolTip.SetTip(button, path);
            panel.Children.Add(button);
        }
        if (files.Length == 0) panel.Children.Add(WorkshopSecondary("Aucun projet ODL récent."));
    }

    private void ShowWorkshopRecent()
    {
        var page = WorkshopPage();
        page.Children.Add(WorkshopHeading("Projets récents", 36));
        var entries = new StackPanel { Spacing = 7 };
        AddWorkshopRecents(entries, 30);
        page.Children.Add(WorkshopPanel(entries));
        SetWorkshopScreen(WorkshopScreen("Récents", page));
    }

    private void ShowWorkshopLibrary()
    {
        var page = WorkshopPage();
        page.Children.Add(WorkshopHeading("Bibliothèque de projets", 36));
        page.Children.Add(WorkshopButton("Choisir un dossier…", async () =>
        {
            try
            {
                if (await PickLiveryDirectory("Bibliothèque de livrées") is not { } path) return;
                _workshopCatalog.SetProjectDirectory(path);
                ShowWorkshopLibrary();
            }
            catch (Exception error) { await OdlMessage("Bibliothèque", error.Message); }
        }));
        if (_workshopCatalog.ProjectDirectory is { } directory && Directory.Exists(directory))
        {
            page.Children.Add(WorkshopSecondary(directory));
            try
            {
                var files = Directory.EnumerateFiles(directory, "*.odl").Take(500).OrderBy(Path.GetFileName).ToArray();
                foreach (var file in files)
                    page.Children.Add(WorkshopButton(Path.GetFileNameWithoutExtension(file), async () => await OpenOdlProjectAsync(file)));
                if (files.Length == 0) page.Children.Add(WorkshopSecondary("Aucun projet .odl dans ce dossier."));
            }
            catch (IOException error) { page.Children.Add(WorkshopSecondary(error.Message)); }
            catch (UnauthorizedAccessException error) { page.Children.Add(WorkshopSecondary(error.Message)); }
        }
        SetWorkshopScreen(WorkshopScreen("Bibliothèque", page));
    }

    private void ShowWorkshopResourceLibrary()=>_ = LoadUvLibrary([]);
    private void ShowSimulatorTemplates()
    {
        const string name = "Gabarits UV";
        var page = WorkshopPage();
        page.Children.Add(WorkshopHeading(name, 36));
        page.Children.Add(WorkshopButton("Dossier des gabarits…", async () =>
        {
            try
            {
                if (await PickLiveryDirectory("Dossier des gabarits de véhicules") is not { } path) return;
                _workshopCatalog.SetSearchDirectory(path);
                await LoadUvLibrary([path]);
            }
            catch (Exception error) { await OdlMessage(name, error.Message); }
        }));
        if (_workshopCatalog.SearchDirectory is { } directory)
            page.Children.Add(WorkshopSecondary(directory));
        var groups = new StackPanel { Spacing = 8 };
        foreach (var profile in LiveryGames.Profiles)
        {
            var group = new StackPanel { Spacing = 7 };
            group.Children.Add(WorkshopHeading(profile.Name, 19));
            group.Children.Add(WorkshopSecondary(profile.Status));
            foreach (var pair in _workshopCatalog.KnownVehicles.Where(item => item.Key.StartsWith(profile.Id + "/", StringComparison.Ordinal)))
                group.Children.Add(WorkshopSecondary(pair.Key.Split('/', 3)[2] + " · " + Path.GetFileName(pair.Value.Guide.Path)));
            group.Children.Add(WorkshopButton("Rechercher un gabarit",
                () => BeginWorkshopCreation(false, profile)));
            groups.Children.Add(WorkshopPanel(group, 14));
        }
        page.Children.Add(groups);
        SetWorkshopScreen(WorkshopScreen(name, page));
    }
}
