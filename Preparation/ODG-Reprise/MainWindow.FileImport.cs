// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.ViewModels;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private IDisposable BeginFileImportUpdate() => new FileImportUpdate(this);

    private sealed class FileImportUpdate : IDisposable
    {
        private readonly IDisposable _update;
        private readonly IDisposable? _browser;
        public FileImportUpdate(MainWindow window)
        {
            _browser = window._objectBrowser?.DeferRefresh();
            _update = window.BeginPropertyUpdate(PropertyUpdateKind.Geometry);
        }
        public void Dispose() { _update.Dispose(); _browser?.Dispose(); }
    }

    // Both the workshop and library use the same format-specific preparation.
    private async Task<IDocument?> DecodeGraphicImportAsync(string path, DocumentFormat format, ImportExportService service)
    {
        if (PdfImporter.Supports(format)) return await PreparePdfImportAsync(path, format == DocumentFormat.AiPdf);
        if (format == DocumentFormat.Cdr) return await PrepareCdrImportAsync(path, service);
        if (format == DocumentFormat.Dxf) return await PrepareDxfImportAsync(path, service);
        if (format == DocumentFormat.Dds) return await Task.Run(() => service.Import(path));
        return service.Import(path);
    }

    // Both the browser command and file drops enter here.
    private async Task ImportFilesAsync(IReadOnlyList<string> paths, bool atomicBatch = false, Point? dropCenter = null, bool advanced=false)
    {
        using var diagnostics = Services.PersonalLibraryDiagnostics.Begin("raster-import-ui");
        InteractionPerformance.Mark("T1.ImportFiles");
        if (_viewModel == null) return;
        CanvasViewport.ClearImportFeedback();
        var previousRoots = _viewModel.Document.Layers.SelectMany(layer => layer.Shapes).ToHashSet();
        var source = _viewModel.Document;
        var service = ImportExportService.CreateDefault();
        var warnings = new List<string>();
        try
        {
            var files = paths.Select(path => (Path: path, Format: DocumentFormatDetector.Detect(path).Format)).ToArray();
            var rasterOnly=files.All(file=>RasterImporter.Supports(file.Format));
            using var batch = atomicBatch || rasterOnly ? new PreparedImportBatch(source,rasterOnly) : null;
            var target = batch?.Model ?? _viewModel;
            foreach (var (filePath, format) in files)
            {
                var isPdf = PdfImporter.Supports(format);
                var doc = await DecodeGraphicImportAsync(filePath, format, service);
                if (_workshops.Active!=this || _viewModel.Document!=source) return;
                if (doc == null) return;
                InteractionPerformance.Mark("Import.DecodedDocumentReady");
                var insertedWithSettings=false;
                if(RasterImporter.Supports(format) && !ActiveLayerNavigation.IsValidCreationDestination(target.Document,target.Document.ActiveLayer))
                {
                    var decoration=new Layer("Décoration");
                    target.Document.AddLayer(decoration);
                    target.Document.ActiveLayerId=decoration.Id;
                }
                if(RasterImporter.Supports(format)&&advanced&&doc.ActiveLayer.Shapes.SingleOrDefault() is ImageShape image)
                {
                    if(!await PrepareImageImportAsync(image,()=>
                    {
                        using(batch==null?BeginFileImportUpdate():null)target.ImportDocument(doc);
                        insertedWithSettings=true;
                    },dropCenter,target.Document.PageBounds,(target.Document as Document)?.Livery))return;
                }
                if(!insertedWithSettings)
                {
                // Importers return source coordinates. Place the detached file once,
                // before page decisions or insertion; previews never enter this route.
                if (RasterImporter.Supports(format)&&doc.ActiveLayer.Shapes.SingleOrDefault() is ImageShape droppedImage)
                {
                    var project=(source as Document)?.Livery;
                    var fit=format==DocumentFormat.Dds && project!=null && dropCenter==null &&
                        (long)droppedImage.Pixels.Width*project.Height==(long)droppedImage.Pixels.Height*project.Width;
                    var draft=new ImagePropertiesDraft(droppedImage,target.Document.PageBounds,true,dropCenter,
                        fit?(project!.Width,project.Height):null);
                    draft.ChooseSize(fit?ImageSizeMode.FitUvAtlas:ImageSizeMode.FitPage);
                    draft.ApplyGeometry(droppedImage);
                }
                else if (doc.Layers.Any(layer => layer.Shapes.Count > 0))
                    ImportedDrawingPlacement.Apply(doc, target.Document.PageBounds);
                ShapeBounds? page = null;
                if (format is DocumentFormat.Dxf or DocumentFormat.Cdr)
                {
                    page = await ChooseDxfPageAsync(doc, format == DocumentFormat.Cdr ? "CDR" : "DXF", target.Document.PageBounds);
                    if (page == null) return;
                }
                using (batch == null ? BeginFileImportUpdate() : null)
                {
                    if (isPdf) target.ImportPdfDocument(doc);
                    else if (format == DocumentFormat.LightBurn)
                    {
                        target.ImportDxfDocument(doc, format: "un dessin LightBurn");
                    }
                    else if (page != null) target.ImportDxfDocument(doc, page.Value, format == DocumentFormat.Cdr ? "CDR" : "DXF");
                    else target.ImportDocument(doc);
                }
                }
                if (advanced && RasterImporter.Supports(format) && doc.ActiveLayer.Shapes.SingleOrDefault() is ImageShape raster
                    && KnownLiveryTexture.Warning(raster.AvailablePixels, (target.Document as Document)?.Livery) is { } mismatch)
                    warnings.Add($"{Path.GetFileName(filePath)} — {mismatch}");
                if (!isPdf) warnings.AddRange(service.ImportWarnings.Select(w => $"{Path.GetFileName(filePath)} : {w}"));
            }
            // Page overflow is normal: retain the exact dimensions and use viewport feedback below.
            if (_viewModel.Document!=source) return;
            if (rasterOnly) SelectCreationTool();
            using (BeginFileImportUpdate())
            {
                batch?.Commit(paths.Count == 1 ? "Importer un fichier" : $"Importer {paths.Count} fichiers", BeginFileImportUpdate);
                var imported = _viewModel.Document.Layers.SelectMany(layer => layer.Shapes)
                    .Where(shape => !previousRoots.Contains(shape)).ToArray();
                SelectHistoryShapes(imported);
            }
            RefreshDocumentBackground();
            UpdateRecentShapes();
            UpdateSelectionUI();
            RefreshPointerSelectionVisuals();
            InteractionPerformance.Mark("T10.ImportRefresh.End");
            Services.PersonalLibraryDiagnostics.ObserveUiCompletion(this);
            ShowImportedObjectsFeedback(_viewModel.Document.Layers.SelectMany(layer => layer.Shapes)
                .Where(shape => !previousRoots.Contains(shape)).ToArray());
            if (warnings.Count > 0)
                await ShowMessage("Import à remarques", string.Join("\n", warnings));
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex)
        {
            if (ImportDiagnostics.Read(ex).Kind == ImportDiagnosticKind.Cancelled) return;
            await ShowMessage("Erreur", $"Erreur lors de l'import:\n{ImportDiagnostics.Read(ex).Message}" +
                (atomicBatch ? "\nAucun fichier du dépôt n'a été ajouté." : ""));
        }
    }

    private void ShowImportedObjectsFeedback(IReadOnlyList<IShape> imported)
    {
        var visuals = DrawingCanvas.Children.Where(control => control.Tag is IShape)
            .GroupBy(control => (IShape)control.Tag!).ToDictionary(group => group.Key, group => group.First());
        var bounds = Views.GroupVisualBounds.Measure(imported.Where(IsShapeEffectivelyVisible),
            shape => visuals.GetValueOrDefault(shape), useExistingLayout: true);
        if (bounds is { } visible) CanvasViewport.ShowImportFeedback(visible);
    }
}
