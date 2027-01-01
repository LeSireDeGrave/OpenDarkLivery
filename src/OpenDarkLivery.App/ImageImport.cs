// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Immutable;
using OpenDarkLivery.Core;
using SkiaSharp;

namespace OpenDarkLivery.App;

public static class ImageImport
{
    public const int MaxEncodedBytes = 16 * 1024 * 1024;
    public static (ImageAsset Asset, int Width, int Height) Inspect(byte[] bytes)
    {
        if (bytes.Length == 0 || bytes.Length > MaxEncodedBytes) throw new ArgumentException("Image limitée à 16 Mio.");
        using var data = SKData.CreateCopy(bytes);
        using var codec = SKCodec.Create(data);
        if (codec == null || codec.EncodedFormat is not (SKEncodedImageFormat.Png or SKEncodedImageFormat.Jpeg))
            throw new ArgumentException("Image PNG / JPEG attendue.");
        var info = codec.Info;
        if (info.Width <= 0 || info.Height <= 0 || (long)info.Width * info.Height > 16_000_000)
            throw new ArgumentException("Image limitée à 16 millions de pixels.");
        // Check dimensions before any full pixel allocation, then validate full decode.
        using var decoded = SKBitmap.Decode(codec) ?? throw new ArgumentException("Image illisible.");
        return (new ImageAsset(bytes.ToImmutableArray(), info.Width, info.Height), info.Width, info.Height);
    }
}
