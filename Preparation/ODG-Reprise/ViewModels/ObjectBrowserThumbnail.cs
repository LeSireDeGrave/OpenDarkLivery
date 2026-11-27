// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Runtime.CompilerServices;
using Avalonia.Media.Imaging;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.ViewModels;

internal static class ObjectBrowserThumbnail
{
    private static readonly ConditionalWeakTable<ImagePixels, Bitmap> Thumbnails = new();

    internal static Bitmap? Get(ImagePixels pixels)
    {
        try { return Thumbnails.GetValue(pixels, Create); }
        catch (Exception error) when (error is InvalidOperationException or System.IO.IOException) { return null; }
    }

    private static Bitmap Create(ImagePixels pixels)
    {
        using var image = PreviewSceneRenderer.Raster(pixels);
        var scale = Math.Min(1, 48d / Math.Max(image.Width, image.Height));
        var width = Math.Max(1, (int)Math.Round(image.Width * scale));
        var height = Math.Max(1, (int)Math.Round(image.Height * scale));
        using var preview = image.Resize(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul),
            new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None))
            ?? throw new InvalidOperationException("Miniature indisponible.");
        using var encoded = preview.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = encoded.AsStream();
        return new Bitmap(stream);
    }
}
