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
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private static readonly FilePickerFileType LiveryPng = new("Image PNG") { Patterns = ["*.png"] };
    private static readonly FilePickerFileType LiveryPngOrTga = new("Texture PNG ou TGA") { Patterns = ["*.png", "*.tga"] };
    private Window? _liveryPreview;
    private LiveryObjMesh? _liveryMesh;
    private Guid _liveryMeshDocument;

    private async void OnLiveryHome(object? sender, RoutedEventArgs e)
    {
        var dialog = LiveryDialog("OpenDarkLivery", out var body);
        var create = LiveryButton("Nouvelle livrée", () => dialog.Close("new"));
        var open = LiveryButton("Ouvrir une livrée…", () => dialog.Close("open"));
        var library = LiveryButton("Choisir un dossier de livrées…", () => dialog.Close("library"));
        body.Children.Add(LiveryRow(create, open, library));
        body.Children.Add(LiveryLabel("Projets récents"));
        var recent = new ListBox { MaxHeight = 260, ItemsSource = _recentFiles.Files.Where(
            p => string.Equals(Path.GetExtension(p), ".odl", StringComparison.OrdinalIgnoreCase)).ToArray() };
        body.Children.Add(recent);
        body.Children.Add(LiveryButton("Ouvrir le projet sélectionné", () =>
        {
            if (recent.SelectedItem is string path) dialog.Close(path);
        }));
        switch (await dialog.ShowDialog<string?>(this))
        {
            case "new": await NewLiveryAsync(); break;
            case "open":
                if (await PickOdlPathAsync(false, null) is { } selected) await OpenOdlProjectAsync(selected);
                break;
            case "library": await BrowseLiveryLibrary(); break;
            case { } path: await OpenOdlProjectAsync(path); break;
        }
    }

    private async Task BrowseLiveryLibrary()
    {
        try
        {
            var directory = await PickLiveryDirectory("Bibliothèque de livrées");
            if (directory == null) return;
            var files = Directory.EnumerateFiles(directory, "*.odl").Take(500).OrderBy(Path.GetFileName).ToArray();
            var dialog = LiveryDialog("Bibliothèque de livrées", out var body);
            var list = new ListBox { ItemsSource = files, MaxHeight = 420 };
            body.Children.Add(files.Length == 0 ? LiveryLabel("Aucun projet .odl dans ce dossier.") : list);
            body.Children.Add(LiveryButton("Ouvrir la livrée", () => dialog.Close(list.SelectedItem as string)));
            if (await dialog.ShowDialog<string?>(this) is { } selected) await OpenOdlProjectAsync(selected);
        }
        catch (Exception ex) { await ShowMessage("Bibliothèque de livrées", ex.Message); }
    }

    private async void OnNewLivery(object? sender, RoutedEventArgs e) => await NewLiveryAsync();

    private async Task NewLiveryAsync()
    {
        if (_odlIoBusy || _viewModel?.Document is not Document current) return;
        try
        {
            var dialog = LiveryDialog("Nouvelle livrée", out var body);
            var title = LiveryField(body, "Nom de la livrée", "");
            var games = new ComboBox { ItemsSource = LiveryGames.Profiles, SelectedIndex = 0 };
            body.Children.Add(LiveryLabel("Jeu"));
            body.Children.Add(games);
            var status = LiveryLabel("");
            body.Children.Add(status);
            var classes = new ComboBox { ItemsSource = LmuVehicles.Keys, SelectedIndex = 0 };
            var vehicles = new ComboBox();
            var catalog = new StackPanel { Spacing = 6, Children = { LiveryLabel("Classe"), classes, LiveryLabel("Voiture"), vehicles } };
            body.Children.Add(catalog);
            var rallyVehicle = new ComboBox { ItemsSource = AssettoCorsaRallyProfile.Vehicles, SelectedIndex = 0 };
            var rallyCatalog = new StackPanel { Spacing = 6, Children = { LiveryLabel("Voiture Rally"), rallyVehicle } };
            body.Children.Add(rallyCatalog);
            var custom = new StackPanel { Spacing = 6 };
            var vehicleClass = LiveryField(custom, "Classe", "");
            var vehicle = LiveryField(custom, "Voiture ou identifiant de dossier", "");
            body.Children.Add(custom);
            var customer = new NumericUpDown { Minimum = 0, Maximum = int.MaxValue, Value = 0, FormatString = "0" };
            var customerLabel = LiveryLabel("Identifiant client iRacing");
            body.Children.Add(customerLabel);
            body.Children.Add(customer);
            var guide = new LiveryTexturePicker(this, body, "Guide du template UV (PNG)");
            var existingPaint = new LiveryTexturePicker(this, body, "Peinture LMU de départ (PNG ou TGA, facultative)", allowTga: true);
            var pairHelp = LiveryLabel("Avec customskin.tga, ODL importe aussi customskin_region.tga du même dossier si aucune carte n’est sélectionnée. "
                + "La peinture peut servir de référence si vous n’avez pas choisi de guide.");
            body.Children.Add(pairHelp);
            var regions = new LiveryTexturePicker(this, body, "Carte des régions matériaux (PNG ou TGA)", allowTga: true);
            var overlay = new LiveryTexturePicker(this, body, "Éléments protégés sur fond transparent (PNG)");
            var ready = new CheckBox();
            body.Children.Add(ready);
            var error = LiveryLabel("");
            body.Children.Add(error);
            void UpdateVehicles()
            {
                vehicles.ItemsSource = classes.SelectedItem is string key ? LmuVehicles[key] : Array.Empty<string>();
                vehicles.SelectedIndex = 0;
            }
            void UpdateGame()
            {
                var profile = (LiveryGameProfile)games.SelectedItem!;
                status.Text = profile.Status;
                var lmu = profile.Id == "lmu";
                catalog.IsVisible = lmu;
                rallyCatalog.IsVisible = profile.Id == "acr";
                custom.IsVisible = !lmu && !rallyCatalog.IsVisible;
                customer.IsVisible = customerLabel.IsVisible = profile.Id == "iracing";
                regions.IsVisible = lmu;
                overlay.IsVisible = lmu;
                existingPaint.IsVisible = pairHelp.IsVisible = lmu;
                ready.IsVisible = profile.CanExport && profile.Id != "acevo";
                ready.IsChecked = false;
                ready.Content = LiveryLabel(profile.Id switch
                {
                    "lmu" => "Template de la voiture préparé avec le masque désactivé et Levels appliqué aux éléments livrés.",
                    "ams2" => "J’utilise l’atlas BODY de la Mercedes-AMG GT3 Evo.",
                    "acr" => "J’utilise le guide Body de la voiture Rally sélectionnée.",
                    "iracing" => "J’ai vérifié les options de peinture du template de la voiture.",
                    _ => ""
                });
                if (profile.Id == "ams2" && string.IsNullOrWhiteSpace(vehicle.Text))
                {
                    vehicle.Text = Automobilista2Profile.Vehicle;
                    vehicleClass.Text = "GT3";
                }
                else if (profile.Id != "ams2" && vehicle.Text == Automobilista2Profile.Vehicle)
                {
                    vehicle.Text = "";
                    vehicleClass.Text = "";
                }
            }
            games.SelectionChanged += (_, _) => UpdateGame();
            classes.SelectionChanged += (_, _) => UpdateVehicles();
            UpdateVehicles();
            UpdateGame();

            body.Children.Add(LiveryButton("Créer la livrée", async () =>
            {
                if (games.SelectedItem is not LiveryGameProfile selected || string.IsNullOrWhiteSpace(title.Text))
                {
                    error.Text = "Renseignez un nom, un jeu et un template UV.";
                    return;
                }
                var basePath = selected.Id == "lmu" ? existingPaint.Path : null;
                var referencePath = guide.Path ?? basePath;
                if (referencePath == null)
                {
                    error.Text = "Choisissez un guide UV ou une peinture LMU de départ.";
                    return;
                }
                var id = selected.Id switch
                {
                    "lmu" => vehicles.SelectedItem as string,
                    "acr" => rallyVehicle.SelectedItem as string,
                    _ => vehicle.Text?.Trim()
                };
                var category = selected.Id switch
                {
                    "lmu" => classes.SelectedItem as string,
                    "acr" => "Rallye",
                    _ => vehicleClass.Text?.Trim()
                };
                if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(category))
                {
                    error.Text = "Renseignez une classe et une voiture.";
                    return;
                }
                dialog.IsEnabled = false;
                try
                {
                    var materialPath = selected.Id == "lmu" ? regions.Path ?? CompanionRegion(basePath) : null;
                    var overlayPath = selected.Id == "lmu" ? overlay.Path : null;
                    var inputs = await Task.Run(() =>
                    {
                        var initialPaint = basePath == null ? null : LiveryTextures.ReadReference(basePath);
                        var template = initialPaint != null && referencePath == basePath ? initialPaint : LiveryTextures.ReadPng(referencePath);
                        return (Guide: template, Paint: initialPaint, Region: materialPath == null ? null : LiveryTextures.ReadReference(materialPath),
                            Overlay: overlayPath == null ? null : LiveryTextures.ReadPng(overlayPath));
                    });
                    var g = inputs.Guide;
                    if (new[] { inputs.Paint, inputs.Region, inputs.Overlay }.Any(p => p != null && (p.Width != g.Width || p.Height != g.Height)))
                        throw new InvalidDataException("Le guide, la peinture, la carte matériaux et les éléments protégés doivent avoir les mêmes dimensions.");
                    var document = new Document { Title = title.Text!.Trim(), PageBounds = new(0, 0, g.WidthMm, g.HeightMm) };
                    document.ActiveLayer.Name = "Décoration";
                    var guideLayer = AddTechnicalImage(document, g, "Guide UV", guide.Path != null);
                    // Put the editable layer above the visual reference.
                    document.Layers.Move(0, 1);
                    if (inputs.Paint != null)
                    {
                        AddTechnicalImage(document, inputs.Paint, "Peinture de départ", true);
                        document.Layers.Move(document.Layers.Count - 1, 1);
                    }
                    var regionLayer = inputs.Region == null ? null : AddTechnicalImage(document, inputs.Region, "Régions matériaux", false);
                    var protectedLayer = inputs.Overlay == null ? null : AddTechnicalImage(document, inputs.Overlay, "Éléments protégés", true);
                    document.Livery = new(selected.Id, id, category, Path.GetFileNameWithoutExtension(referencePath),
                        g.Width, g.Height, guideLayer.Id, regionLayer?.Id, protectedLayer?.Id, ready.IsChecked == true,
                        [], null, [], g.ContentKey, inputs.Region?.ContentKey, inputs.Overlay?.ContentKey,
                        CustomerId: selected.Id == "iracing" ? (int)(customer.Value ?? 0) : 0);
                    document.Livery.Validate();
                    dialog.Close(document);
                }
                catch (Exception ex) { error.Text = ex.Message; }
                finally { dialog.IsEnabled = true; }
            }));
            if (await dialog.ShowDialog<Document?>(this) is not { } prepared || !await ConfirmDiscardChangesAsync()) return;
            _liveryPreview?.Close();
            _liveryMesh = null;
            OdlSession.Reset();
            current.AdoptOdl(prepared, null);
            current.History.InvalidateSavePoint();
            current.NotifyModified();
            RefreshOpenedDocument();
            CanvasViewport.CancelPendingImportedFit();
            CanvasViewport.FitWorkspace();
            RefreshDocumentBackground();
        }
        catch (Exception ex) { await ShowMessage("Création de livrée", ex.Message); }
    }

    private static readonly Dictionary<string, string[]> LmuVehicles = new()
    {
        ["Hypercar"] = ["Alpine A424 LMDh", "Aston Martin Valkyrie AMR LMH", "BMW M Hybrid V8 LMDh", "Cadillac V-Series.R LMDh",
            "Ferrari 499P LMH", "Glickenhaus SCG 007 LMH", "Isotta Fraschini Tipo 6-C", "Peugeot 9X8 LMH", "Peugeot 9X8 2024 LMH",
            "Porsche 963 LMDh", "Toyota GR010-Hybrid LMH", "Vanwall Vandervell 680 LMH"],
        ["LMP2"] = ["Oreca 07 Gibson", "Oreca 07 ELMS"],
        ["GTE"] = ["Aston Martin Vantage GTE", "Chevrolet Corvette C8.R", "Ferrari 488 GTE Evo", "Porsche 911 RSR-19"],
        ["LMGT3"] = ["Aston Martin Vantage AMR LMGT3 Evo", "BMW M4 LMGT3", "Chevrolet Corvette Z06 LMGT3.R",
            "Ferrari 296 LMGT3", "Ford Mustang LMGT3", "Lexus RC F LMGT3", "McLaren 720S LMGT3 Evo", "Mercedes AMG LMGT3 Evo", "Porsche 911 GT3 R LMGT3"]
    };

    private static string? CompanionRegion(string? paint)
    {
        if (paint == null || !string.Equals(Path.GetFileName(paint), "customskin.tga", StringComparison.OrdinalIgnoreCase)) return null;
        var candidate = Path.Combine(Path.GetDirectoryName(paint)!, "customskin_region.tga");
        return File.Exists(candidate) ? candidate : null;
    }

    private static Layer AddTechnicalImage(Document document, ImagePixels pixels, string name, bool visible)
    {
        var page = document.PageBounds;
        var layer = new Layer(name) { IsVisible = visible, IsLocked = true };
        layer.AddShape(new ImageShape(pixels, new Core.Point(page.CenterX, page.CenterY), name: name) { IsLocked = true });
        document.AddLayer(layer);
        return layer;
    }

    private static Window LiveryDialog(string title, out StackPanel body)
    {
        body = new StackPanel { Margin = new Thickness(20), Spacing = 10 };
        var dialog = new Window { Title = title, Width = 660, Height = 650, MinWidth = 420, MinHeight = 340,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = new ScrollViewer { Content = body } };
        WindowUx.Prepare(dialog);
        return dialog;
    }

    private static TextBlock LiveryLabel(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };
    private static TextBox LiveryField(Panel parent, string name, string value)
    {
        var field = new TextBox { Text = value, MaxLength = 256 };
        parent.Children.Add(new StackPanel { Spacing = 4, Children = { LiveryLabel(name), field } });
        return field;
    }
    private static WrapPanel LiveryRow(params Control[] controls)
    {
        var panel = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var control in controls)
        {
            control.Margin = new Thickness(0, 0, 8, 6);
            panel.Children.Add(control);
        }
        return panel;
    }
    private static Button LiveryButton(string text, Action action)
    {
        var button = new Button { Content = text };
        button.Click += (_, _) => action();
        return button;
    }

    private async Task<string?> PickLiveryDirectory(string title)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new() { Title = title, AllowMultiple = false });
        return folders.Count == 1 ? folders[0].TryGetLocalPath() : null;
    }

    private sealed class LiveryTexturePicker
    {
        private readonly StackPanel _panel;
        internal string? Path { get; private set; }
        internal bool IsVisible { set => _panel.IsVisible = value; }

        internal LiveryTexturePicker(MainWindow owner, Panel parent, string title, bool allowTga = false)
        {
            var selected = LiveryLabel("Aucun fichier");
            _panel = new StackPanel { Spacing = 3, Children = { LiveryLabel(title), LiveryRow(
                LiveryButton(allowTga ? "Choisir une texture…" : "Choisir un PNG…", async () =>
                {
                    try
                    {
                        var top = TopLevel.GetTopLevel(_panel) ?? owner;
                        var files = await top.StorageProvider.OpenFilePickerAsync(new()
                        {
                            Title = title, AllowMultiple = false, FileTypeFilter = [allowTga ? LiveryPngOrTga : LiveryPng]
                        });
                        if (files.Count != 1 || files[0].TryGetLocalPath() is not { } path) return;
                        Path = path;
                        selected.Text = System.IO.Path.GetFileName(path);
                    }
                    catch (Exception ex) { selected.Text = ex.Message; }
                }),
                LiveryButton("Retirer", () => { Path = null; selected.Text = "Aucun fichier"; })), selected } };
            parent.Children.Add(_panel);
        }
    }
}
