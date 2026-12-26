// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private sealed record TemplateCompanion(string Kind, string Path, string Detail, bool Valid);

    private async Task ShowPsdTemplatePreview(WorkshopDraft draft, StackPanel panel, string path,
        string[] discovered, Func<Func<Task>, Task> run, Action<PsdTemplateResult, TemplateCompanion[]> associate,
        Func<Task> open)
    {
        panel.Children.Clear();
        panel.Children.Add(WorkshopSecondary("Lecture du PSD et des ressources associées…"));
        var vehicle = draft.Vehicle!;
        var (info, defaultGuide, companions) = await Task.Run(() =>
        {
            if (WorkshopCatalog.KnownTemplateConflict(vehicle, path) is { } conflict) throw new InvalidDataException(conflict);
            if (vehicle.Game == "iracing" &&
                WorkshopCatalog.IRacingTemplateConflict(vehicle, path, WorkshopAsset.Read(path, "PSD iRacing").Sha256) is { } iRacingConflict)
                throw new InvalidDataException(iRacingConflict);
            WorkshopCatalog.ValidateLmuPsd(vehicle, path);
            var info = NativeWorkshopPsd.Inspect(path, vehicle);
            return (info, info.Guide,
                vehicle.Game == "lmu" ? FindTemplateCompanions(path, discovered, info.Index.Width, info.Index.Height) : []);
        });
        if (_workshopDraft != draft || draft.Step != 3) return;

        panel.Children.Clear();
        var (index, preview, _) = info;
        panel.Children.Add(WorkshopHeading(Path.GetFileName(path), 20));
        panel.Children.Add(WorkshopSecondary($"Véhicule associé · {vehicle.Label} ({vehicle.DisplayCategory})"));
        var groups = index.Layers.Count(layer => layer.GroupKind is 1 or 2);
        var masks = index.Layers.Count(layer => layer.Mask);
        panel.Children.Add(WorkshopSecondary($"{index.Width} × {index.Height} px · RVB 8 bits · "
            + $"{index.Layers.Length} entrées · {groups} groupes · {masks} masques de pixels · "
            + (index.Icc != null ? "profil ICC converti en sRGB" : "RVB traité comme sRGB, sans profil ICC incorporé")));
        using var stream = new MemoryStream(preview, writable: false);
        var bitmap = new Bitmap(stream);
        var image = new Image { Source = bitmap, MaxHeight = 300, MaxWidth = 480, Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Left };
        image.DetachedFromVisualTree += (_, _) => { image.Source = null; bitmap.Dispose(); };
        panel.Children.Add(image);

        var features = index.Layers.Where(layer => layer.GroupKind != 3).SelectMany(layer => layer.Features).Distinct().ToArray();
        var modes = index.Layers.Select(layer => layer.Blend).Where(mode => mode is not ("norm" or "pass")).Distinct().ToArray();
        panel.Children.Add(WorkshopSecondary("L’aperçu montre un calque de peinture du PSD. Les calques retenus sont incorporés comme ressources UV séparées."
            + (features.Length == 0 && modes.Length == 0 ? "" : " Les effets et fusions Photoshop restent dans le PSD · "
                + string.Join(", ", features.Concat(modes.Select(mode => "fusion " + mode))))));
        var layerList = new StackPanel { Spacing = 4 };
        foreach (var layer in index.Layers.Where(layer => layer.GroupKind != 3))
            layerList.Children.Add(WorkshopSecondary(layer.Name + (layer.GroupKind is 1 or 2 ? " · Groupe" : "")
                + (layer.Mask ? " · Masque de pixels" : "") + (layer.Levels != null ? " · Niveaux RVB" : "")));
        panel.Children.Add(new Expander { Header = "Inventaire des calques et groupes", Content = layerList });

        var guides = index.Layers.Where(PsdArtworkReader.HasPixels).ToArray();
        var guide = new ComboBox
        {
            ItemsSource = guides, SelectedItem = defaultGuide,
            PlaceholderText = "Choisir le calque de peinture du guide UV",
            ItemTemplate = new FuncDataTemplate<PsdTemplateLayer>((layer, _) => LiveryLabel(layer?.Name ?? ""))
        };
        panel.Children.Add(guide);
        if (vehicle.IsPorscheRsr)
            panel.Children.Add(WorkshopSecondary("Calques PSD · Plastic en référence, Carbon, plaques WEC et Class Stickers en protection. "
                + "Le groupe Region est incorporé comme référence. La carte matériaux se choisit séparément."));
        var choices = new List<(TemplateCompanion Asset, CheckBox Selector)>();
        foreach (var companion in companions)
        {
            var check = new CheckBox
            {
                Content = LiveryLabel($"{companion.Kind} · {Path.GetFileName(companion.Path)}"),
                IsChecked = companion.Valid && companion.Kind == "Carte matériaux TGA"
                    && !choices.Any(choice => choice.Asset.Kind == companion.Kind && choice.Selector.IsChecked == true),
                IsEnabled = companion.Valid
            };
            ToolTip.SetTip(check, companion.Path);
            panel.Children.Add(WorkshopPanel(new StackPanel
            {
                Children = { check, WorkshopSecondary(companion.Detail) }
            }, 9));
            choices.Add((companion, check));
            check.IsCheckedChanged += (_, _) =>
            {
                if (check.IsChecked != true) return;
                foreach (var other in choices.Where(choice => choice.Asset.Kind == companion.Kind && choice.Selector != check))
                    other.Selector.IsChecked = false;
            };
        }
        var attach = WorkshopButton(draft.ResourcesOnly ? "Utiliser ces ressources" : draft.Derive ? "Associer le PSD au projet" : "Importer et ouvrir l’atelier", async () => await run(async () =>
        {
            if (guide.SelectedItem is not PsdTemplateLayer selected) return;
            var (data, confirmed) = await Task.Run(() =>
            {
                WorkshopCatalog.ValidateLmuPsd(vehicle, path);
                using var source = File.OpenRead(path);
                var prepared = NativeWorkshopPsd.Prepare(vehicle, path, selected.Scene);
                var expected = vehicle.Game == "ams2" && Ams2Vehicle.Find(vehicle.Id) is { OfficialPsdHash: { } hash } car
                    && Ams2Vehicle.TemplateOwner(path) == car ? hash
                    : vehicle.Game == "iracing" ? WorkshopCatalog.IRacingPsdHash(vehicle.Id) : null;
                var verified = expected != null && defaultGuide?.Scene == selected.Scene
                    && Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(source)) == expected;
                return (prepared, verified);
            });
            if (_workshopDraft != draft || draft.Step != 3) return;
            associate(data, choices.Where(choice => choice.Selector.IsChecked == true).Select(choice => choice.Asset).ToArray());
            if (confirmed || vehicle.Game == "ac" && defaultGuide?.Scene == selected.Scene) draft.Inputs.Prepared = true;
            if (draft.Derive) RenderWorkshopCreation();
            else await open();
        }), major: true);
        attach.IsEnabled = guide.SelectedItem != null;
        guide.SelectionChanged += (_, _) => attach.IsEnabled = guide.SelectedItem != null;
        panel.Children.Add(attach);
    }

    private static TemplateCompanion[] FindTemplateCompanions(string path, string[] discovered, int width, int height)
    {
        var sha = WorkshopAsset.Read(path, "PSD").Sha256;
        var compatible = discovered.Where(other => !string.Equals(path, other, StringComparison.OrdinalIgnoreCase)
            && Path.GetExtension(other).Equals(".psd", StringComparison.OrdinalIgnoreCase))
            .Where(other =>
            {
                var folder = Path.GetDirectoryName(other)!;
                return File.Exists(Path.Combine(folder, "customskin.tga")) || File.Exists(Path.Combine(folder, "customskin_region.tga"));
            }).Where(other => WorkshopAsset.Read(other, "PSD").Sha256 == sha);
        var folders = new[] { path }.Concat(compatible).Select(file => Path.GetDirectoryName(file)!).Distinct(StringComparer.OrdinalIgnoreCase);
        var companions = new List<TemplateCompanion>();
        foreach (var folder in folders)
        {
            Add(folder, "customskin_region.tga", "Carte matériaux TGA", true);
            Add(folder, "customskin.tga", "Peinture de départ TGA", false);
            Add(folder, Path.GetFileNameWithoutExtension(path) + "_protection.png", "Protection locale PNG", false, protection: true);
        }
        return companions.ToArray();

        void Add(string folder, string filename, string kind, bool region, bool protection = false)
        {
            var asset = Path.Combine(folder, filename);
            if (!File.Exists(asset)) return;
            try
            {
                var pixels = LiveryTextures.ReadReference(asset);
                var validSize = (pixels.Width, pixels.Height) == (width, height);
                var validPalette = !region || LiveryTextures.FirstInvalidLmuRegionPixel(pixels) == -1;
                var valid = validSize && validPalette && (!protection || pixels.HasAlpha);
                var detail = $"{pixels.Width} × {pixels.Height} px · " + (valid
                    ? region ? "palette LMU vérifiée, carte indépendante" : "dimensions vérifiées"
                    : "dimensions, palette ou transparence incompatibles");
                companions.Add(new(kind, asset, detail, valid));
            }
            catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException)
            {
                companions.Add(new(kind, asset, error.Message, false));
            }
        }
    }
}
