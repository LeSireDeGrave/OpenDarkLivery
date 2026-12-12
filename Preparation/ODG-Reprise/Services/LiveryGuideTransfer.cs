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
                var car = AceEvoGarage.Find(root, project.AceEvo)
                    ?? throw new IOException("SavedCar compatible manquant. " + AceEvoGarage.SaveHelp);
                var folder = Directory.CreateDirectory(Path.Combine(sandbox.FullName, "ProfileData", car.Profile, "OpenData", "SavedCars")).FullName;
                File.Copy(car.Path, Path.Combine(folder, Path.GetFileName(car.Path)));
                var original = AceEvoDelivery.Inspect(sandbox.FullName, document, title, car.Id);
                AceEvoDelivery.Install(sandbox.FullName, title, original, project.AceEvo!, files);
                var first = AceEvoDelivery.Inspect(sandbox.FullName, document, title, car.Id);
                LiveryDelivery.VerifyExport(first.Destination, files);
                var backup = AceEvoDelivery.Install(sandbox.FullName, title, first, project.AceEvo!, files)
                    ?? throw new IOException("Sauvegarde isolée manquante.");
                var current = AceEvoDelivery.Inspect(sandbox.FullName, document, title, car.Id);
                AceEvoDelivery.Restore(sandbox.FullName, title, current, backup, AceEvoDelivery.InspectBackup(sandbox.FullName, current, backup));
                Same(first.Files!, AceEvoDelivery.Inspect(sandbox.FullName, document, title, car.Id).Files!);
                return;
            }
            if (profile is AssettoCorsaRallyProfile)
            {
                var rallyTarget = RallyDelivery.Inspect(sandbox.FullName, document, project.Vehicle);
                RallyDelivery.Install(sandbox.FullName, rallyTarget, files);
                LiveryDelivery.VerifyExport(rallyTarget.Path, files);
                var first = RallyDelivery.Inspect(sandbox.FullName, document, project.Vehicle);
                var backup = RallyDelivery.Install(sandbox.FullName, first, files)
                    ?? throw new IOException("Sauvegarde Rally isolée manquante.");
                RallyDelivery.Restore(first, backup);
                Same(first.Files!, RallyDelivery.Inspect(sandbox.FullName, document, project.Vehicle).Files!);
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
                    if (ams2 == Ams2Vehicle.McLaren)
                    {
                        var reference = Ams2Overrides.ReadBodySource(destination, slot, ams2);
                        var path = Path.Combine(target, reference.RelativePath);
                        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                        File.WriteAllBytes(path, reference.Bytes);
                    }
                    return Ams2Overrides.Prepare(target, slot, texture, files.GetValueOrDefault(Ams2Preview.ExportName), ams2, project.Ams2ObservedSlot);
                }
            }
            if (destination != null) CopyExisting(destination, target, files.Keys);
            TestWrite(target, files, LiveryDelivery.Inspect(target, files.Keys));
        }
        finally { sandbox.Delete(recursive: true); }

        static void TestWrite(string folder, IReadOnlyDictionary<string, byte[]> files, IReadOnlyDictionary<string, string?> before)
        {
            var backup = LiveryDelivery.Install(folder, files, before);
            LiveryDelivery.VerifyExport(folder, files);
            LiveryDelivery.Restore(folder, backup, files.Keys.ToArray());
            Same(before, LiveryDelivery.Inspect(folder, before.Keys));
        }

        static void Same(IReadOnlyDictionary<string, string?> expected, IReadOnlyDictionary<string, string?> actual)
        {
            if (expected.Count != actual.Count || expected.Any(pair => !actual.TryGetValue(pair.Key, out var hash) || hash != pair.Value))
                throw new IOException("La restauration isolée ne reproduit pas les empreintes d’origine.");
        }

        static void CopyExisting(string folder, string target, IEnumerable<string> names)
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
}
