// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal static class AceEvoDelivery
{
    internal const string OwnerFile = ".odl-installation.json";
    private const string BackupDirectory = "ODL-LiveryBackups";
    internal sealed record Owner(Guid Project, Guid Car);
    internal sealed record Snapshot(string Destination, Owner Owner, Dictionary<string, string?>? Files);

    internal static string Name(Guid project, string title)
    {
        var slug = new string(title.Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : '-')
            .Take(31).ToArray()).Trim('-', '_');
        return "ODL-" + (slug.Length == 0 ? "Livree" : slug) + "-" + project.ToString("N")[..12];
    }

    internal static string Destination(string root, Guid project, string title) =>
        Path.Combine(root, "ExternalLiveries", Name(project, title));

    internal static Snapshot Inspect(string root, Guid project, string title, Guid car)
    {
        root = Normalize(root);
        LiveryDelivery.CheckDirectory(root);
        var target = Destination(root, project, title);
        var parent = Path.GetDirectoryName(target)!;
        if (Path.Exists(parent)) LiveryDelivery.CheckDirectory(parent);
        var owner = new Owner(project, car);
        if (Directory.Exists(parent))
        {
            var folders = Directory.EnumerateDirectories(parent, "*",
                new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint });
            string? owned = null;
            foreach (var folder in folders)
            {
                if (ReadManifestCar(folder) != car) continue;
                if (ReadOwner(folder) != owner)
                    throw new IOException("Une autre livrée externe est déjà liée à cette voiture. Sélectionnez une autre sauvegarde du même modèle.");
                if (owned != null)
                    throw new IOException("Plusieurs installations ODL correspondent à cette même voiture. Aucune n’a été remplacée.");
                owned = Normalize(folder);
            }
            target = owned ?? target;
        }
        return new(target, owner, Path.Exists(target) ? InspectOwned(target, owner) : null);
    }

    internal static string? Install(string root, string title, Snapshot expected, AceEvoTarget target,
        IReadOnlyDictionary<string, byte[]> files)
    {
        EnsureGameClosed();
        var storage = Storage(root);
        using var lease = Lock(storage);
        EnsureGameClosed();
        if (AceEvoGarage.Find(root, target)?.Id != expected.Owner.Car)
            throw new IOException("La voiture associée n’est plus présente dans le profil AC EVO.");
        using var manifest = JsonDocument.Parse(files[AceEvoTextures.Manifest]);
        if (manifest.RootElement.GetProperty("car_guid").GetGuid() != expected.Owner.Car)
            throw new IOException("Le manifeste ne correspond pas à la voiture sélectionnée.");
        VerifyExpected(root, title, expected);
        var stage = Path.Combine(storage, ".stage-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        try
        {
            foreach (var (name, bytes) in files)
            {
                if (name != Path.GetFileName(name) || string.IsNullOrWhiteSpace(name))
                    throw new IOException("Nom de fichier AC EVO invalide.");
                var payload = name == AceEvoTextures.Manifest && expected.Files != null
                    ? PreserveLinker(expected.Destination, bytes) : bytes;
                LiveryDelivery.Write(Path.Combine(stage, name), payload);
            }
            LiveryDelivery.Write(Path.Combine(stage, OwnerFile), JsonSerializer.SerializeToUtf8Bytes(expected.Owner));
            var parent = Path.GetDirectoryName(expected.Destination)!;
            Directory.CreateDirectory(parent);
            LiveryDelivery.CheckDirectory(parent);
            VerifyExpected(root, title, expected);
            EnsureGameClosed();
            return Swap(storage, stage, expected);
        }
        finally
        {
            if (Directory.Exists(stage))
            {
                foreach (var name in files.Keys.Append(OwnerFile).Where(name => name == Path.GetFileName(name)))
                    File.Delete(Path.Combine(stage, name));
                Directory.Delete(stage);
            }
        }
    }

    internal static string Restore(string root, string title, Snapshot expected, string backup,
        Dictionary<string, string?> expectedBackup)
    {
        EnsureGameClosed();
        var storage = Storage(root);
        using var lease = Lock(storage);
        EnsureGameClosed();
        VerifyExpected(root, title, expected);
        if (expected.Files == null || !Same(InspectBackup(root, expected, backup), expectedBackup))
            throw new IOException("L’installation ou la sauvegarde a changé. Sélectionnez de nouveau la version à restaurer.");
        EnsureGameClosed();
        return Swap(storage, backup, expected)!;
    }

    internal static string[] BackupPaths(string root, Snapshot expected)
    {
        var storage = Path.Combine(Normalize(root), BackupDirectory);
        if (!Directory.Exists(storage)) return [];
        LiveryDelivery.CheckDirectory(storage);
        var prefix = Path.GetFileName(expected.Destination) + "-";
        return Directory.EnumerateDirectories(storage, "*", new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint })
            .Where(path => Path.GetFileName(path).StartsWith(prefix, StringComparison.Ordinal) && ReadOwner(path) == expected.Owner)
            .OrderByDescending(Directory.GetCreationTimeUtc).ToArray();
    }

    internal static Dictionary<string, string?> InspectBackup(string root, Snapshot expected, string backup)
    {
        var path = Normalize(backup);
        if (!string.Equals(Path.GetDirectoryName(path), Path.Combine(Normalize(root), BackupDirectory), StringComparison.OrdinalIgnoreCase)
            || !Path.GetFileName(path).StartsWith(Path.GetFileName(expected.Destination) + "-", StringComparison.Ordinal))
            throw new IOException("Choisissez une sauvegarde ODL de cette livrée dans " + Path.Combine(root, BackupDirectory));
        return InspectOwned(path, expected.Owner);
    }

    private static void VerifyExpected(string root, string title, Snapshot expected)
    {
        var current = Inspect(root, expected.Owner.Project, title, expected.Owner.Car);
        if (current.Destination != expected.Destination || !Same(current.Files, expected.Files))
            throw new IOException("Le dossier de la livrée a changé depuis la confirmation.");
    }

    private static bool Same(Dictionary<string, string?>? first, Dictionary<string, string?>? second) =>
        first == null ? second == null : second != null && first.Count == second.Count
            && first.All(pair => second.TryGetValue(pair.Key, out var hash) && hash == pair.Value);

    private static Dictionary<string, string?> InspectOwned(string path, Owner owner)
    {
        LiveryDelivery.CheckDirectory(path);
        if (ReadOwner(path) != owner || ReadManifestCar(path) != owner.Car)
            throw new IOException("Ce dossier n’appartient pas à ce projet ODL et à cette voiture.");
        return LiveryDelivery.Inspect(path, Directory.EnumerateFileSystemEntries(path).Select(file => Path.GetFileName(file)));
    }

    private static Owner? ReadOwner(string path)
    {
        var marker = Path.Combine(path, OwnerFile);
        if (!File.Exists(marker) || new FileInfo(marker).Length > 4096 || LiveryDelivery.Fingerprint(marker) == null) return null;
        try { return JsonSerializer.Deserialize<Owner>(File.ReadAllBytes(marker)); }
        catch (JsonException) { return null; }
    }

    private static Guid? ReadManifestCar(string directory)
    {
        var file = new FileInfo(Path.Combine(directory, AceEvoTextures.Manifest));
        if (!file.Exists || file.Length > 128 * 1024 || (file.Attributes & FileAttributes.ReparsePoint) != 0) return null;
        try
        {
            using var json = JsonDocument.Parse(File.ReadAllBytes(file.FullName));
            return json.RootElement.ValueKind == JsonValueKind.Object
                && json.RootElement.TryGetProperty("car_guid", out var id) && id.ValueKind == JsonValueKind.String
                && id.TryGetGuid(out var car) ? car : null;
        }
        catch (JsonException) { return null; }
    }

    private static byte[] PreserveLinker(string directory, byte[] bytes)
    {
        using var previous = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(directory, AceEvoTextures.Manifest)));
        if (!previous.RootElement.TryGetProperty("livery_linker", out var linker) || linker.ValueKind != JsonValueKind.Object
            || !ValidLink("a") || !ValidLink("b")) return bytes;
        var manifest = JsonNode.Parse(bytes)!.AsObject();
        manifest["livery_linker"] = JsonNode.Parse(linker.GetRawText());
        return JsonSerializer.SerializeToUtf8Bytes(manifest, new JsonSerializerOptions { WriteIndented = true });

        bool ValidLink(string key) => linker.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String
            && ulong.TryParse(value.GetString(), System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out _);
    }

    private static string Storage(string root)
    {
        root = Normalize(root);
        LiveryDelivery.CheckDirectory(root);
        var path = Path.Combine(root, BackupDirectory);
        Directory.CreateDirectory(path);
        LiveryDelivery.CheckDirectory(path);
        return path;
    }

    private static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    private static FileStream Lock(string storage) => new(Path.Combine(storage, ".odl-install.lock"),
        FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);

    private static string? Swap(string storage, string source, Snapshot expected)
    {
        string? backup = null;
        if (expected.Files != null)
        {
            backup = Path.Combine(storage, Path.GetFileName(expected.Destination) + "-" + Guid.NewGuid().ToString("N"));
            Directory.Move(expected.Destination, backup);
        }
        try { Directory.Move(source, expected.Destination); }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            if (backup != null)
            {
                try { Directory.Move(backup, expected.Destination); }
                catch (Exception recovery) when (recovery is IOException or UnauthorizedAccessException)
                { throw new IOException("Transfert interrompu. La version précédente est conservée dans " + backup, recovery); }
            }
            throw;
        }
        return backup;
    }

    private static void EnsureGameClosed()
    {
        var games = Process.GetProcessesByName("AssettoCorsaEVO");
        foreach (var game in games) game.Dispose();
        if (games.Length != 0) throw new IOException("Fermez Assetto Corsa EVO avant le transfert.");
    }
}
