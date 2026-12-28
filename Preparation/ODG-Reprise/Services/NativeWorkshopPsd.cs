// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using OpenDarkLivery.Candidate.Core;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record PsdTemplatePart(string Name, string Path, int Left, int Top);
internal sealed record PsdTemplateResult(string Guide, string? Protection, PsdTemplatePart[] Parts, LiveryLevels? Levels,
    string? Regions = null, bool TemplatePrepared = false, string? LegacyProtection = null)
{
    public WorkshopAsset[]? CacheFiles { get; init; }
    internal IEnumerable<string> AuxiliaryFiles() => Parts.Select(part => part.Path)
        .Concat(new[] { Protection, Regions, LegacyProtection }.OfType<string>()).Distinct();

    public string? GuideSha256 { get; init; }
}

internal static class NativeWorkshopPsd
{
    internal const string BodyPaintMaskName = "Body Paint Mask";

    internal static (PsdTemplateIndex Index, byte[] Preview, PsdTemplateLayer? Guide) Inspect(string path, WorkshopVehicle? vehicle = null)
    {
        var index = PsdTemplateIndex.Read(path);
        var guide = FindGuide(index, path, vehicle);
        var layer = guide ?? index.Layers.LastOrDefault(PsdArtworkReader.HasPixels)
            ?? throw new InvalidDataException("Le PSD ne contient aucun calque de peinture exploitable.");
        using var atlas = Render(path, index, [layer], new(0, 0, index.Width, index.Height), ignoreOpacity: true);
        var scale = Math.Min(520d / atlas.Width, 360d / atlas.Height);
        var size = new SKImageInfo(Math.Max(1, (int)Math.Round(atlas.Width * scale)),
            Math.Max(1, (int)Math.Round(atlas.Height * scale)));
        using var preview = atlas.Resize(size, new SKSamplingOptions(SKFilterMode.Linear))
            ?? throw new IOException("Aperçu du guide PSD indisponible.");
        using var image = SKImage.FromBitmap(preview);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 90) ?? throw new IOException("Encodage de l’aperçu PSD impossible.");
        return (index, encoded.ToArray(), guide);
    }

    internal static PsdTemplateLayer? FindGuide(PsdTemplateIndex index, string? path = null, WorkshopVehicle? vehicle = null)
    {
        bool Valid(PsdTemplateLayer layer, bool anonymous)
        {
            if (path == null) return !anonymous;
            using var input = File.OpenRead(path);
            return RasterUvCoverage.UsableGuide(PsdArtworkReader.DecodeRaster(input, layer, index.Icc, false), anonymous);
        }
        var candidates = index.Layers.Where(PsdArtworkReader.HasPixels).ToArray();
        if (path != null && vehicle?.Game == "ams2"
            && Ams2Vehicle.Find(vehicle.Id) is { OfficialGuideScene: int scene, OfficialPsdHash: { } sha }
            && WorkshopAsset.Read(path, "PSD").Sha256 == sha)
            return candidates.SingleOrDefault(layer => layer.Scene == scene && Valid(layer, false));

        var matches = candidates.Where(l => RasterUvCoverage.GuideName(l.Name) && Valid(l, false)).Take(2).ToArray();
        if (matches.Length == 0)
            matches = candidates.Where(l => RasterUvCoverage.AnonymousLayer(l.Name)
                && l.Width >= index.Width * .8 && l.Height >= index.Height * .8 && Valid(l, true)).Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    internal static PsdTemplateResult Prepare(WorkshopVehicle vehicle, string path, int? guideScene = null)
    {
        if (WorkshopCatalog.KnownTemplateConflict(vehicle, path) is { } conflict) throw new InvalidDataException(conflict);
        using var sourceGuard = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var index = PsdTemplateIndex.Read(path);
        var expected = vehicle.IsMercedes ? (4096, 6144) : (vehicle.Width, vehicle.Height);
        if (expected.Item1 != 0 && (index.Width, index.Height) != expected)
            throw new InvalidDataException($"Ce véhicule attend un template de {expected.Item1} × {expected.Item2} px.");
        var guide = guideScene.HasValue
            ? index.Layers.SingleOrDefault(layer => layer.Scene == guideScene && PsdArtworkReader.HasPixels(layer))
            : FindGuide(index, path, vehicle);
        if (guide == null) throw new InvalidDataException("Sélectionnez le calque de peinture qui sert de guide UV.");

        var nativeLmu = !vehicle.IsPorscheRsr && WorkshopCatalog.IsInstalledLmuTemplate(vehicle, path);
        var folder = CacheDirectory(path, vehicle, guide.Scene, nativeLmu);
        var oldFolder = nativeLmu ? CacheDirectory(path, vehicle, guide.Scene, nativeLmu, legacyLmu: true) : null;
        PsdTemplateResult? old = null;
        if (oldFolder != null && File.Exists(Path.Combine(oldFolder, "native.json")))
            try { old = JsonSerializer.Deserialize<PsdTemplateResult>(File.ReadAllBytes(Path.Combine(oldFolder, "native.json"))); }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
        string? OldPath(string? candidate) => oldFolder != null && candidate != null &&
            Path.GetFullPath(candidate).StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(oldFolder)) + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase) ? candidate : null;
        Directory.CreateDirectory(folder);
        using var gate = new FileStream(Path.Combine(folder, "import.lock"), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
        var manifest = Path.Combine(folder, "native.json");
        if (File.Exists(manifest))
        {
            PsdTemplateResult? cached;
            try { cached = JsonSerializer.Deserialize<PsdTemplateResult>(File.ReadAllBytes(manifest)); }
            catch (JsonException) { cached = null; }
            if (cached?.Guide != null && File.Exists(cached.Guide) && cached.Parts != null && cached.GuideSha256 != null
                && new WorkshopAsset(cached.Guide, cached.GuideSha256, "PSD").Matches()
                && LiveryTextures.ValidGuide(cached.Guide, vehicle)
                && cached.CacheFiles is { } files && files.All(file => file != null && File.Exists(file.Path) && file.Matches())
                && cached.Parts.All(part => part != null)
                && cached.AuxiliaryFiles().SequenceEqual(files.Select(file => file.Path))) return cached;
        }

        var guidePath = Path.Combine(folder, "guide.png");
        using (var surface = Render(path, index, [guide], new SKRectI(0, 0, index.Width, index.Height), ignoreOpacity: true))
        {
            guidePath = SavePngReuse(surface, guidePath, OldPath(old?.Guide));
        }
        LiveryTextures.ReadWorkshopGuide(guidePath, vehicle);

        // The Porsche has named PSD groups. Other vehicles keep their previously verified workflows.
        var parts = new List<PsdTemplatePart>();
        string? protection = null;
        if (vehicle.Game == "iracing")
        {
            foreach (var name in new[] { "Number Blocks", "Alpha Channel Needed for glass" })
            {
                var matching = index.Layers.Where(layer => layer.Name.Equals(name, StringComparison.OrdinalIgnoreCase)
                    && PsdArtworkReader.HasPixels(layer) && layer.Blend == "norm" && !layer.Clipped).Take(2).ToArray();
                if (matching.Length != 1) continue;
                var filename = Path.Combine(folder, $"iracing-{parts.Count}.png");
                using var rendered = Render(path, index, matching, new(0, 0, index.Width, index.Height), ignoreOpacity: true);
                SavePng(rendered, filename);
                parts.Add(new(name.StartsWith("Alpha", StringComparison.Ordinal) ? IRacingSpecMap.BodyAlphaName : name, filename, 0, 0));
            }
        }
        if (vehicle.IsPorscheRsr)
        {
            var names = new[] { "Class Stickers", "Number Plates(Don't Move)", "Carbon", "Plastic", "Mask(Disable for export)" };
            using var combined = Bitmap(index.Width, index.Height);
            using var canvas = new SKCanvas(combined);
            foreach (var name in names)
            {
                var role = ArtworkLayerRoles.FromSourceName(name);
                var layers = ProtectionLayers(index, name).OrderBy(layer => layer.Scene).ToArray();
                if (layers.Length == 0 && role == ArtworkLayerRole.ExportMask) continue;
                if (layers.Length == 0) throw new InvalidDataException($"Le calque protégé « {name} » manque ou est vide.");
                if (layers.Any(layer => layer.Blend != "norm" || layer.Clipped))
                    throw new InvalidDataException($"Fusion ou écrêtage non qualifié dans « {name} ».");
                var bounds = Bounds(index, layers);
                using var rendered = Render(path, index, layers, bounds);
                using var trimmed = Trim(rendered, ref bounds);
                var filename = Path.Combine(folder, $"protection-{parts.Count + 1}.png");
                SavePng(trimmed, filename);
                var opaqueAtlas = bounds == new SKRectI(0, 0, index.Width, index.Height) && CoversEveryPixel(trimmed);
                if (opaqueAtlas && role == ArtworkLayerRole.Protection)
                    throw new InvalidDataException($"« {name} » couvre tout l’atlas et masquerait la livrée.");
                if (role == ArtworkLayerRole.Protection) canvas.DrawBitmap(trimmed, bounds.Left, bounds.Top);
                parts.Add(new(name, filename, bounds.Left, bounds.Top));
            }
            protection = Path.Combine(folder, "protection.png");
            canvas.Flush();
            SavePng(combined, protection);
            var regions = ProtectionLayers(index, "Region").OrderBy(layer => layer.Scene).ToArray();
            if (regions.Length > 0)
            {
                var bounds = Bounds(index, regions);
                using var rendered = Render(path, index, regions, bounds);
                var reference = Path.Combine(folder, "regions-reference.png");
                SavePng(rendered, reference);
                parts.Add(new("Region · référence", reference, bounds.Left, bounds.Top));
            }
        }

        // Only an explicitly named, aligned mask is eligible. The Porsche's
        // "Mask(Disable for export)" and the UV guide serve different purposes.
        var bodyMasks = index.Layers.Where(layer => layer.Name == BodyPaintMaskName && PsdArtworkReader.HasPixels(layer)
            && layer.Blend == "norm" && !layer.Clipped && layer.Opacity == 255).Take(2).ToArray();
        if (!vehicle.IsMercedes && bodyMasks.Length == 1 && parts.Count < 20)
        {
            using var rendered = Render(path, index, bodyMasks, new(0, 0, index.Width, index.Height));
            var filename = Path.Combine(folder, "body-paint-mask.png");
            SavePng(rendered, filename);
            parts.Add(new(BodyPaintMaskName, filename, 0, 0));
        }

        var reiza = vehicle.Game == "ams2" ? Ams2Vehicle.Find(vehicle.Id) : null;
        var officialBody = reiza?.OfficialPsdHash != null
            && (reiza.OfficialGuideScene == guide.Scene || reiza.OfficialGuideScene == null
                && FindGuide(index, path, vehicle)?.Scene == guide.Scene)
            && WorkshopAsset.Read(path, "Reiza").Sha256 == reiza.OfficialPsdHash;
        if (officialBody && index.Layers.FirstOrDefault(layer => layer.Name == "MAND" && PsdArtworkReader.HasPixels(layer)) is { } mandatory)
        {
            using var raster = Render(path, index, [mandatory], new(0, 0, index.Width, index.Height));
            protection = Path.Combine(folder, "protection.png");
            SavePng(raster, protection);
        }
        var visibleLevels = index.Layers.Where(layer => layer.Visible && layer.Levels != null).ToArray();
        var levels = !nativeLmu || visibleLevels.Length == 1 ? visibleLevels.FirstOrDefault()?.Levels : null;
        var (nativeProtection, nativeRegions, templatePrepared, legacyProtection) = nativeLmu
            ? PrepareLmuAtlas(vehicle, path, index, folder, parts, levels, old, OldPath)
            : (null, null, false, null);
        var result = new PsdTemplateResult(guidePath, protection ?? nativeProtection, parts.ToArray(), levels,
            nativeRegions, officialBody || templatePrepared && (!guideScene.HasValue || FindGuide(index, path, vehicle)?.Scene == guide.Scene), legacyProtection)
            { GuideSha256 = WorkshopAsset.Read(guidePath, "PSD").Sha256 };
        result = result with { CacheFiles = result.AuxiliaryFiles().Select(file => WorkshopAsset.Read(file, "PSD")).ToArray() };
        File.WriteAllBytes(manifest, JsonSerializer.SerializeToUtf8Bytes(result));
        return result;
    }

    private static (string? Protection, string? Regions, bool Prepared, string? LegacyProtection) PrepareLmuAtlas(WorkshopVehicle vehicle,
        string path, PsdTemplateIndex index, string folder, List<PsdTemplatePart> parts, LiveryLevels? levels,
        PsdTemplateResult? old, Func<string?, string?> oldPath)
    {
        var canvasBounds = new SKRectI(0, 0, index.Width, index.Height);
        var isOreca2024 = vehicle.Id == "oreca-07-gibson-2024";
        var legacyPlate = LmuRoot(index, "numberplatesdontmove");
        var plate = LmuRoot(index, "numberplatesdontmove", "numberplates", "numplates", "numplatesdontmove", "numberplate");
        if (isOreca2024 && plate != null)
        {
            var season = GroupChildren(index, plate).SingleOrDefault(layer => layer.Name == "2024" && layer.GroupKind is 1 or 2);
            plate = season == null ? null : GroupChildren(index, season).SingleOrDefault(layer => layer.Name == "LM" && layer.GroupKind is 1 or 2);
        }
        var classStickers = LmuRoot(index, "classstickers");
        var carStickers = LmuRoot(index, "carstickers");
        var carbon = LmuRoot(index, "carbon");
        using var protection = Bitmap(index.Width, index.Height);
        using var surface = new SKCanvas(protection);
        // Older caches omitted plates when the official PSD used an alternate group label.
        // Reconstruct that previous composite to identify an exact legacy protection safely.
        using var legacy = legacyPlate == null && plate != null ? Bitmap(index.Width, index.Height) : null;
        using var legacySurface = legacy == null ? null : new SKCanvas(legacy);
        var plateReady = AddProtection(plate, isOreca2024 ? "Number Plates (Don't Move) · Le Mans 2024" : "Number Plates (Don't Move)", false);
        var classReady = AddProtection(classStickers, "Class Stickers");
        var carReady = AddProtection(carStickers, "Car Stickers");
        var carbonReady = AddProtection(carbon, "Carbon");
        surface.Flush();
        string? protectionPath = null;
        if (plateReady || classReady || carReady || carbonReady)
        {
            protectionPath = Path.Combine(folder, "protection.png");
            protectionPath = SavePngReuse(protection, protectionPath, oldPath(old?.Protection));
        }
        string? legacyProtectionPath = null;
        if (legacy != null && (classReady || carReady || carbonReady))
        {
            legacySurface!.Flush();
            legacyProtectionPath = SavePngReuse(legacy, Path.Combine(folder, "legacy-protection.png"), oldPath(old?.Protection));
        }

        string? regionsPath = null;
        using (var raster = LmuRegions(path, index))
        {
            if (raster != null)
            {
                regionsPath = Path.Combine(folder, "regions.png");
                regionsPath = SavePngReuse(raster, regionsPath, oldPath(old?.Regions));
            }
        }
        // Qualification depends on the structure and actual extracted resources of
        // the official template. Optional sticker groups need only be read if present.
        return (protectionPath, regionsPath, plateReady && (classStickers == null || classReady)
            && (carStickers == null || carReady) && (carbon == null || carbonReady)
            && regionsPath != null && levels != null, legacyProtectionPath);

        bool AddProtection(PsdTemplateLayer? root, string name, bool includeInLegacy = true)
        {
            if (root == null) return false;
            var layers = ProtectionLayers(index, root).OrderBy(layer => layer.Scene).ToArray();
            if (layers.Length == 0 || !layers.All(LmuRasterSupported)) return false;
            var bounds = Bounds(index, layers);
            using var raster = Render(path, index, layers, bounds);
            if (bounds == canvasBounds && CoversEveryPixel(raster)) return false;
            if (!HasVisiblePixels(raster.GetPixelSpan())) return false;
            using var trimmed = Trim(raster, ref bounds);
            var filename = Path.Combine(folder, $"protection-{parts.Count + 1}.png");
            filename = SavePngReuse(trimmed, filename, oldPath(old?.Parts.FirstOrDefault(part => part.Name == name)?.Path));
            surface.DrawBitmap(trimmed, bounds.Left, bounds.Top);
            if (includeInLegacy) legacySurface?.DrawBitmap(trimmed, bounds.Left, bounds.Top);
            parts.Add(new(name, filename, bounds.Left, bounds.Top));
            return true;
        }
    }

    internal static SKBitmap? LmuRegions(string path, PsdTemplateIndex index)
    {
        var region = LmuRoot(index, "region") ?? LmuRoot(index, "regions");
        if (region == null) return null;
        var layers = ProtectionLayers(index, region).OrderBy(layer => layer.Scene).ToArray();
        return layers.Length == 5 && layers.All(LmuRasterSupported)
            ? RenderLmuRegions(path, index, layers, new(0, 0, index.Width, index.Height)) : null;
    }

    private static bool LmuRasterSupported(PsdTemplateLayer layer) => layer.Blend == "norm" && !layer.Clipped;

    private static bool HasVisiblePixels(ReadOnlySpan<byte> pixels)
    {
        for (var i = 3; i < pixels.Length; i += 4)
            if (pixels[i] != 0) return true;
        return false;
    }

    private static SKBitmap? RenderLmuRegions(string path, PsdTemplateIndex index,
        PsdTemplateLayer[] layers, SKRectI bounds)
    {
        var colors = new Dictionary<string, SKColor>(StringComparer.OrdinalIgnoreCase)
        {
            ["Region 0"] = SKColors.Black, ["Region 1"] = SKColors.Red, ["Region 2"] = new(0, 255, 0),
            ["Region 3"] = SKColors.Blue, ["Region 4"] = SKColors.White
        };
        if (layers.Select(layer => layer.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != colors.Count
            || layers.Any(layer => !colors.ContainsKey(layer.Name))) return null;
        var output = Bitmap(index.Width, index.Height);
        using (var surface = new SKCanvas(output)) surface.Clear(SKColors.Black);
        var pixels = output.GetPixelSpan();
        try
        {
            foreach (var layer in layers)
            {
                var color = colors[layer.Name];
                using var source = Render(path, index, [layer], bounds);
                var mask = source.GetPixelSpan();
                for (var i = 0; i < mask.Length; i += 4)
                {
                    var alpha = mask[i + 3];
                    if (mask[i] != (color.Red == 0 ? 0 : alpha)
                        || mask[i + 1] != (color.Green == 0 ? 0 : alpha)
                        || mask[i + 2] != (color.Blue == 0 ? 0 : alpha))
                    {
                        output.Dispose();
                        return null;
                    }
                    // Photoshop antialiases label boundaries. LMU requires one palette entry per pixel.
                    if (alpha < 128) continue;
                    pixels[i] = color.Red;
                    pixels[i + 1] = color.Green;
                    pixels[i + 2] = color.Blue;
                }
            }
            return output;
        }
        catch
        {
            output.Dispose();
            throw;
        }
    }

    private static PsdTemplateLayer? LmuRoot(PsdTemplateIndex index, params string[] names)
    {
        var matches = index.Layers.Where(layer => names.Contains(string.Concat(layer.Name.Where(char.IsAsciiLetterOrDigit)),
            StringComparer.OrdinalIgnoreCase)).Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    private static IEnumerable<PsdTemplateLayer> GroupChildren(PsdTemplateIndex index, PsdTemplateLayer group)
    {
        var depth = 1;
        for (var i = Array.IndexOf(index.Layers, group) - 1; i >= 0 && depth != 0; i--)
        {
            var layer = index.Layers[i];
            if (layer.GroupKind == 3) depth--;
            else
            {
                if (depth == 1) yield return layer;
                if (layer.GroupKind is 1 or 2) depth++;
            }
        }
    }

    private static IEnumerable<PsdTemplateLayer> ProtectionLayers(PsdTemplateIndex index, string name)
    {
        var start = Array.FindIndex(index.Layers, layer => layer.Name == name);
        if (start < 0) yield break;
        foreach (var layer in ProtectionLayers(index, index.Layers[start])) yield return layer;
    }

    private static IEnumerable<PsdTemplateLayer> ProtectionLayers(PsdTemplateIndex index, PsdTemplateLayer root)
    {
        var start = Array.IndexOf(index.Layers, root);
        if (PsdArtworkReader.HasPixels(root)) { yield return root; yield break; }
        if (root.GroupKind is not (1 or 2)) yield break;
        var visibility = new Stack<bool>();
        visibility.Push(true);
        for (var i = start - 1; i >= 0 && visibility.Count != 0; i--)
        {
            var layer = index.Layers[i];
            if (layer.GroupKind is 1 or 2) visibility.Push(visibility.Peek() && layer.Visible);
            else if (layer.GroupKind == 3) visibility.Pop();
            else if (visibility.Peek() && layer.Visible && PsdArtworkReader.HasPixels(layer)) yield return layer;
        }
    }

    private static SKRectI Bounds(PsdTemplateIndex index, PsdTemplateLayer[] layers) =>
        new(Math.Max(0, layers.Min(layer => layer.Left)), Math.Max(0, layers.Min(layer => layer.Top)),
            Math.Min(index.Width, layers.Max(layer => checked(layer.Left + layer.Width))),
            Math.Min(index.Height, layers.Max(layer => checked(layer.Top + layer.Height))));

    internal static SKBitmap Render(string path, PsdTemplateIndex index, IEnumerable<PsdTemplateLayer> layers, SKRectI bounds,
        bool ignoreOpacity = false)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0) throw new InvalidDataException("Calque PSD hors du canevas.");
        var output = Bitmap(bounds.Width, bounds.Height);
        try
        {
            using var canvas = new SKCanvas(output);
            using var input = File.OpenRead(path);
            foreach (var layer in layers)
            {
                using var memory = RasterMemoryBudget.Reserve(RasterMemoryBudget.PixelBytes(layer.Width, layer.Height) * 3);
                var pixels = PsdArtworkReader.DecodeRaster(input, layer, index.Icc, compact: false);
                using var bitmap = Bitmap(layer.Width, layer.Height, SKAlphaType.Unpremul);
                pixels.Rgba.CopyTo(bitmap.GetPixelSpan());
                using var paint = new SKPaint { Color = SKColors.White.WithAlpha(ignoreOpacity ? (byte)255 : (byte)layer.Opacity) };
                canvas.DrawBitmap(bitmap, layer.Left - bounds.Left, layer.Top - bounds.Top, paint);
            }
            canvas.Flush();
            return output;
        }
        catch
        {
            output.Dispose();
            throw;
        }
    }

    private static SKBitmap Trim(SKBitmap bitmap, ref SKRectI bounds)
    {
        var pixels = bitmap.GetPixelSpan();
        var left = bitmap.Width;
        var top = bitmap.Height;
        var right = 0;
        var bottom = 0;
        for (var y = 0; y < bitmap.Height; y++)
        for (var x = 0; x < bitmap.Width; x++)
        {
            if (pixels[y * bitmap.RowBytes + x * 4 + 3] == 0) continue;
            left = Math.Min(left, x);
            right = Math.Max(right, x + 1);
            top = Math.Min(top, y);
            bottom = Math.Max(bottom, y + 1);
        }
        if (right == 0) throw new InvalidDataException("Le calque protégé ne contient aucun pixel visible.");
        var result = Bitmap(right - left, bottom - top);
        using (var canvas = new SKCanvas(result)) canvas.DrawBitmap(bitmap, -left, -top);
        bounds = new SKRectI(bounds.Left + left, bounds.Top + top, bounds.Left + right, bounds.Top + bottom);
        return result;
    }

    private static SKBitmap Bitmap(int width, int height, SKAlphaType alpha = SKAlphaType.Premul)
    {
        var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, alpha));
        bitmap.Erase(SKColors.Transparent);
        return bitmap;
    }

    private static bool CoversEveryPixel(SKBitmap bitmap)
    {
        var pixels = bitmap.GetPixelSpan();
        for (var y = 0; y < bitmap.Height; y++)
        for (var x = 0; x < bitmap.Width; x++)
            if (pixels[y * bitmap.RowBytes + x * 4 + 3] != 255) return false;
        return true;
    }

    private static void SavePng(SKBitmap bitmap, string path)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100) ?? throw new IOException("Encodage du calque impossible.");
        using var output = File.Create(path);
        png.SaveTo(output);
    }

    private static string SavePngReuse(SKBitmap bitmap, string path, string? oldPath)
    {
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100) ?? throw new IOException("Encodage PNG du gabarit impossible.");
        if (oldPath != null && File.Exists(oldPath) && png.AsSpan().SequenceEqual(File.ReadAllBytes(oldPath))) return oldPath;
        using var stream = File.Create(path);
        png.SaveTo(stream);
        return path;
    }

    internal static ImagePixels? LegacyBodyGuide(WorkshopVehicle vehicle, string path)
    {
        if (vehicle.Game != "ams2" || Ams2Vehicle.Find(vehicle.Id) is not { OfficialGuideScene: int scene } car ||
            WorkshopAsset.Read(path, "Reiza").Sha256 != car.OfficialPsdHash) return null;
        var index = PsdTemplateIndex.Read(path);
        if ((index.Width, index.Height) != (4096, 6144)) return null;
        var layer = index.Layers.Single(l => l.Scene == scene);
        using var rendered = Render(path, index, [layer], new SKRectI(0, 0, index.Width, index.Height), ignoreOpacity: true);
        using var previous = rendered.Resize(new SKImageInfo(2730, 4095), new SKSamplingOptions(SKFilterMode.Linear));
        if (previous == null) return null;
        using var image = SKImage.FromBitmap(previous);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        return LiveryTextures.ReadPng(png.ToArray());
    }

    private static string CacheDirectory(string path, WorkshopVehicle vehicle, int scene, bool nativeLmu, bool legacyLmu = false)
    {
        var hash = WorkshopAsset.Read(path, "Template PSD").Sha256;
        var profile = nativeLmu ? $"v{(legacyLmu ? 10 : 11)}-lmu-{vehicle.Id}" : vehicle.Game == "ams2" ? $"v9-body-{vehicle.Id}" : $"v7-{(vehicle.IsPorscheRsr ? "rsr" : vehicle.IsMercedes ? "ams2" : "uv")}";
        return Path.Combine(CandidatePaths.WorkshopCache, $"native-psd-{profile}-{hash}-{scene}");
    }
}
