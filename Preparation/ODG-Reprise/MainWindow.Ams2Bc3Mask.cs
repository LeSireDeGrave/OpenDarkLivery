// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private async Task<bool> ConfirmAms2Bc3Mask(Document document, Window owner)
    {
        if (document.Livery is not { Game: "ams2" } project) return false;
        var dialog = LiveryDialog("Zones de peinture — " + WorkshopCatalog.Resolve(project.Game, project.VehicleClass, project.Vehicle).Label, out var body);
        dialog.Width = 760;
        dialog.Height = 720;
        var preview = new Image { Height = 430, Stretch = Stretch.Uniform };
        var message = LiveryLabel("Aucun masque natif compatible n'est disponible. Vérifiez les zones proposées depuis le guide UV, ou importez votre masque. L'alpha du BODY restera inchangé.");
        var confirm = LiveryButton("Confirmer ces zones de peinture", () => dialog.Close(true));
        confirm.IsEnabled = false;
        var cancel = LiveryButton("Annuler", () => dialog.Close(false));
        PaintMask? candidate = null;
        PaintMask? original = null;
        var padding = new NumericUpDown { Minimum = 0, Maximum = 32, Increment = 1, Value = 0, Width = 90 };
        Bitmap? bitmap = null;
        Bitmap? guideBitmap = null;
        var guideImage = new Image { Height = 430, Stretch = Stretch.Uniform };
        void Present(PaintMask mask)
        {
            original = mask;
            var protection = LiveryTextures.TechnicalImage(document, project.ProtectedLayer, project.ProtectedHash);
            if (project.ProtectedLayer != null && protection == null) throw new InvalidDataException("Protection indisponible.");
            // Reuse the UV padding operation. The expanded paint area is shown and
            // explicitly confirmed; protected pixels are excluded again afterwards.
            var radius = (int)(padding.Value ?? 0);
            if (radius > 0)
            {
                var rgba = MaskRgba(mask.Coverage);
                new RasterUvCoverage(project.Width, project.Height, mask.Coverage, null).Pad(rgba, radius, protection);
                mask = mask with { Coverage = rgba.Where((_, i) => i % 4 == 3).ToArray() };
            }
            mask = BasePaint.ExcludeProtection(mask, protection);
            if (!BasePaint.IsLimited(mask)) throw new InvalidDataException("Le masque doit distinguer les zones peintes et protégées.");
            candidate = mask;
            var next = BuildMaskOverlay(mask, project);
            preview.Source = next;
            bitmap?.Dispose(); bitmap = next;
            confirm.IsEnabled = true;
        }
        var import = LiveryButton("Importer un masque PNG…", async () =>
        {
            try
            {
                var file = (await dialog.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                { Title = "Masque de carrosserie", FileTypeFilter = [new FilePickerFileType("Masque PNG") { Patterns = ["*.png"] }] }))
                    .SingleOrDefault()?.TryGetLocalPath();
                if (file != null) Present(PaintMask.FromPng(file, project));
            }
            catch (Exception error) { message.Text = error.Message; }
        });
        body.Children.Add(LiveryRow(confirm, import, cancel));
        body.Children.Add(LiveryRow(LiveryLabel("Débord autour des îlots (pixels)"), padding));
        padding.ValueChanged += (_, _) => { if (original != null) Present(original); };
        body.Children.Add(message);
        body.Children.Add(LiveryLabel("Le débord éloigne les couleurs natives des bords UV. Vérifiez les zones vertes avant de confirmer ; les protections associées et l’alpha natif restent préservés."));
        body.Children.Add(LiveryLabel("Vert : zones autorisées · Violet : zones préservées. Cette confirmation n'altère ni vos couleurs ni vos objets."));
        body.Children.Add(new Grid { Height = 430, Background = new SolidColorBrush(Color.Parse("#24262B")),
            Children = { guideImage, preview } });
        dialog.Opened += async (_, _) =>
        {
            try
            {
                var mask = await RunLiveryIo(() =>
                {
                    var existing = BasePaint.Bc3Mask(document, project, _workshopCatalog.Find(
                        WorkshopCatalog.Resolve(project.Game, project.VehicleClass, project.Vehicle)));
                    if (existing != null)
                        return new PaintMask("Confirmed", "Couverture actuelle", existing.ContentKey,
                            existing.CopyRgba().Where((_, i) => i % 4 == 3).ToArray());
                    var guide = LiveryTextures.ArtworkGuide(document, project) ?? throw new InvalidDataException("Guide UV indisponible.");
                    var coverage = RasterUvCoverage.WirePieces(RasterUvCoverage.WireInk(guide), guide.Width, guide.Height, project.Width, project.Height);
                    return new PaintMask("Zones", "Zones UV proposées — confirmation requise", project.GuideHash, coverage.Pixels);
                });
                if (dialog.IsVisible && document.Livery == project)
                {
                    if (LiveryTextures.ArtworkGuide(document, project) is { } guide)
                    {
                        using var stream = new MemoryStream(LiveryTextures.EncodePng(guide.Width, guide.Height, guide.Rgba));
                        guideBitmap = new Bitmap(stream);
                        guideImage.Source = guideBitmap;
                    }
                    if (candidate == null)
                    {
                        if (mask.Origin == "Confirmed")
                            message.Text = "Ces zones sont déjà associées à votre livrée. Vous pouvez les conserver ou importer un autre masque. L'alpha du BODY restera inchangé.";
                        else padding.Value = 16;
                        Present(mask);
                    }
                }
            }
            catch (Exception error) { message.Text = error.Message + " Importez un masque PNG compatible."; }
        };
        try
        {
            if (!await dialog.ShowDialog<bool>(owner) || candidate == null || document.Livery != project) return false;
            var pixels = ImagePixels.CompressRgba(project.Width, project.Height, MaskRgba(candidate.Coverage));
            AssociateRasterUvCoverage(document, project, pixels);
            if (document.Livery is { } updated && padding.Value > 0)
                UpdateLiveryMetadata(document, updated with { UvPadding = Math.Max(updated.UvPadding, (int)padding.Value.Value) }, "Débord de peinture confirmé");
            OdlSession.PreserveRecoverySource();
            return true;
        }
        finally { bitmap?.Dispose(); guideBitmap?.Dispose(); }
    }
}
