// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace OpenDarkLivery.Candidate.Services;

internal static class Ams2SlotCatalog
{
    // IDs observed with -showLiveryIDs on the Mercedes-AMG GT3 Evo.
    private const string VerifiedBuild = "25391793";
    private static readonly int[] VerifiedIds = [51, 52, 53, 54, 55, 56];
    // BODY entries observed in the McLaren's active XML on this build.
    private static readonly int[] McLarenIds = [53, 54, 55, 56];
    private static readonly Regex BuildLine = new(@"(?m)^\s*""buildid""\s+""([0-9]+)""\s*$", RegexOptions.CultureInvariant);

    internal sealed record Slot(int Id, string Name)
    {
        public override string ToString() => $"{Id} · {Name}";
    }

    private static int[] Ids(Ams2Vehicle car) => car == Ams2Vehicle.McLaren ? McLarenIds : VerifiedIds;

    internal static bool IsKnown(int? id, Ams2Vehicle? car = null) =>
        id is { } value && Array.IndexOf(Ids(car ?? Ams2Vehicle.Mercedes), value) >= 0;

    internal static IReadOnlyList<Slot> Read(string root, Ams2Vehicle? car = null)
    {
        car ??= Ams2Vehicle.Mercedes;
        var build = ReadBuild(root);
        if (build != VerifiedBuild)
            throw new IOException($"Slots de la {car.Name} non vérifiés pour le build Steam {(build.Length == 0 ? "inconnu" : build)}. "
                + "L’export du DDS reste disponible.");
        var directory = Automobilista2Profile.OverrideDirectory(root, car);
        if (!File.Exists(Path.Combine(directory, car.DistributionFile)))
            throw new IOException($"Le fichier de distribution AMS2 de la {car.Name} est absent.");
        var names = Ams2Overrides.ReadSlotNames(directory, car);
        return Ids(car).Where(id => car != Ams2Vehicle.McLaren || names.ContainsKey(id))
            .Select(id => new Slot(id, names.GetValueOrDefault(id) ?? "Livrée d’origine")).ToArray();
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

    internal static void EnsureGameClosed()
    {
        var processes = Process.GetProcessesByName("AMS2").Concat(Process.GetProcessesByName("AMS2AVX")).ToArray();
        foreach (var process in processes) process.Dispose();
        if (processes.Length != 0) throw new IOException("Fermez AMS2 avant de modifier ou restaurer la livrée.");
    }
}
