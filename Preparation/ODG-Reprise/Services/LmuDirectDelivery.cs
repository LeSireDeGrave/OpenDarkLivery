// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal static class LmuDirectDelivery
{
    internal static string BackupStore => Path.Combine(CandidatePaths.DataDirectory, "lmu-backups");

    internal static Dictionary<string, byte[]> EncodePair(LiveryProject project, byte[] paint, ImagePixels? region)
    {
        if (region == null) throw new InvalidDataException("Carte de régions LMU absente.");
        if ((region.Width, region.Height) != (project.Width, project.Height))
            throw new InvalidDataException("Les dimensions de la carte de régions LMU ne correspondent pas au gabarit.");
        if (LiveryTextures.FirstInvalidLmuRegionPixel(region) is var invalid && invalid >= 0)
            throw new InvalidDataException($"Couleur de région LMU invalide au pixel ({invalid % region.Width}, {invalid / region.Width}).");
        return new(StringComparer.Ordinal)
        {
            [LeMansUltimateProfile.Body] = LiveryTextures.Tga(project.Width, project.Height, paint, rle: false, alpha: project.LmuShowroomFormat, topOrigin: true),
            [LeMansUltimateProfile.Region] = LiveryTextures.Tga(project.Width, project.Height, region.Rgba, rle: false, alpha: false, topOrigin: true)
        };
    }

    internal static void Commit(string destination, IReadOnlyDictionary<string, byte[]> files,
        Action<int>? afterWrite = null)
        => CommitCore(destination, files, null, true, afterWrite);

    internal static string? Install(string destination, IReadOnlyDictionary<string, byte[]> files, string store,
        bool received = false)
    {
        if (received)
        {
            files = files.ToDictionary(item => item.Key, item =>
            {
                using var input = new MemoryStream(item.Value, false);
                var pixels = LiveryTextures.ReadTga(input);
                return LiveryTextures.Tga(pixels.Width, pixels.Height, pixels.Rgba, rle: false,
                    alpha: item.Key == LeMansUltimateProfile.Body && item.Value[16] == 32, topOrigin: true);
            }, StringComparer.Ordinal);
        }
        return CommitCore(destination, files, store, true);
    }

    private static string? CommitCore(string destination, IReadOnlyDictionary<string, byte[]> files,
        string? store, bool allowAlpha, Action<int>? afterWrite = null)
    {
        var names = LeMansUltimateProfile.Pair;
        if (files.Count != 2 || names.Any(n => !files.ContainsKey(n)))
            throw new InvalidDataException("Les deux textures LMU sont nécessaires.");
        var sizes = names.Select(n => Validate(files[n], n, allowAlpha && n == LeMansUltimateProfile.Body)).ToArray();
        if (sizes[0] != sizes[1]) throw new InvalidDataException("Dimensions LMU différentes entre peinture et régions.");
        return WritePair(destination, names.Select(name => (byte[]?)files[name]).ToArray(), store, afterWrite);
    }

    private static string Key(string destination) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        OperatingSystem.IsWindows() ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination)).ToUpperInvariant() :
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination)))));

    private static string History(string destination, string store) => Path.Combine(Path.GetFullPath(store), Key(destination));

    internal static LiveryDelivery.Backup[] Backups(string destination, string store)
    {
        var history = History(destination, store);
        if (!Directory.Exists(history)) return [];
        LiveryDelivery.CheckDirectory(history);
        return Directory.EnumerateDirectories(history, "version-*",
                new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint })
            .Select(path => new LiveryDelivery.Backup(path, Directory.GetCreationTimeUtc(path).ToLocalTime()))
            .OrderByDescending(item => item.Date).ToArray();
    }

    internal static bool IsLocalBackup(string destination, string store, string backup) =>
        string.Equals(Path.GetDirectoryName(Path.GetFullPath(backup)), History(destination, store), StringComparison.OrdinalIgnoreCase);

    internal static string? Restore(string destination, string store, string backup)
    {
        if (!IsLocalBackup(destination, store, backup) ||
            !Path.GetFileName(backup).StartsWith("version-", StringComparison.Ordinal))
            throw new IOException("Cette sauvegarde ne correspond pas au showroom LMU.");
        LiveryDelivery.CheckDirectory(backup);
        var names = LeMansUltimateProfile.Pair;
        if (Directory.EnumerateFileSystemEntries(backup).Any(path => !names.Contains(Path.GetFileName(path), StringComparer.Ordinal)))
            throw new IOException("Sauvegarde LMU invalide.");
        var files = names.Select(name =>
        {
            var path = Path.Combine(backup, name);
            if (!File.Exists(path)) return null;
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new IOException("Sauvegarde LMU liée interdite.");
            return File.ReadAllBytes(path);
        }).ToArray();
        if (files.All(bytes => bytes == null)) throw new IOException("Sauvegarde LMU vide.");
        return WritePair(destination, files, store);
    }

    private static string? WritePair(string destination, byte[]?[] desired, string? store, Action<int>? afterWrite = null)
    {
        var names = LeMansUltimateProfile.Pair;
        destination = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination));
        LiveryDelivery.CheckDirectory(destination);
        var key = Key(destination);
        using var mutex = new Mutex(false, "ODL-LMU-" + key);
        bool acquired = false;
        try
        {
            try { acquired = mutex.WaitOne(TimeSpan.FromSeconds(30)); }
            catch (AbandonedMutexException) { acquired = true; }
            if (!acquired) throw new IOException("Un autre export LMU est en cours.");
            var paths = names.Select(n => Path.Combine(destination, n)).ToArray();
            var previous = new byte[]?[2];
            for (int i = 0; i < paths.Length; i++)
            {
                if (File.Exists(paths[i]))
                {
                    if ((File.GetAttributes(paths[i]) & FileAttributes.ReparsePoint) != 0)
                        throw new IOException("Fichier LMU lié interdit : " + paths[i]);
                    previous[i] = File.ReadAllBytes(paths[i]);
                }
            }
            int started = 0;
            if (previous.Select((bytes, index) => bytes == null ? desired[index] == null :
                desired[index] != null && bytes.AsSpan().SequenceEqual(desired[index])).All(same => same)) return null;
            string? backup = null;
            if (store != null && previous.Any(bytes => bytes != null))
            {
                var history = History(destination, store);
                Directory.CreateDirectory(history);
                LiveryDelivery.CheckDirectory(history);
                var staging = Path.Combine(history, ".stage-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(staging);
                try
                {
                    for (int i = 0; i < names.Length; i++)
                        if (previous[i] is { } bytes) LiveryDelivery.Write(Path.Combine(staging, names[i]), bytes);
                    backup = Path.Combine(history, "version-" + Guid.NewGuid().ToString("N"));
                    Directory.Move(staging, backup);
                }
                finally
                {
                    if (Directory.Exists(staging))
                    {
                        foreach (var name in names) File.Delete(Path.Combine(staging, name));
                        Directory.Delete(staging);
                    }
                }
            }
            try
            {
                for (int i = 0; i < paths.Length; i++)
                {
                    started = i + 1;
                    if (desired[i] is { } bytes)
                    {
                        using var stream = new FileStream(paths[i], FileMode.Create, FileAccess.Write, FileShare.None);
                        stream.Write(bytes); stream.Flush(true);
                    }
                    else File.Delete(paths[i]);
                    afterWrite?.Invoke(i);
                    if (desired[i] == null ? File.Exists(paths[i]) :
                        !File.ReadAllBytes(paths[i]).AsSpan().SequenceEqual(desired[i]))
                        throw new IOException("Vérification impossible : " + paths[i]);
                }
            }
            catch (Exception failure)
            {
                var errors = new List<string>();
                for (int i = started - 1; i >= 0; i--)
                    try
                    {
                        if (previous[i] == null) File.Delete(paths[i]);
                        else
                        {
                            using var stream = new FileStream(paths[i], FileMode.Create, FileAccess.Write, FileShare.None);
                            stream.Write(previous[i]!); stream.Flush(true);
                        }
                    }
                    catch (Exception e) { errors.Add(paths[i] + " : " + e.Message); }
                if (errors.Count != 0)
                    throw new IOException("Export interrompu. Restauration incomplète : " + string.Join("; ", errors), failure);
                throw new IOException("Export interrompu, fichiers précédents restaurés : " + failure.Message, failure);
            }
            return backup;
        }
        finally { if (acquired) mutex.ReleaseMutex(); }
    }

    private static (int width, int height) Validate(byte[] data, string name, bool allowAlpha)
    {
        if (data.Length < 18 || data[0] != 0 || data[1] != 0 || data[2] != 2 ||
            (data[16] != 24 && (!allowAlpha || data[16] != 32)) ||
            (data[17] & 15) != (data[16] == 32 ? 8 : 0))
            throw new InvalidDataException(name + " doit être un TGA RVB 24 bits non compressé.");
        int w = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(12));
        int h = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(14));
        if (w < 1 || h < 1 || data.Length != 18L + (data[16] / 8L) * w * h)
            throw new InvalidDataException(name + " présente des dimensions incorrectes.");
        return (w, h);
    }
}
