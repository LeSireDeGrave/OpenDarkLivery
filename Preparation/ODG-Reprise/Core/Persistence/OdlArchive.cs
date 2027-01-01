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
    internal const int MaxAssetBytes = 16 * 1024 * 1024; // Taille de bloc du format, indépendante de la taille de l'archive.
    internal static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, MaxDepth = 128,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };
    private static readonly Regex AssetPath = new(@"\Aassets/[a-f0-9]{64}\.(rgba|rgz|png|jpg|odx)\z", RegexOptions.CultureInvariant);
    internal static string Hash(ReadOnlySpan<byte> data) => Convert.ToHexStringLower(SHA256.HashData(data));
    internal static void Require([DoesNotReturnIf(false)] bool condition, string message) { if (!condition) throw new InvalidDataException(message); }

    internal static void Write(Stream output, OdlSnapshot snapshot)
    {
        // Reconstruction and canonical comparison detect omissions in reused geometry adapters.
        var rebuilt = OdlGraphMapper.Capture(OdlGraphMapper.Restore(snapshot), captureBlobs: false);
        var expected = JsonSerializer.SerializeToElement(snapshot.Scene, Json);
        var actual = JsonSerializer.SerializeToElement(rebuilt.Scene, Json);
        Require(Equivalent(expected, actual), "Propriété graphique non conservée : " + FirstDifference(expected, actual) + ". Sauvegarde refusée.");
        var version = SceneVersion(snapshot.Scene);
        ValidateBlobs(snapshot.Blobs, version);
        var document = JsonSerializer.SerializeToUtf8Bytes(snapshot.Scene, Json);
        var manifest = new OdlManifest("OpenDarkLivery", version, snapshot.Scene.Id, Hash(document));
#if ODL_INTEGRATION_007B
#if ODL_INTEGRATION_007C
        if(snapshot.Scene.Studio007B != null || snapshot.Scene.Livery?.Game=="studio3d") manifest=manifest with {Format=
#if ODL_STUDIO_PRODUCT
            "OpenDarkLivery.Projections.v1"
#else
            "OpenDarkLivery.007C-preview"
#endif
        };
#else
        if(snapshot.Scene.Studio007B != null) manifest=manifest with {Format="OpenDarkLivery.007B-preview"};
#endif
#endif
        using var zip = new ZipArchive(output, ZipArchiveMode.Create, true);
        WriteEntry(zip, "manifest.json", JsonSerializer.SerializeToUtf8Bytes(manifest, Json));
        WriteEntry(zip, "document.json", document);
        foreach (var (path, bytes) in snapshot.Blobs.OrderBy(p => p.Key, StringComparer.Ordinal)) WriteEntry(zip, path, bytes);
        snapshot.Raw?.Write(zip);
    }

    internal static OdlLoaded Read(Stream input, bool allowAtlases = true, OdlRawBlocks? frozen = null)
    {
        try
        {
            Require(input.CanSeek, "Le flux de l’archive doit permettre l’accès direct.");
            input.Position = 0;
            Span<byte> signature = stackalloc byte[4];
            Require(input.Read(signature) == 4 && signature.SequenceEqual(new byte[] { 80, 75, 3, 4 }), "Signature ZIP invalide.");
            input.Position = 0;
            using var zip = new ZipArchive(input, ZipArchiveMode.Read, true);
            Require(zip.Entries.Count >= 2, "Nombre d'entrées invalide.");
            var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.Ordinal);
            long expanded = 0;
            foreach (var e in zip.Entries)
            {
                Require((e.FullName is "manifest.json" or "document.json" || AssetPath.IsMatch(e.FullName)) && entries.TryAdd(e.FullName, e), "Nom d'entrée inconnu, suspect ou dupliqué.");
                Require(((e.ExternalAttributes >> 16) & 0xf000) != 0xa000 && (e.ExternalAttributes & (int)FileAttributes.ReparsePoint) == 0, "Lien d'archive interdit.");
                var max = e.FullName == "manifest.json" ? 16 * 1024 : e.FullName == "document.json" ? Array.MaxLength : MaxAssetBytes;
                Require(e.Length >= 0 && e.Length <= max, "Entrée incompatible avec le tampon du format ODL.");
                expanded = checked(expanded + e.Length);
            }
            Require(entries.ContainsKey("manifest.json") && entries.ContainsKey("document.json"), "Manifeste/document absent.");
            var manifest = Parse<OdlManifest>(ReadEntry(entries["manifest.json"]));
#if ODL_INTEGRATION_007B
#if ODL_INTEGRATION_007C
            var preview007B = manifest.Format is "OpenDarkLivery.007B-preview" or "OpenDarkLivery.007C-preview" or "OpenDarkLivery.Projections.v1";
#else
            var preview007B = manifest.Format == "OpenDarkLivery.007B-preview";
#endif
            if(preview007B) manifest=manifest with {Format="OpenDarkLivery"};
#endif
            Require(manifest.Format == "OpenDarkLivery" && manifest.SchemaVersion is >= 1 and <= 12 && manifest.DocumentId != Guid.Empty, "Format ou version ODL non pris en charge.");
            Require(manifest.SchemaVersion != 1 || input.Length <= LegacyArchiveBytes, "Archive incompatible avec le lecteur historique V1.");
            bool StreamRaw(ZipArchiveEntry e) => manifest.SchemaVersion > 1 && e.FullName.EndsWith(".rgba", StringComparison.Ordinal);
            var raw = new OdlRawBlocks(zip.Entries.Where(StreamRaw));
            if (frozen != null && frozen.Count == raw.Count)
            {
                frozen.Verify(zip.Entries.Where(StreamRaw));
                raw = frozen;
            }
            expanded -= zip.Entries.Where(StreamRaw).Sum(e => e.Length);
            using var memory = RasterMemoryBudget.Reserve(checked(expanded * 3 + entries["document.json"].Length * 8
                + zip.Entries.Count * 256L + RasterMemoryBudget.WorkspaceBytes));
            var bytes = ReadEntry(entries["document.json"]);
            Require(Hash(bytes) == manifest.DocumentSha256, "Empreinte du document incorrecte.");
            var blobs = entries.Where(p => p.Key.StartsWith("assets/", StringComparison.Ordinal) && !StreamRaw(p.Value)).ToDictionary(p => p.Key, p => ReadEntry(p.Value), StringComparer.Ordinal);
            ValidateBlobs(blobs, manifest.SchemaVersion);
            if (manifest.SchemaVersion == 1)
            {
                Require(zip.Entries.Count <= 130, "Budget d'entrées V1 dépassé.");
                return new(OdlV1Reader.Read(bytes, manifest.DocumentId, blobs), 1);
            }
#if ODL_INTEGRATION_007C
            var scene = Parse<OdlScene>(bytes);
            if(preview007B)scene=StudioArchive.Repair(scene,bytes,entries,blobs);
#else
            var scene = Parse<OdlScene>(bytes);
#endif
            Require(allowAtlases || scene.Atlases == null && scene.PortableModel == null && scene.Presentation == null
                && scene.BlenderLink == null, "Atlas imbriqué ou modèle dupliqué.");
            Require(SceneVersion(scene) == manifest.SchemaVersion, "Schéma des données de projet incohérent.");
            scene.Livery?.Validate();
#if ODL_INTEGRATION_007B
#if ODL_INTEGRATION_007C
            Require(preview007B ? scene.Livery?.Game=="studio3d" : scene.Studio007B==null, "Marqueur de prototype incohérent.");
#else
            Require(preview007B == (scene.Studio007B != null), "Marqueur de prototype incohérent.");
#endif
#endif
            Require(scene.Id == manifest.DocumentId, "Identité documentaire incohérente.");
            var doc = OdlGraphMapper.Restore(new(scene, blobs) { Raw = raw });
            var roundTrip = OdlGraphMapper.Capture(doc, captureBlobs: false);
            var expected = JsonSerializer.SerializeToElement(scene, Json);
            var actual = JsonSerializer.SerializeToElement(roundTrip.Scene, Json);
            Require(Equivalent(expected, actual), "Propriété graphique V2 non conservable : " + FirstDifference(expected, actual));
            return new(doc, manifest.SchemaVersion);
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or OverflowException or KeyNotFoundException or NullReferenceException)
        { throw new InvalidDataException("Projet ODL invalide : " + ex.Message, ex); }
    }

    private static int SceneVersion(OdlScene scene)
    {
        if (scene.Finishes?.Areas is { Length: > 0 }
            || scene.Livery?.ObjectGraphics!=null
            || scene.Livery?.Variants.Any(v=>v.Composition!=null)==true
            || scene.Livery?.LayerSettings?.Any(s=>s.Composition?.Graphics!=null)==true
            || scene.Livery?.FolderCompositions?.Any(f=>f.Effect.Graphics!=null)==true
            || scene.Livery?.LayerSettings?.Any(s=>s.Composition is { ClipLayer: not null } or { MaskDensity: not null })==true
            || scene.Livery?.FolderCompositions?.Any(f=>f.Effect.MaskDensity!=null)==true) return 12;
        if (scene.Layers.Any(layer => layer.Fill != null)) return 11;
        if(scene.Objects.Any(n=>n.Style?.Pattern!=null||n.Kind=="group"&&n.State.TryGetProperty("array",out var a)&&a.ValueKind==JsonValueKind.Object&&a.TryGetProperty("layout",out _)))return 10;
        if(scene.GlobalColors!=null)return 9;
        if (scene.Finishes != null) return 8;
        if (scene.Objects.Any(n => n.DdsSource != null)) return 7;
        if (scene.Livery is { LibreCorsa: not null } or { Ams2ObservedSlot: not null } or { OfficialTemplateHash: not null } or { Identity: not null }
            || scene.BrowserFolders is { Length: > 0 }
            || scene.BrowserFolderSlots is { Count: > 0 }
            || scene.TransformationLinks != null
            || scene.Layers.Any(l => l.ExportVisibility.HasValue || l.BrowserFolder != null))
            return 6;
        if (NeedsV5(scene)) return 5;
        if (NeedsV4(scene)) return 4;
        return scene.Livery == null ? 2 : 3;
    }

    private static bool NeedsV5(OdlScene scene) => scene.PortableModel != null || scene.UvProfile != null
        || scene.Atlases != null || scene.Presentation != null || scene.BlenderLink != null;

    private static bool NeedsV4(OdlScene scene) => scene.LayeredSource != null || scene.Livery?.Paint != null
        || scene.Livery?.UvCoverage != null || scene.Livery?.LayerSettings?.Any(entry => entry?.Raster != null) == true;

    private static void ValidateBlobs(Dictionary<string, byte[]> blobs, int version)
    {
        foreach (var (path, bytes) in blobs)
        {
            Require(AssetPath.IsMatch(path) && bytes.Length is > 0 and <= MaxAssetBytes && Path.GetFileNameWithoutExtension(path) == Hash(bytes), "Ressource/empreinte incorrecte.");
            Require(version >= 4 || !path.EndsWith(".rgz", StringComparison.Ordinal), "Bloc compressé réservé à ODL V4 et ultérieur.");
            Require(version >= 5 || !path.EndsWith(".odx", StringComparison.Ordinal), "Ressource incorporée réservée à ODL V5.");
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
        Require(width > 0 && height > 0 && (long)width * height <= Array.MaxLength / 4
            && (templateSize is not { } size || (width, height) == size) && codec.FrameCount <= 1,
            "Dimensions incompatibles avec le tampon image ou image animée.");
        using var memory = RasterMemoryBudget.Reserve(RasterMemoryBudget.PixelBytes(width, height) * 2 + bytes.LongLength, width, height);
        using var space = SKColorSpace.CreateSrgb();
        var raw = new byte[checked(codec.Info.Width * codec.Info.Height * 4)];
        Require(codec.GetPixels(new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul, space), raw) == SKCodecResult.Success, "Image incomplète.");
        // V1's Avalonia bitmap used the encoded pixel orientation, not EXIF placement.
        return ImagePixels.FromRgba(codec.Info.Width, codec.Info.Height, raw);
    }
}
