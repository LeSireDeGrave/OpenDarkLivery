// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Threading;
using OpenDarkLivery.Candidate.Core;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Services;

public sealed class RasterPreviewProvider : IPreviewProvider
{
    public string Id => "odg.raster";
    public string Version => "2-srgb-physical";
    public bool Supports(DocumentFormat format) => RasterImporter.Supports(format) || format is DocumentFormat.Tiff or DocumentFormat.Heic or DocumentFormat.Heif;
    public PreviewResult Create(PreviewRequest request, DocumentFormat format, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!RasterImporter.Supports(format))
            return PreviewResult.Failure(format, new ImportDiagnostic(ImportDiagnosticKind.Unsupported, RasterImporter.UnsupportedFormatError));
        // Existing decoder enforces dimensions, orientation, allowed codecs and animation policy.
        IDocument document;
        try
        {
            if(format==DocumentFormat.Dds)
            {
                using var stream=System.IO.File.OpenRead(request.Path);
                document=DdsTexture.Import(request.Path,stream,cancellationToken,request.Width,request.Height);
            }
            else document = new RasterImporter().Import(request.Path, cancellationToken);
        }
        catch (RasterImportException error)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return PreviewResult.Failure(format, error);
        }
        cancellationToken.ThrowIfCancellationRequested();
        var pixels = ((ImageShape)document.ActiveLayer.Shapes.Single()).Pixels;
        using var renderingReservation = RasterMemoryBudget.Reserve(checked(2 * RasterMemoryBudget.PixelBytes(pixels.Width,pixels.Height) +
            16L * request.Width * request.Height + RasterMemoryBudget.WorkspaceBytes));
        using var source = PreviewSceneRenderer.Raster(pixels);
        // Fit the same physical rectangle as ImageShape, including per-axis DPI.
        var scale = Math.Min(request.Width / pixels.WidthMm, request.Height / pixels.HeightMm);
        using var output = new SKBitmap(Math.Max(1, (int)Math.Round(pixels.WidthMm * scale)),
            Math.Max(1, (int)Math.Round(pixels.HeightMm * scale)), SKColorType.Rgba8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(output))
        {
            canvas.Clear(SKColors.Transparent);
            using var image = SKImage.FromBitmap(source);
            canvas.DrawImage(image, new SKRect(0, 0, output.Width, output.Height), new SKSamplingOptions(SKFilterMode.Linear));
        }
        cancellationToken.ThrowIfCancellationRequested();
        return new(PreviewStatus.Ready, format, PreviewSceneRenderer.Encode(output));
    }
}

public sealed class SvgPreviewProvider : IPreviewProvider
{
    public string Id => "odg.svg";
    public string Version => "3-svg-v1";
    public bool Supports(DocumentFormat format) => format == DocumentFormat.Svg;
    public PreviewResult Create(PreviewRequest request, DocumentFormat format, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var importer = new SvgImporter(new GeometryService());
            var document = importer.Import(request.Path, cancellationToken);
            var image = PreviewSceneRenderer.Render(document, request.Width, request.Height, cancellationToken, request.PixelsPerDip);
            return new(PreviewStatus.Ready, format, image, importer.Warnings.Count == 0 ? null : string.Join("\n", importer.Warnings));
        }
        catch (Exception e) when (e is NotSupportedException or InvalidDataException or IOException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var diagnostic = SvgImportDiagnostics.Read(e);
            return PreviewResult.Failure(format, new ImportDiagnostic((ImportDiagnosticKind)diagnostic.Kind, diagnostic.Message));
        }
    }
}

public sealed class DxfPreviewProvider : IPreviewProvider
{
    public string Id => "odg.dxf";
    public string Version => "3-dxf-2d";
    public bool Supports(DocumentFormat format) => format == DocumentFormat.Dxf;
    public PreviewResult Create(PreviewRequest request, DocumentFormat format, CancellationToken cancellationToken)
    {
        DxfImportResult result;
        try { result = new DxfImporter().ImportWithReport(request.Path, request.DxfMillimetersPerUnit); }
        catch (DxfUnitsRequiredException e) { return PreviewResult.Failure(format, e); }
        // The imported scene is detached. Reuse ODG's existing glyph-to-path adapter
        // for this preview only; the document opened/imported by the user retains native text.
        foreach (var layer in result.Document.Layers)
        foreach (var text in layer.Shapes.OfType<ITextShape>().ToArray())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var outlines = new Views.TextToPathConverter(null).Convert(text);
            layer.RemoveShape(text);
            foreach (var outline in outlines) { outline.DocumentTransform = text.DocumentTransform; outline.IsVisible = text.IsVisible; layer.AddShape(outline); }
        }
        return new(PreviewStatus.Ready, format,
            PreviewSceneRenderer.Render(result.Document, request.Width, request.Height, cancellationToken,request.PixelsPerDip),
            result.Report.Warnings.Count == 0 ? null : string.Join("\n", result.Report.Warnings));
    }
}
