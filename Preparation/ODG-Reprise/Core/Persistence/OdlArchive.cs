// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Diagnostics.CodeAnalysis;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Core.Persistence;

internal static class OdlArchive
{
    internal const long LegacyArchiveBytes = 70L * 1024 * 1024;
    internal const long MaxArchiveBytes = 262L * 1024 * 1024;
    internal const int MaxDocumentBytes = 4 * 1024 * 1024, MaxAssetBytes = 16 * 1024 * 1024;
    internal static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, MaxDepth = 128,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };
    private static readonly Regex AssetPath = new(@"\Aassets/[a-f0-9]{64}\.(rgba|rgz|png|jpg)\z", RegexOptions.CultureInvariant);
    internal static string Hash(ReadOnlySpan<byte> data) => Convert.ToHexStringLower(SHA256.HashData(data));
    internal static void Require([DoesNotReturnIf(false)] bool condition, string message) { if (!condition) throw new InvalidDataException(message); }

    internal static void Write(Stream output, OdlSnapshot snapshot)
    {
        // Reconstruction and canonical comparison detect omissions in reused geometry adapters.
        var rebuilt = OdlGraphMapper.Capture(OdlGraphMapper.Restore(snapshot), captureBlobs: false);
        var expected = JsonSerializer.SerializeToElement(snapshot.Scene, Json);
        var actual = JsonSerializer.SerializeToElement(rebuilt.Scene, Json);
        Require(Equivalent(expected, actual), "Propriété graphique non conservée : " + FirstDifference(expected, actual) + ". Sauvegarde refusée.");
        var version = NeedsV4(snapshot.Scene)
            ? 4 : snapshot.Scene.Livery == null ? 2 : 3;
        ValidateBlobs(snapshot.Blobs, version);
        var document = JsonSerializer.SerializeToUtf8Bytes(snapshot.Scene, Json);
        Require(document.Length <= MaxDocumentBytes, "Description graphique supérieure à 4 Mio.");
        var manifest = new OdlManifest("OpenDarkLivery", version, snapshot.Scene.Id, Hash(document));
        using var zip = new ZipArchive(output, ZipArchiveMode.Create, true);
        WriteEntry(zip, "manifest.json", JsonSerializer.SerializeToUtf8Bytes(manifest, Json));
        WriteEntry(zip, "document.json", document);
        foreach (var (path, bytes) in snapshot.Blobs.OrderBy(p => p.Key, StringComparer.Ordinal)) WriteEntry(zip, path, bytes);
    }

    internal static OdlLoaded Read(Stream input)
    {
        try
        {
            Require(input.CanSeek && input.Length <= MaxArchiveBytes, "Archive trop volumineuse ou flux non seekable.");
            input.Position = 0;
            Span<byte> signature = stackalloc byte[4];
            Require(input.Read(signature) == 4 && signature.SequenceEqual(new byte[] { 80, 75, 3, 4 }), "Signature ZIP invalide.");
            input.Position = 0;
            using var zip = new ZipArchive(input, ZipArchiveMode.Read, true);
            Require(zip.Entries.Count is >= 2 and <= 258, "Nombre d'entrées invalide.");
            var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.Ordinal);
            long expanded = 0;
            foreach (var e in zip.Entries)
            {
                Require((e.FullName is "manifest.json" or "document.json" || AssetPath.IsMatch(e.FullName)) && entries.TryAdd(e.FullName, e), "Nom d'entrée inconnu, suspect ou dupliqué.");
                Require(((e.ExternalAttributes >> 16) & 0xf000) != 0xa000 && (e.ExternalAttributes & (int)FileAttributes.ReparsePoint) == 0, "Lien d'archive interdit.");
                var max = e.FullName == "manifest.json" ? 16 * 1024 : e.FullName == "document.json" ? MaxDocumentBytes : MaxAssetBytes;
                Require(e.Length >= 0 && e.Length <= max, "Entrée trop volumineuse.");
                expanded = checked(expanded + e.Length);
            }
            Require(entries.ContainsKey("manifest.json") && entries.ContainsKey("document.json"), "Manifeste/document absent.");
            var manifest = Parse<OdlManifest>(ReadEntry(entries["manifest.json"]));
            Require(manifest.Format == "OpenDarkLivery" && manifest.SchemaVersion is >= 1 and <= 4 && manifest.DocumentId != Guid.Empty, "Format ou version ODL non pris en charge.");
            Require(expanded <= AssetBudget(manifest.SchemaVersion) + MaxDocumentBytes + 16384, "Budget décompressé dépassé.");
            Require(manifest.SchemaVersion >= 3 || input.Length <= LegacyArchiveBytes, "Archive V1/V2 trop volumineuse.");
            if (manifest.SchemaVersion == 4)
                RasterMemoryBudget.Ensure(expanded + entries["document.json"].Length * 8 + RasterMemoryBudget.WorkspaceBytes);
            else if (manifest.SchemaVersion == 3) RasterMemoryBudget.Ensure(expanded * 3);
            var bytes = ReadEntry(entries["document.json"]);
            Require(Hash(bytes) == manifest.DocumentSha256, "Empreinte du document incorrecte.");
            var blobs = entries.Where(p => p.Key.StartsWith("assets/", StringComparison.Ordinal)).ToDictionary(p => p.Key, p => ReadEntry(p.Value), StringComparer.Ordinal);
            ValidateBlobs(blobs, manifest.SchemaVersion);
            if (manifest.SchemaVersion == 1)
            {
                Require(zip.Entries.Count <= 130, "Budget d'entrées V1 dépassé.");
                return new(OdlV1Reader.Read(bytes, manifest.DocumentId, blobs), 1);
            }
            var scene = Parse<OdlScene>(bytes);
            Require(NeedsV4(scene) == (manifest.SchemaVersion == 4)
                && (manifest.SchemaVersion == 4 || (scene.Livery != null) == (manifest.SchemaVersion == 3)), "Schéma des données de projet incohérent.");
            scene.Livery?.Validate();
            Require(scene.Id == manifest.DocumentId, "Identité documentaire incohérente.");
            var doc = OdlGraphMapper.Restore(new(scene, blobs));
            var roundTrip = OdlGraphMapper.Capture(doc, captureBlobs: false);
            var expected = JsonSerializer.SerializeToElement(scene, Json);
            var actual = JsonSerializer.SerializeToElement(roundTrip.Scene, Json);
            Require(Equivalent(expected, actual), "Propriété graphique V2 non conservable : " + FirstDifference(expected, actual));
            return new(doc, manifest.SchemaVersion);
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or OverflowException or KeyNotFoundException or NullReferenceException)
        { throw new InvalidDataException("Projet ODL invalide : " + ex.Message, ex); }
    }

    private static long AssetBudget(int version) => (version >= 3 ? 256L : 64L) * 1024 * 1024;

    private static bool NeedsV4(OdlScene scene) => scene.LayeredSource != null || scene.Livery?.Paint != null
        || scene.Livery?.UvCoverage != null || scene.Livery?.LayerSettings?.Any(entry => entry?.Raster != null) == true;

    private static void ValidateBlobs(Dictionary<string, byte[]> blobs, int version)
    {
        Require(blobs.Count <= 256, "Trop de ressources.");
        long total = 0;
        foreach (var (path, bytes) in blobs)
        {
            Require(AssetPath.IsMatch(path) && bytes.Length is > 0 and <= MaxAssetBytes && Path.GetFileNameWithoutExtension(path) == Hash(bytes), "Ressource/empreinte incorrecte.");
            Require(version == 4 || !path.EndsWith(".rgz", StringComparison.Ordinal), "Bloc compressé réservé au format ODL V4.");
            total = checked(total + bytes.LongLength);
            Require(total <= AssetBudget(version), "Budget des ressources dépassé.");
        }
    }
    internal static T Parse<T>(byte[] bytes)
    {
        using var doc = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 128 });
        Unique(doc.RootElement);
        return doc.RootElement.Deserialize<T>(Json) ?? throw new InvalidDataException("JSON absent.");
    }
    private static void Unique(JsonElement e)
    {
        if (e.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var p in e.EnumerateObject()) { Require(names.Add(p.Name), "Propriété JSON dupliquée."); Unique(p.Value); }
        }
        else if (e.ValueKind == JsonValueKind.Array) foreach (var child in e.EnumerateArray()) Unique(child);
    }
    internal static bool Equivalent(JsonElement a, JsonElement b)
    {
        if (a.ValueKind != b.ValueKind) return false;
        if (a.ValueKind == JsonValueKind.Object)
        {
            var pa = a.EnumerateObject().ToArray(); var pb = b.EnumerateObject().ToArray();
            return pa.Length == pb.Length && pa.All(p => b.TryGetProperty(p.Name, out var v) && Equivalent(p.Value, v));
        }
        if (a.ValueKind == JsonValueKind.Array)
        {
            var aa = a.EnumerateArray().ToArray(); var bb = b.EnumerateArray().ToArray();
            return aa.Length == bb.Length && aa.Zip(bb).All(p => Equivalent(p.First, p.Second));
        }
        if (a.ValueKind == JsonValueKind.Number)
        {
            var x = a.GetDouble(); var y = b.GetDouble();
            return double.IsFinite(x) && double.IsFinite(y) && Math.Abs(x - y) <= 1e-10 * Math.Max(1, Math.Max(Math.Abs(x), Math.Abs(y)));
        }
        return a.GetRawText() == b.GetRawText();
    }
    private static string FirstDifference(JsonElement a, JsonElement b, string path = "document")
    {
        if (a.ValueKind == JsonValueKind.Object && b.ValueKind == JsonValueKind.Object)
            foreach (var p in a.EnumerateObject())
            {
                if (!b.TryGetProperty(p.Name, out var other)) return path + "." + p.Name;
                if (!Equivalent(p.Value, other)) return FirstDifference(p.Value, other, path + "." + p.Name);
            }
        if (a.ValueKind == JsonValueKind.Array && b.ValueKind == JsonValueKind.Array)
            for (var i = 0; i < Math.Min(a.GetArrayLength(), b.GetArrayLength()); i++)
                if (!Equivalent(a[i], b[i])) return FirstDifference(a[i], b[i], path + "[" + i + "]");
        return path;
    }
    private static byte[] ReadEntry(ZipArchiveEntry e)
    {
        using var source = e.Open();
        var bytes = new byte[checked((int)e.Length)];
        Require(source.ReadAtLeast(bytes.AsSpan(), bytes.Length, false) == bytes.Length, "Entrée tronquée.");
        Require(source.ReadByte() == -1, "Entrée décompressée hors limite.");
        return bytes;
    }
    private static void WriteEntry(ZipArchive z, string path, byte[] bytes)
    { using var s = z.CreateEntry(path, CompressionLevel.Optimal).Open(); s.Write(bytes); }

    internal static string ImageExtension(byte[] bytes)
    {
        if (bytes.AsSpan().StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })) return ".png";
        if (bytes.Length > 2 && bytes[0] == 255 && bytes[1] == 216) return ".jpg";
        throw new InvalidDataException("Ressource autre que PNG/JPEG.");
    }
    internal static ImagePixels DecodeImage(byte[] bytes, (int Width, int Height)? templateSize = null)
    {
        _ = ImageExtension(bytes);
        using var data = SKData.CreateCopy(bytes);
        using var codec = SKCodec.Create(data) ?? throw new InvalidDataException("Image indécodable.");
        var width = codec.Info.Width;
        var height = codec.Info.Height;
        var admissibleSize = templateSize is { } size
            ? width == size.Width && height == size.Height && width <= 4096 && height <= 4096
            : (long)width * height <= 16000000;
        Require(width > 0 && height > 0 && admissibleSize && codec.FrameCount <= 1, "Budget image dépassé ou image animée.");
        using var space = SKColorSpace.CreateSrgb();
        var raw = new byte[checked(codec.Info.Width * codec.Info.Height * 4)];
        Require(codec.GetPixels(new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul, space), raw) == SKCodecResult.Success, "Image incomplète.");
        // V1's Avalonia bitmap used the encoded pixel orientation, not EXIF placement.
        return ImagePixels.FromRgba(codec.Info.Width, codec.Info.Height, raw);
    }
}
