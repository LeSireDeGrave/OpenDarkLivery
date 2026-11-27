// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using OpenDarkLivery.Candidate.Core;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record PaintMask(string Origin, string Source, string SourceHash, byte[] Coverage)
{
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
        return new(paint.Origin, paint.Source, paint.SourceHash, coverage);
    }
}

internal static class BasePaint
{
    internal const string LayerName = "Peinture de base";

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
            || LiveryTextures.TechnicalImage(document, paint.Layer, paint.PixelsHash) is not { } pixels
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
