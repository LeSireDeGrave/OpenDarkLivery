// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Security.Cryptography;

namespace OpenDarkLivery.Candidate.Core.Persistence;

internal sealed record OdlFingerprint(string Sha256, long Length);
internal sealed record OdlLoadedFile(OdlLoaded Project, OdlFingerprint Fingerprint);
internal sealed record OdlSavedFile(OdlFingerprint Fingerprint, string? Warning);

// The single filesystem commit boundary also allows meaningful failure-injection tests.
public interface IOdlFileCommitter
{
    void Commit(string temporary, string destination, string? backup);
}
public sealed class LocalOdlFileCommitter : IOdlFileCommitter
{
    public void Commit(string temporary, string destination, string? backup)
    {
        if (backup == null) File.Move(temporary, destination, overwrite: false);
        else File.Replace(temporary, destination, backup, ignoreMetadataErrors: false);
    }
}

internal sealed class OdlFileStore(IOdlFileCommitter? committer = null)
{
    private readonly IOdlFileCommitter _committer = committer ?? new LocalOdlFileCommitter();

    public Task<OdlLoadedFile> LoadAsync(string path, CancellationToken token = default) => Task.Run(() =>
    {
        using var stream = OpenRead(path);
        var fingerprint = Fingerprint(stream, token);
        stream.Position = 0;
        var project = OdlArchive.Read(stream);
        stream.Position = 0;
        if (Fingerprint(stream, token) != fingerprint) throw new IOException("Le projet a changé pendant la lecture.");
        return new OdlLoadedFile(project, fingerprint);
    }, token);

    public Task<OdlFingerprint?> GetFingerprintAsync(string path, CancellationToken token = default) => Task.Run(() => GetFingerprint(path, token), token);

    public Task<OdlSavedFile> SaveAsync(string path, OdlSnapshot snapshot, OdlFingerprint? expected, CancellationToken token = default) => Task.Run(() =>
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
            OdlFingerprint written;
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            {
                OdlArchive.Write(stream, snapshot);
                if (stream.Length > OdlArchive.MaxArchiveBytes) throw new IOException("Archive ODL trop volumineuse.");
                stream.Flush(flushToDisk: true);
                stream.Position = 0; _ = OdlArchive.Read(stream);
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
            return new OdlSavedFile(written, warning);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException or ArgumentException or OperationCanceledException)
        {
            // Never remove or roll back a destination, recovery copy or verified temporary on failure.
            var recovery = new[] { temporary, backup }.Where(p => p != null && File.Exists(p));
            throw new IOException("Enregistrement non confirmé : " + ex.Message +
                " Le document reste en mémoire. Fichiers de travail/secours conservés : " + string.Join(", ", recovery), ex);
        }
    }, token);

    private static OdlFingerprint? GetFingerprint(string path, CancellationToken token)
    {
        try
        {
            using var stream = OpenRead(path);
            return Fingerprint(stream, token);
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }
    private static FileStream OpenRead(string path)
    {
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length <= OdlArchive.MaxArchiveBytes) return stream;
        stream.Dispose();
        throw new InvalidDataException("Projet trop volumineux.");
    }

    private static OdlFingerprint Fingerprint(Stream stream, CancellationToken token)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[81920];
        long length = 0;
        int read;
        while ((read = stream.Read(buffer)) > 0)
        {
            token.ThrowIfCancellationRequested();
            length += read;
            if (length > OdlArchive.MaxArchiveBytes) throw new InvalidDataException("Projet trop volumineux.");
            hash.AppendData(buffer.AsSpan(0, read));
        }
        return new(Convert.ToHexStringLower(hash.GetHashAndReset()), length);
    }
}
