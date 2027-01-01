// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using OpenDarkLivery.Candidate.Core;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record PaintMask(string Origin, string Source, string SourceHash, byte[] Coverage, string? OriginalSourceHash = null)
{
    internal bool IsFree => Origin == "Free";

    internal static PaintMask Free(LiveryProject project)
    {
        var coverage = new byte[checked(project.Width * project.Height)];
        Array.Fill(coverage, byte.MaxValue);
        return new("Free", "Fond libre sur tout l’atlas", Convert.ToHexString(SHA256.HashData(coverage)), coverage);
    }

    internal static PaintMask? FromTemplate(ImagePixels pixels, LiveryProject project)
    {
        if ((pixels.Width, pixels.Height) != (project.Width, project.Height)) return null;
        var rgba = pixels.Rgba;
        var coverage = new byte[checked(pixels.Width * pixels.Height)];
        for (var i = 0; i < coverage.Length; i++)
        {
            var offset = i * 4;
            if (rgba[offset + 3] == 0) continue;
            if (rgba[offset] != rgba[offset + 1] || rgba[offset] != rgba[offset + 2]) return null;
            coverage[i] = (byte)(rgba[offset] * rgba[offset + 3] / 255);
        }
        var mask = new PaintMask("TemplateMask", NativeWorkshopPsd.BodyPaintMaskName, pixels.ContentKey, coverage);
        return BasePaint.IsLimited(mask) ? mask : null;
    }

    internal static PaintMask FromZones(LiveryProject project, IReadOnlyList<Point[]> zones)
    {
        using var surface = new SKBitmap(project.Width, project.Height, SKColorType.Alpha8, SKAlphaType.Premul);
        surface.Erase(SKColors.Transparent);
        using var canvas = new SKCanvas(surface);
        using var brush = new SKPaint { Color = SKColors.White, IsAntialias = false };
        foreach (var zone in zones)
        {
            using var path = new SKPath();
            path.MoveTo(Normalize(zone[0]));
            foreach (var vertex in zone.Skip(1)) path.LineTo(Normalize(vertex));
            path.Close();
            canvas.DrawPath(path, brush);
        }
        canvas.Flush();
        var alpha = new byte[checked(project.Width * project.Height)];
        var source = surface.GetPixelSpan();
        for (var y = 0; y < project.Height; y++)
            source.Slice(y * surface.RowBytes, project.Width).CopyTo(alpha.AsSpan(y * project.Width));
        return new("Zones", "Zones tracées et confirmées dans ODL", Convert.ToHexString(SHA256.HashData(alpha)), alpha);

        SKPoint Normalize(Point point) => new((float)(point.X * project.Width), (float)(point.Y * project.Height));
    }

    internal static PaintMask FromPng(string file, LiveryProject project)
    {
        using var input = File.OpenRead(file);
        if (input.Length is < 33 or > 80L * 1024 * 1024) throw new InvalidDataException("Choisissez un masque PNG valide de 80 Mio maximum.");
        var bytes = new byte[(int)input.Length];
        input.ReadExactly(bytes);
        if (!bytes.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }))
            throw new InvalidDataException("Le masque doit être un PNG en niveaux de gris.");
        var image = LiveryTextures.ReadRenderedPng(bytes);
        var size = (image.Width, image.Height);
        if (size != (project.Width, project.Height) && size != LiveryGames.Get(project).OutputSize(project))
            throw new InvalidDataException("Le PNG doit avoir les dimensions de l’atlas BODY ou du guide intégré à ce projet.");
        var rgba = image.Rgba;
        var coverage = new byte[checked(project.Width * project.Height)];
        for (var i = 0; i < rgba.Length; i += 4)
            if (rgba[i + 3] != 0 && (rgba[i] != rgba[i + 1] || rgba[i] != rgba[i + 2]))
                throw new InvalidDataException("Utilisez un masque en niveaux de gris. Blanc peint, noir ou transparent protégé.");
        for (var y = 0; y < project.Height; y++)
        for (var x = 0; x < project.Width; x++)
        {
            var i = (y * image.Height / project.Height * image.Width + x * image.Width / project.Width) * 4;
            coverage[y * project.Width + x] = (byte)(rgba[i] * rgba[i + 3] / 255);
        }
        return new("PNG", Path.GetFileName(file), Convert.ToHexString(SHA256.HashData(bytes)), coverage);
    }

    internal static PaintMask FromPaint(LiveryBasePaint paint, ImagePixels pixels)
    {
        var rgba = pixels.Rgba;
        var coverage = new byte[rgba.Length / 4];
        for (var i = 0; i < coverage.Length; i++) coverage[i] = rgba[i * 4 + 3];
        return new(paint.Origin, paint.Source, paint.SourceHash, coverage, paint.OriginalSourceHash);
    }

    internal static PaintMask Combine(PaintMask? previous, byte[] delta, bool subtract)
    {
        var coverage = previous == null ? new byte[delta.Length] : (byte[])previous.Coverage.Clone();
        if (coverage.Length != delta.Length) throw new InvalidDataException("Les masques ne partagent pas les dimensions de l’atlas.");
        for (var i = 0; i < coverage.Length; i++)
            coverage[i] = subtract ? (byte)(coverage[i] * (255 - delta[i]) / 255) : Math.Max(coverage[i], delta[i]);
        return new("Zones", "Zones corrigées et confirmées dans ODL", Convert.ToHexString(SHA256.HashData(coverage)), coverage,
            previous?.OriginalSourceHash ?? previous?.SourceHash);
    }

    internal static byte[] Stroke(LiveryProject project, IReadOnlyList<Point> points)
    {
        using var bitmap = new SKBitmap(project.Width, project.Height, SKColorType.Alpha8, SKAlphaType.Premul);
        bitmap.Erase(SKColors.Transparent);
        using var canvas = new SKCanvas(bitmap);
        using var brush = new SKPaint { Color = SKColors.White, StrokeWidth = Math.Max(4, Math.Min(project.Width, project.Height) / 70f),
            StrokeCap = SKStrokeCap.Round, Style = SKPaintStyle.Stroke };
        var start = Pixel(points[0]);
        canvas.DrawPoint(start, brush);
        foreach (var point in points.Skip(1))
        {
            var end = Pixel(point);
            canvas.DrawLine(start, end, brush);
            start = end;
        }
        canvas.Flush();
        var alpha = new byte[checked(project.Width * project.Height)];
        for (var y = 0; y < project.Height; y++)
            bitmap.GetPixelSpan().Slice(y * bitmap.RowBytes, project.Width).CopyTo(alpha.AsSpan(y * project.Width));
        return alpha;

        SKPoint Pixel(Point point) => new((float)(point.X * project.Width), (float)(point.Y * project.Height));
    }
}

internal static class BasePaint
{
    internal const string LayerName = "Peinture de base";

    // Export coverage is independent of the colour/opacity of the base paint.
    // Never use the DDS alpha as paint coverage: it carries native material data.
    internal static ImagePixels? Bc3Mask(Document document, LiveryProject project, WorkshopResources? registered = null)
    {
        PaintMask? mask = null;
        if (project.UvCoverage == null && project.Paint is { Origin: not "Free" } paint && Pixels(document, project) is { } pixels)
            mask = PaintMask.FromPaint(paint, pixels);
        if (mask == null)
        {
            var (resource, embedded) = RasterUvCoverage.CoverageResource(document, project);
            if (resource != null)
                mask = embedded
                    ? new PaintMask("TemplateMask", "Couverture confirmée", resource.ContentKey,
                        resource.CopyRgba().Where((_, i) => i % 4 == 3).ToArray())
                    : PaintMask.FromTemplate(resource, project);
        }
        if (mask == null && registered is { Template: { } source } && source.Matches()
            && string.Equals(Path.GetExtension(source.Path), ".psd", StringComparison.OrdinalIgnoreCase)
            && registered.GuideContentKey == project.GuideHash && registered.Guide.Matches()
            && source.Sha256 == project.OfficialTemplateHash)
        {
            var index = PsdTemplateIndex.Read(source.Path);
            var named = index.Layers.Where(layer => layer.Name == NativeWorkshopPsd.BodyPaintMaskName
                && layer.Left == 0 && layer.Top == 0 && layer.Width == project.Width && layer.Height == project.Height
                && PsdArtworkReader.HasPixels(layer) && layer.Blend == "norm" && !layer.Clipped && layer.Opacity == 255).Take(2).ToArray();
            if (named.Length == 1)
            {
                using var input = File.OpenRead(source.Path);
                mask = PaintMask.FromTemplate(PsdArtworkReader.DecodeRaster(input, named[0], index.Icc, false), project);
            }
        }
        if (mask == null || !IsLimited(mask)) return null;
        var protection = LiveryTextures.TechnicalImage(document, project.ProtectedLayer, project.ProtectedHash);
        if (project.ProtectedLayer != null && protection == null)
            throw new InvalidDataException("La protection de cette voiture est indisponible.");
        mask = ExcludeProtection(mask, protection);
        return IsLimited(mask) ? Tint(mask, project.Width, project.Height, new VectorColor(255, 255, 255)) : null;
    }

    internal static string TextureRole(string game) => game switch
    {
        "ams2" => "BODY",
        "lmu" => "customskin.tga",
        "acevo" => "EXT_Skin_C",
        "acr" => "body_livery_albedo",
        "iracing" => "Paint",
        _ => "Couleur"
    };

    internal static ImagePixels? Pixels(Document document, LiveryProject project)
    {
        if (project.Paint is not { } paint || paint.Game != project.Game || paint.Vehicle != project.Vehicle
            || paint.GuideHash != project.GuideHash || paint.TextureRole != TextureRole(project.Game)
            || paint.ProtectionHash != project.ProtectedHash
            || LiveryTextures.PaintImage(document, paint.Layer, paint.PixelsHash) is not { } pixels
            || (pixels.Width, pixels.Height) != (project.Width, project.Height))
            return null;
        return pixels;
    }

    internal static PaintMask ExcludeProtection(PaintMask mask, ImagePixels? protection)
    {
        if (protection == null) return mask;
        var rgba = protection.Rgba;
        if (rgba.Length / 4 != mask.Coverage.Length)
            throw new InvalidDataException("La protection ne correspond pas au masque de peinture.");
        var coverage = (byte[])mask.Coverage.Clone();
        for (var i = 0; i < coverage.Length; i++)
            if (rgba[i * 4 + 3] != 0) coverage[i] = 0;
        return mask with { Coverage = coverage };
    }

    internal static bool IsLimited(PaintMask mask) => mask.Coverage.Contains((byte)0) && mask.Coverage.Any(alpha => alpha != 0);

    internal static ImagePixels Tint(PaintMask mask, int width, int height, VectorColor color)
    {
        var pixels = new byte[checked(width * height * 4)];
        for (var i = 0; i < mask.Coverage.Length; i++)
        {
            var alpha = mask.Coverage[i];
            if (alpha == 0) continue;
            pixels[i * 4] = color.R;
            pixels[i * 4 + 1] = color.G;
            pixels[i * 4 + 2] = color.B;
            pixels[i * 4 + 3] = alpha;
        }
        return ImagePixels.CompressRgba(width, height, pixels);
    }
}
