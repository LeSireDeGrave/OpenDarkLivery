// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal static class Ams2SlotCatalog
{
    // IDs observed with -showLiveryIDs on the Mercedes-AMG GT3 Evo.
    private const string VerifiedBuild = "25391793";
    private static readonly int[] VerifiedIds = [51, 52, 53, 54, 55, 56];
    // BODY entries observed in the McLaren's active XML on this build.
    private static readonly int[] McLarenIds = [53, 54, 55, 56];
    private static readonly Regex BuildLine = new(@"(?m)^\s*""buildid""\s+""([0-9]+)""\s*$", RegexOptions.CultureInvariant);
    private static readonly Regex BodySpec = new(@"^\s*BODY\s+-[^\r\n]*\r?\n\s*-\s*(\d+)\s*x\s*(\d+)\r?\n\s*-\s*DXT1 with MIPs\s*$",
        RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    internal sealed record Slot(int Id, string Name)
    {
        public override string ToString() => $"{Id} · {Name}";
    }

    private static int[] Ids(Ams2Vehicle car) => car == Ams2Vehicle.McLaren ? McLarenIds
        : car == Ams2Vehicle.Mercedes ? VerifiedIds : [];

    internal static bool IsKnown(int? id, Ams2Vehicle? car = null) =>
        id is { } value && Array.IndexOf(Ids(car ?? Ams2Vehicle.Mercedes), value) >= 0;

    internal static bool IsSelected(LiveryProject project, Ams2Vehicle car) =>
        IsSelected(project.Ams2Slot, car, project.Ams2ObservedSlot);

    internal static bool IsSelected(int? slot, Ams2Vehicle car, Ams2SlotObservation? observation) =>
        IsKnown(slot, car) || (car.AcceptObservedSlots && observation is { IsValid: true }
            && observation.Vehicle == car.Id && observation.Slot == slot);

    internal static Ams2SlotObservation Observe(string root, Ams2Vehicle car, int slot)
    {
        var observed = new Ams2SlotObservation(car.Id, ReadBuild(root), slot);
        if (!IsSelected(slot, car, observed) || !car.AcceptObservedSlots || Read(root, car, observed).Count == 0)
            throw new IOException("Le numéro de livrée doit correspondre à la voiture et à l’installation AMS2 sélectionnées.");
        return observed;
    }

    internal static IReadOnlyList<Slot> Read(string root, Ams2Vehicle? car = null, Ams2SlotObservation? observation = null)
    {
        car ??= Ams2Vehicle.Mercedes;
        var (build, directory) = CheckInstallation(root, car);
        if (!car.AcceptObservedSlots && build != VerifiedBuild)
            throw new IOException($"Slots de la {car.Name} non vérifiés pour le build Steam {(build.Length == 0 ? "inconnu" : build)}. "
                + "L’export du DDS reste disponible.");
        if (car.AcceptObservedSlots && !(build == VerifiedBuild && Ids(car).Length != 0 && observation == null))
        {
            if (observation is not { } recorded || recorded.Build != build || !IsSelected(recorded.Slot, car, recorded)) return [];
            var observedNames = Ams2Overrides.ReadSlotNames(directory, car, recorded);
            return [new(recorded.Slot, observedNames.GetValueOrDefault(recorded.Slot) ?? "Numéro confirmé en jeu")];
        }
        var names = Ams2Overrides.ReadSlotNames(directory, car);
        return Ids(car).Where(id => car != Ams2Vehicle.McLaren || names.ContainsKey(id))
            .Select(id => new Slot(id, names.GetValueOrDefault(id) ?? "Livrée d’origine")).ToArray();
    }

    internal static (string Build, string Directory) CheckInstallation(string root, Ams2Vehicle car)
    {
        var build = ReadBuild(root);
        var directory = Automobilista2Profile.OverrideDirectory(root, car);
        var distribution = Path.Combine(directory, car.DistributionFile);
        if (!File.Exists(distribution))
            throw new IOException($"Le fichier de distribution AMS2 de la {car.Name} est absent.");
        if (car.Package != null || car.AtlasOwner == Ams2Vehicle.Oreca || car == Ams2Vehicle.Mercedes || car.AcceptObservedSlots && car.OfficialPsdHash == null) VerifyBodySpec(distribution, car);
        if (car == Ams2Vehicle.OrecaGen1)
        {
            var crd = Path.Combine(root, "Vehicles", car.AtlasOwner.Id, car.Id + ".crd");
            var props = XDocument.Load(crd).Descendants("prop").Where(p => p.Attribute("data") != null).ToArray();
            bool Matches(string name, string data) => props.Where(p => (string?)p.Attribute("name") == name)
                .Select(p => (string?)p.Attribute("data")).SequenceEqual([data]);
            if (!Matches("Name", "Oreca_07_G1") || !Matches("Vehicle Class", "LMP2_Gen1")
                || !Matches("Vehicle Render Model", "Oreca_07.vhf")
                || !File.Exists(Path.Combine(root, "PakFiles", "Vehicles", "Oreca_07_G1_Livery.bff")))
                throw new IOException("La variante Oreca 07 LMP2 Gen 1 est introuvable dans cette installation.");
        }
        return (build, directory);
    }

    internal static string ReadBuild(string root)
    {
        var game = new DirectoryInfo(root);
        var steamApps = game.Parent?.Parent;
        if (!File.Exists(Path.Combine(game.FullName, "AMS2.exe")) || steamApps == null)
            throw new IOException("Choisissez le dossier Automobilista 2 de la bibliothèque Steam.");
        var manifest = Path.Combine(steamApps.FullName, "appmanifest_1066890.acf");
        if (!File.Exists(manifest) || new FileInfo(manifest).Length > 128 * 1024)
            throw new IOException("Le manifeste Steam d’Automobilista 2 est indisponible.");
        return BuildLine.Match(File.ReadAllText(manifest)).Groups[1].Value;
    }

    internal static (int Width, int Height) ReadBodySpec(string path)
    {
        var source = new FileInfo(path);
        if (!source.Exists || source.Length > 2 * 1024 * 1024 || (source.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Le fichier de spécifications Reiza ne peut pas être vérifié.");
        var match = BodySpec.Match(File.ReadAllText(path));
        if (!match.Success || !int.TryParse(match.Groups[1].Value, out var width)
            || !int.TryParse(match.Groups[2].Value, out var height) || width is not (2048 or 4096) || height is not (2048 or 4096 or 6144))
            throw new IOException("Spécification BODY DDS absente ou non prise en charge.");
        return (width, height);
    }

    internal static void VerifyBodySpec(string path, Ams2Vehicle car)
    {
        if (ReadBodySpec(path) != (car.BodyWidth, car.BodyHeight))
            throw new IOException($"Le format de carrosserie de la {car.Name} a changé dans cette installation.");
    }

    internal static bool IsGameRunning()
    {
        var processes = Process.GetProcessesByName("AMS2").Concat(Process.GetProcessesByName("AMS2AVX")).ToArray();
        foreach (var process in processes) process.Dispose();
        return processes.Length != 0;
    }

    internal static bool RequestGameClose(string root)
    {
        var directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var requested = false;
        foreach (var process in Process.GetProcessesByName("AMS2").Concat(Process.GetProcessesByName("AMS2AVX")))
        {
            using (process)
            {
                try
                {
                    if (process.MainModule?.FileName is { } executable
                        && string.Equals(Path.GetDirectoryName(executable), directory, StringComparison.OrdinalIgnoreCase))
                        requested |= process.CloseMainWindow();
                }
                catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            }
        }
        return requested;
    }

    internal static void EnsureGameClosed()
    {
        if (IsGameRunning()) throw new IOException("Fermez AMS2 avant de modifier ou restaurer la livrée.");
    }
}
