// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.IO;
using System.Threading;
using OpenDarkLivery.Candidate.Core;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Services;

/// <summary>Validate through the existing CDR importer before publishing a thumbnail or vector fallback.</summary>
public sealed class CdrPreviewProvider : IPreviewProvider
{
    internal const string UnavailableMessage = "Aperçu indisponible pour ce fichier CDR";
    private readonly Func<string, CancellationToken, (IDocument Document, string Warnings)> _import;
    public CdrPreviewProvider() => _import = (path, token) =>
    {
        var importer = new CdrImporter();
        var document = importer.ImportDocumentAsync(path, token).GetAwaiter().GetResult();
        return (document, string.Join("\n", importer.Warnings));
    };
    internal CdrPreviewProvider(Func<string, CancellationToken, IDocument> import) => _import = (path, token) => (import(path, token), "");
    public string Id => "odg.cdr";
    public string Version => "3-validated-native-text";
    public bool Supports(DocumentFormat format) => format == DocumentFormat.Cdr;

    public PreviewResult Create(PreviewRequest request, DocumentFormat format, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            // Preserve the bounded container check before starting the native helper.
            var resources = CdrPreviewSource.Read(request.Path, cancellationToken);
            var result = _import(request.Path, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var resource in resources)
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var source = Decode(resource);
                if (source == null) continue;
                var frame = PreviewFraming.Fit(new(0, 0, source.Width, source.Height), request.Width, request.Height, request.PixelsPerDip);
                using var output = new SKBitmap(request.Width, request.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
                using (var canvas = new SKCanvas(output))
                {
                    canvas.Clear(SKColors.Transparent);
                    using var image = SKImage.FromBitmap(source);
                    canvas.DrawImage(image, new SKRect((float)frame.X, (float)frame.Y,
                        (float)(frame.X + source.Width * frame.Scale), (float)(frame.Y + source.Height * frame.Scale)),
                        new SKSamplingOptions(SKFilterMode.Linear));
                }
                cancellationToken.ThrowIfCancellationRequested();
                return new(PreviewStatus.Ready, format, PreviewSceneRenderer.Encode(output),
                    "Miniature embarquée du CDR ; résolution et contenu fournis par le fichier.\nImportabilité vérifiée par le lecteur ODG." +
                    (result.Warnings.Length == 0 ? "" : "\n" + result.Warnings));
            }
            return new(PreviewStatus.Ready, format, PreviewSceneRenderer.Render(result.Document, request.Width, request.Height,
                cancellationToken, request.PixelsPerDip), "Aperçu vectoriel CDR via le lecteur existant." +
                (result.Warnings.Length == 0 ? "" : "\n" + result.Warnings));
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception e) when (e is not OutOfMemoryException)
        { return PreviewResult.Failure(format, e); }
    }

    private static SKBitmap? Decode(CdrPreviewResource resource)
    {
        var bytes = resource.MediaType == "image/x-dib" ? DibToBmp(resource.Bytes) : resource.Bytes;
        if (bytes == null) return null;
        using var data = SKData.CreateCopy(bytes);
        using var codec = SKCodec.Create(data);
        if (codec == null || codec.EncodedFormat is not (SKEncodedImageFormat.Png or SKEncodedImageFormat.Bmp) || codec.FrameCount > 1) return null;
        var width = codec.Info.Width; var height = codec.Info.Height;
        if (width <= 0 || height <= 0 || width > 4096 || height > 4096 || (long)width * height * 4 > CdrPreviewSource.Limit)
            throw ImportDiagnostics.WithKind(new InvalidDataException("CDR thumbnail dimensions exceed limits."), ImportDiagnosticKind.Limit);
        var bitmap = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
        if (codec.GetPixels(bitmap.Info, bitmap.GetPixels()) == SKCodecResult.Success) return bitmap;
        bitmap.Dispose(); return null;
    }

    // DISP type 8 is a Windows DIB without the 14-byte BMP file header.
    // Accept bounded BITMAPINFOHEADER-compatible, uncompressed DIBs; other encodings use the vector fallback.
    private static byte[]? DibToBmp(byte[] dib)
    {
        if (dib.Length < 40) return null;
        var header = BinaryPrimitives.ReadUInt32LittleEndian(dib);
        var bits = BinaryPrimitives.ReadUInt16LittleEndian(dib.AsSpan(14));
        var compression = BinaryPrimitives.ReadUInt32LittleEndian(dib.AsSpan(16));
        var colors = BinaryPrimitives.ReadUInt32LittleEndian(dib.AsSpan(32));
        if (header < 40 || header > dib.Length || compression != 0 || bits is not (1 or 4 or 8 or 24 or 32)) return null;
        if (bits <= 8 && colors == 0) colors = (uint)(1 << bits);
        var offset = (long)header + colors * 4L;
        if (offset >= dib.Length) return null;
        var bmp = new byte[dib.Length + 14]; bmp[0] = (byte)'B'; bmp[1] = (byte)'M';
        BinaryPrimitives.WriteUInt32LittleEndian(bmp.AsSpan(2), (uint)bmp.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(bmp.AsSpan(10), (uint)(14 + offset));
        dib.CopyTo(bmp, 14); return bmp;
    }
}
