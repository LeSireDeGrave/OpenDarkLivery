// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;

namespace OpenDarkLivery.Candidate.Services;

internal static class LiveryDelivery
{
    private const string ReceiptFile = "installation.json";
    private const string BackupPrefix = "ODL-Sauvegarde-";
    private sealed record Receipt(Dictionary<string, string?> Before, Dictionary<string, string?> After);
    internal sealed record Backup(string Path, DateTime Date)
    {
        public override string ToString() => Date.ToString("G");
    }

    internal static string Export(string parent, IReadOnlyDictionary<string, byte[]> textures, string label = "Livree")
        => Publish(parent, textures, NewLiveryName(label));

    internal static string NewLiveryName(string label = "Livree") => label + "-" + Guid.NewGuid().ToString("N")[..12];

    private static string Publish(string parent, IReadOnlyDictionary<string, byte[]> textures, string name)
    {
        CheckDirectory(parent);
        if (string.IsNullOrWhiteSpace(name) || Path.GetFileName(name) != name || name is "." or "..")
            throw new IOException("Nom de dossier de livrée invalide.");
        var stage = NewDirectory(parent, "_odl-export-");
        var result = Path.Combine(parent, name);
        try
        {
            foreach (var (file, bytes) in textures) Write(Path.Combine(stage, file), bytes);
            Directory.Move(stage, result);
            return result;
        }
        finally { CleanStage(stage, textures.Keys); }
    }

    internal static void ExportZip(string path, string folder, IReadOnlyDictionary<string, byte[]> files)
    {
        var parent = Path.GetDirectoryName(Path.GetFullPath(path))!;
        CheckDirectory(parent);
        var stage = Path.Combine(parent, ".odl-zip-" + Guid.NewGuid().ToString("N"));
        try
        {
            using (var stream = new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
                    foreach (var (name, bytes) in files)
                    {
                        using var output = zip.CreateEntry(folder + "/" + name, CompressionLevel.NoCompression).Open();
                        output.Write(bytes);
                    }
                stream.Flush(flushToDisk: true);
            }
            File.Move(stage, path, overwrite: false);
        }
        finally { TryDelete(stage); }
    }

    internal static string InstallNewLivery(string destination, IReadOnlyDictionary<string, byte[]> textures, int limit, string? name = null)
    {
        CheckDirectory(destination);
        using var lease = new FileStream(Path.Combine(destination, ".odl-install.lock"), FileMode.CreateNew,
            FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
        if (Directory.EnumerateDirectories(destination).Count(path => !Path.GetFileName(path).StartsWith('_')) >= limit)
            throw new IOException($"Ce dossier contient déjà {limit} livrées. Choisissez un emplacement d’export.");
        return Publish(destination, textures, name ?? NewLiveryName());
    }

    internal static void VerifyExport(string path, IReadOnlyDictionary<string, byte[]> files, string? zipFolder = null)
    {
        if (zipFolder == null)
        {
            foreach (var (name, bytes) in files)
                if (Fingerprint(Path.Combine(path, name)) != Hash(bytes))
                    throw new IOException($"Vérification impossible pour {name}.");
            return;
        }
        using var zip = ZipFile.OpenRead(path);
        if (zip.Entries.Count != files.Count) throw new IOException("Nombre de fichiers inattendu dans le ZIP.");
        foreach (var (name, bytes) in files)
        {
            using var input = (zip.GetEntry(zipFolder + "/" + name) ?? throw new IOException($"Fichier absent du ZIP : {name}")).Open();
            if (!SHA256.HashData(input).AsSpan().SequenceEqual(SHA256.HashData(bytes)))
                throw new IOException($"Le fichier {name} du ZIP diffère de la sortie attendue.");
        }
    }

    internal static Dictionary<string, string?> Inspect(string destination, IEnumerable<string> names)
    {
        CheckDirectory(destination);
        return names.ToDictionary(name => name, name => Fingerprint(Path.Combine(destination, name)), StringComparer.Ordinal);
    }

    internal static string Install(string destination, IReadOnlyDictionary<string, byte[]> textures,
        IReadOnlyDictionary<string, string?> expected) =>
        Apply(destination, textures.ToDictionary(p => p.Key, p => (byte[]?)p.Value, StringComparer.Ordinal), expected);

    internal static string ReplaceLiveryFiles(string destination, IReadOnlyDictionary<string, byte[]> textures,
        IReadOnlyDictionary<string, string?> expected) =>
        Apply(destination, expected.Keys.ToDictionary(name => name, name => textures.GetValueOrDefault(name),
            StringComparer.Ordinal), expected);

    internal static string Restore(string destination, string backup, string[] names) =>
        RestoreAny(destination, backup, [names]);

    internal static Backup[] CompatibleBackups(string destination, string[][] allowedSets)
    {
        var current = Inspect(destination, allowedSets.SelectMany(set => set).Distinct(StringComparer.Ordinal));
        var matches = new List<Backup>();
        foreach (var backup in Directory.EnumerateDirectories(destination, BackupPrefix + "*"))
        {
            try
            {
                var receipt = ReadReceipt(destination, backup);
                var names = ReceiptNames(receipt, allowedSets);
                if (names != null && names.All(name => receipt.After[name] == current[name]))
                    matches.Add(new(backup, File.GetLastWriteTime(Path.Combine(backup, ReceiptFile))));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { }
        }
        return matches.OrderByDescending(backup => backup.Date).ThenBy(backup => backup.Path, StringComparer.Ordinal).ToArray();
    }

    internal sealed record Ams2Revision(string Path, IReadOnlyDictionary<string, string?> Before,
        IReadOnlyDictionary<string, string?> After);

    internal static List<Ams2Revision> ReadAms2History(string destination, string[][] allowed)
    {
        var revisions = new List<Ams2Revision>();
        foreach (var backup in Directory.EnumerateDirectories(destination, BackupPrefix + "*"))
        {
            try
            {
                var receipt = ReadReceipt(destination, backup);
                if (ReceiptNames(receipt, allowed) != null)
                    revisions.Add(new(backup, receipt.Before, receipt.After));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { }
        }
        return revisions;
    }

    internal static bool MatchesInstalledReceipt(string destination, string backup, string[][] allowed, string[]? superseded = null)
    {
        var receipt = ReadReceipt(destination, backup);
        var names = ReceiptNames(receipt, allowed);
        return names != null && names.Where(name => superseded?.Contains(name, StringComparer.Ordinal) != true)
            .All(name => Fingerprint(Path.Combine(destination, name)) == receipt.After[name]);
    }

    internal static string RestoreAny(string destination, string backup, string[][] allowedSets)
    {
        destination = Path.GetFullPath(destination);
        backup = Path.TrimEndingDirectorySeparator(Path.GetFullPath(backup));
        var receipt = ReadReceipt(destination, backup);
        var names = ReceiptNames(receipt, allowedSets);
        if (names == null)
            throw new IOException("La sauvegarde ne correspond pas aux fichiers de ce profil.");
        var textures = new Dictionary<string, byte[]?>(StringComparer.Ordinal);
        foreach (var name in names)
        {
            var hash = receipt.Before![name];
            if (hash == null) { textures.Add(name, null); continue; }
            using var file = OpenBackupFile(Path.Combine(backup, name), 80L * 1024 * 1024);
            var bytes = new byte[checked((int)file.Length)];
            file.ReadExactly(bytes);
            if (Hash(bytes) != hash) throw new IOException($"Sauvegarde altérée : {name}");
            textures.Add(name, bytes);
        }
        return Apply(destination, textures, receipt.After!);
    }

    private static Receipt ReadReceipt(string destination, string backup)
    {
        destination = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination));
        backup = Path.TrimEndingDirectorySeparator(Path.GetFullPath(backup));
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!string.Equals(Path.GetDirectoryName(backup), destination, comparison)
            || !Path.GetFileName(backup).StartsWith(BackupPrefix, StringComparison.Ordinal))
            throw new IOException("Choisissez un dossier ODL-Sauvegarde dans la destination du jeu.");
        CheckDirectory(backup);
        using var input = OpenBackupFile(Path.Combine(backup, ReceiptFile), 16_384);
        return JsonSerializer.Deserialize<Receipt>(input) ?? throw new IOException("Reçu d’installation absent.");
    }

    private static string[]? ReceiptNames(Receipt receipt, string[][] allowedSets) =>
        receipt.Before == null || receipt.After == null ? null : allowedSets.FirstOrDefault(set =>
            receipt.Before.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(set)
            && receipt.After.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(set));

    private static FileStream OpenBackupFile(string path, long limit)
    {
        if ((File.GetAttributes(path) & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
            throw new IOException($"Fichier de sauvegarde invalide : {path}");
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length <= limit) return stream;
        stream.Dispose();
        throw new IOException($"Fichier de sauvegarde trop volumineux : {path}");
    }

    private static string Apply(string destination, IReadOnlyDictionary<string, byte[]?> textures,
        IReadOnlyDictionary<string, string?> expected)
    {
        CheckDirectory(destination);
        using var lease = new FileStream(Path.Combine(destination, ".odl-install.lock"), FileMode.CreateNew,
            FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
        var current = Inspect(destination, textures.Keys);
        if (current.Any(pair => !expected.TryGetValue(pair.Key, out var hash) || hash != pair.Value))
            throw new IOException("La destination a changé depuis la confirmation. Relancez l’installation.");

        var stage = NewDirectory(destination, ".odl-install-");
        var after = textures.ToDictionary(p => p.Key, p => p.Value == null ? null : Hash(p.Value), StringComparer.Ordinal);
        string? backup = null;
        string? receiptPath = null;
        var replaced = new List<string>();
        var origMoved = new List<string>();
        try
        {
            foreach (var (name, bytes) in textures)
                if (bytes != null) Write(Path.Combine(stage, name), bytes);
            backup = NewDirectory(destination, BackupPrefix);
            foreach (var (name, hash) in current)
            {
                var target = Path.Combine(destination, name);
                if (Fingerprint(target) != hash)
                    throw new IOException($"Le fichier {name} a changé depuis la confirmation.");
                if (hash != null)
                {
                    var saved = Path.Combine(backup, name);
                    File.Move(target, saved, overwrite: false);
                    origMoved.Add(name);
                    if (Fingerprint(saved) != hash)
                        throw new IOException($"Le fichier {name} a changé pendant le remplacement.");
                }
                if (textures[name] != null)
                {
                    File.Move(Path.Combine(stage, name), target, overwrite: false);
                    replaced.Add(name);
                }
            }
            if (Inspect(destination, textures.Keys).Any(pair => pair.Value != after[pair.Key]))
                throw new IOException("Les fichiers cibles ont changé pendant le transfert.");
            receiptPath = Path.Combine(backup, ReceiptFile);
            Write(receiptPath, JsonSerializer.SerializeToUtf8Bytes(new Receipt(current, after)));
            return backup;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            var errors = new List<string>();
            foreach (var name in replaced.Concat(origMoved).Distinct().Reverse())
            {
                var target = Path.Combine(destination, name);
                try
                {
                    if (replaced.Contains(name))
                    {
                        if (Fingerprint(target) != after[name])
                            throw new IOException("Le fichier cible a changé depuis le transfert.");
                        File.Move(target, Path.Combine(stage, name), overwrite: false);
                    }
                    if (origMoved.Contains(name))
                        File.Move(Path.Combine(backup!, name), target, overwrite: false);
                }
                catch (Exception repair) when (repair is IOException or UnauthorizedAccessException)
                { errors.Add(name + " — " + repair.Message); }
            }
            if (errors.Count != 0)
                throw new IOException(ex.Message + "\nRestauration partielle. Sauvegarde : " + (backup ?? "aucune")
                    + "\n" + string.Join("\n", errors), ex);
            if (receiptPath != null) TryDelete(receiptPath);
            if (backup != null) TryRemoveEmpty(backup);
            throw;
        }
        finally { CleanStage(stage, textures.Keys); }
    }

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    internal static string? Fingerprint(string path)
    {
        try
        {
            if ((File.GetAttributes(path) & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
                throw new IOException($"Point de jonction, lien ou dossier interdit : {path}");
            using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (input.Length > 80L * 1024 * 1024) throw new IOException($"Fichier cible trop volumineux : {path}");
            return Convert.ToHexString(SHA256.HashData(input));
        }
        catch (FileNotFoundException) { return null; }
    }

    internal static void CheckDirectory(string path)
    {
        for (DirectoryInfo? folder = new(Path.GetFullPath(path)); folder != null; folder = folder.Parent)
            if ((File.GetAttributes(folder.FullName) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != FileAttributes.Directory)
                throw new IOException($"Dossier ordinaire requis : {folder.FullName}");
    }

    private static string NewDirectory(string parent, string prefix)
    {
        var path = Path.Combine(parent, prefix + Guid.NewGuid().ToString("N"));
        if (Path.Exists(path)) throw new IOException("Le dossier temporaire existe déjà.");
        Directory.CreateDirectory(path);
        return path;
    }

    internal static void Write(string path, byte[] bytes)
    {
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        stream.Write(bytes);
        stream.Flush(flushToDisk: true);
    }

    private static void CleanStage(string path, IEnumerable<string> names)
    {
        if (!Directory.Exists(path)) return;
        foreach (var name in names)
        {
            TryDelete(Path.Combine(path, name));
        }
        TryRemoveEmpty(path);
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static void TryRemoveEmpty(string path)
    {
        try { Directory.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
