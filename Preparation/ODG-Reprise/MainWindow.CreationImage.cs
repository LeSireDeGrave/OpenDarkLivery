// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.ViewModels;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private ImageShape? _imageToPlace;

    private async Task ChooseCreationImageAsync()
    {
        if (_viewModel?.Document is not Document target || IsFinalArtworkPreview) return;
        var id = target.OdlId;
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Choisir les images pour la livrée", AllowMultiple = true,
                FileTypeFilter = [new FilePickerFileType("Images")
                    { Patterns = new RasterImporter().SupportedExtensions.Select(extension => "*" + extension).ToArray() }]
            });
            if (files.Count == 0) return;
            var paths=files.Select(file=>file.TryGetLocalPath()).OfType<string>().ToArray();
            if (paths.Length!=files.Count)
            {
                CreationHint("Choisissez une image enregistrée sur cet ordinateur.");
                return;
            }
            if (_viewModel?.Document is Document current && current.OdlId==id && !IsFinalArtworkPreview)
                await ImportFilesAsync(paths,atomicBatch:true);
        }
        catch (Exception error)
        {
            CreationHint($"Image indisponible. {error.Message}");
        }
    }

    private async Task PrepareCreationImageAsync(string path, Guid documentId)
    {
        var image = await Task.Run(() =>
        {
            var format = DocumentFormatDetector.Detect(path).Format;
            return RasterImporter.Supports(format)
                ? new RasterImporter().Import(path).ActiveLayer.Shapes.SingleOrDefault() as ImageShape
                : null;
        });
        if (_viewModel?.Document is not Document document || document.OdlId != documentId || IsFinalArtworkPreview) return;
        if (image == null)
        {
            CreationHint("Ce format d’image n’est pas pris en charge.");
            return;
        }
        SelectCreationTool();
        _imageToPlace = image;
        var placement = "Cliquez sur le dessin pour placer l’image. Échap annule le placement.";
        var warning = KnownLiveryTexture.Warning(image.AvailablePixels, document.Livery);
        CreationHint(warning is null ? placement : warning + " " + placement);
        CanvasViewport.InteractionSurface.Cursor = new Cursor(StandardCursorType.Cross);
    }

    private bool PlaceCreationImage(Point center)
    {
        if (_imageToPlace is not { } image || _viewModel == null) return false;
        CancelImagePlacement();
        var draft = new ImagePropertiesDraft(image, _viewModel.Document.PageBounds, importing: true, dropCenter: center);
        draft.ChooseSize(ImageSizeMode.FitPage);
        draft.ApplyGeometry(image);
        CommitDrawnShape(image);
        return true;
    }

    private bool CancelImagePlacement()
    {
        if (_imageToPlace == null) return false;
        _imageToPlace = null;
        CanvasViewport.InteractionSurface.Cursor = new Cursor(StandardCursorType.Arrow);
        CreationHint("");
        return true;
    }
}
