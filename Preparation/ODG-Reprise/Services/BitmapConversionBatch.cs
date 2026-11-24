// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using OpenDarkLivery.Candidate.Core;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Services;

/// <summary>A render plan only; all pixels are prepared before a single document edit.</summary>
internal sealed class BitmapConversionBatch
{
    internal BitmapConversionService.Run[] Runs { get; }
    private readonly RasterExportScene[] _scenes;
    internal ShapeBounds Bounds { get; }
    internal int Count => Runs.Length;

    internal BitmapConversionBatch(IDocument document, IReadOnlyList<IShape> selection, Func<IShape, Control?> createVisual)
    {
        Runs = BitmapConversionService.CreateRuns(document, selection);
        _scenes = Runs.Select(run => RasterExportScene.Capture(document, RasterExportScope.Selection,
            run.Sources, null, createVisual, localSelectionOpacity: true)).ToArray();
        Bounds = new(_scenes.Min(s => s.Bounds.MinX), _scenes.Min(s => s.Bounds.MinY),
            _scenes.Max(s => s.Bounds.MaxX), _scenes.Max(s => s.Bounds.MaxY));
    }

    internal sealed record Estimate(RasterExportSize[] Sizes, long PixelBytes, long PeakBytes);
    internal Estimate Measure(BitmapConversionOptions options)
    {
        var sizes = _scenes.Select(s => options.Measure(s.Bounds)).ToArray();
        var pixels = sizes.Aggregate(0L, (sum, size) => checked(sum + RasterMemoryBudget.PixelBytes(size.Width, size.Height)));
        return new(sizes, pixels, checked(16 * pixels + RasterMemoryBudget.WorkspaceBytes));
    }

    private static ImageShape Image(ImagePixels pixels, ShapeBounds bounds, string name)
    {
        var image = new ImageShape(pixels, new(bounds.CenterX, bounds.CenterY), name: name);
        image.Resize(bounds.Width, bounds.Height);
        return image;
    }

    internal async Task<ImageShape[]> RenderAsync(BitmapConversionOptions options, string name, CancellationToken token)
    {
        var images = new List<ImageShape>();
        for (var i = 0; i < _scenes.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var encoded = _scenes[i].EncodeDocumentImage(options);
            var pixels = await Task.Run(() => Decode(encoded, options.Dpi, token), token);
            token.ThrowIfCancellationRequested();
            images.Add(Image(pixels, _scenes[i].Bounds, Count == 1 ? name : $"{name} {i + 1}"));
        }
        return images.ToArray();
    }

    internal byte[] Preview(IDocument document, BitmapConversionOptions options, bool keepOriginals, Func<IShape, Control?> createVisual)
    {
        var dpi = Math.Min(options.Dpi, 480 * 25.4 / Math.Max(Bounds.Width, Bounds.Height));
        var previewOptions = options with { Dpi = dpi };
        var estimate = Measure(previewOptions);
        using var reservation = RasterMemoryBudget.Reserve(checked(estimate.PeakBytes + 32L * 480 * 480));
        var substitutions = new Dictionary<IShape, ImageShape?>();
        for (var i = 0; i < _scenes.Length; i++)
        {
            var pixels = Decode(_scenes[i].EncodeDocumentImage(previewOptions), dpi, default);
            foreach (var source in Runs[i].Sources) substitutions.Add(source, null);
            substitutions[Runs[i].Sources[^1]] = Image(pixels, _scenes[i].Bounds, "Preview");
        }
        // Render the actual planned stack, including unselected objects between runs.
        // The live document is never reparented or edited for this preview.
        return RasterExportScene.Capture(document, RasterExportScope.Document, Array.Empty<IShape>(), null,
            createVisual, substitutions: substitutions, keepOriginals: keepOriginals, frameBounds: Bounds)
            .EncodeDocumentImage(previewOptions);
    }

    private static ImagePixels Decode(byte[] encoded, double dpi, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var data = SKData.CreateCopy(encoded);
        using var codec = SKCodec.Create(data) ?? throw new IOException("Bitmap decode failed.");
        RasterMemoryBudget.EnsureAsset(codec.Info.Width, codec.Info.Height);
        var rgba = new byte[checked((int)RasterMemoryBudget.PixelBytes(codec.Info.Width, codec.Info.Height))];
        using var srgb = SKColorSpace.CreateSrgb();
        if (codec.GetPixels(new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul, srgb), rgba) != SKCodecResult.Success)
            throw new IOException("Bitmap decode failed.");
        token.ThrowIfCancellationRequested();
        return ImagePixels.FromRgba(codec.Info.Width, codec.Info.Height, rgba, dpi, dpi);
    }
}
