// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.IO;
using OpenDarkLivery.Candidate.Core;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Services;

internal static class Ams2Preview
{
    internal const string ExportName = "preview.dds";
    internal const int Width = 2048;
    internal const int Height = 600;
    private const int HeaderBytes = 128;
    private const int FileBytes = HeaderBytes + Width * Height * 4;

    // Game-supplied previews may be compressed. This reader is display-only:
    // it does not relax the format required when writing a new preview.
    internal static byte[] ReadCard(string path)
    {
        using var input = File.OpenRead(path);
        if (input.Length is < 128 or > 8 * 1024 * 1024) throw InvalidFormat();
        var data = new byte[(int)input.Length];
        input.ReadExactly(data);
        if (!data.AsSpan(84, 4).SequenceEqual("DXT5"u8)) return PreviewPng(data);
        var level = LiveryDds.ReadBc3(data)[0];
        if (level.Width > 4096 || level.Height > 2048) throw InvalidFormat();
        try
        {
            using var image = new ImageMagick.MagickImage(data, ImageMagick.MagickFormat.Dds);
            image.Thumbnail(320, 180);
            return image.ToByteArray(ImageMagick.MagickFormat.Png);
        }
        catch (ImageMagick.MagickException error)
        {
            throw new InvalidDataException("Miniature AMS2 illisible.", error);
        }
    }

    internal static byte[] Read(string path)
    {
        if (!string.Equals(Path.GetExtension(path), ".dds", StringComparison.OrdinalIgnoreCase))
            return Encode(LiveryTextures.ReadPreviewImage(path));
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (file.Length != FileBytes) throw InvalidFormat();
        var data = new byte[FileBytes];
        file.ReadExactly(data);
        Validate(data);
        return data;
    }

    internal static byte[] Encode(ImagePixels pixels)
    {
        if (pixels.Width == Width && pixels.Height == Height) return Pack(pixels.Rgba);
        using var source = new SKBitmap(new SKImageInfo(pixels.Width, pixels.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        pixels.Rgba.CopyTo(source.GetPixelSpan());
        using var image = SKImage.FromBitmap(source);
        using var destination = new SKBitmap(new SKImageInfo(Width, Height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        using var canvas = new SKCanvas(destination);
        canvas.Clear(SKColors.Transparent);
        var scale = Math.Min((float)Width / pixels.Width, (float)Height / pixels.Height);
        var w = pixels.Width * scale;
        var h = pixels.Height * scale;
        canvas.DrawImage(image, SKRect.Create((Width - w) / 2, (Height - h) / 2, w, h),
            new SKSamplingOptions(SKFilterMode.Linear));
        canvas.Flush();
        return Pack(destination.GetPixelSpan());
    }

    internal static byte[] PreviewPng(byte[] dds)
    {
        Validate(dds);
        var rgba = dds.AsSpan(HeaderBytes).ToArray();
        for (var i = 0; i < rgba.Length; i += 4)
            (rgba[i], rgba[i + 2]) = (rgba[i + 2], rgba[i]);
        return LiveryTextures.EncodePng(Width, Height, rgba);
    }

    private static byte[] Pack(ReadOnlySpan<byte> rgba)
    {
        var data = new byte[FileBytes];
        "DDS "u8.CopyTo(data);
        void Field(int offset, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(offset), value);
        Field(4, 124); Field(8, 0x100F);
        Field(12, Height); Field(16, Width); Field(20, Width * 4); Field(28, 1);
        Field(76, 32); Field(80, 0x41); Field(88, 32);
        Field(92, 0x00FF0000); Field(96, 0x0000FF00); Field(100, 0x000000FF); Field(104, 0xFF000000);
        Field(108, 0x1000);
        for (var pixel = 0; pixel < rgba.Length; pixel += 4)
        {
            var index = HeaderBytes + pixel;
            data[index] = rgba[pixel + 2];
            data[index + 1] = rgba[pixel + 1];
            data[index + 2] = rgba[pixel];
            data[index + 3] = rgba[pixel + 3];
        }
        return data;
    }

    internal static void Validate(byte[] data)
    {
        uint Field(int offset) => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset));
        if (data.Length != FileBytes || !data.AsSpan(0, 4).SequenceEqual("DDS "u8)
            || Field(4) != 124 || Field(12) != Height || Field(16) != Width || Field(20) != Width * 4
            || Field(28) > 1 || Field(76) != 32 || Field(80) != 0x41 || Field(84) != 0 || Field(88) != 32
            || Field(92) != 0x00FF0000 || Field(96) != 0x0000FF00 || Field(100) != 0x000000FF
            || Field(104) != 0xFF000000 || Field(112) != 0)
            throw InvalidFormat();
    }

    private static InvalidDataException InvalidFormat() =>
        new("Miniature AMS2 attendue : DDS 2048 × 600 en BGRA 32 bits non compressé, sans mipmaps.");
}
