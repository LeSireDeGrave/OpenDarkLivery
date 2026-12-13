// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace OpenDarkLivery.Candidate.Services;

internal sealed class ReceivedLiveryFiles
{
    internal const int FileLimit = 64 * 1024 * 1024;
    internal const int TotalLimit = 192 * 1024 * 1024;
    internal const int XmlLimit = 512 * 1024;
    internal const int MaxEntries = 128;
    internal static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
    private static InvalidDataException Invalid(string message) => new(message);

    internal readonly Dictionary<string, string> sources = new(Names);
    internal readonly Dictionary<string, byte[]> files = new(Names);
    private int total;

    private static bool Allowed(string name) => Path.GetExtension(name).ToLowerInvariant() is ".xml" or ".dds"
        || RallyReceivedLivery.IsResource(Path.GetFileName(name)) || AceEvoReceivedLivery.Supports(name)
        || LmuReceivedLivery.Supports(name) || AcReceivedLivery.Extra(name);

    private static int Limit(string name) => Path.GetExtension(name).ToLowerInvariant() switch
    {
        ".xml" or ".json" => XmlLimit,
        // A 4096² BGRA image alone fills 64 MiB, before its TGA header.
        ".tga" when LmuReceivedLivery.Supports(name) => 80 * 1024 * 1024,
        _ when Names.Equals(Path.GetFileName(name), AceEvoDelivery.OwnerFile) => 4096,
        AceEvoGarage.SaveExtension => 128 * 1024,
        ".png" when Names.Equals(Path.GetFileName(name), "icon.png") => 1024 * 1024,
        _ => FileLimit
    };

    internal static ReceivedLiveryFiles Read(string path)
    {
        var result = new ReceivedLiveryFiles();
        var name = SafeName(Path.GetFileName(path));
        if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            result.ReadArchive(result.ReadSource(path, TotalLimit));
        else if (Allowed(name)) result.Include(path, name);
        else throw Invalid("Choisissez une livrée LMU, AMS2, Rally, AC EVO ou Assetto Corsa 2014.");
        return result;
    }

    internal void Include(string path, string name) =>
        Add(name, ReadSource(path, Math.Min(Limit(name), TotalLimit - total)));

    internal static string SafeName(string raw)
    {
        var name = raw.Replace('\\','/').Normalize(NormalizationForm.FormC);
        if (name.Length is 0 or > 240) throw Invalid("Chemin de livrée invalide.");
        foreach (var part in name.Split('/'))
        {
            var stem = part.Split('.')[0].TrimEnd().ToUpperInvariant();
            if (part.Length == 0 || part is "." or ".." || part.EndsWith('.') || part.EndsWith(' ')
                || part.IndexOfAny("<>:\"|?*".ToCharArray()) >= 0 || part.Any(char.IsControl)
                || stem is "CON" or "AUX" or "NUL" or "PRN" or "CONIN$" or "CONOUT$"
                || stem.Length == 4 && (stem.StartsWith("LPT") || stem.StartsWith("COM")) && "0123456789¹²³".Contains(stem[3]))
                throw Invalid("Chemin interdit dans la livrée.");
        }
        return name;
    }

    internal static FileStream OpenLocal(string path)
    {
        if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\") || path.StartsWith("//")
            || path.Length < 4 || path[1] != ':' || !char.IsAsciiLetter(path[0]))
            throw Invalid("Choisissez un fichier local.");
        if (new DriveInfo(path[..3]).DriveType == DriveType.Network) throw Invalid("Choisissez une copie locale.");
        SafeName(path[3..]);
        var file = new FileInfo(path);
        for (var dir = file.Directory; dir != null; dir = dir.Parent)
            if ((dir.Attributes & FileAttributes.ReparsePoint) != 0) throw Invalid("Dossier redirigé refusé.");
        if ((file.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Device)) != 0)
            throw Invalid("Choisissez un fichier ordinaire.");
        var input = file.Open(FileMode.Open, FileAccess.Read, FileShare.Read);
        if (input.Length is > 0 and <= TotalLimit) return input;
        input.Dispose();
        throw Invalid("Fichier vide ou trop volumineux.");
    }

    private byte[] ReadSource(string path, int limit)
    {
        using var input = OpenLocal(path);
        if (input.Length > limit) throw Invalid("Ressource trop volumineuse.");
        var data = new byte[(int)input.Length];
        input.ReadExactly(data);
        sources.Add(Path.GetFullPath(path), Convert.ToHexString(SHA256.HashData(data)));
        return data;
    }

    private void Add(string name, byte[] data)
    {
        if (files.Count >= MaxEntries || data.Length > (Limit(name))
            || (total += data.Length) > TotalLimit || !files.TryAdd(name, data))
            throw Invalid("Ressource en double ou trop volumineuse.");

    }

    private void ReadArchive(byte[] bytes)
    {
        if (!bytes.AsSpan().StartsWith("PK\x03\x04"u8)) throw Invalid("Archive ZIP invalide.");
        // Bound central directory allocation before ZipArchive materializes its entry list.
        int end = bytes.Length - 22;
        while (end >= Math.Max(0, bytes.Length - 65557) && (Field(bytes, end) != 0x06054B50
            || end + 22 + BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(end + 20)) != bytes.Length)) end--;
        if (end < Math.Max(0, bytes.Length - 65557) || Field(bytes, end + 4) != 0
            || BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(end + 10)) > MaxEntries
            || Field(bytes,end + 12) is < 0 or > 1048576 || Field(bytes,end + 16) < 0
            || (long)Field(bytes,end + 12) + Field(bytes,end + 16) != end)
            throw Invalid("Inventaire ZIP invalide ou trop volumineux.");
        var cursor = Field(bytes, end + 16);
        int count = 0;
        while (cursor < end)
        {
            if (++count > MaxEntries || end - cursor < 46 || Field(bytes, cursor) != 0x02014B50)
                throw Invalid("Inventaire ZIP incohérent.");
            int Word(int offset) => BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(cursor + offset));
            if (Word(10) is not (0 or 8) || (Word(8) & 0x41) != 0 || Word(34) != 0)
                throw Invalid("Archive chiffrée, fractionnée ou compression non prise en charge.");
            cursor += 46 + Word(28) + Word(30) + Word(32);
        }
        if (cursor != end || count != BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(end + 10)))
            throw Invalid("Inventaire ZIP incohérent.");
        using var archive = new ZipArchive(new MemoryStream(bytes, false), ZipArchiveMode.Read);
        if (archive.Entries.Count is 0 or > MaxEntries) throw Invalid("Le ZIP doit contenir entre 1 et 128 entrées.");
        var inventory = new Dictionary<string,ZipArchiveEntry>(Names);
        long size = 0;
        foreach (var entry in archive.Entries)
        {
            var folder = entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\');
            var name = SafeName(folder ? entry.FullName[..^1] : entry.FullName);
            var kind = (entry.ExternalAttributes >> 16) & 0xF000;
            if (entry.IsEncrypted || (entry.ExternalAttributes & 0x440) != 0
                || kind != 0 && kind != (folder ? 0x4000 : 0x8000)
                || !inventory.TryAdd(name, entry)
                || folder && entry.Length != 0
                || !folder && ((entry.ExternalAttributes & 0x10) != 0 || !Allowed(name)
                    && !name.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                    && !name.EndsWith(AceEvoGarage.SaveExtension, StringComparison.OrdinalIgnoreCase)
                    && !Names.Equals(Path.GetFileName(name), AceEvoDelivery.OwnerFile)
                    && !Names.Equals(Path.GetFileName(name), AceEvoDelivery.LegacyOwnerFile)
                    || entry.Length <= 0 || entry.Length > (Limit(name))
                    || (size += entry.Length) > TotalLimit))
                throw Invalid("ZIP refusé. Gardez uniquement les fichiers de livrée pris en charge, sans lien, doublon ni chiffrement.");
        }
        foreach (var (name, entry) in inventory)
        {
            if (entry.Length == 0) continue;
            if (inventory.Any(p => p.Value.Length > 0 && name.StartsWith(p.Key + "/", StringComparison.OrdinalIgnoreCase)))
                throw Invalid("Collision de chemins dans le ZIP.");
            using var input = entry.Open();
            var data = new byte[(int)entry.Length];
            input.ReadExactly(data);
            if (input.ReadByte() != -1 || Crc(data) != entry.Crc32)
                throw Invalid("Archive endommagée ou taille incorrecte.");
            Add(name, data);
        }
    }

    private static readonly uint[] Table = Enumerable.Range(0, 256).Select(i =>
    {
        uint value = (uint)i;
        for (int bit = 0; bit < 8; bit++) value = (value >> 1) ^ ((value & 1) == 0 ? 0u : 0xEDB88320u);
        return value;
    }).ToArray();

    private static uint Crc(byte[] bytes)
    {
        var crc = uint.MaxValue;
        foreach (byte value in bytes) crc = Table[(byte)(crc ^ value)] ^ (crc >> 8);
        return ~crc;
    }

    private static int Field(byte[] data, int offset) => BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(offset));
}
