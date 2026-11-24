// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Interactivity;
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
        var variant = LiveryVariantChoice(project);
        if (variant.IsVisible) body.Children.Add(variant);
        var status = LiveryLabel("Vérification en cours…");
        body.Children.Add(status);
        var export = LiveryButton("Exporter vers un dossier…", () => dialog.Close("export"));
        var install = LiveryButton("Installer dans le jeu…", () => dialog.Close("install"));
        export.IsEnabled = install.IsEnabled = false;
        install.IsVisible = profile.CanInstall;
        var restore = LiveryButton("Restaurer une version…", () => dialog.Close("restore"));
        restore.IsVisible = profile.CanInstall && !profile.InstallAsNewFolder;
        body.Children.Add(LiveryRow(export, install, restore));

        byte[]? paint = null;
        ImagePixels? regions = null;
        void Preflight()
        {
            paint = null;
            export.IsEnabled = install.IsEnabled = false;
            try
            {
                var errors = CheckLivery(document, project, profile, out regions, out var overlay);
                var chosen = SelectedLiveryVariant(project, variant);
                if (chosen == null && document.Layers.Where(l => l.IsVisible && !project.IsTechnical(l.Id))
                    .SelectMany(l => l.Shapes).SelectMany(shape => GroupHierarchy.VisibleLeaves(shape)).Any(ContainsLiveryToken))
                    errors.Add("Sélectionnez une variante pour renseigner les variables de la livrée maître.");
                if (errors.Count == 0) paint = CaptureLiveryPaint(document, project, overlay, width, height, chosen,
                    preserveAlpha: profile.PreservePaintAlpha);
                if (errors.Count != 0) status.Text = string.Join("\n", errors.Select(error => "• " + error));
                else
                {
                    status.Text = "Prêt à exporter. Dimensions, ressources et règles du profil vérifiées. "
                        + (profile.PreservePaintAlpha ? $"Les zones transparentes laissent apparaître la couche de base {project.BaseColor}."
                            : $"Les éléments protégés sont composés au-dessus de la décoration. Couleur de fond {project.BaseColor}.");
                    export.IsEnabled = true;
                    install.IsEnabled = profile.CanInstall;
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
            if (action == null || paint == null) return;
            if (action == "export")
            {
                var parent = await PickLiveryDirectory("Dossier de destination pour la livrée");
                if (parent == null) return;
                var folder = await RunLiveryIo(() => LiveryDelivery.Export(parent, profile.Encode(project, paint, regions)));
                await ShowMessage("Livrée exportée", folder + "\n\n" + profile.Status);
            }
            else await InstallLivery(document, project, profile, paint, regions);
        }
        catch (Exception ex) { await ShowMessage("Livrée non transférée", ex.Message); }
    }

    private async Task InstallLivery(Document document, LiveryProject project, LiveryGameProfile profile, byte[] paint, ImagePixels? region)
    {
        var destination = await PickLiveryDestination(project, profile);
        if (destination == null || !ReferenceEquals(document.Livery, project)) return;
        var files = await RunLiveryIo(() => profile.Encode(project, paint, region));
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
        var destination = await PickLiveryDestination(project, profile);
        if (destination == null) return;
        var backup = await PickLiveryDirectory("Dossier ODL-Sauvegarde à restaurer");
        if (backup == null) return;
        var names = profile.TextureNames(project);
        if (!await ConfirmAsync("Restaurer la livrée précédente", backup + "\n\nDestination\n" + destination
            + "\n\nLes fichiers de la version courante seront conservés dans une nouvelle sauvegarde.", "Restaurer", 360))
            return;
        var recovery = await RunLiveryIo(() => LiveryDelivery.Restore(destination, backup, names));
        await ShowMessage("Version restaurée", destination + "\n\nSauvegarde de la version déplacée\n" + recovery);
    }

    private async Task<string?> PickLiveryDestination(LiveryProject project, LiveryGameProfile profile)
    {
        var root = profile.DetectRoot();
        if (root != null && !await ConfirmAsync("Installation détectée", root, "Utiliser ce dossier", 240)) root = null;
        root ??= await PickLiveryDirectory("Racine de " + profile.Name);
        return root == null ? null : profile.Destination(root, project);
    }

    private async Task<T> RunLiveryIo<T>(Func<T> action)
    {
        SetOdlBusy(true);
        try { return await Task.Run(action); }
        finally { SetOdlBusy(false); }
    }

    private static List<string> CheckLivery(Document document, LiveryProject project, LiveryGameProfile profile,
        out ImagePixels? regions, out ImagePixels? overlay)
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
        if (document.Layers.Where(l => l.IsVisible && !project.IsTechnical(l.Id)).SelectMany(l => l.Shapes)
            .SelectMany(GroupHierarchy.Nodes).OfType<ImageShape>().Any(i => i.AvailablePixels == null))
            errors.Add("Une ressource image liée est indisponible.");
        if (overlay != null && HasSize(overlay) && !ProtectedZonesCovered(project, overlay))
            errors.Add("Des zones déclarées protégées ne sont pas couvertes par des pixels opaques du PNG de protection.");
        else if (overlay == null && project.Zones.Any(z => z.Protected))
            errors.Add("Le PNG de protection est requis pour les zones déclarées protégées.");
        profile.Check(project, regions, overlay, errors);
        return errors;
    }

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
        LiveryVariant? variant = null, bool preserveAlpha = false)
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
            includeLayer: layer => !project.IsTechnical(layer.Id));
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
