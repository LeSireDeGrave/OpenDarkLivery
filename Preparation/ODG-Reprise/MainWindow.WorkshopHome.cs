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
        Add("Récents", "list", ShowWorkshopRecent);
        Add("Véhicules", "vehicle", () => BeginWorkshopCreation(false));
        Add("Ressources", "image", ShowWorkshopResourceLibrary);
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
        if (active == "Accueil") scroll.Classes.Add("workshop-home-canvas");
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
        _workshopDraft = null;
        var main = new StackPanel { Spacing = 12 };
        main.Children.Add(HomeCardRow("workshop-home-main",
            HomeCard("Créer pour une voiture", "vehicle", () => BeginWorkshopCreation(false), primary: true),
            HomeCard("Créer un design libre", "pen-nib", async () => await NewProjectAsync()),
            HomeCard("Ouvrir un projet .odl", "folder-open", async () => await OpenWorkshopPicker())));
        var advancedHeading = WorkshopHeading("Création avancée et importation", 14);
        advancedHeading.Margin = new Thickness(0, 0, 0, 3);
        main.Children.Add(advancedHeading);
        main.Children.Add(HomeCardRow("workshop-home-advanced",
            HomeCard("Importer un modèle 3D", "cube", async () => await ChooseStudioModel(), "OBJ, GLB, glTF"),
            HomeCard("AutoMesh", "scan", async () => await ReconstructFromStandaloneUv(), "Reconstruire en 3D"),
            HomeCard("Model Finder", "search", async () =>
            {
                if (await FindVehicleModel() is { } asset)
                    await ShowStudioModelBinding(asset.Path, null, null, null, asset);
            }, "Banques de modèles"),
            HomeCard("ODL Connect", "arrows-opposite", async () => await ShowConnectAsync(), "Import Blender"),
            HomeCard("Importer un gabarit", "landscape", async () =>
            {
                if (await PickWorkshopFile("Ouvrir un PSD ou XCF", LayeredFiles) is { } source)
                    await OpenLayeredArtworkAsync(source);
            }, "PSD / XCF")));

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
        var page = new Border { Classes = { "workshop-home-panel" }, Child = main };
        SetWorkshopScreen(WorkshopScreen("Accueil", page), isHome: true);
    }

    private static Grid HomeCardRow(string style, params Button[] cards)
    {
        var row = new Grid { Classes = { style }, ColumnSpacing = 8 };
        for (var i = 0; i < cards.Length; i++)
        {
            row.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            Grid.SetColumn(cards[i], i);
            row.Children.Add(cards[i]);
        }
        return row;
    }

    private static Button HomeCard(string title, string icon, Action click, string? detail = null, bool primary = false)
    {
        var card = LiveryButton(title, click);
        var advanced = detail != null;
        card.Classes.Add("workshop-home-card");
        if (advanced) card.Classes.Add("advanced");
        if (primary) card.Classes.Add("primary");
        var size = advanced ? 22 : 20;
        var heading = WorkshopHeading(title, advanced ? 14 : 16);
        heading.TextAlignment = advanced ? TextAlignment.Center : TextAlignment.Left;
        if (advanced) heading.LineHeight = 20;
        var face = new StackPanel { Spacing = advanced ? 9 : 8, IsHitTestVisible = false };
        face.Children.Add(new OpenDarkIcon
        {
            Key = icon, Width = size, Height = size,
            HorizontalAlignment = advanced ? HorizontalAlignment.Center : HorizontalAlignment.Left
        });
        face.Children.Add(heading);
        if (detail != null)
        {
            var description = WorkshopSecondary(detail);
            description.FontSize = 14;
            description.LineHeight = 18;
            description.TextAlignment = TextAlignment.Center;
            face.Children.Add(description);
            AutomationProperties.SetHelpText(card, detail);
        }
        card.Content = face;
        AutomationProperties.SetName(card, title);
        return card;
    }

    private async Task OpenWorkshopPicker()
    {
        if (await PickOdlPathAsync(false, null) is { } path) await OpenOdlProjectAsync(path);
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

    private void ShowWorkshopResourceLibrary()
    {
        const string name = "Ressources";
        var page = WorkshopPage();
        page.Children.Add(WorkshopHeading(name, 36));
        page.Children.Add(WorkshopButton("Dossier des gabarits…", async () =>
        {
            try
            {
                if (await PickLiveryDirectory("Dossier des gabarits de véhicules") is not { } path) return;
                _workshopCatalog.SetSearchDirectory(path);
                ShowWorkshopResourceLibrary();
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
            group.Children.Add(WorkshopButton("Rechercher pour une voiture",
                () => BeginWorkshopCreation(false, profile)));
            groups.Children.Add(WorkshopPanel(group, 14));
        }
        page.Children.Add(groups);
        SetWorkshopScreen(WorkshopScreen(name, page));
    }
}
