// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record PersonalLibraryEntry(int Version, Guid Id, string Name, string Category, string Description,
    DateTimeOffset CreatedUtc, DateTimeOffset ModifiedUtc, string ContentSha256, string ThumbnailSha256,
    int ObjectCount, double WidthMm, double HeightMm, string[] Fonts,
    string Tags = "", bool Favorite = false, string? Fingerprint = null)
{
    internal bool InCategory(string? category) => category == null ||
        Category.Equals(category, StringComparison.OrdinalIgnoreCase) ||
        Category.StartsWith(category + "/", StringComparison.OrdinalIgnoreCase);

    internal bool Matches(string query) => query.Length == 0 ||
        NormalizeApostrophes(Name + " " + Category + " " + Description + " " + Tags)
            .Contains(NormalizeApostrophes(query), StringComparison.CurrentCultureIgnoreCase);

    private static string NormalizeApostrophes(string value) => value.Replace('’', '\'').Replace('‘', '\'');
}
internal sealed record PersonalLibraryListing(PersonalLibraryEntry[] Entries, string[] Categories, string[] Errors);

/// <summary>Independent atomic entries: listing never reads or reconstructs their native geometry.</summary>
internal sealed class PersonalLibraryStore
{
    internal const string Extension = ".odglib";
    private const int MetadataLimit = 32 * 1024, ThumbnailLimit = 256 * 1024;
    private static readonly long EntryLimit = Array.MaxLength;
    private readonly Func<IShape[], CancellationToken, byte[]>? _thumbnailFallback;
    private readonly SemaphoreSlim _operations = new(1);
    private readonly object _cacheGate = new();
    private readonly Dictionary<Guid, (string Hash, byte[] Bytes)> _thumbnails = new();
    internal string Root { get; }
    internal PersonalLibraryStore(string root, Func<IShape[], CancellationToken, byte[]>? thumbnailFallback = null)
    { Root = Path.GetFullPath(root); _thumbnailFallback = thumbnailFallback; }
    private byte[] Thumbnail(IShape[] shapes, CancellationToken token)
    {
        try { return PersonalLibraryContent.Thumbnail(shapes, token); }
        catch (NotSupportedException) when (_thumbnailFallback != null) { return _thumbnailFallback(shapes, token); }
    }
    internal static string DefaultRoot => Path.Combine(CandidatePaths.DataDirectory, "PersonalLibrary", "v1");
    internal static string ResolveRoot(string platform, string home, string local, string? xdg) => Path.Combine(
        UserDataPaths.Resolve(platform, home, local, xdg), "PersonalLibrary", "v1");
    private string FileFor(Guid id) => Path.Combine(Root, id.ToString("N") + Extension);
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    // Capture regenerates IDs and can assign new default object names.
    // Preserve reference structure and compare graphical content independently of labels.
    private static string Fingerprint(byte[] bytes)
    {
        var odl=bytes.AsSpan().StartsWith("PK\x03\x04"u8);
        if(odl)
        {
            using var zip=new ZipArchive(new MemoryStream(bytes,false),ZipArchiveMode.Read);
            bytes=Read(zip,"document.json",ProjectPersistenceLimits.MaxFileSizeBytes);
        }
        var reader = new Utf8JsonReader(bytes, new JsonReaderOptions { MaxDepth = ProjectPersistenceLimits.MaxJsonDepth });
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var ids = new Dictionary<Guid, int>();
        var start = 0;
        var identity = false;
        var label = false;
        Span<byte> ordinal = stackalloc byte[sizeof(int)];
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.String && (label || ((identity || odl) && reader.TryGetGuid(out _))))
            {
                var at = checked((int)reader.TokenStartIndex);
                hash.AppendData(bytes.AsSpan(start, at - start));
                if (!label)
                {
                    var id = reader.GetGuid();
                    if (!ids.TryGetValue(id, out var index)) ids.Add(id, index = ids.Count);
                    System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(ordinal, index);
                    hash.AppendData(ordinal);
                }
                start = checked((int)reader.BytesConsumed);
            }
            label = reader.TokenType == JsonTokenType.PropertyName && (reader.ValueTextEquals("Name"u8) ||
                odl && (reader.ValueTextEquals("name"u8) || reader.ValueTextEquals("created"u8) || reader.ValueTextEquals("modified"u8)));
            identity = reader.TokenType == JsonTokenType.PropertyName &&
                (reader.ValueTextEquals("Id"u8) || reader.ValueTextEquals("ActiveLayerId"u8) ||
                 reader.ValueTextEquals("StartNodeId"u8) || reader.ValueTextEquals("EndNodeId"u8) ||
                 reader.ValueTextEquals("ActiveRegionId"u8));
        }
        hash.AppendData(bytes.AsSpan(start));
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    internal static string NormalizeCategory(string category) =>
        string.Join("/", category.Split('/', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));

    internal static IEnumerable<string> CategoryPaths(string category)
    {
        for (var index = category.IndexOf('/'); index >= 0; index = category.IndexOf('/', index + 1))
            yield return category[..index];
        yield return category;
    }
    private static readonly JsonSerializerOptions Json = new() { MaxDepth = 16 };
    private static void Metadata(PersonalLibraryEntry entry)
    {
        if (entry.Version is not (1 or 2)) throw new InvalidDataException("Version de bibliothèque non prise en charge. Conservez cette entrée et utilisez une version compatible d’ODG.");
        if (entry.Id == Guid.Empty || string.IsNullOrWhiteSpace(entry.Name) || entry.Name.Length > 120 ||
            entry.Category == null || entry.Category.Length > 80 || entry.Description == null || entry.Description.Length > 4096 ||
            entry.Tags == null || entry.Tags.Length > 512 || (entry.Fingerprint != null && !Digest(entry.Fingerprint)) ||
            entry.Fonts == null || entry.Fonts.Length > 1000 || entry.Fonts.Any(f => f == null || f.Length > 512) ||
            entry.ObjectCount < 1 || entry.ObjectCount > ProjectPersistenceLimits.MaxTotalNodes ||
            !double.IsFinite(entry.WidthMm) || !double.IsFinite(entry.HeightMm) || entry.WidthMm < 0 || entry.HeightMm < 0 ||
            entry.WidthMm > 2_000_000 || entry.HeightMm > 2_000_000 || !Digest(entry.ContentSha256) || !Digest(entry.ThumbnailSha256))
            throw new InvalidDataException("Métadonnées de bibliothèque invalides. Restaurez cette entrée depuis une sauvegarde.");
    }
    private static bool Digest(string? value) => value?.Length == 64 && value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
    private static byte[] Read(ZipArchive zip, string name, long limit)
    {
        var entry = zip.GetEntry(name) ?? throw new InvalidDataException("Entrée de bibliothèque incomplète.");
        if (entry.Length < 1 || entry.Length > limit) throw new InvalidDataException("Entrée de bibliothèque trop volumineuse.");
        using var stream = entry.Open(); using var data = new MemoryStream();
        var buffer = new byte[8192]; int count;
        while ((count = stream.Read(buffer)) > 0)
        { if (data.Length + count > limit) throw new InvalidDataException("Limite de lecture de bibliothèque atteinte."); data.Write(buffer, 0, count); }
        if (data.Length != entry.Length) throw new InvalidDataException("Entrée tronquée.");
        return data.ToArray();
    }
    private static PersonalLibraryEntry ReadMetadata(ZipArchive zip)
    {
        if (zip.Entries.Count != 3 || zip.Entries.Select(e => e.FullName).Distinct().Count() != 3 ||
            zip.Entries.Any(e => e.FullName is not ("metadata.json" or "content.odg" or "content.odl" or "thumbnail.png")))
            throw new InvalidDataException("Structure de bibliothèque invalide.");
        var entry = JsonSerializer.Deserialize<PersonalLibraryEntry>(Read(zip, "metadata.json", MetadataLimit), Json)
            ?? throw new InvalidDataException("Métadonnées absentes.");
        Metadata(entry);
        if(zip.GetEntry(entry.Version==2?"content.odl":"content.odg")==null)throw new InvalidDataException("Contenu graphique absent.");
        return entry;
    }
    private static byte[] ReadContent(ZipArchive zip,PersonalLibraryEntry entry)
    {
        if(entry.Version==1)return Read(zip,"content.odg",ProjectPersistenceLimits.MaxFileSizeBytes);
        var item=zip.GetEntry("content.odl")!;
        if(item.Length<=0 || item.Length>Array.MaxLength)throw new InvalidDataException("Taille de la ressource ODL invalide.");
        using var budget=RasterMemoryBudget.Reserve(item.Length);
        using var stream=item.Open();
        var data=GC.AllocateUninitializedArray<byte>((int)item.Length);
        stream.ReadExactly(data);
        if(stream.ReadByte()!=-1 || !data.AsSpan().StartsWith("PK\x03\x04"u8))throw new InvalidDataException("Ressource ODL invalide.");
        return data;
    }
    private static void Regular(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("Les liens de fichiers ne sont pas acceptés dans la bibliothèque.");
        if (new FileInfo(path).Length > EntryLimit) throw new InvalidDataException("Fichier de bibliothèque excessif.");
    }
    private (PersonalLibraryEntry Entry, byte[] Content, byte[] Thumbnail) Load(Guid id)
    {
        var path = FileFor(id); Regular(path);
        using var zip = ZipFile.OpenRead(path); var entry = ReadMetadata(zip);
        if (entry.Id != id) throw new InvalidDataException("Identifiant de bibliothèque incohérent.");
        var content = ReadContent(zip,entry);
        var thumbnail = Read(zip, "thumbnail.png", ThumbnailLimit);
        if (Hash(content) != entry.ContentSha256 || Hash(thumbnail) != entry.ThumbnailSha256)
            throw new InvalidDataException("Cette entrée est corrompue. Restaurez-la depuis une sauvegarde ; les autres entrées restent utilisables.");
        return (entry, content, thumbnail);
    }
    private async Task<T> Work<T>(Func<T> action, CancellationToken token = default)
    {
        await _operations.WaitAsync(token).ConfigureAwait(false);
        try { return await Task.Run(() => { token.ThrowIfCancellationRequested(); return action(); }, token).ConfigureAwait(false); }
        finally { _operations.Release(); }
    }
    private FileStream Lock()
    {
        Directory.CreateDirectory(Root);
        return new FileStream(Path.Combine(Root, ".library.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }
    private static void Atomic(string destination, Action<Stream> write, bool overwrite, CancellationToken token = default, Action<string>? validate = null)
    {
        var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            token.ThrowIfCancellationRequested();
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { write(stream); stream.Flush(true); }
            // Publication is the commit point. Cancellation before it removes
            // only our temporary; after it the complete entry is a success.
            token.ThrowIfCancellationRequested();
            validate?.Invoke(temporary);
            token.ThrowIfCancellationRequested();
            File.Move(temporary, destination, overwrite);
        }
        finally { try { if (File.Exists(temporary)) File.Delete(temporary); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
    }
    private static void ZipWrite(ZipArchive zip, string name, byte[] bytes, CancellationToken token = default)
    {
        using var stream = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
        for (var offset = 0; offset < bytes.Length; offset += 128 * 1024)
        { token.ThrowIfCancellationRequested(); stream.Write(bytes, offset, Math.Min(128 * 1024, bytes.Length - offset)); }
    }
    private void Write(PersonalLibraryEntry entry, byte[] content, byte[] thumbnail, bool overwrite, CancellationToken token = default)
    {
        using var timing = InteractionPerformance.Measure("Library.AtomicWrite");
        Metadata(entry);
        var metadataBytes = JsonSerializer.SerializeToUtf8Bytes(entry, Json);
        if (metadataBytes.Length > MetadataLimit) throw new InvalidDataException("Métadonnées trop volumineuses pour cette entrée.");
        Atomic(FileFor(entry.Id), stream =>
        {
            using var zip = new ZipArchive(stream, ZipArchiveMode.Create, true);
            ZipWrite(zip, "metadata.json", metadataBytes, token);
            ZipWrite(zip, entry.Version==2?"content.odl":"content.odg", content, token); ZipWrite(zip, "thumbnail.png", thumbnail, token);
        }, overwrite, token);
        lock (_cacheGate)
        {
            if (_thumbnails.Count >= 64) _thumbnails.Remove(_thumbnails.Keys.First());
            _thumbnails[entry.Id] = (entry.ThumbnailSha256, thumbnail);
        }
    }
    private string[] Categories()
    {
        var path = Path.Combine(Root, "categories.json");
        if (!File.Exists(path)) return Array.Empty<string>();
        Regular(path);
        if (new FileInfo(path).Length > 64 * 1024) throw new InvalidDataException("Liste de catégories excessive.");
        var values = JsonSerializer.Deserialize<string[]>(File.ReadAllBytes(path), Json) ?? throw new InvalidDataException("Catégories illisibles.");
        if (values.Length > 1000 || values.Any(v => string.IsNullOrWhiteSpace(v) || v.Length > 80)) throw new InvalidDataException("Catégories invalides.");
        return values.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }
    internal Task<PersonalLibraryListing> ListAsync(CancellationToken token = default) => Work(() =>
    {
        using var diagnostics = PersonalLibraryDiagnostics.Begin("index-worker");
        using var timing = InteractionPerformance.Measure("Library.Index");
        lock (_cacheGate) _thumbnails.Clear();
        var entries = new List<PersonalLibraryEntry>(); var errors = new List<string>(); var categories = Array.Empty<string>();
        if (!Directory.Exists(Root)) return new PersonalLibraryListing([], [], []);
        try { categories = Categories(); } catch (Exception e) when (Recoverable(e)) { errors.Add("Catégories : " + e.Message); }
        foreach (var path in Directory.EnumerateFiles(Root, "*" + Extension))
        {
            token.ThrowIfCancellationRequested();
            try
            {
                Regular(path); using var zip = ZipFile.OpenRead(path); var entry = ReadMetadata(zip);
                if (Path.GetFileName(path) != entry.Id.ToString("N") + Extension) throw new InvalidDataException("Identifiant incohérent.");
                entries.Add(entry);
            }
            catch (Exception e) when (Recoverable(e)) { errors.Add(Path.GetFileName(path) + " : " + e.Message); }
        }
        return new PersonalLibraryListing(entries.OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToArray(),
            categories.Concat(entries.Select(e => e.Category)).SelectMany(CategoryPaths).Where(c => c.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase).Order().ToArray(), errors.ToArray());
    }, token);
    internal static bool Recoverable(Exception e) => e is InvalidDataException or IOException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException;
    internal Task<PersonalLibraryEntry> AddAsync(IShape[] shapes, string name, string category, string description, CancellationToken token = default, string tags = "", bool favorite = false) => Work(() =>
    {
        using var diagnostics = PersonalLibraryDiagnostics.Begin("add-worker", shapes.Length);
        using var timing = InteractionPerformance.Measure("Library.Add");
        using (InteractionPerformance.Measure("Library.Validate")) PersonalLibraryContent.Validate(shapes);
        byte[] bytes; ShapeBounds bounds;
        using (InteractionPerformance.Measure("Library.Serialize")) bytes = PersonalLibraryContent.Encode(shapes);
        token.ThrowIfCancellationRequested();
        var fingerprint = Fingerprint(bytes);
        using (Lock()) if (FindDuplicate(fingerprint, token) is { } duplicate) return duplicate;
        using (InteractionPerformance.Measure("Library.Bounds")) bounds = AffineShear.Bounds(shapes);
        var now = DateTimeOffset.UtcNow;
        var thumbnail = Thumbnail(shapes, token);
        PersonalLibraryEntry entry;
        using (InteractionPerformance.Measure("Library.Dependencies")) entry = new PersonalLibraryEntry(bytes.AsSpan().StartsWith("PK\x03\x04"u8)?2:1, Guid.NewGuid(), name.Trim(), NormalizeCategory(category), description.Trim(), now, now, Hash(bytes), Hash(thumbnail),
            shapes.SelectMany(ObjectClipboard.Nodes).Count(), bounds.Width, bounds.Height,
            shapes.SelectMany(ObjectClipboard.Nodes).OfType<ITextShape>().Select(t => t.FontFamilyName).Distinct().ToArray(), tags.Trim(), favorite, fingerprint);
        token.ThrowIfCancellationRequested();
        using var lease = Lock();
        if (FindDuplicate(fingerprint, token) is { } existing) return existing;
        Write(entry, bytes, thumbnail, false, token);
        return entry;
    }, token);
    private IEnumerable<(PersonalLibraryEntry Entry, string Fingerprint)> ExistingFingerprints(CancellationToken token)
    {
        foreach (var path in Directory.EnumerateFiles(Root, "*" + Extension))
        {
            token.ThrowIfCancellationRequested();
            string fingerprint;
            PersonalLibraryEntry entry;
            try
            {
                Regular(path);
                using var zip = ZipFile.OpenRead(path);
                entry = ReadMetadata(zip);
                if (Path.GetFileName(path) != entry.Id.ToString("N") + Extension) continue;
                fingerprint = entry.Fingerprint ?? Fingerprint(ReadContent(zip,entry));
            }
            catch (Exception e) when (Recoverable(e)) { continue; }
            yield return (entry, fingerprint);
        }
    }
    private PersonalLibraryEntry? FindDuplicate(string fingerprint, CancellationToken token) =>
        ExistingFingerprints(token).FirstOrDefault(candidate => candidate.Fingerprint == fingerprint).Entry;
    internal Task<IShape[]> LoadAsync(Guid id, CancellationToken token = default) => Work(() =>
    {
        using var diagnostics = PersonalLibraryDiagnostics.Begin("load-worker");
        InteractionPerformance.Mark("Library.Load.Begin");
        var content = Load(id).Content;
        InteractionPerformance.Mark("Library.Load.End", content.Length);
        var shapes = PersonalLibraryContent.Decode(content);
        InteractionPerformance.Mark("Library.Deserialize.End", shapes.Length);
        return shapes;
    }, token);
    internal async Task<byte[]> ThumbnailAsync(PersonalLibraryEntry entry, CancellationToken token = default)
    {
        lock (_cacheGate) if (_thumbnails.TryGetValue(entry.Id, out var saved) && saved.Hash == entry.ThumbnailSha256) return (byte[])saved.Bytes.Clone();
        return await Work(() =>
        {
            var path = FileFor(entry.Id); Regular(path); using var zip = ZipFile.OpenRead(path); var current = ReadMetadata(zip);
            var bytes = Read(zip, "thumbnail.png", ThumbnailLimit);
            if (current.Id != entry.Id || current.ThumbnailSha256 != entry.ThumbnailSha256 || Hash(bytes) != current.ThumbnailSha256)
                throw new InvalidDataException("Miniature corrompue ou remplacée. Actualisez la bibliothèque.");
            ValidateThumbnail(bytes);
            lock (_cacheGate) { if (_thumbnails.Count >= 64) _thumbnails.Remove(_thumbnails.Keys.First()); _thumbnails[entry.Id] = (current.ThumbnailSha256, bytes); }
            return (byte[])bytes.Clone();
        }, token).ConfigureAwait(false);
    }
    private static void ValidateThumbnail(byte[] bytes)
    {
        using var data = SKData.CreateCopy(bytes); using var codec = SKCodec.Create(data);
        if (codec == null || codec.Info.Width != 192 || codec.Info.Height != 160 || codec.EncodedFormat != SKEncodedImageFormat.Png)
            throw new InvalidDataException("Miniature PNG invalide. Actualisez la miniature depuis les propriétés.");
    }
    internal Task<PersonalLibraryEntry> UpdateAsync(Guid id, string name, string category, string description, bool regenerate = false, CancellationToken token = default, string? tags = null, bool? favorite = null) => Work(() =>
    {
        using var lease = Lock(); var item = Load(id);
        var png = regenerate ? Thumbnail(PersonalLibraryContent.Decode(item.Content), token) : item.Thumbnail;
        var entry = item.Entry with { Name = name.Trim(), Category = NormalizeCategory(category), Description = description.Trim(),
            Tags = tags?.Trim() ?? item.Entry.Tags, Favorite = favorite ?? item.Entry.Favorite,
            ModifiedUtc = DateTimeOffset.UtcNow, ThumbnailSha256 = Hash(png) };
        token.ThrowIfCancellationRequested(); Write(entry, item.Content, png, true, token); return entry;
    }, token);
    internal Task AddCategoryAsync(string name, CancellationToken token = default) => Work(() =>
    {
        name = name.Trim(); if (name.Length is < 1 or > 80) throw new InvalidDataException("Choisissez un nom de catégorie entre 1 et 80 caractères.");
        using var lease = Lock(); var values = Categories().Append(name).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (values.Length > 1000) throw new InvalidDataException("Limite de 1000 catégories atteinte.");
        var bytes = JsonSerializer.SerializeToUtf8Bytes(values, Json);
        if (bytes.Length > 64 * 1024) throw new InvalidDataException("Liste de catégories trop volumineuse.");
        Atomic(Path.Combine(Root, "categories.json"), s => s.Write(bytes), true); return true;
    }, token);
    internal Task DeleteAsync(Guid id, CancellationToken token = default) => Work(() =>
    {
        using var lease = Lock(); var path = FileFor(id); if (File.Exists(path)) { Regular(path); File.Delete(path); }
        lock (_cacheGate) _thumbnails.Remove(id); return true;
    }, token);
    private const long ArchiveBytes = 512L * 1024 * 1024;
    private const int ArchiveEntries = 5001;
    internal Task BackupAsync(string path, CancellationToken token = default, string? category = null) => Work(() =>
    {
        using var lease = Lock();
        if (Path.GetFullPath(path).StartsWith(Root + Path.DirectorySeparatorChar, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)) throw new IOException("Enregistrez la sauvegarde hors du dossier de bibliothèque.");
        Atomic(path, stream =>
        {
            using var zip = new ZipArchive(stream, ZipArchiveMode.Create, true);
            int count=1; // categories.json
            foreach (var file in Directory.EnumerateFiles(Root, "*" + Extension))
            {
                token.ThrowIfCancellationRequested();
                Regular(file);
                if (category != null)
                {
                    using var entry = ZipFile.OpenRead(file);
                    if (!ReadMetadata(entry).InCategory(category)) continue;
                }
                using var input = File.OpenRead(file);
                if(++count>ArchiveEntries || input.Length>ArchiveBytes-stream.Position)
                    throw new InvalidDataException("Sauvegarde excessive (512 Mio ou 5 001 entrées).");
                using var output = zip.CreateEntry(Path.GetFileName(file), CompressionLevel.NoCompression).Open();
                input.CopyTo(output);
            }
            var categories = Categories().Where(value => category == null ||
                value.Equals(category, StringComparison.OrdinalIgnoreCase) ||
                value.StartsWith(category + "/", StringComparison.OrdinalIgnoreCase)).ToArray();
            ZipWrite(zip, "categories.json", JsonSerializer.SerializeToUtf8Bytes(categories, Json), token);
        }, true, token, temporary=>ReadArchive(temporary,token,false)); return true;
    }, token);
    internal Task<int> RestoreAsync(string path, CancellationToken token = default) => Work(() =>
    {
        using var lease=Lock();
        return ReadArchive(path,token,true);
    },token);
    private int ReadArchive(string path,CancellationToken token,bool restore)
    {
        if (new FileInfo(path).Length > ArchiveBytes) throw new InvalidDataException("Sauvegarde trop volumineuse pour cette restauration (512Mio).");
        using var zip = ZipFile.OpenRead(path);
        if (zip.Entries.Count > ArchiveEntries || zip.Entries.Any(e => e.Length < 0 || e.Length > EntryLimit) || zip.Entries.Sum(e => e.Length) > ArchiveBytes || zip.Entries.Select(e => e.FullName).Distinct().Count() != zip.Entries.Count)
            throw new InvalidDataException("Sauvegarde invalide ou excessive.");
        using var reservation = RasterMemoryBudget.Reserve(checked(zip.Entries.Sum(e => e.Length) * 2 + RasterMemoryBudget.WorkspaceBytes));
        var pending = new List<(Guid Id, byte[] Bytes)>(); var categories = restore?Categories():Array.Empty<string>();
        var fingerprints = restore?ExistingFingerprints(token).Select(item => item.Fingerprint).ToHashSet(StringComparer.Ordinal):new HashSet<string>(StringComparer.Ordinal);
        foreach (var archived in zip.Entries)
        {
            token.ThrowIfCancellationRequested();
            if (archived.FullName == "categories.json")
            {
                var names = JsonSerializer.Deserialize<string[]>(Read(zip, archived.FullName, 64 * 1024), Json) ?? throw new InvalidDataException("Catégories invalides.");
                if (names.Length > 1000 || names.Any(n => string.IsNullOrWhiteSpace(n) || n.Length > 80)) throw new InvalidDataException("Catégories invalides.");
                categories = categories.Concat(names).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(); continue;
            }
            if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(archived.FullName), "N", out var id) || archived.FullName != id.ToString("N") + Extension)
                throw new InvalidDataException("Chemin inattendu dans la sauvegarde. Aucun fichier restauré.");
            var bytes = Read(zip, archived.FullName, EntryLimit);
            using var nested = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read); var metadata = ReadMetadata(nested);
            var content = ReadContent(nested,metadata);
            var thumbnail = Read(nested, "thumbnail.png", ThumbnailLimit);
            var fingerprint = Fingerprint(content);
            if (metadata.Id != id || Hash(content) != metadata.ContentSha256 || Hash(thumbnail) != metadata.ThumbnailSha256 ||
                (metadata.Fingerprint != null && metadata.Fingerprint != fingerprint))
                throw new InvalidDataException("Entrée corrompue dans la sauvegarde.");
            ValidateThumbnail(thumbnail);
            _ = PersonalLibraryContent.Decode(content);
            if(!restore)continue;
            if (File.Exists(FileFor(id)))
            {
                Regular(FileFor(id)); if (Hash(File.ReadAllBytes(FileFor(id))) != Hash(bytes)) throw new IOException("Une entrée existante diffère de la sauvegarde. Rien n’a été remplacé ; conservez une sauvegarde des deux versions.");
            }
            else if (fingerprints.Add(fingerprint)) pending.Add((id, bytes));
        }
        if (categories.Length > 1000) throw new InvalidDataException("Limite de catégories atteinte.");
        var categoryBytes = JsonSerializer.SerializeToUtf8Bytes(categories, Json);
        if (categoryBytes.Length > 64 * 1024) throw new InvalidDataException("Liste de catégories trop volumineuse.");
        if(!restore)return 0;
        var created = new List<string>();
        try
        {
            foreach (var item in pending) { Atomic(FileFor(item.Id), s => s.Write(item.Bytes), false); created.Add(FileFor(item.Id)); }
            Atomic(Path.Combine(Root, "categories.json"), s => s.Write(categoryBytes), true);
        }
        catch { foreach (var file in created) File.Delete(file); throw; }
        return pending.Count;
    }
}
