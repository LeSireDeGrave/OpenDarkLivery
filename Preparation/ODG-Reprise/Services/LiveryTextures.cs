// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using OpenDarkLivery.Candidate.Core;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Services;

internal static class LiveryTextures
{
    internal static byte[] EncodePng(int width, int height, ReadOnlySpan<byte> rgba)
    {
        if (width < 1 || height < 1 || (long)width * height != rgba.Length / 4L || rgba.Length % 4 != 0)
            throw new ArgumentException("Dimensions PNG incohérentes.");
        using var memory = RasterMemoryBudget.Reserve(rgba.Length * 3L, width, height);
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        rgba.CopyTo(bitmap.GetPixelSpan());
        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100) ?? throw new IOException("Encodage PNG impossible.");
        return encoded.ToArray();
    }

    internal static ImagePixels ReadPng(string path) => ReadImage(path, allowJpeg: false, limit: 6144);

    internal static ImagePixels ReadPng(byte[] bytes, int limit = 4096)
    {
        using var source = new MemoryStream(bytes, false);
        using var codec = SKCodec.Create(source);
        if (codec == null || codec.EncodedFormat != SKEncodedImageFormat.Png)
            throw new InvalidDataException("Image PNG attendue.");
        return Decode(codec, limit);
    }
    internal static ImagePixels ReadWorkshopGuide(string path, bool ams2)
    {
        var pixels = ReadPng(path);
        if (!RasterUvCoverage.UsableGuide(pixels))
            throw new InvalidDataException("Le guide UV est vide, uniforme ou transparent. Choisissez un autre calque.");
        return pixels;
    }

    internal static ImagePixels ReadWorkshopGuide(string path, WorkshopVehicle vehicle)
    {
        var guide = ReadWorkshopGuide(path, vehicle.Game == "ams2");
        if (vehicle.Game == "ams2" && Ams2Vehicle.Find(vehicle.Id) is { } car
            && (long)guide.Width * car.AtlasSize.Height != (long)guide.Height * car.AtlasSize.Width)
            throw new InvalidDataException($"Utilisez l'atlas BODY de la {vehicle.Label} ({car.AtlasSize.Width} × {car.AtlasSize.Height} px).");
        if (vehicle.Width > 0 && vehicle.Game != "ams2" && (guide.Width != vehicle.Width || guide.Height != vehicle.Height))
            throw new InvalidDataException($"Le guide exact doit mesurer {vehicle.Width} × {vehicle.Height} px.");
        return guide;
    }

    internal static bool ValidGuide(string path, WorkshopVehicle vehicle)
    {
        try { ReadWorkshopGuide(path, vehicle); return true; }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { return false; }
    }

    internal static ImagePixels ReadPreviewImage(string path) => ReadImage(path, allowJpeg: true);

    private static ImagePixels ReadImage(string path, bool allowJpeg, int limit = 4096)
    {
        using var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (source.Length > 80L * 1024 * 1024) throw new InvalidDataException("Image trop volumineuse.");
        using var codec = SKCodec.Create(source);
        if (codec == null || (codec.EncodedFormat != SKEncodedImageFormat.Png
            && (!allowJpeg || codec.EncodedFormat != SKEncodedImageFormat.Jpeg)))
            throw new InvalidDataException(allowJpeg ? "Choisissez une image PNG ou JPEG." : "Choisissez une image PNG.");
        return Decode(codec, limit);
    }

    internal static ImagePixels ReadReference(string path) =>
        string.Equals(Path.GetExtension(path), ".tga", StringComparison.OrdinalIgnoreCase) ? ReadTga(path) : ReadPng(path);

    internal static int FirstInvalidLmuRegionPixel(ImagePixels regions)
    {
        var rgba = regions.Rgba;
        for (var i = 0; i < rgba.Length; i += 4)
        {
            if (rgba[i + 3] == 255 && (rgba[i], rgba[i + 1], rgba[i + 2]) is
                (0, 0, 0) or (255, 0, 0) or (0, 255, 0) or (0, 0, 255) or (255, 255, 255)) continue;
            return i / 4;
        }
        return -1;
    }

    internal static ImagePixels ReadTga(string path)
    {
        using var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return ReadTga(source);
    }

    internal static ImagePixels ReadTga(Stream source)
    {
        Span<byte> header = stackalloc byte[18];
        source.ReadExactly(header);
        var width = BinaryPrimitives.ReadUInt16LittleEndian(header[12..]);
        var height = BinaryPrimitives.ReadUInt16LittleEndian(header[14..]);
        var channels = header[16] / 8;
        var descriptor = header[17];
        if (header[1] != 0 || header[2] is not (2 or 10) || header[16] is not (24 or 32)
            || (descriptor & 0xc0) != 0 || (descriptor & 15) != 0 && (channels != 4 || (descriptor & 15) != 8)
            || width is < 1 or > 4096 || height is < 1 or > 4096 || source.Length > 90L * 1024 * 1024)
            throw new InvalidDataException("TGA couleur 24 ou 32 bits, au plus 4096 × 4096, attendu.");
        var pixels = width * height;
        using var reservation = RasterMemoryBudget.Reserve(pixels * 8L, width, height);
        source.Position += header[0];
        using var input = new BufferedStream(source, 64 * 1024);
        var rgba = new byte[pixels * 4];
        Span<byte> packet = stackalloc byte[128 * 4];
        var at = 0;
        while (at < pixels)
        {
            int flags = header[2] == 10 ? input.ReadByte() : Math.Min(128, pixels - at) - 1;
            if (flags < 0) throw new InvalidDataException("Paquet TGA incomplet.");
            var length = (flags & 127) + 1;
            if (length > pixels - at) throw new InvalidDataException("Paquet TGA hors image.");
            var repeat = (flags & 128) != 0;
            input.ReadExactly(packet[..((repeat ? 1 : length) * channels)]);
            for (var i = 0; i < length; i++, at++)
            {
                var x = at % width;
                var y = at / width;
                if ((descriptor & 0x10) != 0) x = width - 1 - x;
                if ((descriptor & 0x20) == 0) y = height - 1 - y;
                var target = (y * width + x) * 4;
                var offset = repeat ? 0 : i * channels;
                rgba[target] = packet[offset + 2];
                rgba[target + 1] = packet[offset + 1];
                rgba[target + 2] = packet[offset];
                rgba[target + 3] = (descriptor & 15) == 8 ? packet[offset + 3] : (byte)255;
            }
        }
        return ImagePixels.FromRgba(width, height, rgba);
    }

    internal static ImagePixels ReadRenderedPng(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        using var codec = SKCodec.Create(stream) ?? throw new InvalidDataException("Rendu de texture illisible.");
        // Internal render. Only external templates carry format-specific limits.
        return Decode(codec, null);
    }

    private static ImagePixels Decode(SKCodec codec, int? limit)
    {
        var width = codec.Info.Width;
        var height = codec.Info.Height;
        if (width < 1 || height < 1 || (long)width * height > Array.MaxLength / 4 || codec.FrameCount > 1
            || (limit is int max && (width > max || height > max || (long)width * height > 4096L * max)))
            throw new InvalidDataException("PNG fixe hors du budget de dimensions.");
        using var decodeBudget = RasterMemoryBudget.Reserve(RasterMemoryBudget.PixelBytes(width, height) * 2, width, height);
        using var colorSpace = SKColorSpace.CreateSrgb();
        var info = new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul, colorSpace);
        using var bitmap = new SKBitmap(info);
        if (bitmap.GetPixels() == IntPtr.Zero || codec.GetPixels(info, bitmap.GetPixels()) != SKCodecResult.Success)
            throw new InvalidDataException("PNG incomplet ou illisible.");
        return ImagePixels.FromRgba(width, height, bitmap.GetPixelSpan());
    }

    internal static ImagePixels? TechnicalImage(Document document, Guid? id, string? hash) =>
        VerifiedAtlasImage(document, id, hash, technical: true);

    internal static ImagePixels? ArtworkGuide(Document document, LiveryProject project) =>
        VerifiedAtlasImage(document, project.GuideLayer, project.GuideHash, technical: true, requireLayerLock: false);

    internal static ImagePixels? PaintImage(Document document, Guid id, string hash) =>
        VerifiedAtlasImage(document, id, hash, technical: false);

    private static ImagePixels? VerifiedAtlasImage(Document document, Guid? id, string? hash, bool technical, bool requireLayerLock = true)
    {
        var layer = document.Layers.FirstOrDefault(l => l.Id == id);
        if (layer == null || technical && requireLayerLock && !layer.IsLocked || layer.Shapes.Count != 1
            || layer.Shapes[0] is not ImageShape { AvailablePixels: { } pixels, Link: null, IsLocked: true, Clip: null } image
            || pixels.ContentKey != hash || image.Adjustments != ImageAdjustments.Neutral || technical && image.VisualStyle.Opacity != 1)
            return null;
        var transform = AffineGeometry.EffectiveTransform(image) * image.PixelPlacement;
        var page = document.PageBounds;
        static bool Same(double a, double b) => Math.Abs(a - b) < 1e-8;
        return Same(transform.A, page.Width) && Same(transform.B, 0) && Same(transform.C, 0)
            && Same(transform.D, page.Height) && Same(transform.E, page.MinX) && Same(transform.F, page.MinY) ? pixels : null;
    }

    internal static byte[] Composite(ImagePixels artwork, ImagePixels? protectedOverlay, string baseColor = "#FFFFFF",
        LiveryLevels? levels = null)
    {
        var rgba = artwork.CopyRgba();
        var mask = protectedOverlay == null ? ReadOnlySpan<byte>.Empty : protectedOverlay.Rgba;
        var color = VectorColor.Parse(baseColor);
        Span<byte> background = [color.R, color.G, color.B];
        Span<byte> lookup = stackalloc byte[256];
        levels ??= LiveryLevels.Neutral;
        for (var n = 0; n < 256; n++)
        {
            var normalized = ImageAdjustmentRendering.Levels(n, levels.InputBlack, levels.InputWhite, levels.Gamma);
            lookup[n] = (byte)Math.Round(levels.OutputBlack + normalized * (levels.OutputWhite - levels.OutputBlack));
        }
        for (var i = 0; i < rgba.Length; i += 4)
        {
            var alpha = rgba[i + 3];
            for (var c = 0; c < 3; c++)
            {
                // Protected pixels already carry the appearance specified by the template.
                int value = lookup[(rgba[i + c] * alpha + background[c] * (255 - alpha) + 127) / 255];
                if (!mask.IsEmpty)
                    value = (mask[i + c] * mask[i + 3] + value * (255 - mask[i + 3]) + 127) / 255;
                rgba[i + c] = (byte)value;
            }
            rgba[i + 3] = 255;
        }
        return rgba;
    }

    internal static ImagePixels Reduce(ImagePixels source, int width, int height)
    {
        var output = new byte[width * height * 4];
        var rgba = source.Rgba;
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var at = (int)(((long)y * source.Height / height * source.Width + (long)x * source.Width / width) * 4);
            rgba.Slice(at, 4).CopyTo(output.AsSpan((y * width + x) * 4, 4));
        }
        return ImagePixels.FromRgba(width, height, output);
    }

    internal static ImagePixels TextureRegion(ImagePixels source, int width, int height, Avalonia.PixelRect area)
    {
        var rgba = source.Rgba;
        var result = new byte[area.Width * area.Height * 4];
        for (var y = 0; y < area.Height; y++)
        for (var x = 0; x < area.Width; x++)
        {
            var input = (int)((((long)(y + area.Y) * source.Height / height) * source.Width
                + (long)(x + area.X) * source.Width / width) * 4);
            rgba.Slice(input, 4).CopyTo(result.AsSpan((y * area.Width + x) * 4, 4));
        }
        return ImagePixels.TakeRgba(area.Width, area.Height, result, 96, 96, ImageDpiOrigin.Fallback,
            ImageDpiOrigin.Fallback, ImageOrientation.Normal);
    }

    internal static byte[] Tga(int width, int height, ReadOnlySpan<byte> rgba, bool rle, bool alpha = false, bool topOrigin = true)
    {
        if (width is < 1 or > 4096 || height is < 1 or > 4096 || rgba.Length != width * height * 4)
            throw new ArgumentException("Dimensions TGA incohérentes.");
        var channels = alpha ? 4 : 3;
        using var stream = new MemoryStream(18 + width * height * channels + (rle ? height * ((width + 127) / 128) : 0));
        Span<byte> header = stackalloc byte[18];
        header.Clear();
        header[2] = (byte)(rle ? 10 : 2);
        BinaryPrimitives.WriteUInt16LittleEndian(header[12..], (ushort)width);
        BinaryPrimitives.WriteUInt16LittleEndian(header[14..], (ushort)height);
        header[16] = (byte)(channels * 8);
        header[17] = (byte)((topOrigin ? 0x20 : 0) | (alpha ? 8 : 0));
        stream.Write(header);
        Span<byte> row = stackalloc byte[width * channels];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var source = ((topOrigin ? y : height - 1 - y) * width + x) * 4;
                var target = x * channels;
                row[target] = rgba[source + 2];
                row[target + 1] = rgba[source + 1];
                row[target + 2] = rgba[source];
                if (alpha) row[target + 3] = rgba[source + 3];
            }
            if (rle) WritePackets(stream, row, channels);
            else stream.Write(row);
        }
        return stream.ToArray();
    }

    private static void WritePackets(Stream stream, ReadOnlySpan<byte> row, int channels)
    {
        var at = 0;
        while (at < row.Length)
        {
            var run = 1;
            while (run < 128 && at + (run + 1) * channels <= row.Length
                && row.Slice(at, channels).SequenceEqual(row.Slice(at + run * channels, channels)))
                run++;
            if (run > 1)
            {
                stream.WriteByte((byte)(0x80 | (run - 1)));
                stream.Write(row.Slice(at, channels));
                at += run * channels;
                continue;
            }
            var start = at;
            do { at += channels; }
            while (at - start < 128 * channels && at < row.Length
                && (at + 2 * channels > row.Length || !row.Slice(at, channels).SequenceEqual(row.Slice(at + channels, channels))));
            stream.WriteByte((byte)((at - start) / channels - 1));
            stream.Write(row[start..at]);
        }
    }
}
