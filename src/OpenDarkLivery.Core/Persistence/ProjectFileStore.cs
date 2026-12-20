// SPDX-License-Identifier: GPL-3.0-or-later
using System.Security.Cryptography;

namespace OpenDarkLivery.Core.Persistence;

public sealed record ProjectFingerprint(string Sha256, long Length);
public sealed record LoadedProject(ProjectSnapshot Snapshot, ProjectFingerprint Fingerprint);
public sealed record SavedProject(ProjectFingerprint Fingerprint, string? Warning);

// The single filesystem commit boundary also allows meaningful failure-injection tests.
public interface IProjectFileCommitter
{
    void Commit(string temporary, string destination, string? backup);
}
public sealed class LocalProjectFileCommitter : IProjectFileCommitter
{
    public void Commit(string temporary, string destination, string? backup)
    {
        if (backup == null) File.Move(temporary, destination, overwrite: false);
        else File.Replace(temporary, destination, backup, ignoreMetadataErrors: false);
    }
}

public sealed class ProjectFileStore(ProjectArchive archive, IProjectFileCommitter? committer = null)
{
    private readonly IProjectFileCommitter _committer = committer ?? new LocalProjectFileCommitter();

    public Task<LoadedProject> LoadAsync(string path, CancellationToken token = default) => Task.Run(() =>
    {
        var bytes = ReadFile(path, token);
        using var memory = new MemoryStream(bytes, writable: false);
        return new LoadedProject(archive.Read(memory), Fingerprint(bytes));
    }, token);

    public Task<ProjectFingerprint?> GetFingerprintAsync(string path, CancellationToken token = default) => Task.Run(() => GetFingerprint(path, token), token);

    public Task<SavedProject> SaveAsync(string path, ProjectSnapshot snapshot, ProjectFingerprint? expected, CancellationToken token = default) => Task.Run(() =>
    {
        path = Path.GetFullPath(path);
        if (!string.Equals(Path.GetExtension(path), ".odl", StringComparison.OrdinalIgnoreCase))
            throw new IOException("L'extension du projet doit être .odl.");
        if (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("L'enregistrement à travers un lien de fichier n'est pas pris en charge.");
        if (GetFingerprint(path, token) != expected)
            throw new IOException("Le fichier a changé extérieurement ou existe déjà. Ouvrez-le à nouveau ou utilisez Enregistrer sous.");
        var folder = Path.GetDirectoryName(path)!;
        var temporary = Path.Combine(folder, "." + Path.GetFileName(path) + "." + Guid.NewGuid().ToString("N") + ".tmp");
        var backup = expected == null ? null : Path.Combine(folder, "." + Path.GetFileName(path) + "." + Guid.NewGuid().ToString("N") + ".recovery");
        try
        {
            token.ThrowIfCancellationRequested();
            ProjectFingerprint written;
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            {
                archive.Write(stream, snapshot);
                if (stream.Length > ProjectArchive.MaxArchiveBytes) throw new IOException("Archive ODL trop volumineuse.");
                stream.Flush(flushToDisk: true);
                stream.Position = 0; _ = archive.Read(stream);
                stream.Position = 0;
                written = new(Convert.ToHexStringLower(SHA256.HashData(stream)), stream.Length);
            }
            token.ThrowIfCancellationRequested();
            if (GetFingerprint(path, token) != expected)
                throw new IOException("Le fichier a changé pendant l'enregistrement ; remplacement refusé.");
            _committer.Commit(temporary, path, backup);
            // After commit, do not turn a confirmed write into a cancellation result.
            if (backup != null && GetFingerprint(backup, CancellationToken.None) != expected)
                throw new IOException("La version remplacée diffère de celle attendue (écriture concurrente possible) ; sa copie de secours est conservée.");
            if (GetFingerprint(path, CancellationToken.None) != written)
                throw new IOException("Le fichier final ne correspond pas à l'instantané vérifié.");
            string? warning = null;
            if (backup != null && File.Exists(backup))
            {
                try { File.Delete(backup); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                { warning = "Projet enregistré ; copie précédente conservée : " + backup; }
            }
            return new SavedProject(written, warning);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or OperationCanceledException)
        {
            // Never remove or roll back a destination, recovery copy or verified temporary on failure.
            var recovery = new[] { temporary, backup }.Where(p => p != null && File.Exists(p));
            throw new IOException("Enregistrement non confirmé : " + ex.Message +
                " Le document reste en mémoire. Fichiers de travail/secours conservés : " + string.Join(", ", recovery), ex);
        }
    }, token);

    private static ProjectFingerprint? GetFingerprint(string path, CancellationToken token)
    {
        try { return Fingerprint(ReadFile(path, token)); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }
    private static ProjectFingerprint Fingerprint(byte[] bytes) => new(ProjectArchive.Hash(bytes), bytes.LongLength);
    private static byte[] ReadFile(string path, CancellationToken token)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > ProjectArchive.MaxArchiveBytes) throw new ProjectFormatException("Projet trop volumineux (70 Mio maximum).");
        using var result = new MemoryStream(); var buffer = new byte[81920]; int read;
        while ((read = stream.Read(buffer)) > 0)
        {
            token.ThrowIfCancellationRequested();
            if (result.Length + read > ProjectArchive.MaxArchiveBytes) throw new ProjectFormatException("Projet trop volumineux.");
            result.Write(buffer, 0, read);
        }
        return result.ToArray();
    }
}
