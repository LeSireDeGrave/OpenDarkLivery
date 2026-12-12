// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

namespace OpenDarkLivery.Candidate.Services;

internal static class RallyMaterialFiles
{
    internal const string WindowAlbedo = "window_livery_albedo.dds";
    private enum Compression { Bc1, Bc3, Bc4, Bc7 }
    private sealed record Map(string Name, bool Mipmaps, params Compression[] Formats);
    private static readonly Map[] Maps =
    [
        new(WindowAlbedo, false, Compression.Bc3),
        new("body_livery_roughness.dds", false, Compression.Bc4),
        new("body_livery_metallic.dds", true, Compression.Bc4),
        new("body_livery_coat_mask.dds", true, Compression.Bc1, Compression.Bc3, Compression.Bc7)
    ];
    internal static IEnumerable<string> Names
    {
        get { foreach (var map in Maps) yield return map.Name; }
    }

    internal static Dictionary<string, byte[]> ReadForVehicle(string directory, string vehicle)
    {
        var maps = Read(directory);
        if (maps.ContainsKey(WindowAlbedo) && !AssettoCorsaRallyProfile.SupportsBanner(vehicle))
            throw new InvalidDataException("Le jeu ne fournit pas de gabarit de bandeau pour cette voiture.");
        return maps;
    }

    internal static Dictionary<string, byte[]> Read(string directory)
    {
        var result = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        Span<byte> header = stackalloc byte[148];
        foreach (var map in Maps)
        {
            var path = Path.Combine(directory, map.Name);
            if (!File.Exists(path))
            {
                var png = Path.ChangeExtension(path, ".png");
                if (File.Exists(png)) result.Add(map.Name, EncodeImage(map, png));
                continue;
            }
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (file.Length < 128) throw Invalid(map);
            file.ReadExactly(header[..128]);
            var extended = header[84..88].SequenceEqual("DX10"u8);
            if (extended)
            {
                if (file.Length < 148) throw Invalid(map);
                file.ReadExactly(header[128..]);
            }
            var headerSize = extended ? 148 : 128;
            Validate(map, header[..headerSize], file.Length);
            file.Position = 0;
            var bytes = new byte[checked((int)file.Length)];
            file.ReadExactly(bytes);
            result.Add(map.Name, bytes);
        }
        if (result.Count == 0) throw new IOException("Aucune texture de matériau Rally reconnue dans ce dossier.");
        return result;
    }

    internal static byte[] Prepare(string name, byte[] bytes, bool png)
    {
        var map = name == RallyReceivedLivery.Body ? new Map(name, false, Compression.Bc3)
            : Array.Find(Maps, item => item.Name == name) ?? throw new InvalidDataException("Carte Rally inconnue.");
        if (png) return EncodeImage(map, LiveryTextures.ReadPng(bytes), name);
        if (bytes.Length < 148 || ReadField(bytes, 24) > 1 || ReadField(bytes, 28) < 0
            || (ReadField(bytes, 108) & 0x1000) == 0) throw Invalid(map);
        var size = bytes.AsSpan(84,4).SequenceEqual("DX10"u8) ? 148 : 128;
        // The official step-by-step packages also ship full mip chains for these maps.
        if (ReadField(bytes, 28) == 13 && name is RallyReceivedLivery.Body or "body_livery_roughness.dds")
            map = map with { Mipmaps = true };
        Validate(map, bytes.AsSpan(0, size), bytes.Length);
        return bytes;
    }

    private static byte[] EncodeImage(Map map, string path) => EncodeImage(map, LiveryTextures.ReadPng(path), path);

    private static byte[] EncodeImage(Map map, OpenDarkLivery.Candidate.Core.ImagePixels image, string path)
    {
        if (image.Width != 4096 || image.Height != 4096)
            throw new InvalidDataException($"{Path.GetFileName(path)} doit reprendre le gabarit Rally de 4 096 × 4 096 px.");
        var format = map.Formats[0];
        if (format == Compression.Bc4)
        {
            var rgba = image.Rgba;
            for (var i = 0; i < rgba.Length; i += 4)
                if (rgba[i] != rgba[i + 1] || rgba[i] != rgba[i + 2] || rgba[i + 3] != 255)
                    throw new InvalidDataException($"{Path.GetFileName(path)} doit être opaque et en niveaux de gris.");
        }
        var data = format switch
        {
            Compression.Bc4 => LiveryDds.EncodeBc4(image.Width, image.Height, image.Rgba, map.Mipmaps),
            Compression.Bc3 => LiveryDds.EncodeBc3(image.Width, image.Height, image.Rgba),
            _ => LiveryDds.EncodeBc1(image.Width, image.Height, image.Rgba)
        };
        Validate(map, data.AsSpan(0, 128), data.Length);
        return data;
    }

    private static void Validate(Map map, ReadOnlySpan<byte> header, long length)
    {
        var width = ReadField(header, 16);
        var height = ReadField(header, 12);
        if (!header[..4].SequenceEqual("DDS "u8) || ReadField(header, 4) != 124 || ReadField(header, 76) != 32
            || width != 4096 || height != 4096 || (ReadField(header, 80) & 4) == 0
            || (ReadField(header, 112) & 0x0020FE00) != 0)
            throw Invalid(map);
        Compression? format = null;
        if (header.Length == 148)
        {
            if (ReadField(header, 132) != 3 || (ReadField(header, 136) & 4) != 0 || ReadField(header, 140) != 1)
                throw Invalid(map);
            format = ReadField(header, 128) switch
            {
                71 or 72 => Compression.Bc1,
                77 or 78 => Compression.Bc3,
                80 => Compression.Bc4,
                98 or 99 => Compression.Bc7,
                _ => null
            };
        }
        else if (header[84..88].SequenceEqual("DXT1"u8)) format = Compression.Bc1;
        else if (header[84..88].SequenceEqual("DXT5"u8)) format = Compression.Bc3;
        else if (header[84..88].SequenceEqual("ATI1"u8) || header[84..88].SequenceEqual("BC4U"u8)) format = Compression.Bc4;
        var levels = Math.Max(1, ReadField(header, 28));
        if (format == null || Array.IndexOf(map.Formats, format.Value) < 0 || levels != (map.Mipmaps ? 13 : 1))
            throw Invalid(map);
        var expected = (long)header.Length;
        var block = format is Compression.Bc1 or Compression.Bc4 ? 8 : 16;
        for (var level = 0; level < levels; level++)
        {
            expected += (long)((width + 3) / 4) * ((height + 3) / 4) * block;
            width = Math.Max(1, width / 2);
            height = Math.Max(1, height / 2);
        }
        if (length != expected) throw Invalid(map);
    }

    private static int ReadField(ReadOnlySpan<byte> header, int offset) => BinaryPrimitives.ReadInt32LittleEndian(header[offset..]);
    private static IOException Invalid(Map map) => new($"{map.Name} incompatible. DDS 4096 × 4096, "
        + $"{string.Join(" / ", map.Formats)}, {(map.Mipmaps ? "chaîne de mipmaps complète" : "sans mipmaps")}.");
}
