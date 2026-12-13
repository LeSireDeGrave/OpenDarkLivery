// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record CatalogCar(string Id, string Name, string? Manufacturer, string? Model, int? Year,
    string? Generation, string? Conditions, string? Store, string? Source, string? NativeId);

internal sealed record CatalogClass(string Id, string Name, string? Family, string? Source, CatalogCar[] Cars);

internal sealed record CatalogSnapshot(int Schema, string Game, string Version, string AsOf, string Source,
    string? CoverageNote, CatalogClass[] Classes);

internal sealed record CatalogVehicle(CatalogSnapshot Snapshot, CatalogClass Class, CatalogCar Car)
{
    internal string Source => Car.Source ?? Class.Source ?? Snapshot.Source;
}

internal static class VehicleCatalog
{
    private const string Prefix = "ODL.VehicleCatalog.";
    private static readonly Lazy<IReadOnlyDictionary<string, CatalogSnapshot>> Snapshots = new(Load);

    internal static CatalogSnapshot For(string game) => game == "ac" ? AcGarage.Current.Catalog : Snapshots.Value[game];

    internal static CatalogVehicle? Find(string game, string category, string id)
    {
        var snapshot = game == "ac" ? AcGarage.Current.Catalog : Snapshots.Value.GetValueOrDefault(game);
        if (snapshot == null) return null;
        var matches = snapshot.Classes.SelectMany(group => group.Cars
            .Where(car => car.Id == id || car.NativeId == id)
            .Select(car => new CatalogVehicle(snapshot, group, car))).ToArray();
        return matches.FirstOrDefault(item => item.Class.Name == category || item.Class.Id == category)
            ?? (matches.Length == 1 ? matches[0] : null);
    }

    private static IReadOnlyDictionary<string, CatalogSnapshot> Load()
    {
        var assembly = typeof(VehicleCatalog).Assembly;
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        var snapshots = new Dictionary<string, CatalogSnapshot>(StringComparer.Ordinal);
        foreach (var name in assembly.GetManifestResourceNames().Where(name => name.StartsWith(Prefix, StringComparison.Ordinal)))
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            var snapshot = JsonSerializer.Deserialize<CatalogSnapshot>(stream, options);
            if (snapshot is not { Schema: 1, Classes.Length: > 0 }
                || snapshot.Classes.Select(group => group.Id).Distinct(StringComparer.Ordinal).Count() != snapshot.Classes.Length
                || snapshot.Classes.Any(group => group.Cars.Select(car => car.Id).Distinct(StringComparer.Ordinal).Count() != group.Cars.Length))
                throw new InvalidDataException($"Catalogue automobile invalide · {name}");
            snapshots.Add(snapshot.Game, snapshot);
        }
        return snapshots;
    }
}
