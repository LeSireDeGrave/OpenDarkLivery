/*
 * OpenDarkGrave - Logiciel de gravure laser open-source
 * 
 * Copyright (C) 2026 LeSireDeGrave (Pinel S.)
 * 
 * Ce programme est un logiciel libre : vous pouvez le redistribuer
 * et/ou le modifier selon les termes de la GNU General Public License
 * telle que publiée par la Free Software Foundation, version 3 ou
 * (à votre choix) toute version ultérieure.
 * 
 * Ce programme est distribué dans l'espoir qu'il sera utile,
 * mais SANS AUCUNE GARANTIE ; sans même la garantie implicite de
 * COMMERCIALISATION ou d'ADAPTATION À UN OBJET PARTICULIER.
 * Consultez la GNU General Public License pour plus de détails.
 * 
 * Vous avez dû recevoir une copie de la GNU General Public License
 * avec ce programme. Si ce n'est pas le cas, consultez :
 * <https://www.gnu.org/licenses/gpl-3.0.html>.
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace OpenDarkLivery.Candidate.Core;

// ============================================
// Interface IImporter
// ============================================

public interface IImporter
{
    string FormatName { get; }
    string[] SupportedExtensions { get; }
    bool CanImport(string filePath);
    IDocument Import(string filePath);
}

// ============================================
// Interface IExporter
// ============================================

public interface IExporter
{
    string FormatName { get; }
    string[] SupportedExtensions { get; }
    bool CanExport(string filePath);
    void Export(IDocument document, string filePath);
}

// ============================================
// Interface IImportExportService
// ============================================

public interface IImportExportService
{
    void RegisterImporter(IImporter importer);
    void RegisterExporter(IExporter exporter);
    IDocument Import(string filePath);
    void Export(IDocument document, string filePath);
    void Open(string filePath, IDocument currentDocument);
    string[] GetSupportedImportFormats();
    string[] GetSupportedExportFormats();
}

// ============================================
// Implémentation du service
// ============================================

public sealed class ImportExportService : IImportExportService
{
    private readonly List<IImporter> _importers = new();
    private readonly List<IExporter> _exporters = new();

    public static bool CanOpen(DocumentFormat format) => format is DocumentFormat.Odg or DocumentFormat.Svg or DocumentFormat.Dxf or DocumentFormat.Cdr or DocumentFormat.LightBurn || PdfImporter.Supports(format) || RasterImporter.Supports(format);
    public IReadOnlyList<string> ImportWarnings { get; private set; } = Array.Empty<string>();

    public static ImportExportService CreateDefault()
    {
        var service = new ImportExportService();
        service.RegisterImporter(new SvgImporter(new GeometryService()));
        service.RegisterImporter(new RasterImporter());
        service.RegisterImporter(new PdfImporter());
        service.RegisterImporter(new DxfImporter());
        service.RegisterImporter(new CdrImporter());
        service.RegisterImporter(new LightBurnImporter());
        service.RegisterExporter(new PdfExporter());
        return service;
    }

    public void Open(string filePath, IDocument currentDocument) => Open(filePath, currentDocument, out _);

    public void Open(string filePath, IDocument currentDocument, out DocumentFormat format)
    {
        format = DocumentFormat.Unknown;
        ArgumentNullException.ThrowIfNull(currentDocument);
        var detection = DocumentFormatDetector.Detect(filePath);
        format = detection.Format;
        ThrowIfUnavailable(detection);
        if (detection.Format == DocumentFormat.Odg)
        {
            // Document.Load already prepares and validates before committing. Keep its diagnostics.
            currentDocument.Load(filePath);
            return;
        }
        var imported = ImportDetected(filePath, detection);
        if (imported.Layers.Any(layer => layer.Shapes.Count > 0))
        {
            var placement = ImportedDrawingPlacement.Apply(imported, imported.PageBounds);
            if (format == DocumentFormat.LightBurn && imported is Document placed) placed.ValidateDxfImport();
            // An oversize drawing is valid; the host selects/frames it without a modal warning.
        }
        currentDocument.NewFromImport(imported);
    }

    private static void ThrowIfUnavailable(DocumentFormatDetection detection)
    {
        if (detection.ErrorMessage is not { } message) return;
        throw ImportDiagnostics.Exception(detection.Diagnostic ?? new(detection.IsInvalid ? ImportDiagnosticKind.Invalid : ImportDiagnosticKind.Unsupported, message));
    }

    private IImporter? FindImporter(DocumentFormat format)
    {
        var extension = format switch { DocumentFormat.LightBurn => ".lbrn", DocumentFormat.Cdr => ".cdr", DocumentFormat.Dxf => ".dxf", DocumentFormat.Pdf or DocumentFormat.AiPdf => ".pdf", DocumentFormat.Svg => ".svg", DocumentFormat.Png => ".png",
            DocumentFormat.Jpeg => ".jpg", DocumentFormat.Bmp => ".bmp", DocumentFormat.WebP => ".webp", DocumentFormat.Dds => ".dds", _ => null };
        return _importers.FirstOrDefault(item => extension != null && item.SupportedExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase));
    }

    public FileDropPlan PlanFileDrop(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0) return new(FileDropAction.Reject, "Déposez un fichier local.");
        if (paths.Any(Directory.Exists)) return new(FileDropAction.Reject, "Le glisser-déposer de dossiers n'est pas encore pris en charge.");
        if (paths.Any(OpenDarkLivery.Candidate.Services.LayeredArtwork.Supports))
            return paths.Count == 1 ? new(FileDropAction.Open, "Relâcher pour ouvrir le document PSD ou XCF")
                : new(FileDropAction.Reject, "Ouvrez un document PSD ou XCF à la fois.");
        try
        {
            var detected = paths.Select(DocumentFormatDetector.Detect).ToArray();
            var native = detected.Count(d => d.Format == DocumentFormat.Odg);
            if (native > 0 && native != paths.Count) return new(FileDropAction.Reject, "Un fichier ODG doit être ouvert séparément des fichiers à importer.");
            if (native > 1) return new(FileDropAction.Reject, "Un seul document ODG peut être ouvert à la fois.");
            foreach (var item in detected)
            {
                if (item.ErrorMessage is { } error) return new(FileDropAction.Reject, error);
                if (item.Format != DocumentFormat.Odg && FindImporter(item.Format) == null)
                    return new(FileDropAction.Reject, $"Le format {item.Name} est reconnu mais son import n'est pas encore disponible.");
            }
            return native == 1 ? new(FileDropAction.Open, "Relâcher pour ouvrir") :
                new(FileDropAction.Import, paths.Count == 1 ? "Relâcher pour importer" : $"{paths.Count} fichiers seront importés");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { return new(FileDropAction.Reject, "Impossible de lire un des fichiers déposés."); }
    }

    public IDocument ImportDxf(string filePath, double? millimetersPerUnit = null)
    {
        var result = new DxfImporter().ImportWithReport(filePath, millimetersPerUnit);
        ImportWarnings = result.Report.Warnings;
        return result.Document;
    }

    private IDocument ImportDetected(string filePath, DocumentFormatDetection detection, CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        ThrowIfUnavailable(detection);
        // Match the proven content, never CanImport(filePath)'s extension heuristic.
        ImportWarnings = Array.Empty<string>();
        var importer = FindImporter(detection.Format);
        if (importer == null)
            throw new NotSupportedException($"Le format {detection.Name} est reconnu mais son import n'est pas encore disponible.");
        try
        {
            if (importer is DxfImporter dxf)
            {
                var result = dxf.ImportWithReport(filePath); ImportWarnings = result.Report.Warnings; return result.Document;
            }
            var document = importer is SvgImporter svgImporter ? svgImporter.Import(filePath, cancellation) : importer.Import(filePath);
            if (detection.Format == DocumentFormat.Cdr && document is Document nativeCdr)
                nativeCdr.ValidateDxfImport(); // Same native persistence validator as insertion into an existing document.
            if (importer is SvgImporter svg) ImportWarnings = svg.Warnings;
            if (importer is CdrImporter cdr) ImportWarnings = cdr.Warnings;
            if (importer is LightBurnImporter lightBurn) ImportWarnings = lightBurn.Warnings;
            return document;
        }
        catch (CdrImportException) { throw; }
        catch (LightBurnImportException) { throw; }
        catch (DxfImportException) { throw; }
        catch (RasterImportException) { throw; }
        catch (PdfImportException) { throw; }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (detection.Format == DocumentFormat.Svg && ex is not (FileNotFoundException or DirectoryNotFoundException or UnauthorizedAccessException))
        { throw SvgImportDiagnostics.ForUser(ex); }
        catch (Exception ex) when (ex is not (FileNotFoundException or DirectoryNotFoundException or UnauthorizedAccessException))
        {
            throw ImportDiagnostics.ForUser(ex);
        }
    }

    public async Task<IDocument> ImportAsync(string filePath, CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        var detection = DocumentFormatDetector.Detect(filePath);
        ThrowIfUnavailable(detection);
        if (detection.Format != DocumentFormat.Cdr) return ImportDetected(filePath, detection, cancellation);
        ImportWarnings = Array.Empty<string>();
        var importer = _importers.OfType<CdrImporter>().FirstOrDefault()
            ?? throw new CdrImportException("Le helper CDR privé est indisponible sur cette plateforme.", kind: ImportDiagnosticKind.Dependency);
        var document = await Task.Run(() => importer.ImportDocumentAsync(filePath, cancellation), cancellation);
        ImportWarnings = importer.Warnings;
        return document;
    }

    public void RegisterImporter(IImporter importer)
    {
        if (importer == null)
            throw new ArgumentNullException(nameof(importer));
        _importers.Add(importer);
    }

    public void RegisterExporter(IExporter exporter)
    {
        if (exporter == null)
            throw new ArgumentNullException(nameof(exporter));
        _exporters.Add(exporter);
    }

    public IDocument Import(string filePath)
    {
        if (string.IsNullOrEmpty(filePath))
            throw new ArgumentException("Le chemin ne peut pas être vide", nameof(filePath));
        
        return ImportDetected(filePath, DocumentFormatDetector.Detect(filePath));
    }

    public void Export(IDocument document, string filePath)
    {
        if (document == null)
            throw new ArgumentNullException(nameof(document));
        if (string.IsNullOrEmpty(filePath))
            throw new ArgumentException("Le chemin ne peut pas être vide", nameof(filePath));
        
        foreach (var exporter in _exporters)
        {
            if (exporter.CanExport(filePath))
            {
                exporter.Export(document, filePath);
                return;
            }
        }
        
        throw new NotSupportedException($"Format non supporté : {filePath}");
    }

    public string[] GetSupportedImportFormats()
    {
        var formats = new List<string>();
        foreach (var importer in _importers)
        {
            formats.AddRange(importer.SupportedExtensions);
        }
        return formats.ToArray();
    }

    public string[] GetSupportedExportFormats()
    {
        var formats = new List<string>();
        foreach (var exporter in _exporters)
        {
            formats.AddRange(exporter.SupportedExtensions);
        }
        return formats.ToArray();
    }
}
