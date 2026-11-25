// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private static readonly Regex LiveryToken = new(@"\{(pilote|numero|pays|sponsor|categorie)\}", RegexOptions.CultureInvariant);

    private async void OnLiveryExport(object? sender, RoutedEventArgs e)
    {
        if (_viewModel?.Document is not Document { Livery: { } project } document)
        {
            await ShowMessage("Préflight", "Ouvrez ou créez une livrée avec un template UV.");
            return;
        }
        EndInlineTextEditing();
        EndImagePreview(true);
        var profile = LiveryGames.Get(project.Game);
        var (width, height) = profile.OutputSize(project);
        var dialog = LiveryDialog("Préflight, export et installation", out var body);
        body.Children.Add(LiveryLabel($"{profile.Name} · {project.Vehicle} · Sortie {width} × {height} px"));
        body.Children.Add(LiveryLabel(profile.Status));
        if (profile.Id == "lmu")
            body.Children.Add(LiveryLabel(project.LmuShowroomFormat
                ? "Format showroom · peinture 32 bits RLE · régions 24 bits non compressées."
                : "Format du guide · peinture 32 bits et régions 24 bits non compressées."));
        var canInstall = profile.CanInstall;
        if (profile is Automobilista2Profile ams2)
        {
            canInstall = false;
            var root = _ams2Root ?? ams2.DetectRoot();
            if (root == null || !Ams2SlotCatalog.IsKnown(project.Ams2Slot))
                body.Children.Add(LiveryLabel("Choisissez un slot vérifié dans Options du jeu pour activer l’installation AMS2."));
            else
            {
                try { canInstall = Ams2SlotCatalog.Read(root).Any(slot => slot.Id == project.Ams2Slot); }
                catch (Exception error) { body.Children.Add(LiveryLabel(error.Message)); }
            }
        }
        var variant = LiveryVariantChoice(project);
        if (variant.IsVisible) body.Children.Add(variant);
        var status = LiveryLabel("Vérification en cours…");
        body.Children.Add(status);
        IReadOnlyDictionary<string, byte[]>? materials = null;
        var installPreview = LiveryButton("Installer la miniature seule…", () => dialog.Close("preview"));
        installPreview.IsVisible = profile is Automobilista2Profile;
        installPreview.IsEnabled = false;
        if (profile is AssettoCorsaRallyProfile)
        {
            var defaultMaps = project.Vehicle == "Peugeot306IIMaxi"
                ? "Peugeot 306 Maxi · vitrage transparent si aucun DDS de bandeau n’est joint."
                : "Dossier facultatif pour les DDS de vernis, rugosité, métal et bandeau.";
            var maps = LiveryLabel(defaultMaps);
            body.Children.Add(LiveryRow(LiveryButton("Joindre des DDS Rally…", async () =>
            {
                var folder = await PickLiveryDirectory("Dossier contenant les DDS Rally");
                if (folder == null) return;
                try
                {
                    var loaded = await RunLiveryIo(() => RallyMaterialFiles.Read(folder));
                    if (loaded.ContainsKey(RallyMaterialFiles.WindowAlbedo) && !await ConfirmAsync("Bandeau Rally",
                        "Confirmez que la voiture sélectionnée propose un template Windows pour le bandeau.", "Joindre les DDS", 240))
                        return;
                    materials = loaded;
                    maps.Text = string.Join(", ", loaded.Keys);
                }
                catch (Exception ex) { await ShowMessage("DDS Rally", ex.Message); }
            }), LiveryButton("Retirer les DDS joints", () =>
            {
                materials = null;
                maps.Text = defaultMaps;
            })));
            body.Children.Add(maps);
        }
        else if (profile is Automobilista2Profile)
        {
            const string hint = "Miniature facultative pour l’export unitaire ou l’installation. Utilisez une vue recadrée de la voiture.";
            var source = LiveryLabel(hint);
            body.Children.Add(LiveryRow(LiveryButton("Importer la miniature AMS2…", async () =>
            {
                var picked = await dialog.StorageProvider.OpenFilePickerAsync(new()
                {
                    Title = "Vue de la voiture ou miniature DDS",
                    FileTypeFilter = [new FilePickerFileType("Image PNG ou JPEG") { Patterns = ["*.png", "*.jpg", "*.jpeg"] },
                        new FilePickerFileType("Miniature DDS 2048 × 600") { Patterns = ["*.dds"] }]
                });
                if (picked.Count != 1 || picked[0].TryGetLocalPath() is not { } path) return;
                try
                {
                    var data = await RunLiveryIo(() => Ams2Preview.Read(path));
                    materials = new Dictionary<string, byte[]> { [Ams2Preview.ExportName] = data };
                    source.Text = $"{Path.GetFileName(path)} · DDS 2048 × 600, sans déformation.";
                    installPreview.IsEnabled = canInstall;
                }
                catch (Exception error) { await ShowMessage("Miniature AMS2", error.Message); }
            }), LiveryButton("Retirer la miniature", () =>
            {
                materials = null;
                source.Text = hint;
                installPreview.IsEnabled = false;
            })));
            body.Children.Add(source);
        }
        else if (profile is IRacingProfile)
        {
            var maps = LiveryLabel("Export des matériaux facultatif. Choisissez metallic.png, roughness.png et éventuellement mask-light.png dans le même dossier.");
            body.Children.Add(LiveryRow(LiveryButton("Joindre la carte spéculaire…", async () =>
            {
                var folder = await PickLiveryDirectory("Dossier des cartes de matériaux iRacing");
                if (folder == null) return;
                try
                {
                    var loaded = await RunLiveryIo(() => IRacingSpecMap.Read(folder, project));
                    materials = loaded;
                    maps.Text = string.Join(", ", loaded.Keys) + " · Export vers un dossier. Le simulateur produit le fichier .mip.";
                }
                catch (Exception ex) { await ShowMessage("Carte spéculaire iRacing", ex.Message); }
            }), LiveryButton("Retirer la carte jointe", () =>
            {
                materials = null;
                maps.Text = "Aucune carte spéculaire jointe.";
            })));
            body.Children.Add(maps);
        }
        var export = LiveryButton("Exporter vers un dossier…", () => dialog.Close("export"));
        var batch = LiveryButton("Exporter les variantes…", () => dialog.Close("batch"));
        batch.IsVisible = profile.CanExport && project.Variants.Length != 0;
        var install = LiveryButton("Installer dans le jeu…", () => dialog.Close("install"));
        export.IsEnabled = install.IsEnabled = false;
        install.IsVisible = profile.CanInstall;
        var restore = LiveryButton("Restaurer une version…", () => dialog.Close("restore"));
        restore.IsVisible = profile.CanInstall && !profile.InstallAsNewFolder
            && (profile is not Automobilista2Profile || project.Ams2Slot.HasValue);
        body.Children.Add(LiveryRow(export, batch, install, restore));
        if (installPreview.IsVisible) body.Children.Add(installPreview);

        byte[]? paint = null;
        ImagePixels? regions = null;
        var preserveAlpha = profile.PreserveAlpha(project);
        void Preflight()
        {
            paint = null;
            export.IsEnabled = install.IsEnabled = false;
            try
            {
                var chosen = SelectedLiveryVariant(project, variant);
                var errors = CheckLivery(document, project, profile, out regions, out var overlay, chosen);
                if (chosen == null && document.Layers.Where(l => project.IncludesPaintLayer(l, null))
                    .SelectMany(l => l.Shapes).SelectMany(shape => GroupHierarchy.VisibleLeaves(shape)).Any(ContainsLiveryToken))
                    errors.Add("Sélectionnez une variante pour renseigner les variables de la livrée maître.");
                if (errors.Count == 0) paint = CaptureLiveryPaint(document, project, overlay, width, height, chosen,
                    preserveAlpha: preserveAlpha);
                if (errors.Count != 0) status.Text = string.Join("\n", errors.Select(error => "• " + error));
                else
                {
                    status.Text = "Prêt à exporter. Dimensions, ressources et règles du profil vérifiées. "
                        + (preserveAlpha ? $"Le canal alpha de la décoration est conservé. Couleur de base {project.BaseColor}."
                            : $"Les éléments protégés sont composés au-dessus de la décoration. Couleur de fond {project.BaseColor}.");
                    export.IsEnabled = true;
                    install.IsEnabled = canInstall;
                }
            }
            catch (Exception ex) { status.Text = "Préflight refusé. " + ex.Message; }
        }
        dialog.Opened += (_, _) => Preflight();
        variant.SelectionChanged += (_, _) => Preflight();

        try
        {
            var action = await dialog.ShowDialog<string?>(this);
            if (action == "restore")
            {
                await RestoreLivery(project, profile);
                return;
            }
            if (action == "preview" && profile is Automobilista2Profile
                && materials?.GetValueOrDefault(Ams2Preview.ExportName) is { } preview)
            {
                await InstallAms2Preview(document, project, profile, preview);
                return;
            }
            var exportProject = profile is Automobilista2Profile && !canInstall ? project with { Ams2Slot = null } : project;
            if (action == "batch")
            {
                await ExportLiveryVariants(document, project, exportProject, profile, width, height,
                    profile is Automobilista2Profile ? null : materials);
                return;
            }
            if (action == null || paint == null) return;
            if (action == "export")
            {
                var parent = await PickLiveryDirectory("Dossier de destination pour la livrée");
                if (parent == null) return;
                var folder = await RunLiveryIo(() => LiveryDelivery.Export(parent, EncodeLivery(profile, exportProject, paint, regions, materials)));
                await ShowMessage("Livrée exportée", folder + "\n\n" + profile.Status);
            }
            else await InstallLivery(document, project, profile, paint, regions, materials);
        }
        catch (Exception ex) { await ShowMessage("Livrée non transférée", ex.Message); }
    }

    private async Task ExportLiveryVariants(Document document, LiveryProject project, LiveryProject exportProject, LiveryGameProfile profile, int width, int height,
        IReadOnlyDictionary<string, byte[]>? materials)
    {
        var parent = await PickLiveryDirectory("Dossier de destination des variantes");
        if (parent == null || !ReferenceEquals(document.Livery, project)) return;
        var completed = new List<string>();
        var commonErrors = CheckLivery(document, project, profile, out var regions, out var overlay);
        if (commonErrors.Count != 0)
        {
            await ShowMessage("Export des variantes", string.Join("\n", commonErrors));
            return;
        }
        foreach (var variant in project.Variants)
        {
            if (HasMissingLiveryImages(document.Layers.Where(layer => layer.Id == variant.CustomLayer)))
            {
                await ShowMessage("Export des variantes", variant.Name + "\nUne ressource image liée est indisponible.");
                return;
            }
        }
        SetOdlBusy(true);
        string? failure = null;
        try
        {
            foreach (var variant in project.Variants)
            {
                var paint = CaptureLiveryPaint(document, project, overlay, width, height, variant, profile.PreserveAlpha(project));
                var label = "Variante-" + (completed.Count + 1).ToString("000");
                var result = await Task.Run(() => LiveryDelivery.Export(parent, EncodeLivery(profile, exportProject, paint, regions, materials), label));
                completed.Add(variant.Name + " → " + Path.GetFileName(result));
            }
        }
        catch (Exception ex) { failure = ex.Message; }
        finally { SetOdlBusy(false); }
        await ShowMessage("Export des variantes", parent + "\n\n" + string.Join("\n", completed)
            + (failure == null ? "" : "\n\nExport interrompu. " + failure));
    }

    private static Dictionary<string, byte[]> EncodeLivery(LiveryGameProfile profile, LiveryProject project, byte[] paint,
        ImagePixels? region, IReadOnlyDictionary<string, byte[]>? materials)
    {
        if (profile is AssettoCorsaRallyProfile rally)
            return rally.EncodeWithMaterials(project, paint, materials);
        if (profile is Automobilista2Profile ams2)
            return ams2.EncodeWithPreview(project, paint, materials?.GetValueOrDefault(Ams2Preview.ExportName));
        var files = profile.Encode(project, paint, region);
        if (materials != null)
            foreach (var (name, bytes) in materials) files.Add(name, bytes);
        return files;
    }

    private async Task InstallLivery(Document document, LiveryProject project, LiveryGameProfile profile, byte[] paint, ImagePixels? region,
        IReadOnlyDictionary<string, byte[]>? materials)
    {
        if (profile is IRacingProfile && materials != null
            && !await ConfirmAsync("Installer la peinture iRacing", "Ce parcours installe la peinture. Utilisez Exporter vers un dossier pour récupérer la carte spéculaire.",
                "Installer la peinture", 260)) return;
        var destination = await PickLiveryDestination(project, profile);
        if (destination == null || !ReferenceEquals(document.Livery, project)) return;
        var files = await RunLiveryIo(() => EncodeLivery(profile, project, paint, region, profile is IRacingProfile ? null : materials));
        if (profile is Automobilista2Profile && project.Ams2Slot is { } slot)
        {
            var choice = Ams2SlotCatalog.Read(_ams2Root!).Single(item => item.Id == slot);
            var preview = files.GetValueOrDefault(Ams2Preview.ExportName);
            var transfer = await RunLiveryIo(() => Ams2Overrides.Prepare(destination, slot, files["body.dds"], preview));
            var previous = transfer.PreviousBody == null ? "" : "\nLien BODY actuel : " + transfer.PreviousBody;
            if (!await ConfirmAsync("Remplacer temporairement la livrée AMS2", destination + $"\n\n{choice}" + previous
                + (preview == null ? "" : "\nLa miniature jointe sera associée à ce slot.")
                + "\nLe XML et les DDS éventuellement remplacés sont sauvegardés. Fermez AMS2 avant de confirmer.",
                "Sauvegarder et remplacer", 330)) return;
            Ams2SlotCatalog.Read(_ams2Root!);
            Ams2SlotCatalog.EnsureGameClosed();
            var receipt = await RunLiveryIo(() => LiveryDelivery.Install(destination, transfer.Files, transfer.Expected));
            await ShowMessage("Livrée AMS2 installée", destination + "\n\nSauvegarde utilisable dans Restaurer une version\n" + receipt);
            return;
        }
        if (profile.InstallAsNewFolder)
        {
            if (!await ConfirmAsync("Installer une nouvelle livrée", destination
                + "\n\nODL créera un nouveau dossier. Confirmez que le jeu est fermé.", "Installer", 280)) return;
            var result = await RunLiveryIo(() => LiveryDelivery.InstallNewLivery(destination, files, limit: 25));
            await ShowMessage("Livrée installée", result + "\n\n" + profile.Status);
            return;
        }
        var expected = await RunLiveryIo(() => LiveryDelivery.Inspect(destination, files.Keys));
        var existing = expected.Where(e => e.Value != null).Select(e => e.Key).ToArray();
        var message = destination + "\n" + string.Join("\n", files.Keys);
        if (existing.Length != 0)
            message += "\n\nCes fichiers seront déplacés vers un dossier de sauvegarde avant leur remplacement.\n" + string.Join("\n", existing);
        if (!await ConfirmAsync("Confirmer l’installation", message, existing.Length == 0 ? "Installer" : "Sauvegarder et remplacer", 360)) return;
        var backup = await RunLiveryIo(() => LiveryDelivery.Install(destination, files, expected));
        var details = "\n\nReçu et sauvegarde : " + backup
            + "\nPour revenir à la version précédente, sélectionnez ce dossier dans « Restaurer une version… ».";
        await ShowMessage("Livrée installée", destination + "\n\n" + profile.Status + details);
    }

    private async Task RestoreLivery(LiveryProject project, LiveryGameProfile profile)
    {
        var destination = await PickLiveryDestination(project, profile, restoring: true);
        if (destination == null) return;
        var backup = await PickLiveryDirectory("Dossier ODL-Sauvegarde à restaurer");
        if (backup == null) return;
        var fileSets = profile is Automobilista2Profile && project.Ams2Slot is { } slot
            ? Ams2Overrides.RestorationSets(slot) : [profile.TextureNames(project)];
        if (!await ConfirmAsync("Restaurer la livrée précédente", backup + "\n\nDestination\n" + destination
            + "\n\nLes fichiers de la version courante seront conservés dans une nouvelle sauvegarde.", "Restaurer", 360))
            return;
        if (profile is Automobilista2Profile) Ams2SlotCatalog.EnsureGameClosed();
        var recovery = await RunLiveryIo(() => LiveryDelivery.RestoreAny(destination, backup, fileSets));
        await ShowMessage("Version restaurée", destination + "\n\nSauvegarde de la version déplacée\n" + recovery);
    }

    private async Task InstallAms2Preview(Document document, LiveryProject project, LiveryGameProfile profile, byte[] preview)
    {
        var destination = await PickLiveryDestination(project, profile);
        if (destination == null || project.Ams2Slot is not { } slot || !ReferenceEquals(document.Livery, project)) return;
        var choice = Ams2SlotCatalog.Read(_ams2Root!).Single(item => item.Id == slot);
        var transfer = await RunLiveryIo(() => Ams2Overrides.PreparePreview(destination, slot, preview));
        if (!await ConfirmAsync("Installer la miniature AMS2", destination + $"\n\n{choice}"
            + "\nLa carrosserie reste en place. Le XML courant et la miniature éventuellement remplacée seront sauvegardés. Fermez AMS2 avant de confirmer.",
            "Installer la miniature", 330)) return;
        Ams2SlotCatalog.Read(_ams2Root!);
        Ams2SlotCatalog.EnsureGameClosed();
        var receipt = await RunLiveryIo(() => LiveryDelivery.Install(destination, transfer.Files, transfer.Expected));
        await ShowMessage("Miniature AMS2 installée", "Sauvegarde utilisable dans Restaurer une version\n" + receipt);
    }

    private async Task<string?> PickLiveryDestination(LiveryProject project, LiveryGameProfile profile, bool restoring = false)
    {
        var root = profile is Automobilista2Profile ? _ams2Root ?? profile.DetectRoot() : profile.DetectRoot();
        if (root != null && !await ConfirmAsync("Installation détectée", root, "Utiliser ce dossier", 240)) root = null;
        root ??= await PickLiveryDirectory("Racine de " + profile.Name);
        if (root == null) return null;
        var destination = profile.Destination(root, project);
        if (profile is Automobilista2Profile && !restoring)
        {
            if (!Ams2SlotCatalog.Read(root).Any(slot => slot.Id == project.Ams2Slot))
                throw new IOException("Le slot enregistré n’est pas disponible dans ce build AMS2.");
            _ams2Root = root;
        }
        return destination;
    }

    private async Task<T> RunLiveryIo<T>(Func<T> action)
    {
        SetOdlBusy(true);
        try { return await Task.Run(action); }
        finally { SetOdlBusy(false); }
    }

    private static List<string> CheckLivery(Document document, LiveryProject project, LiveryGameProfile profile,
        out ImagePixels? regions, out ImagePixels? overlay, LiveryVariant? variant = null)
    {
        project.Validate();
        var errors = new List<string>();
        var guide = LiveryTextures.TechnicalImage(document, project.GuideLayer, project.GuideHash);
        regions = LiveryTextures.TechnicalImage(document, project.RegionLayer, project.RegionHash);
        overlay = LiveryTextures.TechnicalImage(document, project.ProtectedLayer, project.ProtectedHash);
        bool HasSize(ImagePixels pixels) => pixels.Width == project.Width && pixels.Height == project.Height;
        if (guide == null || !HasSize(guide)) errors.Add("Le guide UV verrouillé est absent, déverrouillé ou altéré.");
        if (regions != null && !HasSize(regions)) errors.Add("La carte matériaux n’a pas les dimensions du guide.");
        if (overlay != null && !HasSize(overlay)) errors.Add("Les éléments protégés n’ont pas les dimensions du guide.");
        if (!IsLiveryPageAligned(document, project)) errors.Add("Le cadre 2D ne correspond plus aux dimensions du template UV.");
        if (HasMissingLiveryImages(document.Layers.Where(l => project.IncludesPaintLayer(l, variant))))
            errors.Add("Une ressource image liée est indisponible.");
        if (overlay != null && HasSize(overlay) && !ProtectedZonesCovered(project, overlay))
            errors.Add("Des zones déclarées protégées ne sont pas couvertes par des pixels opaques du PNG de protection.");
        else if (overlay == null && project.Zones.Any(z => z.Protected))
            errors.Add("Le PNG de protection est requis pour les zones déclarées protégées.");
        profile.Check(project, regions, overlay, errors);
        return errors;
    }

    private static bool HasMissingLiveryImages(IEnumerable<ILayer> layers) =>
        layers.SelectMany(layer => layer.Shapes).SelectMany(GroupHierarchy.Nodes).OfType<ImageShape>()
            .Any(image => image.AvailablePixels == null);

    private static bool ProtectedZonesCovered(LiveryProject project, ImagePixels overlay)
    {
        var rgba = overlay.Rgba;
        var boxes = project.Zones.Where(z => z.Protected).Select(z => (
            Left: (int)Math.Floor(z.U * project.Width), Top: (int)Math.Floor(z.V * project.Height),
            Right: Math.Min(project.Width, (int)Math.Ceiling((z.U + z.Width) * project.Width)),
            Bottom: Math.Min(project.Height, (int)Math.Ceiling((z.V + z.Height) * project.Height))))
            .OrderBy(rect => rect.Left).ToArray();
        if (boxes.Length == 0) return true;
        var bottom = boxes.Max(rect => rect.Bottom);
        for (var y = boxes.Min(rect => rect.Top); y < bottom; y++)
        {
            var covered = 0;
            foreach (var rect in boxes)
            {
                if (y < rect.Top || y >= rect.Bottom) continue;
                for (var x = Math.Max(rect.Left, covered); x < rect.Right; x++)
                    if (rgba[(x + y * project.Width) * 4 + 3] != 255) return false;
                covered = Math.Max(covered, rect.Right);
            }
        }
        return true;
    }

    private static bool IsLiveryPageAligned(Document document, LiveryProject project) =>
        Math.Abs(document.PageBounds.MinX) < 1e-9 && Math.Abs(document.PageBounds.MinY) < 1e-9
        && Math.Abs(document.WidthMm - project.Width * 25.4 / ImagePixels.FallbackDpi) < 1e-8
        && Math.Abs(document.HeightMm - project.Height * 25.4 / ImagePixels.FallbackDpi) < 1e-8;

    internal byte[] CaptureLiveryPaint(Document document, LiveryProject project, ImagePixels? overlay, int width, int height,
        LiveryVariant? variant = null, bool preserveAlpha = false, Func<ILayer, IEnumerable<IShape>>? rootShapes = null)
    {
        if (!IsLiveryPageAligned(document, project)) throw new InvalidDataException("Le cadre 2D ne correspond plus au guide UV.");
        ITextShape RenderText(ITextShape source)
        {
            if (variant == null || !LiveryToken.IsMatch(source.Content)) return source;
            var text = (ITextShape)source.Clone();
            text.DocumentTransform = AffineGeometry.EffectiveTransform(source);
            text.Content = LiveryToken.Replace(source.Content, token => token.Groups[1].Value switch
            {
                "pilote" => variant.Driver,
                "numero" => variant.Number,
                "pays" => variant.Country,
                "sponsor" => variant.Sponsor,
                _ => variant.Category
            });
            return text;
        }
        var scene = RasterExportScene.Capture(document, RasterExportScope.Document, [], null, copy => CreateShapeControl(copy, RenderText),
            includeLayer: layer => project.IncludesPaintLayer(layer, variant), respectLayerVisibility: false, rootShapes: rootShapes);
        var artwork = LiveryTextures.ReadRenderedPng(scene.EncodeTexture(width, height));
        if (preserveAlpha) return artwork.CopyRgba();
        if (overlay != null && (overlay.Width != width || overlay.Height != height))
            overlay = LiveryTextures.Reduce(overlay, width, height);
        return LiveryTextures.Composite(artwork, overlay, project.BaseColor, project.Levels);
    }

    private static bool ContainsLiveryToken(IShape shape) => shape switch
    {
        ITextShape text => LiveryToken.IsMatch(text.Content),
        LinkedCloneShape clone => GroupHierarchy.VisibleLeaves(clone.Materialize()).Any(ContainsLiveryToken),
        _ => false
    };

    private static ComboBox LiveryVariantChoice(LiveryProject project) => new()
    {
        ItemsSource = new[] { "Livrée maître" }.Concat(project.Variants.Select(v => v.Name)).ToArray(),
        SelectedIndex = 0, IsVisible = project.Variants.Length != 0
    };

    private static LiveryVariant? SelectedLiveryVariant(LiveryProject project, ComboBox selector) =>
        selector.SelectedIndex > 0 ? project.Variants[selector.SelectedIndex - 1] : null;

    private async void OnLiveryMaterials(object? sender, RoutedEventArgs e)
    {
        if (_viewModel?.Document is not Document { Livery: { } project } document)
        {
            await ShowMessage("Template et matériaux", "Ouvrez ou créez une livrée avec un template UV.");
            return;
        }
        var dialog = LiveryDialog("Template et matériaux", out var body);
        body.Children.Add(LiveryLabel($"{project.Template} · {project.Width} × {project.Height} px"));
        var baseColor = new CompactColorPickerControl { ColorHex = project.BaseColor };
        baseColor.SetCaption("Couleur de fond d’export");
        body.Children.Add(baseColor);
        var region = new LiveryTexturePicker(this, body, "Nouvelle carte de régions (PNG ou TGA)", allowTga: true);
        var overlay = new LiveryTexturePicker(this, body, "Nouvelle couche de protection (PNG)");
        var lmu = project.Game == "lmu";
        var showroom = new CheckBox { IsVisible = lmu, IsChecked = project.LmuShowroomFormat,
            Content = LiveryLabel("Format showroom LMU · peinture TGA 32 bits RLE et régions 24 bits non compressées") };
        body.Children.Add(showroom);
        region.IsVisible = lmu;
        overlay.IsVisible = lmu;
        var levels = project.Levels ?? LiveryLevels.Neutral;
        var applyLevels = new CheckBox { Content = "Appliquer les niveaux RVB du template à la décoration", IsChecked = project.Levels != null,
            IsVisible = lmu };
        body.Children.Add(applyLevels);
        static NumericUpDown Number(double value, decimal min, decimal max, decimal step = 1) =>
            new() { Value = (decimal)value, Minimum = min, Maximum = max, Increment = step, Width = 112 };
        var inBlack = Number(levels.InputBlack, 0, 254);
        var inWhite = Number(levels.InputWhite, 1, 255);
        var gamma = Number(levels.Gamma, .1m, 10m, .05m);
        var outBlack = Number(levels.OutputBlack, 0, 255);
        var outWhite = Number(levels.OutputWhite, 0, 255);
        var levelFields = LiveryRow(new StackPanel { Children = { LiveryLabel("Noir entrée"), inBlack } },
            new StackPanel { Children = { LiveryLabel("Blanc entrée"), inWhite } }, new StackPanel { Children = { LiveryLabel("Gamma"), gamma } },
            new StackPanel { Children = { LiveryLabel("Noir sortie"), outBlack } }, new StackPanel { Children = { LiveryLabel("Blanc sortie"), outWhite } });
        levelFields.IsVisible = lmu && applyLevels.IsChecked == true;
        applyLevels.IsCheckedChanged += (_, _) => levelFields.IsVisible = applyLevels.IsChecked == true;
        body.Children.Add(levelFields);
        var ready = new CheckBox
        {
            IsChecked = project.LevelsPrepared, IsVisible = lmu || project.Game is "iracing" or "ams2" or "acr",
            Content = LiveryLabel(project.Game switch
            {
                "lmu" => "Template préparé, Mask désactivé, niveaux conformes au PSD.",
                "ams2" => "J’utilise l’atlas BODY de la Mercedes-AMG GT3 Evo.",
                "acr" => "J’utilise le guide Body de la voiture Rally sélectionnée.",
                _ => "Le template iRacing utilise une peinture RGB sans canal alpha."
            })
        };
        body.Children.Add(ready);
        var error = LiveryLabel("");
        body.Children.Add(error);
        body.Children.Add(LiveryButton("Appliquer", async () =>
        {
            dialog.IsEnabled = false;
            try
            {
                var regionPath = region.Path;
                var overlayPath = overlay.Path;
                var pixels = await Task.Run(() => (Region: regionPath == null ? null : LiveryTextures.ReadReference(regionPath),
                    Overlay: overlayPath == null ? null : LiveryTextures.ReadPng(overlayPath)));
                if (new[] { pixels.Region, pixels.Overlay }.Any(p => p != null && (p.Width != project.Width || p.Height != project.Height)))
                    throw new InvalidDataException("Les textures doivent avoir les dimensions du guide UV.");
                var color = VectorColor.Parse(baseColor.ColorHex);
                if (color.A != 255) throw new InvalidDataException("Choisissez une couleur de fond opaque.");
                var updated = project with { LevelsPrepared = ready.IsChecked == true, BaseColor = color.ToHex(),
                    LmuShowroomFormat = lmu && showroom.IsChecked == true,
                    Levels = !lmu || applyLevels.IsChecked != true ? null : new((int)(inBlack.Value ?? 0), (int)(inWhite.Value ?? 255),
                        (double)(gamma.Value ?? 1), (int)(outBlack.Value ?? 0), (int)(outWhite.Value ?? 255)) };
                var changes = new List<(ILayer Layer, ImageShape Image, IShape[] Before, bool New)>();
                if (pixels.Region != null)
                {
                    var layer = StageTechnicalLayer(document, project.RegionLayer, "Régions matériaux", false, pixels.Region, changes);
                    updated = updated with { RegionLayer = layer, RegionHash = pixels.Region.ContentKey };
                }
                if (pixels.Overlay != null)
                {
                    var layer = StageTechnicalLayer(document, project.ProtectedLayer, "Éléments protégés", true, pixels.Overlay, changes);
                    updated = updated with { ProtectedLayer = layer, ProtectedHash = pixels.Overlay.ContentKey };
                }
                updated.Validate();
                if (updated != project || changes.Count > 0)
                {
                    void Edit(bool forward)
                    {
                        using var batch = document.DeferStateChanges();
                        foreach (var change in changes)
                        {
                            if (forward && change.New) document.AddLayer(change.Layer);
                            var contents = change.Layer.Shapes;
                            contents.Clear();
                            if (forward) contents.Add(change.Image);
                            else foreach (var shape in change.Before) contents.Add(shape);
                            if (!forward && change.New) document.RemoveLayer(change.Layer);
                        }
                        document.Livery = forward ? updated : project;
                    }
                    document.History.Push(new LiveryEdit("Template et matériaux", () => Edit(true), () => Edit(false)));
                    RedrawShapes();
                }
                dialog.Close();
            }
            catch (Exception ex) { error.Text = ex.Message; }
            finally { dialog.IsEnabled = true; }
        }));
        await dialog.ShowDialog(this);
    }

    private static Guid StageTechnicalLayer(Document document, Guid? id, string name, bool visible, ImagePixels pixels,
        List<(ILayer Layer, ImageShape Image, IShape[] Before, bool New)> changes)
    {
        var layer = document.Layers.FirstOrDefault(layer => layer.Id == id);
        var image = new ImageShape(pixels, new Core.Point(document.PageBounds.CenterX, document.PageBounds.CenterY), name: name)
            { IsLocked = true };
        var isNew = layer == null;
        layer ??= new Layer(name) { IsLocked = true, IsVisible = visible };
        if (!layer.IsLocked) throw new InvalidOperationException("Reverrouillez le calque technique avant son remplacement.");
        changes.Add((layer, image, layer.Shapes.ToArray(), isNew));
        return layer.Id;
    }

    private sealed class LiveryEdit(string name, Action apply, Action revert) : Core.ICommand
    {
        public string Name => name;
        public void Execute() => apply();
        public void Undo() => revert();
    }
}
