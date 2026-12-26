// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenDarkLivery.Candidate.Core;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Services;

internal static class XcfWorkshopTemplate
{
    internal static IEnumerable<ArtworkLayer> RasterLayers(IEnumerable<ArtworkLayer> layers)
    {
        foreach (var layer in layers.Reverse())
        {
            if (layer.Pixels != null) yield return layer;
            if (layer.Children != null)
                foreach (var child in RasterLayers(layer.Children)) yield return child;
        }
    }

    internal static ArtworkLayer? FindGuide(LayeredArtwork art)
    {
        var layers = RasterLayers(art.Layers).ToArray();
        var matches = layers.Where(l => RasterUvCoverage.GuideName(l.Name)
            && RasterUvCoverage.UsableGuide(l.Pixels!)).Take(2).ToArray();
        if (matches.Length == 0)
            matches = layers.Where(l => RasterUvCoverage.AnonymousLayer(l.Name)
                && l.Pixels!.Width >= art.Width * .8 && l.Pixels.Height >= art.Height * .8
                && RasterUvCoverage.UsableGuide(l.Pixels, true)).Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    internal static PsdTemplateResult Prepare(WorkshopVehicle vehicle, WorkshopAsset asset, LayeredArtwork source, ArtworkLayer guide)
    {
        using var sourceGuard = File.OpenRead(asset.Path);
        if (!asset.Matches()) throw new InvalidDataException("Le XCF a changé depuis son aperçu. Ouvrez-le de nouveau.");
        var path = asset.Path;
        if (source.Width > 4096 || source.Height > 4096 || vehicle.Width != 0 && (source.Width, source.Height) != (vehicle.Width, vehicle.Height))
            throw new InvalidDataException($"Dimensions du XCF incompatibles avec l’atlas de {vehicle.Label}.");
        if (WorkshopCatalog.KnownTemplateConflict(vehicle, path) is { } conflict) throw new InvalidDataException(conflict);
        if (vehicle.Game == "lmu" && !vehicle.IsPorscheRsr && source.Layers.Any(l => l.Name == "Number Plates(Don't Move)")
            && source.Layers.Any(l => l.Name == "Car Stickers") && source.Layers.Any(l => l.Name == "Plastic")
            && source.Layers.Any(l => l.Children?.Any(child => child.Name == "Region 4") == true))
            throw new InvalidDataException("Les calques techniques correspondent au template Porsche 911 RSR-19 GTE.");

        var root = Environment.GetEnvironmentVariable("OdlArtifactsRoot") ?? CandidatePaths.DataDirectory;
        var folder = Path.Combine(root, "workshop-resources", $"native-xcf-{asset.Sha256}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        var guidePath = Path.Combine(folder, "guide.png");
        using (var canvasImage = Render([guide with { Opacity = 1 }], source.Width, source.Height))
            Save(canvasImage, guidePath);
        LiveryTextures.ReadWorkshopGuide(guidePath, vehicle);

        var parts = new List<PsdTemplatePart>();
        using var protection = Bitmap(source.Width, source.Height);
        using var composite = new SKCanvas(protection);
        var protectedParts = 0;
        var technical = source.Layers.Where(l => IsTechnical(l.Name) && !ReferenceEquals(l, guide)).ToArray();
        if (technical.Length > 20) throw new InvalidDataException("Le XCF contient plus de 20 ressources techniques détectées.");
        if (vehicle.IsPorscheRsr && !new[] { "Region", "Number Plates(Don't Move)", "Class Stickers", "Plastic" }
            .All(name => technical.Any(l => l.Name.Equals(name, StringComparison.OrdinalIgnoreCase))))
            throw new InvalidDataException("Le XCF doit contenir Region, Number Plates, Class Stickers et Plastic pour cette Porsche.");
        foreach (var layer in technical)
        {
            using var rendered = Render([layer], source.Width, source.Height);
            var bounds = AlphaBounds(rendered, out var opaque);
            if (bounds.IsEmpty) continue;
            var part = Path.Combine(folder, $"resource-{parts.Count + 1}.png");
            using var subset = new SKBitmap();
            if (!rendered.ExtractSubset(subset, bounds)) throw new IOException("Extraction d’une ressource XCF impossible.");
            Save(subset, part);
            var protect = ArtworkLayerRoles.FromSourceName(layer.Name) == ArtworkLayerRole.Protection && !opaque;
            if (protect)
            {
                composite.DrawBitmap(rendered, 0, 0);
                protectedParts++;
            }
            parts.Add(new(layer.Name, part, bounds.Left, bounds.Top));
        }
        var protectionPath = protectedParts == 0 ? null : Path.Combine(folder, "protection.png");
        if (protectionPath != null)
        {
            composite.Flush();
            Save(protection, protectionPath);
        }
        return new(guidePath, protectionPath, parts.ToArray(), null);
    }

    private static bool IsTechnical(string name) => ArtworkLayerRoles.FromSourceName(name) is not
        (ArtworkLayerRole.Decoration or ArtworkLayerRole.UvReference);

    internal static SKBitmap Render(IEnumerable<ArtworkLayer> layers, int width, int height)
    {
        var output = Bitmap(width, height);
        try
        {
            using var canvas = new SKCanvas(output);
            foreach (var layer in layers) Draw(layer);
            canvas.Flush();
            return output;

            void Draw(ArtworkLayer layer)
            {
                using var paint = new SKPaint { Color = SKColors.White.WithAlpha((byte)Math.Round(layer.Opacity * 255)) };
                if (layer.Pixels is { } pixels)
                {
                    using var image = PreviewSceneRenderer.Raster(pixels);
                    canvas.DrawBitmap(image, layer.Left, layer.Top, paint);
                }
                else if (layer.Children != null)
                {
                    if (layer.Opacity < 1) canvas.SaveLayer(paint);
                    foreach (var child in layer.Children.Where(c => c.Visible)) Draw(child);
                    if (layer.Opacity < 1) canvas.Restore();
                }
            }
        }
        catch { output.Dispose(); throw; }
    }

    private static SKRectI AlphaBounds(SKBitmap bitmap, out bool opaque)
    {
        var left = bitmap.Width;
        var top = bitmap.Height;
        var right = 0;
        var bottom = 0;
        opaque = true;
        var bytes = bitmap.GetPixelSpan();
        for (var y = 0; y < bitmap.Height; y++)
        for (var x = 0; x < bitmap.Width; x++)
        {
            var alpha = bytes[y * bitmap.RowBytes + x * 4 + 3];
            if (alpha != 255) opaque = false;
            if (alpha == 0) continue;
            left = Math.Min(left, x);
            top = Math.Min(top, y);
            right = Math.Max(right, x + 1);
            bottom = Math.Max(bottom, y + 1);
        }
        return right == 0 ? SKRectI.Empty : new(left, top, right, bottom);
    }

    private static SKBitmap Bitmap(int width, int height)
    {
        var bitmap = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
        bitmap.Erase(SKColors.Transparent);
        return bitmap;
    }

    internal static void Save(SKBitmap bitmap, string path)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100) ?? throw new IOException("Encodage de la ressource XCF impossible.");
        using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        png.SaveTo(output);
    }
}
