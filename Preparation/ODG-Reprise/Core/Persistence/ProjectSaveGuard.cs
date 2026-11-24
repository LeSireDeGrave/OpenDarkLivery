// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace OpenDarkLivery.Candidate.Core.Persistence;

internal sealed class ProjectSaveConflictException() : IOException(
    "Le fichier sur disque a été modifié ou supprimé depuis son ouverture ou sa dernière sauvegarde. " +
    "Rien n’a été enregistré. Vos modifications restent en mémoire ; utilisez « Enregistrer sous » pour créer une copie.");

// Content, rather than timestamp/length, identifies the bytes actually loaded or saved.
internal readonly record struct ProjectFileRevision(string? Sha256)
{
    internal static ProjectFileRevision Read(string path)
    {
        try
        {
            using var stream = OpenRead(path);
            return new(Convert.ToHexString(SHA256.HashData(stream)));
        }
        catch (FileNotFoundException) { return default; }
        catch (DirectoryNotFoundException) { return default; }
        catch (UnauthorizedAccessException ex) when (Directory.Exists(path))
        { throw new IOException("Le chemin de sauvegarde désigne un répertoire.", ex); }
    }

    internal static string ReadJson(string path, out ProjectFileRevision revision)
    {
        using var stream = OpenRead(path);
        using var hash = SHA256.Create();
        using var hashing = new CryptoStream(stream, hash, CryptoStreamMode.Read);
        using var reader = new StreamReader(hashing, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var json = reader.ReadToEnd();
        revision = new(Convert.ToHexString(hash.Hash!));
        return json;
    }

    private static FileStream OpenRead(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
}

// Serialize cooperating ODG saves across processes, including check -> atomic rename.
// Uncooperative external editors do not participate in this mutex protocol.
internal sealed class ProjectSaveGuard : IDisposable
{
    private readonly Mutex _mutex;
    private ProjectSaveGuard(Mutex mutex) => _mutex = mutex;

    internal static string PathKey(string path)
    {
        var full = Path.GetFullPath(path);
        return OperatingSystem.IsWindows() ? full.ToUpperInvariant() : full;
    }

    internal static ProjectSaveGuard Acquire(string path)
    {
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(PathKey(path))));
        var mutex = new Mutex(false, "OpenDarkLivery.Candidate.Save." + key);
        try
        {
            bool acquired;
            try { acquired = mutex.WaitOne(0); }
            catch (AbandonedMutexException) { acquired = true; }
            if (!acquired)
                throw new IOException("Une autre instance enregistre ce fichier. Rien n’a été enregistré ; vos modifications restent en mémoire.");
            return new(mutex);
        }
        catch { mutex.Dispose(); throw; }
    }

    public void Dispose()
    {
        _mutex.ReleaseMutex();
        _mutex.Dispose();
    }
}
