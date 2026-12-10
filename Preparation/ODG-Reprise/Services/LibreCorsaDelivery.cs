// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace OpenDarkLivery.Candidate.Services;

internal static class LibreCorsaDelivery
{
    private static readonly string[] PackageFiles = ["mod.json", "ATTRIBUTION.txt", "skins/livree/atlas.png"];
    private static readonly string[] PackageEntries = [.. PackageFiles, "skins", "skins/livree"];
    internal sealed record Snapshot(string Path, Dictionary<string, string?>? Files);

    internal static string PackageId(Guid project)
    {
        var id = project.ToString("N");
        return $"odl-{id[..12]}.{id[12..]}";
    }

    internal static Snapshot Inspect(string root, Guid project)
    {
        var mods = Path.Combine(Path.GetFullPath(root), "mods");
        LiveryDelivery.CheckDirectory(mods);
        var path = Path.Combine(mods, PackageId(project));
        return new(path, Path.Exists(path) ? InspectPackage(path, PackageId(project)) : null);
    }

    internal static string BackupDirectory(string root) => Path.Combine(root, "ODL-LiveryBackups");

    internal static Snapshot InspectBackup(string root, Guid project, string path)
    {
        var backup = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var storage = Path.GetFullPath(BackupDirectory(root));
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!string.Equals(Path.GetDirectoryName(backup), storage, comparison)
            || !Path.GetFileName(backup).StartsWith(PackageId(project) + "-", StringComparison.Ordinal))
            throw new IOException("Sélectionnez une sauvegarde LibreCorsa de ce projet.");
        return new(backup, InspectPackage(backup, PackageId(project)));
    }

    internal static string? Install(string root, Guid project, Snapshot expected,
        IReadOnlyDictionary<string, byte[]> files)
    {
        if (!PackageFiles.ToHashSet(StringComparer.Ordinal).SetEquals(files.Keys))
            throw new IOException("Contenu du paquet LibreCorsa inattendu.");
        using (var manifest = JsonDocument.Parse(files["mod.json"])) ValidateId(manifest, PackageId(project));
        using var lease = Lock(root);
        Verify(expected, Inspect(root, project));
        var stage = Path.Combine(BackupDirectory(root), ".stage-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(stage, "skins", "livree"));
            foreach (var (name, bytes) in files) LiveryDelivery.Write(Path.Combine(stage, name), bytes);
            LiveryDelivery.VerifyExport(stage, files);
            Verify(expected, Inspect(root, project));
            return Swap(root, expected, stage);
        }
        finally
        {
            if (Directory.Exists(stage))
            {
                foreach (var name in PackageFiles) File.Delete(Path.Combine(stage, name));
                foreach (var name in new[] { "skins/livree", "skins", "" })
                {
                    var directory = Path.Combine(stage, name);
                    if (Directory.Exists(directory)) Directory.Delete(directory);
                }
            }
        }
    }

    internal static string Restore(string root, Guid project, Snapshot expected, Snapshot backup)
    {
        using var lease = Lock(root);
        Verify(expected, Inspect(root, project));
        Verify(backup, InspectBackup(root, project, backup.Path));
        if (expected.Files == null) throw new IOException("Aucune version LibreCorsa de ce projet n'est installée.");
        return Swap(root, expected, backup.Path)!;
    }

    private static FileStream Lock(string root)
    {
        LiveryDelivery.CheckDirectory(Path.Combine(root, "mods"));
        var storage = BackupDirectory(root);
        if (!Path.Exists(storage)) Directory.CreateDirectory(storage);
        LiveryDelivery.CheckDirectory(storage);
        return new(Path.Combine(storage, ".odl-install.lock"),
            FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
    }

    private static Dictionary<string, string?> InspectPackage(string path, string id)
    {
        foreach (var folder in new[] { path, Path.Combine(path, "skins"), Path.Combine(path, "skins", "livree") })
            LiveryDelivery.CheckDirectory(folder);
        var entries = Directory.EnumerateFileSystemEntries(path)
            .Concat(Directory.EnumerateFileSystemEntries(Path.Combine(path, "skins")))
            .Concat(Directory.EnumerateFileSystemEntries(Path.Combine(path, "skins", "livree")))
            .Select(entry => Path.GetRelativePath(path, entry).Replace('\\', '/'));
        if (!PackageEntries.ToHashSet(StringComparer.Ordinal).SetEquals(entries))
            throw new IOException("Contenu inattendu dans le paquet. Les fichiers existants ont été conservés.");
        var files = LiveryDelivery.Inspect(path, PackageFiles);
        using var input = File.OpenRead(Path.Combine(path, "mod.json"));
        if (input.Length > 128 * 1024) throw new IOException("Manifeste LibreCorsa trop volumineux.");
        using var manifest = JsonDocument.Parse(input);
        ValidateId(manifest, id);
        return files;
    }

    private static void ValidateId(JsonDocument manifest, string id)
    {
        var root = manifest.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("id", out var value)
            || value.ValueKind != JsonValueKind.String || value.GetString() != id)
            throw new IOException("Le paquet LibreCorsa ne correspond pas à ce projet ODL.");
    }

    private static void Verify(Snapshot expected, Snapshot current)
    {
        if (expected.Path != current.Path || (expected.Files == null) != (current.Files == null)
            || expected.Files != null && expected.Files.Any(pair => current.Files![pair.Key] != pair.Value))
            throw new IOException("Le paquet a changé depuis la confirmation. Relancez le transfert.");
    }

    private static string? Swap(string root, Snapshot expected, string source)
    {
        string? backup = null;
        if (expected.Files != null)
        {
            backup = Path.Combine(BackupDirectory(root), Path.GetFileName(expected.Path) + "-" + Guid.NewGuid().ToString("N"));
            Directory.Move(expected.Path, backup);
        }
        try { Directory.Move(source, expected.Path); }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            if (backup != null)
            {
                try { Directory.Move(backup, expected.Path); }
                catch (Exception recovery) when (recovery is IOException or UnauthorizedAccessException)
                { throw new IOException("Transfert interrompu. Version précédente conservée dans " + backup, recovery); }
            }
            throw;
        }
        return backup;
    }
}
