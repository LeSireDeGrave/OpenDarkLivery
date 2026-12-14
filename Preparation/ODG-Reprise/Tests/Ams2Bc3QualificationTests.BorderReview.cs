using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using SkiaSharp;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed partial class Ams2Bc3QualificationTests
{
    private sealed record EdgeBlock(int X, int Y, int Covered, int Changed, int MaxError, int WorstX, int WorstY);

    private static void InspectBoundary025B(string folder, byte[] input, byte[] output, ImagePixels baseline,
        ImagePixels decoded, ImagePixels mask, byte[] artwork, Document document, bool revised)
    {
        var original = baseline.Rgba;
        var final = decoded.Rgba;
        var maskRgba = mask.Rgba;
        var width = decoded.Width;
        var height = decoded.Height;
        var intended = revised ? LiveryDds.SoftenBc3Edges(mask, artwork, width, height).Artwork : artwork;
        var edges = new List<EdgeBlock>();
        var offset = 128;
        var max = 0;
        var worst = 0;
        int over64 = 0, over128 = 0, edgePixels = 0, changedBoundaryBlocks = 0, transitionMax = 0;
        var expectedPixels = (byte[])artwork.Clone();
        for (var by = 0; by < height; by += 4)
        for (var bx = 0; bx < width; bx += 4, offset += 16)
        {
            var blockChanged = !input.AsSpan(offset, 16).SequenceEqual(output.AsSpan(offset, 16));
            int covered = 0, changed = 0, maxError = 0, worstPixel = 0, high = 0, veryHigh = 0;
            for (var y = by; y < by + 4; y++)
            for (var x = bx; x < bx + 4; x++)
            {
                var pixel = y * width + x;
                var i = pixel * 4;
                var maskIndex = (y * mask.Height / height * mask.Width + x * mask.Width / width) * 4 + 3;
                var authorized = maskRgba[maskIndex] == 255 && artwork[i + 3] != 0;
                var strength = authorized ? intended[i + 3] : 0;
                if (authorized) covered++;
                if (!original.Slice(i, 3).SequenceEqual(final.Slice(i, 3))) changed++;
                var error = 0;
                for (var channel = 0; channel < 3; channel++)
                {
                    var expect = (artwork[i + channel] * strength + original[i + channel] * (255 - strength) + 127) / 255;
                    expectedPixels[i + channel] = (byte)expect;
                    error = Math.Max(error, Math.Abs(final[i + channel] - expect));
                }
                expectedPixels[i + 3] = original[i + 3];
                if (authorized && strength != artwork[i + 3]) transitionMax = Math.Max(transitionMax, error);
                if (error > maxError) { maxError = error; worstPixel = pixel; }
                if (error > 64) high++;
                if (error > 128) veryHigh++;
            }
            if (maxError > max) { max = maxError; worst = worstPixel; }
            if (covered is 0 or 16 || (!revised && !blockChanged)) continue;
            edges.Add(new(bx, by, covered, changed, maxError, worstPixel % width, worstPixel / width));
            if (blockChanged) changedBoundaryBlocks++;
            edgePixels += covered;
            over64 += high;
            over128 += veryHigh;
        }
        Assert.NotEmpty(edges);
        if (revised)
        {
            Assert.Equal(0, changedBoundaryBlocks);
            Assert.Equal(0, over128);
            Assert.True(max < 217, $"Écart maximal dans le masque : {max}");
            Assert.True(transitionMax < 128, $"Écart maximal dans la transition : {transitionMax}");
        }
        else
        {
            Assert.Equal(203, edges.Count);
            Assert.InRange(max, 215, 219);
        }
        var top = edges.OrderByDescending(block => block.MaxError).ThenBy(block => block.Y).ThenBy(block => block.X).ToArray();
        var left = edges.Min(block => block.X) - 14;
        var right = edges.Max(block => block.X) + 18;
        var upper = edges.Min(block => block.Y) - 14;
        var lower = edges.Max(block => block.Y) + 18;
        Compare("limites-ensemble.png", left, upper, right - left, lower - upper, 1, expectedPixels, final, width, null);
        for (var i = 0; i < Math.Min(4, top.Length); i++)
        {
            var block = top[i];
            Compare($"limite-zoom-{i + 1}.png", block.X - 8, block.Y - 8, 20, 20, 10, expectedPixels, final, width, block);
        }
        File.WriteAllLines(Path.Combine(folder, "203-blocs-frontiere.csv"), new[] { "X,Y,PixelsMasque,PixelsModifies,ErreurMax,XErreur,YErreur" }
            .Concat(edges.Select(b => $"{b.X},{b.Y},{b.Covered},{b.Changed},{b.MaxError},{b.WorstX},{b.WorstY}")));
        File.WriteAllText(Path.Combine(folder, "analyse-bordures.json"), JsonSerializer.Serialize(new
        {
            CandidateSha256 = Sha(output), ReviewedBoundaryBlocks = edges.Count, ChangedBoundaryBlocks = changedBoundaryBlocks, LargestRgbError = max,
            InwardTransitionMaxError = transitionMax,
            LargestErrorAt = new { X = worst % width, Y = worst / width }, BoundaryCoveredPixels = edgePixels,
            BoundaryPixelsOver64 = over64, BoundaryPixelsOver128 = over128,
            ArtworkRectangles = document.Layers.SelectMany(layer => layer.Shapes).OfType<RectangleShape>()
                .Select(shape => new { shape.Name, Fill = shape.VisualStyle.FillColor.ToString(), Stroke = shape.VisualStyle.Stroke.IsEnabled })
        }, new JsonSerializerOptions { WriteIndented = true }));

        void Compare(string name, int x0, int y0, int w, int h, int scale, ReadOnlySpan<byte> desired,
            ReadOnlySpan<byte> result, int stride, EdgeBlock? block)
        {
            using var bitmap = new SKBitmap(w * scale * 2 + 24, h * scale + 42);
            using var canvas = new SKCanvas(bitmap);
            canvas.Clear(new SKColor(36, 36, 36));
            using var label = new SKPaint { Color = SKColors.White, IsAntialias = true };
            using var font = new SKFont(SKTypeface.Default, 14);
            canvas.DrawText("Couleur attendue", 8, 21, SKTextAlign.Left, font, label);
            canvas.DrawText("BODY BC3 / aperçu ODL", w * scale + 16, 21, SKTextAlign.Left, font, label);
            using var pixel = new SKPaint();
            for (var row = 0; row < h; row++)
            for (var col = 0; col < w; col++)
            {
                var at = ((y0 + row) * stride + x0 + col) * 4;
                pixel.Color = new(desired[at], desired[at + 1], desired[at + 2], desired[at + 3]);
                canvas.DrawRect(8 + col * scale, 30 + row * scale, scale, scale, pixel);
                pixel.Color = new(result[at], result[at + 1], result[at + 2], result[at + 3]);
                canvas.DrawRect(16 + w * scale + col * scale, 30 + row * scale, scale, scale, pixel);
            }
            if (block != null)
            {
                pixel.Color = SKColors.Cyan;
                pixel.Style = SKPaintStyle.Stroke;
                canvas.DrawRect(16 + w * scale + (block.X - x0) * scale, 30 + (block.Y - y0) * scale, 4 * scale, 4 * scale, pixel);
            }
            using var image = SKImage.FromBitmap(bitmap);
            using var png = image.Encode(SKEncodedImageFormat.Png, 100);
            using var file = File.Create(Path.Combine(folder, name));
            png.SaveTo(file);
        }
    }
}
