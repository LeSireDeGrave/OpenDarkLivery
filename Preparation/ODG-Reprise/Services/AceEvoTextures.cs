// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using OpenDarkLivery.Candidate.Core;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Services;

internal static class AceEvoTextures
{
    internal const string Manifest = "external_livery.json";
    internal const string Color = "EXT_Skin_C.png";
    internal const string Detail = "EXT_Skin_D.png";
    internal const string Banner = "EXT_Banner_C.png";
    internal const string Thumbnail = "livery_thumbnail.png";
    internal const int MaxFile = 32_000_000;
    internal const int MaxPackage = 150_000_000;
    internal static readonly (string Property, string File)[] Pbr =
    [
        ("roughness_replacement_texture_path", "EXT_Skin_R.png"),
        ("metalness_replacement_texture_path", "EXT_Skin_M.png"),
        ("clearcoat_replacement_texture_path", "EXT_Skin_CC.png"),
        ("clearcoat_roughness_replacement_texture_path", "EXT_Skin_CR.png")
    ];
    internal static readonly string[] Optional = [Detail, .. Pbr.Select(channel => channel.File), Banner, Thumbnail];
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    internal static bool ValidDimension(int value) => value is > 0 and <= 4096 && (value & (value - 1)) == 0;

    internal static Dictionary<string, byte[]> ReadOptional(string directory, LiveryProject project)
    {
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var name in Optional)
        {
            var file = new FileInfo(Path.Combine(directory, name));
            if (!file.Exists) continue;
            if (file.Length > MaxFile) throw new InvalidDataException($"{name} dépasse 32 Mo.");
            var bytes = File.ReadAllBytes(file.FullName);
            VerifyPng(name, bytes, project.Width, project.Height, project.AceEvo?.NativeModel);
            files.Add(name, bytes);
        }
        if (files.Count == 0) throw new InvalidDataException("Aucun PNG facultatif AC EVO trouvé dans ce dossier.");
        return files;
    }

    internal static Dictionary<string, byte[]> Encode(LiveryProject project, byte[] paint, IReadOnlyDictionary<string, byte[]>? optional)
    {
        if (project.AceEvo is not { CarGuid: { } id } target
            || !target.IsValid(project.GuideHash) || AceEvoGarage.NativeId(project.Vehicle) != target.NativeModel)
            throw new InvalidDataException("Associez d’abord le gabarit UV et une voiture sauvegardée du même modèle.");
        if (!ValidDimension(project.Width) || !ValidDimension(project.Height))
            throw new InvalidDataException("L’atlas AC EVO doit avoir des dimensions en puissances de deux jusqu’à 4096 px.");
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            [Color] = EncodeColor(project.Width, project.Height, paint)
        };
        foreach (var (name, data) in optional?.AsEnumerable() ?? [])
        {
            if (!Optional.Contains(name, StringComparer.Ordinal))
                throw new InvalidDataException($"Canal AC EVO inconnu. {name}");
            files.Add(name, data);
        }
        foreach (var (name, data) in files)
            VerifyPng(name, data, project.Width, project.Height, target.NativeModel);
        AddManifest(files, id);
        return files;
    }

    // Black selects the painted pixels instead of the car's stock colour zones.
    // The body PNG has already passed VerifyPng. Match its atlas without a second RGBA buffer.
    internal static void EnsurePaintMask(Dictionary<string, byte[]> files)
    {
        if (files.ContainsKey(Detail)) return;
        var color = files[Color];
        int width = BinaryPrimitives.ReadInt32BigEndian(color.AsSpan(16));
        int height = BinaryPrimitives.ReadInt32BigEndian(color.AsSpan(20));
        if (!ValidDimension(width) || !ValidDimension(height))
            throw new InvalidDataException("Dimensions du masque EVO invalides.");
        using var space = SKColorSpace.CreateSrgb();
        using var mask = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque, space));
        mask.Erase(SKColors.Black);
        using var png = mask.Encode(SKEncodedImageFormat.Png, 100);
        files.Add(Detail, png?.ToArray() ?? throw new IOException("Encodage du masque EVO impossible."));
    }

    internal static void AddManifest(Dictionary<string, byte[]> files, Guid id)
    {
        EnsurePaintMask(files);
        // Structure and field names follow Kunos' my_porsche sample. An empty path
        // or zero material override retains the game's source property.
        var body = Material("EXT_SKIN", Color, Detail);
        var materials = files.ContainsKey(Banner) ? new[] { body, Material("EXT_BANNER", Banner, null) } : [body];
        files.Add(Manifest, JsonSerializer.SerializeToUtf8Bytes(new { car_guid = id, materials }, Indented));
        if (files.Values.Sum(data => (long)data.Length) > MaxPackage)
            throw new InvalidDataException("Le paquet AC EVO dépasse 150 Mo.");
        object Material(string batch, string color, string? detail)
        {
            var baseTextures = new Dictionary<string, object>
            {
                ["base_color_replacement_texture_path"] = color
            };
            foreach (var (property, file) in Pbr)
                baseTextures[property] = detail != null && files.ContainsKey(file) ? file : "";
            var zeroColor = new { x = 0, y = 0, z = 0 };
            baseTextures["emissive_replacement_texture_path"] = "";
            baseTextures["emissive_color"] = zeroColor;
            baseTextures["emissive_intensity"] = 0;
            var original = new { base_color = zeroColor, roughness = 0, metalness = 0, clearcoat = 0,
                clearcoat_roughness = 0, normal_scale = 0, clearcoat_normal_scale = 0 };
            return new { batch_name = batch, @base = baseTextures, red = original, green = original, blue = original,
                splat_map_replacement_texture_path = detail != null && files.ContainsKey(detail) ? detail : "" };
        }
    }

    private static byte[] EncodeColor(int width, int height, byte[] paint)
    {
        if (paint.Length != checked(width * height * 4))
            throw new InvalidDataException("Les pixels de la couleur ne correspondent pas aux dimensions de l’atlas AC EVO.");
        using var colorSpace = SKColorSpace.CreateSrgb();
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque, colorSpace));
        paint.AsSpan().CopyTo(bitmap.GetPixelSpan());
        using var image = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return image?.ToArray() ?? throw new IOException("Encodage du PNG AC EVO impossible.");
    }

    internal static void VerifyPng(string name, byte[] bytes, int atlasWidth, int atlasHeight, string? model)
    {
        ReadOnlySpan<byte> header = bytes;
        if (header.Length is < 33 or > MaxFile || !header[..8].SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })
            || !header[12..16].SequenceEqual("IHDR"u8) || header[24] != 8 || header[25] is not (0 or 2 or 4 or 6))
            throw new InvalidDataException($"{name} doit être un PNG réel en niveaux de gris ou RVB, 8 bits par canal, de 32 Mo maximum.");
        var width = BinaryPrimitives.ReadInt32BigEndian(header[16..20]);
        var height = BinaryPrimitives.ReadInt32BigEndian(header[20..24]);
        if (!ValidDimension(width) || !ValidDimension(height))
            throw new InvalidDataException($"{name} doit avoir des dimensions en puissances de deux jusqu’à 4096 px.");
        if (name.StartsWith("EXT_Skin_", StringComparison.Ordinal) && (width, height) != (atlasWidth, atlasHeight))
            throw new InvalidDataException($"{name} doit reprendre les dimensions de l’atlas UV ({atlasWidth} × {atlasHeight}).");
        if (name == Banner && model == AceEvoGarage.PorscheModel && (width, height) != (2048, 512))
            throw new InvalidDataException("Le bandeau Porsche 992 GT3 Cup doit mesurer 2048 × 512 px.");
        using var stream = new MemoryStream(bytes, writable: false);
        using var codec = SKCodec.Create(stream);
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        if (codec == null || codec.EncodedFormat != SKEncodedImageFormat.Png || codec.FrameCount > 1
            || codec.GetPixels(bitmap.Info, bitmap.GetPixels()) != SKCodecResult.Success)
            throw new InvalidDataException($"{name} ne peut pas être décodé intégralement.");
        if (name.StartsWith("EXT_Skin_", StringComparison.Ordinal) && codec.Info.AlphaType != SKAlphaType.Opaque)
        {
            var pixels = bitmap.GetPixelSpan();
            for (var i = 3; i < pixels.Length; i += 4)
                if (pixels[i] != byte.MaxValue)
                    throw new InvalidDataException($"{name} contient de la transparence. Les canaux de carrosserie doivent être opaques.");
        }
    }
}
