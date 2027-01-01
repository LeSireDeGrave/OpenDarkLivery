// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Immutable;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Diagnostics.CodeAnalysis;

namespace OpenDarkLivery.Core.Persistence;

public sealed class ProjectFormatException(string message, Exception? inner = null) : IOException(message, inner);

public sealed class ProjectArchive(Func<byte[], ImageAsset> decodeImage)
{
    public const long MaxArchiveBytes = 70L * 1024 * 1024;
    public const int MaxDocumentBytes = 4 * 1024 * 1024;
    public const int MaxAssetBytes = 16 * 1024 * 1024;
    public const long MaxAssetTotalBytes = 64L * 1024 * 1024;
    private const int MaxEntries = 130;
    private static readonly Regex AssetName = new(@"\Aassets/[a-f0-9]{64}\.(png|jpg)\z", RegexOptions.CultureInvariant);
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true, MaxDepth = 16,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public void Write(Stream output, ProjectSnapshot snapshot)
    {
        snapshot.Validate();
        var resources = new Dictionary<string, (ImageAsset Image, string Path)>();
        var objects = new List<ObjectData>();
        foreach (var item in snapshot.Items)
        {
            string? assetPath = null;
            if (item.Image is { } image)
            {
                var hash = Hash(image.Bytes.AsSpan());
                if (!resources.TryGetValue(hash, out var entry))
                {
                    var bytes = image.Bytes.ToArray();
                    var decoded = Decode(bytes);
                    Require(decoded.PixelWidth == image.PixelWidth && decoded.PixelHeight == image.PixelHeight, "Dimensions image incohérentes.");
                    entry = (image, "assets/" + hash + Extension(bytes));
                    resources.Add(hash, entry);
                }
                Require(entry.Image.Bytes.AsSpan().SequenceEqual(image.Bytes.AsSpan()) &&
                    entry.Image.PixelWidth == image.PixelWidth && entry.Image.PixelHeight == image.PixelHeight, "Ressources image incohérentes.");
                assetPath = entry.Path;
            }
            var m = item.Transform; var s = item.VisualStyle;
            objects.Add(new ObjectData
            {
                Id = item.Id, Type = TypeName(item.Kind), Width = item.Width, Height = item.Height, Text = item.Text, Asset = assetPath,
                Matrix = new MatrixData { A = m.A, B = m.B, C = m.C, D = m.D, E = m.E, F = m.F },
                Appearance = new AppearanceData { FillArgb = s.FillArgb, StrokeArgb = s.StrokeArgb, StrokeWidth = s.StrokeWidth, Opacity = s.Opacity }
            });
        }
        var document = new DocumentData
        {
            Id = snapshot.Id, PageWidth = snapshot.PageWidth, PageHeight = snapshot.PageHeight, Objects = objects,
            Assets = resources.Select(pair => new AssetData
            {
                Path = pair.Value.Path, Sha256 = pair.Key, PixelWidth = pair.Value.Image.PixelWidth, PixelHeight = pair.Value.Image.PixelHeight
            }).ToList()
        };
        var documentBytes = JsonSerializer.SerializeToUtf8Bytes(document, Json);
        Require(documentBytes.Length <= MaxDocumentBytes, "Description du projet trop volumineuse (4 Mio maximum).");
        var manifest = new ManifestData { Format = "OpenDarkLivery", SchemaVersion = 1, DocumentId = snapshot.Id, DocumentSha256 = Hash(documentBytes) };
        using var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);
        WriteEntry(archive, "manifest.json", JsonSerializer.SerializeToUtf8Bytes(manifest, Json));
        WriteEntry(archive, "document.json", documentBytes);
        foreach (var entry in resources.Values) WriteEntry(archive, entry.Path, entry.Image.Bytes.AsSpan());
    }

    public ProjectSnapshot Read(Stream input)
    {
        try { return ReadValidated(input); }
        catch (ProjectFormatException) { throw; }
        catch (Exception ex) when (ex is InvalidDataException or JsonException or ArgumentException or OverflowException or DecoderFallbackException)
        { throw new ProjectFormatException("Projet ODL invalide : " + ex.Message, ex); }
    }

    private ProjectSnapshot ReadValidated(Stream input)
    {
        Require(input.CanSeek && input.Length >= 4 && input.Length <= MaxArchiveBytes, "Taille ou flux du projet invalide (70 Mio maximum).");
        input.Position = 0;
        Span<byte> signature = stackalloc byte[4]; input.ReadExactly(signature);
        Require(signature.SequenceEqual(new byte[] { 0x50, 0x4b, 0x03, 0x04 }), "Signature ZIP du projet ODL absente.");
        input.Position = 0;
        using var archive = new ZipArchive(input, ZipArchiveMode.Read, leaveOpen: true);
        Require(archive.Entries.Count is >= 2 and <= MaxEntries, "Nombre d'entrées ZIP invalide.");
        var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        long expanded = 0, compressed = 0;
        foreach (var entry in archive.Entries)
        {
            var name = entry.FullName;
            Require(name is "manifest.json" or "document.json" || AssetName.IsMatch(name), "Chemin ZIP non autorisé.");
            Require(((entry.ExternalAttributes >> 16) & 0xF000) != 0xA000, "Lien symbolique ZIP interdit.");
            Require(entries.TryAdd(name, entry), "Entrée ZIP dupliquée.");
            var limit = name == "manifest.json" ? 16 * 1024 : name == "document.json" ? MaxDocumentBytes : MaxAssetBytes;
            Require(entry.Length >= 0 && entry.Length <= limit && entry.CompressedLength >= 0, "Entrée ZIP trop volumineuse.");
            expanded = checked(expanded + entry.Length); compressed = checked(compressed + entry.CompressedLength);
            Require(expanded <= MaxAssetTotalBytes + MaxDocumentBytes + 16 * 1024 && compressed <= MaxArchiveBytes, "Budget ZIP dépassé.");
        }
        Require(entries.ContainsKey("manifest.json") && entries.ContainsKey("document.json"), "Manifeste ou document manquant.");
        var manifest = Parse<ManifestData>(ReadEntry(entries["manifest.json"], 16 * 1024));
        Require(manifest.Format == "OpenDarkLivery", "Ce fichier n'est pas un projet OpenDarkLivery.");
        Require(manifest.SchemaVersion == 1, "Version du format ODL non prise en charge : " + manifest.SchemaVersion);
        var documentBytes = ReadEntry(entries["document.json"], MaxDocumentBytes);
        Require(Hash(documentBytes) == manifest.DocumentSha256, "Empreinte du document incorrecte.");
        var document = Parse<DocumentData>(documentBytes);
        Require(document.Id == manifest.DocumentId && document.Id != Guid.Empty, "Identité documentaire incohérente.");
        Require(document.Objects != null && document.Assets != null && document.Objects.Count <= 10000 && document.Assets.Count <= 128, "Liste d'objets ou de ressources invalide.");
        var assets = new Dictionary<string, ImageAsset>(StringComparer.Ordinal);
        long encodedTotal = 0, pixelsTotal = 0;
        foreach (var asset in document.Assets!)
        {
            Require(asset != null && asset.Path != null && AssetName.IsMatch(asset.Path), "Référence de ressource invalide.");
            Require(asset!.Sha256 != null && asset.Path == "assets/" + asset.Sha256 + System.IO.Path.GetExtension(asset.Path), "Identité de ressource incohérente.");
            Require(entries.TryGetValue(asset.Path, out var entry), "Ressource image manquante.");
            Require(asset.PixelWidth > 0 && asset.PixelHeight > 0 && (long)asset.PixelWidth * asset.PixelHeight <= 16_000_000, "Dimensions image hors budget.");
            pixelsTotal = checked(pixelsTotal + (long)asset.PixelWidth * asset.PixelHeight);
            encodedTotal = checked(encodedTotal + entry!.Length);
            Require(pixelsTotal <= 16_000_000 && encodedTotal <= MaxAssetTotalBytes, "Budget images du projet dépassé.");
            var bytes = ReadEntry(entry, MaxAssetBytes);
            Require(Hash(bytes) == asset.Sha256 && Extension(bytes) == System.IO.Path.GetExtension(asset.Path), "Empreinte ou format image incorrect.");
            var image = Decode(bytes);
            Require(image.PixelWidth == asset.PixelWidth && image.PixelHeight == asset.PixelHeight, "Dimensions réelles de l'image incohérentes.");
            Require(assets.TryAdd(asset.Path, image), "Référence image dupliquée.");
        }
        Require(entries.Count == assets.Count + 2, "Entrées ZIP inutilisées ou ressources non déclarées.");
        var items = ImmutableArray.CreateBuilder<LiveryItem>();
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var obj in document.Objects!)
        {
            Require(obj != null && obj.Matrix != null && obj.Appearance != null && obj.Text != null, "Propriétés d'objet absentes.");
            var kind = ParseType(obj!.Type);
            ImageAsset? image = null;
            if (kind == ItemKind.Image)
            {
                Require(obj.Asset != null && assets.TryGetValue(obj.Asset, out image), "Référence image d'objet incohérente.");
                used.Add(obj.Asset!);
            }
            else Require(obj.Asset == null, "Image inattendue sur un objet vectoriel.");
            var m = obj.Matrix!; var s = obj.Appearance!;
            items.Add(new LiveryItem(obj.Id, kind, obj.Width, obj.Height, new(m.A, m.B, m.C, m.D, m.E, m.F), obj.Text!, image,
                new(s.FillArgb, s.StrokeArgb, s.StrokeWidth, s.Opacity)));
        }
        Require(used.Count == assets.Count, "Ressource image déclarée mais inutilisée.");
        var result = new ProjectSnapshot(document.Id, document.PageWidth, document.PageHeight, items.ToImmutable());
        result.Validate();
        return result;
    }

    private ImageAsset Decode(byte[] bytes)
    {
        try { return decodeImage(bytes); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or InvalidDataException)
        { throw new ProjectFormatException("Ressource image illisible : " + ex.Message, ex); }
    }
    private static string Extension(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })) return ".png";
        if (bytes.Length >= 3 && bytes[0] == 255 && bytes[1] == 216 && bytes[2] == 255) return ".jpg";
        throw new ProjectFormatException("Seules les ressources PNG/JPEG sont prises en charge.");
    }
    public static string Hash(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static string TypeName(ItemKind kind) => kind switch
    { ItemKind.Rectangle => "rectangle", ItemKind.Ellipse => "ellipse", ItemKind.Text => "text", ItemKind.Image => "image", _ => throw new ProjectFormatException("Type d'objet non pris en charge.") };
    private static ItemKind ParseType(string type) => type switch
    { "rectangle" => ItemKind.Rectangle, "ellipse" => ItemKind.Ellipse, "text" => ItemKind.Text, "image" => ItemKind.Image, _ => throw new ProjectFormatException("Type d'objet non pris en charge.") };
    private static void Require([DoesNotReturnIf(false)] bool valid, string message) { if (!valid) throw new ProjectFormatException(message); }
    private static byte[] ReadEntry(ZipArchiveEntry entry, int maximum)
    {
        Require(entry.Length <= maximum, "Entrée trop volumineuse.");
        using var source = entry.Open(); using var memory = new MemoryStream();
        var buffer = new byte[81920]; int read;
        while ((read = source.Read(buffer)) > 0)
        {
            Require(memory.Length + read <= maximum && memory.Length + read <= entry.Length, "Taille décompressée incohérente.");
            memory.Write(buffer, 0, read);
        }
        Require(memory.Length == entry.Length, "Entrée ZIP tronquée.");
        return memory.ToArray();
    }
    private static void WriteEntry(ZipArchive archive, string path, ReadOnlySpan<byte> bytes)
    { using var stream = archive.CreateEntry(path, CompressionLevel.Fastest).Open(); stream.Write(bytes); }
    private static T Parse<T>(byte[] bytes)
    {
        var text = new UTF8Encoding(false, true).GetString(bytes);
        using var parsed = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = 16 });
        CheckUniqueProperties(parsed.RootElement);
        return JsonSerializer.Deserialize<T>(text, Json) ?? throw new ProjectFormatException("JSON vide.");
    }
    private static void CheckUniqueProperties(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
            { Require(names.Add(property.Name), "Propriété JSON dupliquée."); CheckUniqueProperties(property.Value); }
        }
        else if (element.ValueKind == JsonValueKind.Array) foreach (var value in element.EnumerateArray()) CheckUniqueProperties(value);
    }
    private sealed class ManifestData
    {
        public required string Format { get; init; }
        public required int SchemaVersion { get; init; }
        public required Guid DocumentId { get; init; }
        public required string DocumentSha256 { get; init; }
    }
    private sealed class DocumentData
    {
        public required Guid Id { get; init; }
        public required double PageWidth { get; init; }
        public required double PageHeight { get; init; }
        public required List<ObjectData> Objects { get; init; }
        public required List<AssetData> Assets { get; init; }
    }
    private sealed class ObjectData
    {
        public required Guid Id { get; init; }
        public required string Type { get; init; }
        public required double Width { get; init; }
        public required double Height { get; init; }
        public required MatrixData Matrix { get; init; }
        public required AppearanceData Appearance { get; init; }
        public required string Text { get; init; }
        public required string? Asset { get; init; }
    }
    private sealed class AssetData
    {
        public required string Path { get; init; }
        public required string Sha256 { get; init; }
        public required int PixelWidth { get; init; }
        public required int PixelHeight { get; init; }
    }
    private sealed class MatrixData
    {
        public required double A { get; init; } public required double B { get; init; }
        public required double C { get; init; } public required double D { get; init; }
        public required double E { get; init; } public required double F { get; init; }
    }
    private sealed class AppearanceData
    {
        public required uint FillArgb { get; init; } public required uint StrokeArgb { get; init; }
        public required double StrokeWidth { get; init; } public required double Opacity { get; init; }
    }
}
