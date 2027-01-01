// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Threading;
using SkiaSharp;
using OpenDarkLivery.Candidate.Core.Persistence;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Admits a raster by its predicted allocation peak before decoding its full pixels.</summary>
public sealed class RasterImporter : IImporter
{
    public string FormatName => "Image";
    public string[] SupportedExtensions => new[] { ".png", ".jpg", ".jpeg", ".bmp", ".webp", ".dds" };
    internal static bool Supports(DocumentFormat format) => format is DocumentFormat.Png or DocumentFormat.Jpeg or DocumentFormat.Bmp or DocumentFormat.WebP or DocumentFormat.Dds;
    public bool CanImport(string path) => File.Exists(path) && Supports(DocumentFormatDetector.Detect(path).Format);
    internal const string SizeError = "L’image dépasse la capacité du tampon natif de décodage. Aucune image n’a été ajoutée.";
    internal const string UnsupportedFormatError = "Ce format d'image n'est pas encore pris en charge.";

    public IDocument Import(string filePath) => Import(filePath, default);

    internal IDocument Import(string filePath, CancellationToken token)
    {
        using var timing = InteractionPerformance.Measure("Raster.Import");
        InteractionPerformance.Mark("Raster.Admission.Begin");
        token.ThrowIfCancellationRequested();
        using var stream = File.OpenRead(filePath);
        var sourceLength = stream.Length;
        var sourceWrite = File.GetLastWriteTimeUtc(filePath).Ticks;
        if (sourceLength > Array.MaxLength) throw new RasterImportException(SizeError, kind: RasterImportFailure.Limit);
        Span<byte> signature=stackalloc byte[4];
        var dds=stream.Read(signature)==4 && signature.SequenceEqual("DDS "u8);
        stream.Position=0;
        if (dds) return OpenDarkLivery.Candidate.Services.DdsTexture.Import(filePath,stream,token);
        var peak = checked(2 * sourceLength + RasterMemoryBudget.WorkspaceBytes);
        RasterMemoryBudget.Ensure(peak);
        int? headerWidth = null, headerHeight = null;
        // Codec header inspection allocates no full decoded raster. The file is reopened by
        // the decoding codec below only after admission; pixels are decoded exactly once.
        using (var headerFile = File.OpenRead(filePath))
        using (var headerStream = new SKManagedStream(headerFile))
        using (var header = SKCodec.Create(headerStream))
        {
            if (header != null)
            {
                headerWidth = header.Info.Width; headerHeight = header.Info.Height;
                EnsurePixelBuffer(headerWidth.Value, headerHeight.Value);
                peak = RasterMemoryBudget.ImportPeak(header.Info.Width, header.Info.Height, sourceLength);
            }
        }
        using var reservation = RasterMemoryBudget.Reserve(peak, headerWidth, headerHeight);
        InteractionPerformance.Mark("Raster.Admission.End", peak);
        if (stream.Length != sourceLength) throw new RasterImportException("Le fichier image a changé pendant sa lecture.");
        var bytes = new byte[checked((int)sourceLength)];
        stream.ReadExactly(bytes);
        InteractionPerformance.Mark("Raster.Read.End", sourceLength);
        token.ThrowIfCancellationRequested();
        var format = DocumentFormatDetector.Detect(new MemoryStream(bytes, false), filePath).Format;
        if (format is DocumentFormat.Tiff or DocumentFormat.Heic or DocumentFormat.Heif) throw new RasterImportException(UnsupportedFormatError, kind: RasterImportFailure.Unsupported);
        if (!Supports(format)) throw new RasterImportException("Ce fichier ne contient pas une image PNG, JPEG, BMP ou WebP valide.");
        try
        {
            var dpi = RasterMetadata.Read(bytes, format);
            using var data = SKData.CreateCopy(bytes);
            using var codec = SKCodec.Create(data) ?? throw new InvalidDataException();
            var expected = format switch { DocumentFormat.Png => SKEncodedImageFormat.Png, DocumentFormat.Jpeg => SKEncodedImageFormat.Jpeg,
                DocumentFormat.Bmp => SKEncodedImageFormat.Bmp, _ => SKEncodedImageFormat.Webp };
            if (codec.EncodedFormat != expected) throw new InvalidDataException();
            var width = codec.Info.Width; var height = codec.Info.Height;
            if (width <= 0 || height <= 0) throw new InvalidDataException();
            var size = EnsurePixelBuffer(width, height);
            if (width != headerWidth || height != headerHeight)
                throw new RasterImportException("Le fichier image a changé pendant sa lecture.");
            // Recheck pressure immediately before the expensive allocation.
            RasterMemoryBudget.Ensure(checked(RasterMemoryBudget.ImportPeak(width, height, sourceLength) - 2 * sourceLength), width, height);
            // B2 imports still images; do not silently discard frames from an animated source.
            if (codec.FrameCount > 1) throw new RasterImportException("Les images animées ne sont pas prises en charge dans cet import.", kind: RasterImportFailure.Unsupported);
            token.ThrowIfCancellationRequested();
            var rgba = new byte[(int)size];
            // Documentary RGBA has no attached ICC profile: normalize into sRGB
            // at decoding rather than interpreting source gamut samples as sRGB.
            using var colorSpace = SKColorSpace.CreateSrgb();
            if (codec.GetPixels(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul, colorSpace), rgba) != SKCodecResult.Success)
                throw new InvalidDataException();
            InteractionPerformance.Mark("Raster.Decode.End", size);
            token.ThrowIfCancellationRequested();
            var orientation = dpi.Orientation ?? (ImageOrientation)codec.EncodedOrigin;
            // Skia already filled an exclusively owned RGBA buffer. Only an orientation
            // change needs a second full-size image.
            var pixels = orientation == ImageOrientation.Normal
                ? ImagePixels.TakeRgba(width, height, rgba, dpi.X ?? ImagePixels.FallbackDpi, dpi.Y ?? ImagePixels.FallbackDpi,
                    dpi.X.HasValue ? ImageDpiOrigin.Source : ImageDpiOrigin.Fallback,
                    dpi.Y.HasValue ? ImageDpiOrigin.Source : ImageDpiOrigin.Fallback, orientation)
                : ImagePixels.FromRgba(width, height, rgba, dpi.X, dpi.Y, orientation);
            ImageLinkResolver.RecordDecoded(filePath,pixels,sourceLength,sourceWrite,format);
            var document = new Document { Title = Path.GetFileNameWithoutExtension(filePath), Author = "Import image" };
            var image=new ImageShape(pixels,new(document.WidthMm/2,document.HeightMm/2),name:Path.GetFileNameWithoutExtension(filePath));
            image.ReferencePath=Path.GetFullPath(filePath);image.SetEmbedded(pixels,Path.GetFileName(filePath),format);
            document.ActiveLayer.AddShape(image);
            InteractionPerformance.Mark("Raster.ImageShapeReady");
            document.ValidateImageImport();
            InteractionPerformance.Mark("Raster.Validation.End");
            token.ThrowIfCancellationRequested();
            return document;
        }
        catch (RasterImportException) { throw; }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or OverflowException or IndexOutOfRangeException)
        { throw new RasterImportException($"Fichier {new DocumentFormatDetection(format).Name} invalide, tronqué ou endommagé.", ex); }
    }

    private static long EnsurePixelBuffer(int width, int height)
    {
        if (width <= 0 || height <= 0 || (long)width * height > Array.MaxLength / 4)
            throw new RasterImportException(SizeError, kind: RasterImportFailure.Limit);
        return RasterMemoryBudget.PixelBytes(width, height);
    }
}

internal enum RasterImportFailure { Invalid, Unsupported, Limit }

internal sealed class RasterImportException : IOException
{
    internal RasterImportFailure Kind { get; }
    internal RasterImportException(string message, Exception? inner = null, RasterImportFailure kind = RasterImportFailure.Invalid) : base(message, inner) => Kind = kind;
}
