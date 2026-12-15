// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace OpenDarkLivery.Candidate.Services;

internal static class RallyDelivery
{
    private const string OwnerFile = ".odl-installation.json";
    private static readonly string[] CoreFiles = ["body_livery_albedo.dds", "livery.json", "icon.png"];
    private static readonly string[] ManagedFiles = [.. CoreFiles, .. RallyMaterialFiles.Names];
    internal sealed record Owner(Guid Project, string Vehicle, string? Variant);
    internal sealed record Target(string Path, Owner Owner, Dictionary<string, string?>? Files);

    internal static Target Inspect(string vehicleDirectory, Guid project, string vehicle, string? variant = null)
    {
        LiveryDelivery.CheckDirectory(vehicleDirectory);
        if (project == Guid.Empty || !AssettoCorsaRallyProfile.Vehicles.Contains(vehicle, StringComparer.Ordinal))
            throw new IOException("Identité du projet ou du véhicule Rally invalide.");
        var suffix = variant == null ? "" : "-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(variant)))[..16];
        var folder = Path.Combine(vehicleDirectory, "ODL-" + project.ToString("N") + suffix);
        var owner = new Owner(project, vehicle, variant);
        try { File.GetAttributes(folder); }
        catch (FileNotFoundException) { return new(folder, owner, null); }
        catch (DirectoryNotFoundException) { return new(folder, owner, null); }
        return new(folder, owner, ReadOwnedPackage(folder, owner));
    }

    internal static void PreserveWindow(Target target, Dictionary<string, byte[]> files, bool supplied)
    {
        const string name = RallyMaterialFiles.WindowAlbedo;
        if (supplied || !AssettoCorsaRallyProfile.SupportsBanner(target.Owner.Vehicle)
            || target.Files?.GetValueOrDefault(name) is not string expected) return;
        var path = Path.Combine(target.Path, name);
        if (LiveryDelivery.Fingerprint(path) != expected)
            throw new IOException("Le vitrage installé a changé. Relancez la vérification.");
        var bytes = File.ReadAllBytes(path);
        if (Convert.ToHexString(SHA256.HashData(bytes)) != expected)
            throw new IOException("Le vitrage installé a changé pendant sa lecture.");
        files[name] = RallyMaterialFiles.Prepare(name, bytes, png: false);
    }

    internal static string? Install(string vehicleDirectory, Target target, IReadOnlyDictionary<string, byte[]> files)
    {
        if (!CoreFiles.All(files.ContainsKey) || files.Keys.Any(name => !ManagedFiles.Contains(name, StringComparer.Ordinal)))
            throw new InvalidDataException("Le paquet Rally contient des fichiers inconnus ou incomplets.");
        var current = Inspect(vehicleDirectory, target.Owner.Project, target.Owner.Vehicle, target.Owner.Variant);
        if (current.Path != target.Path || (target.Files == null) != (current.Files == null))
            throw new IOException("La destination Rally a changé. Relancez le préflight.");
        if (target.Files != null)
            return LiveryDelivery.ReplaceLiveryFiles(target.Path, files, target.Files);

        var first = new Dictionary<string, byte[]>(files, StringComparer.Ordinal)
        {
            [OwnerFile] = JsonSerializer.SerializeToUtf8Bytes(target.Owner)
        };
        LiveryDelivery.InstallNewLivery(vehicleDirectory, first, limit: 25, Path.GetFileName(target.Path));
        return null;
    }

    internal static string? Commit(string vehicleDirectory, Target target, IReadOnlyDictionary<string, byte[]> files)
    {
        EnsureGameClosed();
        var backup = Install(vehicleDirectory, target, files);
        LiveryDelivery.VerifyExport(target.Path, files);
        return backup;
    }

    internal static LiveryDelivery.Backup[] Backups(Target target) => target.Files == null
        ? [] : LiveryDelivery.CompatibleBackups(target.Path, [ManagedFiles]);

    internal static string Restore(Target target, string backup)
    {
        ReadOwnedPackage(target.Path, target.Owner);
        return LiveryDelivery.Restore(target.Path, backup, ManagedFiles);
    }

    internal static bool IsRunning() => LiveryProcessGuard.IsRunning("acr", "acr-Win64-Shipping");

    internal static void EnsureGameClosed() =>
        LiveryProcessGuard.EnsureClosed("Assetto Corsa Rally", "acr", "acr-Win64-Shipping");

    private static Dictionary<string, string?> ReadOwnedPackage(string directory, Owner owner)
    {
        LiveryDelivery.CheckDirectory(directory);
        var expected = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(owner)));
        if (LiveryDelivery.Fingerprint(Path.Combine(directory, OwnerFile)) != expected)
            throw new IOException("Ce dossier Rally appartient à une autre livrée ou a été créé hors de ce parcours ODL.");
        var files = LiveryDelivery.Inspect(directory, ManagedFiles);
        if (CoreFiles.Any(name => files[name] == null))
            throw new IOException("La livrée Rally installée est incomplète. Ses fichiers ont été conservés.");
        return files;
    }
}

internal static class LiveryProcessGuard
{
    internal static void EnsureClosed(string game, params string[] executableNames)
    {
        if (IsRunning(executableNames)) throw new IOException($"Fermez {game} avant d’installer ou de restaurer la livrée.");
    }

    internal static bool IsRunning(params string[] executableNames)
    {
        foreach (var name in executableNames)
        {
            var processes = Process.GetProcessesByName(name);
            foreach (var process in processes) process.Dispose();
            if (processes.Length != 0) return true;
        }
        return false;
    }
}
