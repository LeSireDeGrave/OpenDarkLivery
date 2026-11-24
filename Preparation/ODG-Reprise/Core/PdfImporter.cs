// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using SkiaSharp;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Tokenization.Scanner;
using UglyToad.PdfPig.Rendering.Skia;
using OpenDarkLivery.Candidate.Core.Persistence;

namespace OpenDarkLivery.Candidate.Core;

public sealed class PdfImporter : IImporter
{
    public const double MillimetersPerPoint = 25.4 / 72;
    public string FormatName => "PDF";
    public string[] SupportedExtensions => new[] { ".pdf", ".ai" };
    internal static bool Supports(DocumentFormat format) => format is DocumentFormat.Pdf or DocumentFormat.AiPdf;
    public bool CanImport(string path) => File.Exists(path) && DocumentFormatDetector.Detect(path) is { IsInvalid: false } detection && Supports(detection.Format);
    public IDocument Import(string path)
    {
        if (Inspect(path).PageCount != 1) throw new PdfImportException("Choisissez la page du PDF à importer.", kind: ImportDiagnosticKind.Unsupported);
        return Import(path, new PdfImportOptions());
    }

    public PdfImportInfo Inspect(string path, PdfImportLimits? limits = null) => Execute(() =>
    {
        using var pdf = Open(path, new PdfImportOptions { Limits = limits ?? new() }, out _);
        return new PdfImportInfo(pdf.NumberOfPages);
    });

    public IDocument Import(string path, PdfImportOptions options) => Execute<IDocument>(() =>
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!Enum.IsDefined(options.Mode) || !double.IsFinite(options.Dpi) || options.Dpi <= 0)
            throw new ArgumentOutOfRangeException(nameof(options));
        using var pdf = Open(path, options, out var parsing);
        if (options.PageNumber < 1 || options.PageNumber > pdf.NumberOfPages)
            throw new PdfImportException("La page PDF demandée n'existe pas.");
        if (!string.IsNullOrWhiteSpace(options.RasterSubstituteFontFamily) && options.FontSubstitutionWarning is null)
            throw new PdfImportException("Une substitution de police exige un avertissement explicite.", kind: ImportDiagnosticKind.Internal);
        PdfNativePage? native = null;
        PdfRasterPage page;
        if (options.Mode == PdfImportMode.Vector)
        {
            pdf.AddPageFactory<PdfNativePage, PdfNativePageFactory>();
            native = pdf.GetPage<PdfNativePage>(options.PageNumber);
            page = new(native.Width, native.Height, native.UserUnit);
        }
        else
        {
            pdf.AddPageFactory<PdfRasterPage, PdfRasterPageFactory>();
            page = pdf.GetPage<PdfRasterPage>(options.PageNumber);
        }
        var document = new Document { Title = Path.GetFileNameWithoutExtension(path), Author = "Import PDF" };
        document.WidthMm = page.Width * MillimetersPerPoint;
        document.HeightMm = page.Height * MillimetersPerPoint;
        if (options.Mode == PdfImportMode.Vector)
        {
            foreach (var shape in native!.Shapes) document.ActiveLayer.AddShape(shape);
        }
        else
        {
            var width = checked((int)Math.Ceiling(page.Width * options.Dpi / 72));
            var height = checked((int)Math.Ceiling(page.Height * options.Dpi / 72));
            parsing.Budget.Decoded(parsing.Budget.Image(width, height) * 3);
            pdf.AddSkiaPageFactory();
            using var picture = pdf.GetPageAsSKPicture(options.PageNumber);
            using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
            using (var canvas = new SKCanvas(bitmap))
            {
                canvas.Clear(SKColors.Transparent);
                // The renderer ignores UserUnit. Our page factory retains its physical value.
                canvas.Scale((float)(options.Dpi / 72 * page.UserUnit));
                canvas.DrawPicture(picture);
            }
            var pixels = Pixels(bitmap, options.Dpi, options.Dpi);
            var image = new ImageShape(pixels, new(document.WidthMm / 2, document.HeightMm / 2));
            // Pixel rounding must never change the physical page dimensions.
            image.Resize(document.WidthMm, document.HeightMm);
            document.ActiveLayer.AddShape(image);
        }
        document.ValidatePdfImport();
        return document;
    });

    internal static ImagePixels Pixels(SKBitmap source, double dpiX, double dpiY)
    {
        using var rgba = new SKBitmap(new SKImageInfo(source.Width, source.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        using var image = SKImage.FromBitmap(source);
        if (!image.ReadPixels(rgba.Info, rgba.GetPixels(), rgba.RowBytes, 0, 0))
            throw new PdfImportException("Impossible de décoder les pixels de l'image PDF.");
        var bytes = new byte[checked(source.Width * source.Height * 4)];
        Marshal.Copy(rgba.GetPixels(), bytes, 0, bytes.Length);
        return ImagePixels.FromRgba(source.Width, source.Height, bytes, dpiX, dpiY);
    }

    private static PdfDocument Open(string path, PdfImportOptions options, out PdfParsingOptions parsing)
    {
        options.Limits.Validate();
        using var input = File.OpenRead(path);
        if (input.Length == 0 || input.Length > options.Limits.MaxFileBytes)
            throw new PdfImportException("Le PDF est vide ou dépasse la taille de fichier configurée.", kind: input.Length == 0 ? ImportDiagnosticKind.Invalid : ImportDiagnosticKind.Limit);
        var bytes = new byte[checked((int)input.Length)];
        input.ReadExactly(bytes);
        var detection = DocumentFormatDetector.Detect(new MemoryStream(bytes, false), path);
        if (!Supports(detection.Format) || detection.IsInvalid)
            throw new PdfImportException(detection.ErrorMessage ?? "Ce fichier n'est pas un PDF pris en charge.");
        var end = System.Text.Encoding.ASCII.GetString(bytes.AsSpan(Math.Max(0, bytes.Length - 1024)));
        if (!end.TrimEnd().EndsWith("%%EOF", StringComparison.Ordinal))
            throw new PdfImportException("PDF tronqué : marqueur de fin absent.");
        parsing = new PdfParsingOptions(options);
        parsing.Budget.Decoded(bytes.Length);
        var pdf = PdfDocument.Open(bytes, parsing);
        try
        {
            if (pdf.NumberOfPages < 1 || pdf.NumberOfPages > options.Limits.MaxPages)
                throw new PdfImportException("Le nombre de pages PDF dépasse la limite configurée ou est nul.", kind: pdf.NumberOfPages < 1 ? ImportDiagnosticKind.Invalid : ImportDiagnosticKind.Limit);
            if (pdf.Structure.CrossReferenceTable.ObjectOffsets.Count > options.Limits.MaxObjects)
                throw new PdfImportException("Le nombre d'objets PDF dépasse la limite configurée.", kind: ImportDiagnosticKind.Limit);
            return pdf;
        }
        catch { pdf.Dispose(); throw; }
    }

    private static T Execute<T>(Func<T> action)
    {
        try { return action(); }
        catch (PdfImportException) { throw; }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (ex is not (FileNotFoundException or DirectoryNotFoundException or UnauthorizedAccessException or OutOfMemoryException))
        { throw new PdfImportException(ImportDiagnostics.Read(ex).Message!, ex, ImportDiagnostics.Read(ex).Kind); }
    }
}

internal sealed class PdfParsingOptions : ParsingOptions, ISkiaRenderPolicy
{
    public PdfImportOptions Import { get; }
    public PdfImportBudget Budget { get; }
    public PdfParsingOptions(PdfImportOptions options)
    {
        Import = options;
        Budget = new(options.Limits);
        UseLenientParsing = false;
        SkipMissingFonts = false;
        ClipPaths = false;
        MaxStackDepth = options.Limits.MaxResourceDepth;
        FilterProvider = new PdfImportFilters(Budget);
        Logger = new PdfStrictLog();
    }
    private int _resourceDepth;
    private readonly System.Collections.Generic.HashSet<string> _fontWarnings = new(StringComparer.Ordinal);
    public SKTypeface ResolveFont(UglyToad.PdfPig.PdfFonts.IFont font, string unicode) =>
        PdfRasterFontResolver.Resolve(font, unicode, Import.RasterSubstituteFontFamily, warning =>
        {
            if (Import.FontSubstitutionWarning is null) throw new PdfImportException("Avertissement de substitution manquant.", kind: ImportDiagnosticKind.Internal);
            if (_fontWarnings.Add(warning)) Import.FontSubstitutionWarning(warning);
        });
    public IDisposable EnterOperations(int count)
    {
        Budget.Operations(count);
        if (_resourceDepth >= Import.Limits.MaxResourceDepth) throw new PdfImportException("Ressources PDF trop imbriquées.", kind: ImportDiagnosticKind.Limit);
        _resourceDepth++;
        return new ResourceScope(this);
    }
    private sealed class ResourceScope(PdfParsingOptions owner) : IDisposable
    { public void Dispose() => owner._resourceDepth--; }
    public void CheckStack(int depth)
    {
        if (depth >= Import.Limits.MaxResourceDepth) throw new PdfImportException("Imbrication graphique PDF excessive.", kind: ImportDiagnosticKind.Limit);
    }
    public void AllocateImage(int width, int height) => Budget.Decoded(Budget.Image(width, height) * 3);
    public void ValidateImage(UglyToad.PdfPig.Tokens.DictionaryToken dictionary, UglyToad.PdfPig.Tokenization.Scanner.IPdfTokenScanner scanner)
    {
        var visited = new System.Collections.Generic.HashSet<UglyToad.PdfPig.Tokens.DictionaryToken>();
        Visit(dictionary, 0);
        void Visit(UglyToad.PdfPig.Tokens.DictionaryToken token, int depth)
        {
            if (depth >= Import.Limits.MaxResourceDepth || !visited.Add(token)) throw new PdfImportException("Masque image PDF récursif.", kind: ImportDiagnosticKind.Limit);
            if (token.TryGet(UglyToad.PdfPig.Tokens.NameToken.Width, scanner, out UglyToad.PdfPig.Tokens.NumericToken? width) &&
                token.TryGet(UglyToad.PdfPig.Tokens.NameToken.Height, scanner, out UglyToad.PdfPig.Tokens.NumericToken? height))
                AllocateImage(width.Int, height.Int);
            foreach (var name in new[] { UglyToad.PdfPig.Tokens.NameToken.Smask, UglyToad.PdfPig.Tokens.NameToken.Mask })
                if (token.TryGet(name, scanner, out UglyToad.PdfPig.Tokens.StreamToken? mask)) Visit(mask.StreamDictionary, depth + 1);
            visited.Remove(token);
        }
    }

}


internal sealed class PdfStrictLog : UglyToad.PdfPig.Logging.ILog
{
    public void Debug(string message) { }
    public void Debug(string message, Exception exception) { }
    public void Warn(string message)
    {
        // Both ODG page factories retain UserUnit; raster applies it on the canvas.
        if (message == "User space unit other than 1 is not implemented") return;
        throw new PdfImportException($"PDF refusé : {message}");
    }
    public void Error(string message) => throw new PdfImportException($"Rendu PDF impossible : {message}");
    public void Error(string message, Exception exception) => throw new PdfImportException(ImportDiagnostics.Read(exception).Message!, exception, ImportDiagnostics.Read(exception).Kind);
}
