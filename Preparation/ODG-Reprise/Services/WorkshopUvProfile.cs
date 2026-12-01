// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal enum UvEntryRole { Selection, Island, Paintable, Protected }
internal enum UvEntryOrigin { UserSelection, WireframeAssisted, ConfirmedMesh, CoverageMask, ProfileSelection }
internal enum UvEntryReview { Draft, LocallyReviewed }

internal sealed record UvProfileKey(string Game, string Vehicle, string Template, string GuideHash, int Width, int Height)
{
    internal static UvProfileKey For(LiveryProject project, (int Width, int Height) size) =>
        new(project.Game, project.Vehicle, project.Template, project.GuideHash, size.Width, size.Height);

    internal bool Matches(UvProfileKey key) => Game == key.Game && Vehicle == key.Vehicle
        && string.Equals(GuideHash, key.GuideHash, StringComparison.OrdinalIgnoreCase)
        && Width == key.Width && Height == key.Height;
}

internal sealed record UvProfileEntry(Guid Id, string Name, UvEntryRole Role, UvEntryOrigin Origin, UvEntryReview Review,
    UvProfileMask Mask, Guid? Counterpart = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] UvIslandBinding? Islands = null);

internal sealed record UvIslandBinding(string Atlas, string[] Ids);

internal sealed record WorkshopUvProfile(int Version, UvProfileKey Key, UvProfileEntry[] Entries)
{
    internal const int MaximumEntries = 96;
    internal const int MaximumFileSize = 12 * 1024 * 1024;
    private const long MaximumDecodedBytes = 120L * 1024 * 1024;

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    internal static WorkshopUvProfile Read(string path, UvProfileKey expected)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Read(stream, expected);
    }

    internal static WorkshopUvProfile Read(Stream stream, UvProfileKey expected, bool decode = true)
    {
        if (stream.Length is < 2 or > MaximumFileSize) throw new InvalidDataException("Profil UV hors du budget de fichier.");
        var profile = JsonSerializer.Deserialize<WorkshopUvProfile>(stream, Json) ?? throw Invalid();
        profile.Validate(expected, decode);
        return profile;
    }

    internal static UvProfileKey? ReadKey(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length is < 2 or > MaximumFileSize) return null;
        using var document = JsonDocument.Parse(stream);
        return document.RootElement.ValueKind == JsonValueKind.Object
            && document.RootElement.TryGetProperty("key", out var key)
            ? key.Deserialize<UvProfileKey>(Json) : null;
    }

    internal byte[] Encode()
    {
        Validate(Key, decode: false);
        var data = JsonSerializer.SerializeToUtf8Bytes(this, Json);
        if (data.Length > MaximumFileSize) throw new InvalidDataException("Profil trop volumineux. Réduisez les sélections enregistrées.");
        return data;
    }

    internal void Write(string path)
    {
        var data = Encode();
        var parent = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(parent);
        var temporary = Path.Combine(parent, $".uv-profile-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(data);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            try { File.Delete(temporary); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    internal static string LibraryPath(string root, UvProfileKey key)
    {
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes($"{key.Game}\n{key.Vehicle}\n{key.GuideHash.ToUpperInvariant()}\n{key.Width}x{key.Height}"));
        return Path.Combine(root, "uv-profiles", Convert.ToHexString(digest) + ".odluv");
    }

    private void Validate(UvProfileKey expected, bool decode)
    {
        if (Version is not (1 or 2) || Key == null || !Label(Key.Game, 32) || !Label(Key.Vehicle, 256)
            || !Label(Key.Template, 256) || Key.GuideHash is not { Length: 64 } || !Key.GuideHash.All(Uri.IsHexDigit)
            || Key.Width < 1 || Key.Height < 1 || (long)Key.Width * Key.Height > Array.MaxLength / 4
            || Entries is not { Length: <= MaximumEntries }) throw Invalid();
        if (!Key.Matches(expected)) throw new InvalidDataException("Le profil UV vise un autre véhicule, une autre grille ou une autre empreinte de guide.");
        long decoded = 0;
        foreach (var entry in Entries)
        {
            if (entry == null || entry.Id == Guid.Empty || !Label(entry.Name, 90)
                || !Enum.IsDefined(entry.Role) || !Enum.IsDefined(entry.Origin) || !Enum.IsDefined(entry.Review)
                || entry.Role != UvEntryRole.Selection && entry.Review != UvEntryReview.LocallyReviewed
                || entry.Counterpart == entry.Id || entry.Role == UvEntryRole.Selection && entry.Counterpart.HasValue
                || entry.Islands is { } islands && (Version != 2 || entry.Role != UvEntryRole.Selection
                    || islands.Atlas is not { Length: 64 } || !islands.Atlas.All(Uri.IsHexDigit)
                    || islands.Ids is not { Length: > 0 and <= 4096 } || islands.Ids.Any(id => !Label(id, 64))
                    || islands.Ids.Distinct(StringComparer.Ordinal).Count() != islands.Ids.Length)
                || entry.Mask == null || !entry.Mask.Fits(Key.Width, Key.Height))
                throw Invalid();
            decoded += (long)entry.Mask.Width * entry.Mask.Height;
            if (decoded > MaximumDecodedBytes) throw new InvalidDataException("Trop de pixels de sélection dans ce profil UV.");
            if (decode) entry.Mask.Decode();
        }
        if (Entries.Select(entry => entry.Id).Distinct().Count() != Entries.Length
            || Entries.Select(entry => entry.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != Entries.Length
            || Entries.Any(entry => entry.Counterpart is { } id && !Entries.Any(other => other.Id == id && other.Counterpart == entry.Id)))
            throw Invalid();
    }

    private static bool Label(string? value, int max) => !string.IsNullOrWhiteSpace(value)
        && value.Length <= max && !value.Any(char.IsControl);

    private static InvalidDataException Invalid() => new("Métadonnées de profil UV invalides.");
}

internal sealed record UvProfileMask(int X, int Y, int Width, int Height, byte[] Data)
{
    internal bool Fits(int width, int height) => X >= 0 && Y >= 0 && Width > 0 && Height > 0
        && (long)X + Width <= width && (long)Y + Height <= height && Data is { Length: > 0 and <= WorkshopUvProfile.MaximumFileSize };

    internal static UvProfileMask From(PixelSelection selection)
    {
        var left = selection.Width;
        var right = -1;
        var top = selection.Height;
        var bottom = -1;
        for (var y = 0; y < selection.Height; y++)
        {
            var row = selection.Coverage.AsSpan(y * selection.Width, selection.Width);
            var first = row.IndexOfAnyExcept((byte)0);
            if (first < 0) continue;
            left = Math.Min(left, first);
            right = Math.Max(right, row.LastIndexOfAnyExcept((byte)0));
            top = Math.Min(top, y);
            bottom = y;
        }
        if (bottom < 0) throw new InvalidDataException("Sélectionnez une zone avant de la mémoriser.");
        var width = right - left + 1;
        using var output = new MemoryStream();
        using (var compressor = new BrotliStream(output, CompressionLevel.Fastest, leaveOpen: true))
            for (var y = top; y <= bottom; y++)
                compressor.Write(selection.Coverage.AsSpan(y * selection.Width + left, width));
        return new(left, top, width, bottom - top + 1, output.ToArray());
    }

    internal byte[] Decode()
    {
        using var input = new MemoryStream(Data, writable: false);
        using var decoder = new BrotliStream(input, CompressionMode.Decompress);
        var pixels = new byte[checked(Width * Height)];
        decoder.ReadExactly(pixels);
        if (decoder.ReadByte() != -1 || pixels.AsSpan().IndexOfAnyExcept((byte)0) < 0)
            throw new InvalidDataException("Données de sélection UV invalides.");
        return pixels;
    }

    internal bool Contains(int x, int y, byte[] pixels) => x >= X && y >= Y && x < X + Width && y < Y + Height
        && pixels[(y - Y) * Width + x - X] != 0;

    internal void Apply(byte[] target, int stride, byte[] pixels, bool subtract = false)
    {
        for (var row = 0; row < Height; row++)
        {
            var offset = (Y + row) * stride + X;
            for (var col = 0; col < Width; col++)
            {
                var value = pixels[row * Width + col];
                var index = offset + col;
                target[index] = subtract ? (byte)(target[index] * (255 - value) / 255) : Math.Max(target[index], value);
            }
        }
    }
}
