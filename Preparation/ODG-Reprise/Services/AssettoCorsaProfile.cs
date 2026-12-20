// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using ImageMagick;
using OpenDarkLivery.Candidate.Core;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record AssettoCorsaProfile(string? SelectedBody = null) : LiveryGameProfile("ac", "Assetto Corsa (2014)",
    "Livrées locales compatibles avec le jeu et Content Manager. Sélectionnez le modèle et la carrosserie.")
{
    internal override bool CanExport => true;
    internal override bool InstallAsNewFolder => true;
    internal override string? DetectRoot() => AcGarage.Current.Root;
    internal override string Destination(string root, LiveryProject project) => AcGarage.Current.Require(project.Vehicle).Skins;

    private string? Body(LiveryProject project)
    {
        if (SelectedBody != null) return SelectedBody;
        if (!AcGarage.Current.Cars.TryGetValue(project.Vehicle, out var car)) return null;
        var bodies = AcGarage.Bodies(car, AcGarage.Skins(car));
        return bodies.FirstOrDefault(b => Path.GetFileNameWithoutExtension(b).Equals(
            Path.GetFileNameWithoutExtension(project.Template), StringComparison.OrdinalIgnoreCase))
            ?? (bodies.Length == 1 ? bodies[0] : null);
    }

    internal override string[] TextureNames(LiveryProject project) => Body(project) is { } name ? [name] : [];
    internal override void Check(LiveryProject project, ImagePixels? regions, ImagePixels? overlay, List<string> errors)
    {
        if (project.Game != Id || !project.LevelsPrepared)
            errors.Add("Confirmez le gabarit de ce modèle dans les réglages de la livrée.");
        if (!AcTexture.Dimension(project.Width) || !AcTexture.Dimension(project.Height))
            errors.Add("Choisissez une carrosserie dont chaque dimension est une puissance de deux entre 512 et 4 096 px.");
        if (Body(project) == null) errors.Add("Choisissez la texture de carrosserie dans Installer la livrée.");
    }

    internal override Dictionary<string, byte[]> Encode(LiveryProject project, byte[] paint, ImagePixels? regions)
    {
        var name = AcGarage.Leaf(Body(project) ?? throw new InvalidDataException("Carrosserie inconnue."));
        if (!name.EndsWith(".dds", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("DDS requis.");
        return new(StringComparer.OrdinalIgnoreCase) { [name] = LiveryDds.EncodeBc3(project.Width, project.Height, paint) };
    }
}

internal static class AcTexture
{
    internal static bool Dimension(int n) => n is >= 512 and <= 4096 && (n & (n - 1)) == 0;
    internal static (int W, int H) Validate(byte[] data, bool body = true)
    {
        int Int(int offset) => BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(offset));
        var error = new InvalidDataException("DDS AC invalide. Utilisez une texture 2D DXT1, DXT3, DXT5 ou RVB non compressée.");
        if (data.Length < 128 || !data.AsSpan().StartsWith("DDS "u8) || Int(4) != 124 || Int(76) != 32
            || Int(112) != 0 || Int(24) > 1 || Int(28) is < 0 or > 13) throw error;
        int w = Int(16), h = Int(12), mips = Math.Max(1, Int(28));
        if (w is <= 0 or > 4096 || h is <= 0 or > 4096 || body && (!Dimension(w) || !Dimension(h))) throw error;
        var block = Int(84) switch
        {
            0x31545844 => 8, 0x33545844 or 0x35545844 => 16,
            0 when (Int(80) & 64) != 0 && Int(88) is 24 or 32 => 0,
            _ => throw error
        };
        long size = 128;
        for (int i = 0; i < mips; i++)
        {
            if (i > 0 && Math.Max(w,h) >> i == 0) throw error;
            int x = Math.Max(w >> i, 1), y = Math.Max(h >> i, 1);
            size += block == 0 ? x * y * (Int(88) / 8) : ((x+3)/4) * ((y+3)/4) * block;
        }
        if (size != data.Length) throw error;
        return (w,h);
    }

    internal static byte[] Read(string path, int max = ReceivedLiveryFiles.FileLimit)
    {
        using var stream = ReceivedLiveryFiles.OpenLocal(path);
        if (stream.Length > max) throw new InvalidDataException("Texture AC trop volumineuse.");
        var data = new byte[stream.Length];
        stream.ReadExactly(data);
        return data;
    }

    internal static ImagePixels Edit(string path, int width, int height)
    {
        var data = Read(path);
        var (w,h) = Validate(data);
        if (w * height != h * width) throw new InvalidDataException("La livrée ne correspond pas au cadre du gabarit AC.");
        using var image = new MagickImage(data, MagickFormat.Dds);
        if (width != w) image.Resize((uint)width, (uint)height);
        return ImagePixels.FromRgba(width, height, image.ToByteArray(MagickFormat.Rgba));
    }

    internal static byte[]? Preview(AcGarage.Skin? skin)
    {
        try
        {
            if (skin?.Preview is { } path)
            {
                var data = Read(path, 8 * 1024 * 1024);
                CheckPreview(data);
                return data;
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { }
        return null;
    }

    internal static void CheckPreview(byte[] data)
    {
        using var source = new MemoryStream(data, false);
        using var codec = SKCodec.Create(source);
        if (data.Length > 8 * 1024 * 1024 || codec == null || codec.EncodedFormat is not (SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Png)
            || codec.Info.Width is < 1 or > 4096 || codec.Info.Height is < 1 or > 4096 || codec.FrameCount > 1)
            throw new InvalidDataException("Miniature AC illisible.");
    }

    internal static string Slug(string title)
    {
        var key = Regex.Replace(title.Trim(), "[^A-Za-z0-9]+", "_").Trim('_');
        return "ODL_" + (key.Length == 0 ? "Livree" : key[..Math.Min(key.Length,48)]);
    }

    internal static void Complete(Dictionary<string,byte[]> files, string title,LiveryIdentity? identity=null)
    {
        if (title.Length is 0 or > 80 || title.Any(char.IsControl)) throw new IOException("Donnez un nom de 1 à 80 caractères à la livrée.");
        files.TryAdd("ui_skin.json", JsonSerializer.SerializeToUtf8Bytes(new
            { skinname = title, drivername = "", country = "", team = identity?.Team??"",
                number = string.IsNullOrWhiteSpace(identity?.Number)?"0":identity.Number, priority = 0 }));
    }
}
