// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private async Task ShowXcfTemplatePreview(WorkshopDraft draft, StackPanel panel, string path,
        Func<Func<Task>, Task> run, Action<PsdTemplateResult, TemplateCompanion[]> associate, Func<Task> open)
    {
        panel.Children.Clear();
        panel.Children.Add(WorkshopSecondary("Lecture des calques XCF et des ressources associées…"));
        var vehicle = draft.Vehicle!;
        var (source, original, companions) = await Task.Run(() =>
        {
            if (WorkshopCatalog.KnownTemplateConflict(vehicle, path) is { } conflict)
                throw new System.IO.InvalidDataException(conflict);
            using var guard = System.IO.File.OpenRead(path);
            var asset = WorkshopAsset.Read(path, "GIMP XCF");
            var artwork = LayeredArtwork.Read(path);
            return (artwork, asset, vehicle.Game == "lmu" ? FindTemplateCompanions(path, [], artwork.Width, artwork.Height) : []);
        });
        if (_workshopDraft != draft || draft.Step != 3) return;
        panel.Children.Clear();
        panel.Children.Add(WorkshopHeading(System.IO.Path.GetFileName(path), 20));
        panel.Children.Add(WorkshopSecondary($"{vehicle.Label} ({vehicle.DisplayCategory}) · {source.Format} · " +
            $"{source.Width} × {source.Height} px · {source.Entries} entrées"));
        panel.Children.Add(WorkshopSecondary("Le guide et les éléments techniques retenus seront incorporés dans la livrée. " +
            "Les autres calques sont disponibles via l’ouverture en document graphique libre."));
        panel.Children.Add(WorkshopButton("Rapport de compatibilité XCF", async () =>
            await ShowLayeredImportReportAsync(new(source.Format, source.Width, source.Height, source.Diagnostics.ToArray()), source.Entries)));
        var candidates = XcfWorkshopTemplate.RasterLayers(source.Layers).ToArray();
        var guide = new ComboBox
        {
            ItemsSource = candidates,
            SelectedItem = XcfWorkshopTemplate.FindGuide(source),
            PlaceholderText = "Choisir le calque de peinture du guide UV",
            ItemTemplate = new FuncDataTemplate<ArtworkLayer>((layer, _) => LiveryLabel(layer?.Name ?? ""))
        };
        panel.Children.Add(guide);
        var choices = companions.Where(c => c.Kind != "Protection locale PNG").Select(companion =>
        {
            var selector = new CheckBox
            {
                Content = LiveryLabel($"{companion.Kind} · {companion.Detail}"),
                IsEnabled = companion.Valid,
                IsChecked = companion.Valid && companion.Kind == "Carte matériaux TGA"
            };
            panel.Children.Add(selector);
            return (Companion: companion, Selector: selector);
        }).ToArray();
        var attach = WorkshopButton(draft.ResourcesOnly ? "Utiliser ces ressources" : draft.Derive ? "Associer le XCF au projet" : "Importer et ouvrir l’atelier",
            async () => await run(async () =>
            {
                if (guide.SelectedItem is not ArtworkLayer selected) return;
                var prepared = await Task.Run(() => XcfWorkshopTemplate.Prepare(vehicle, original, source, selected));
                if (_workshopDraft != draft || draft.Step != 3) return;
                associate(prepared, choices.Where(pair => pair.Selector.IsChecked == true).Select(pair => pair.Companion).ToArray());
                if (draft.Derive) RenderWorkshopCreation();
                else await open();
            }), major: true);
        attach.IsEnabled = guide.SelectedItem != null;
        guide.SelectionChanged += (_, _) => attach.IsEnabled = guide.SelectedItem != null;
        panel.Children.Add(attach);
    }
}
