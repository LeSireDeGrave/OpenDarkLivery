// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal static class LiveryGuideTransfer
{
    internal static string Describe(IEnumerable<string> names, IReadOnlyDictionary<string, string?>? before)
    {
        var added = names.ToHashSet(StringComparer.Ordinal);
        var all = added.Concat(before?.Keys ?? Array.Empty<string>()).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
        return string.Join("\n", all.Select(name =>
        {
            var exists = before?.GetValueOrDefault(name) != null;
            return (added.Contains(name) ? exists ? "Remplacer" : "Créer" : "Sauvegarder et retirer") + " · " + name;
        }));
    }

    internal static void VerifyIsolated(LiveryProject project, LiveryGameProfile profile, string? root, string? destination,
        Guid document, string title, IReadOnlyDictionary<string, byte[]> files)
    {
        var sandbox = Directory.CreateTempSubdirectory("odl-livree-");
        try
        {
            if (profile is AssettoCorsaEvoProfile)
            {
                VerifyEvoIn(sandbox.FullName, root, project.AceEvo, document, title, files);
                return;
            }
            if (profile is AssettoCorsaRallyProfile)
            {
                VerifyRallyIn(sandbox.FullName, document, project.Vehicle, files);
                return;
            }
            if (profile is LibreCorsaProfile)
            {
                Directory.CreateDirectory(Path.Combine(sandbox.FullName, "mods"));
                var targetPackage = LibreCorsaDelivery.Inspect(sandbox.FullName, document);
                LibreCorsaDelivery.Install(sandbox.FullName, document, targetPackage, files);
                LiveryDelivery.VerifyExport(targetPackage.Path, files);
                var first = LibreCorsaDelivery.Inspect(sandbox.FullName, document);
                var previous = LibreCorsaDelivery.Install(sandbox.FullName, document, first, files)
                    ?? throw new IOException("Sauvegarde LibreCorsa isolée manquante.");
                var current = LibreCorsaDelivery.Inspect(sandbox.FullName, document);
                LibreCorsaDelivery.Restore(sandbox.FullName, document, current,
                    LibreCorsaDelivery.InspectBackup(sandbox.FullName, document, previous));
                Same(first.Files!, LibreCorsaDelivery.Inspect(sandbox.FullName, document).Files!);
                return;
            }
            var target = sandbox.FullName;
            if (profile is Automobilista2Profile { Car: { } ams2 })
            {
                if (root == null || destination == null || project.Ams2Slot is not { } slot
                    || !Ams2SlotCatalog.Read(root, ams2, project.Ams2ObservedSlot).Any(choice => choice.Id == slot))
                    throw new IOException("Choisissez un slot vérifié pour cette voiture avant le test isolé.");
                CopyExisting(destination, target, Ams2Overrides.RestorationSets(slot, ams2).SelectMany(names => names)
                    .Append(ams2.DistributionFile).Distinct(StringComparer.Ordinal));
                var transfer = files.TryGetValue("body.dds", out var body)
                    ? PrepareBody(body)
                    : Ams2Overrides.PreparePreview(target, slot, files[Ams2Preview.ExportName], ams2, project.Ams2ObservedSlot);
                TestWrite(target, transfer.Files, transfer.Expected);
                return;

                Ams2Overrides.Transfer PrepareBody(byte[] texture)
                {
                    // Resolve BC3 provenance in the live directory, read-only. Installation
                    // and rollback still run on the isolated copy with identical fingerprints.
                    if (ams2 == Ams2Vehicle.McLaren)
                        return Ams2Overrides.Prepare(destination, slot, texture, files.GetValueOrDefault(Ams2Preview.ExportName),
                            ams2, project.Ams2ObservedSlot);
                    return Ams2Overrides.Prepare(target, slot, texture, files.GetValueOrDefault(Ams2Preview.ExportName), ams2, project.Ams2ObservedSlot);
                }
            }
            if (destination != null) CopyExisting(destination, target, files.Keys);
            TestWrite(target, files, LiveryDelivery.Inspect(target, files.Keys));
        }
        finally { sandbox.Delete(recursive: true); }

    }

    internal static void VerifyEvo(string root, AceEvoTarget target, Guid id, string title,
        IReadOnlyDictionary<string,byte[]> files)
    {
        var sandbox = Directory.CreateTempSubdirectory("odl-evo-");
        try { VerifyEvoIn(sandbox.FullName, root, target, id, title, files); }
        finally { sandbox.Delete(recursive: true); }
    }

    private static void VerifyEvoIn(string directory, string? root, AceEvoTarget? target, Guid document,
        string title, IReadOnlyDictionary<string,byte[]> files)
    {
        var car = AceEvoGarage.Find(root, target)
            ?? throw new IOException("SavedCar compatible manquant. " + AceEvoGarage.SaveHelp);
        var folder = Directory.CreateDirectory(Path.Combine(directory, "ProfileData", car.Profile, "OpenData", "SavedCars")).FullName;
        File.Copy(car.Path, Path.Combine(folder, Path.GetFileName(car.Path)));
        var original = AceEvoDelivery.Inspect(directory, document, title, car.Id);
        AceEvoDelivery.Install(directory, title, original, target!, files);
        var first = AceEvoDelivery.Inspect(directory, document, title, car.Id);
        LiveryDelivery.VerifyExport(first.Destination, files);
        var backup = AceEvoDelivery.Install(directory, title, first, target!, files)
            ?? throw new IOException("Sauvegarde isolée manquante.");
        var current = AceEvoDelivery.Inspect(directory, document, title, car.Id);
        AceEvoDelivery.Restore(directory, title, current, backup, AceEvoDelivery.InspectBackup(directory, current, backup));
        Same(first.Files!, AceEvoDelivery.Inspect(directory, document, title, car.Id).Files!);
    }

    internal static void VerifyRally(Guid document, string vehicle, IReadOnlyDictionary<string,byte[]> files)
    {
        var sandbox = Directory.CreateTempSubdirectory("odl-rally-");
        try { VerifyRallyIn(sandbox.FullName, document, vehicle, files); }
        finally { sandbox.Delete(recursive: true); }
    }

    private static void VerifyRallyIn(string directory, Guid document, string vehicle, IReadOnlyDictionary<string,byte[]> files)
    {
        var rallyTarget = RallyDelivery.Inspect(directory, document, vehicle);
        RallyDelivery.Install(directory, rallyTarget, files);
        LiveryDelivery.VerifyExport(rallyTarget.Path, files);
        var first = RallyDelivery.Inspect(directory, document, vehicle);
        var backup = RallyDelivery.Install(directory, first, files)
            ?? throw new IOException("Sauvegarde Rally isolée manquante.");
        RallyDelivery.Restore(first, backup);
        Same(first.Files!, RallyDelivery.Inspect(directory, document, vehicle).Files!);
    }

    internal static void VerifyPair(string destination, IReadOnlyDictionary<string,byte[]> files)
    {
        var sandbox = Directory.CreateTempSubdirectory("odl-lmu-");
        try
        {
            CopyExisting(destination, sandbox.FullName, files.Keys);
            TestWrite(sandbox.FullName, files, LiveryDelivery.Inspect(sandbox.FullName, files.Keys));
        }
        finally { sandbox.Delete(recursive: true); }
    }

    internal static void VerifyPrepared(string destination, Ams2Overrides.Transfer transfer)
    {
        var sandbox = Directory.CreateTempSubdirectory("odl-ams2-");
        try
        {
            CopyExisting(destination, sandbox.FullName, transfer.Expected.Keys);
            TestWrite(sandbox.FullName, transfer.Files, transfer.Expected);
        }
        finally { sandbox.Delete(recursive: true); }
    }

    private static void TestWrite(string folder, IReadOnlyDictionary<string, byte[]> files, IReadOnlyDictionary<string, string?> before)
    {
        var backup = LiveryDelivery.Install(folder, files, before);
        LiveryDelivery.VerifyExport(folder, files);
        LiveryDelivery.Restore(folder, backup, files.Keys.ToArray());
        Same(before, LiveryDelivery.Inspect(folder, before.Keys));
    }

    private static void Same(IReadOnlyDictionary<string, string?> expected, IReadOnlyDictionary<string, string?> actual)
    {
        if (expected.Count != actual.Count || expected.Any(pair => !actual.TryGetValue(pair.Key, out var hash) || hash != pair.Value))
            throw new IOException("La restauration isolée ne reproduit pas les empreintes d’origine.");
    }

    private static void CopyExisting(string folder, string target, IEnumerable<string> names)
    {
        foreach (var (name, hash) in LiveryDelivery.Inspect(folder, names))
            if (hash != null)
            {
                File.Copy(Path.Combine(folder, name), Path.Combine(target, name));
                if (LiveryDelivery.Fingerprint(Path.Combine(target, name)) != hash)
                    throw new IOException($"Le fichier {name} a changé pendant sa copie.");
            }
    }
}
