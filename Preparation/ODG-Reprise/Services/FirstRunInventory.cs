// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record FirstRunInventory(int Vehicles, int Covered, string[] Guides, int? Installed,
    WorkshopVehicle[] Official, AcGarage? Garage, WorkshopVehicle[] Catalog, HashSet<string> Identified)
{
    internal static bool IsFreshProfile(string directory)
    {
        try
        {
            // Program creates this reproducible cache before Avalonia initializes.
            return !Directory.Exists(directory) || !Directory.EnumerateFileSystemEntries(directory)
                .Any(path => Path.GetFileName(path) != "Jit");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    internal static FirstRunInventory Read(string game, string root, CancellationToken token)
    {
        var workshop = new WorkshopCatalog();
        var associations = workshop.KnownVehicles;
        var garage = game == "ac" ? new AcGarage(root,cancel:token) : null;
        var snapshot = garage?.Catalog ?? VehicleCatalog.For(game);
        var vehicles = snapshot.Classes.SelectMany(group => group.Cars.Select(car =>
            WorkshopCatalog.Describe(new CatalogVehicle(snapshot, group, car)))).ToArray();
        var paths = new HashSet<string>(UvLibrary.PathIdentity);
        var available = new HashSet<string>(UvLibrary.PathIdentity);
        var directory = game switch
        {
            "lmu" => Path.Combine(root, "Support", "LiveryTemplates"),
            "acr" => Path.Combine(root, "acr", "Content", "LiveryTemplates"),
            "ams2" => Path.Combine(CandidatePaths.DataDirectory, "reiza-templates"),
            "pmr" => Path.Combine(PmrLivery.Resources, "UV-2.4"),
            _ => null
        };
        if (directory != null && Directory.Exists(directory))
        {
            var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 4,
                IgnoreInaccessible = false, AttributesToSkip = FileAttributes.ReparsePoint };
            foreach (var path in Directory.EnumerateFiles(directory, "*", options))
            {
                token.ThrowIfCancellationRequested();
                if (Supported(path)) paths.Add(path);
            }
        }
        var library = UvLibrary.KnownPaths();
        foreach (var path in library.Where(path => Supported(path) && File.Exists(path))) paths.Add(path);
        var identified = new HashSet<string>();
        var optionsLibrary = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 4,
            IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var folder in library.Concat(new[] { workshop.SearchDirectory }.OfType<string>())
            .Where(Directory.Exists).Distinct(UvLibrary.PathIdentity))
            foreach (var path in Directory.EnumerateFiles(folder, "*", optionsLibrary).Take(10000))
            {
                token.ThrowIfCancellationRequested();
                if (Supported(path)) paths.Add(path);
            }
        int covered = 0;
        foreach (var vehicle in vehicles)
        {
            token.ThrowIfCancellationRequested();
            var matches = paths.Where(path => game == "acevo" ? AceEvoGarage.MatchesTemplate(vehicle.Id, path)
                : WorkshopCatalog.MatchesTemplate(vehicle, Path.GetFileNameWithoutExtension(path)));
            if (garage?.Cars.GetValueOrDefault(vehicle.Id) is { } car) matches = matches.Concat(car.Guides)
                .Concat(paths.Where(path=>string.Equals(Path.GetFileName(Path.GetDirectoryName(path)),car.Id,StringComparison.OrdinalIgnoreCase) && AcGarage.IsGuide(path)));
            if (WorkshopCatalog.Find(vehicle, associations) is { } association)
            {
                var preferred = association.Template?.Path;
                matches = matches.Append(preferred != null && File.Exists(preferred) ? preferred : association.Guide.Path);
            }
            var found = matches.Where(File.Exists).ToArray();
            if (found.Length > 0) { covered++; identified.Add(vehicle.Key); }
            available.UnionWith(found);
        }
        int? installed = garage?.Cars.Count;
        if (game == "acevo" && AceEvoGarage.DetectRoot() is { } saves)
            installed = AceEvoGarage.Read(saves).Select(car => car.Model).Distinct().Count();
        return new(vehicles.Length, covered, available.ToArray(), installed,
            vehicles.Where(v=>ReizaWorkshopTemplate.Supports(v) ||
                (v.Game=="acevo" && AceEvoGarage.OfficialFolder(v.Id)!=null)).DistinctBy(v => v.Id).ToArray(), garage, vehicles, identified);
    }

    private static bool Supported(string path) => Path.GetExtension(path).ToLowerInvariant() is ".png" or ".psd" or ".xcf";
}
