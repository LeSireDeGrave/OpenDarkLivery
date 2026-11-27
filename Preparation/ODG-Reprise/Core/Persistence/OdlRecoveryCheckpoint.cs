// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace OpenDarkLivery.Candidate.Core.Persistence;

internal sealed class OdlRecoveryCheckpoint(FileStream lease, string path) : IDisposable
{
    private readonly object _gate = new();
    private FileStream? _lease = lease;
    internal string Path { get; } = path;

    internal static OdlRecoveryCheckpoint Create(string directory)
    {
        Directory.CreateDirectory(directory);
        var path = System.IO.Path.Combine(directory, Guid.NewGuid().ToString("N") + ".odl");
        return new(new FileStream(LeasePath(path), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None), path);
    }

    internal static IEnumerable<FileInfo> Candidates(string directory) =>
        Directory.Exists(directory)
            ? new DirectoryInfo(directory).EnumerateFiles("*.odl")
                .Where(file => Guid.TryParseExact(System.IO.Path.GetFileNameWithoutExtension(file.Name), "N", out _))
                .OrderByDescending(file => file.LastWriteTimeUtc)
            : [];

    internal static OdlRecoveryCheckpoint? TryClaim(string path)
    {
        try
        {
            var lease = new FileStream(LeasePath(path), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            if (File.Exists(path)) return new(lease, path);
            lease.Dispose();
        }
        catch (IOException) { /* The owner is still running or the checkpoint was retired. */ }
        return null;
    }

    internal Task WriteAsync(OdlSnapshot snapshot) => Task.Run(() =>
    {
        var temporary = Path + "." + Guid.NewGuid().ToString("N") + ".pending";
        try
        {
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                OdlArchive.Write(output, snapshot);
                if (output.Length > OdlArchive.MaxArchiveBytes) throw new InvalidDataException("Copie de récupération trop volumineuse.");
                output.Flush(flushToDisk: true);
            }
            lock (_gate)
            {
                if (_lease != null) File.Move(temporary, Path, overwrite: true);
            }
        }
        finally { File.Delete(temporary); }
    });

    // Retire only a checkpoint owned by this window after save or explicit discard.
    internal void Retire()
    {
        lock (_gate)
        {
            if (_lease == null) return;
            try { File.Delete(Path); }
            finally
            {
                _lease.Dispose();
                _lease = null;
            }
        }
        File.Delete(LeasePath(Path));
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _lease?.Dispose();
            _lease = null;
        }
    }

    private static string LeasePath(string path) => path + ".lease";
}
