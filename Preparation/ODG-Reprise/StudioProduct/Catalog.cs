using System;
using System.Linq;
using OpenDarkLivery.Candidate.Services;
namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private static string? StudioKey(WorkshopVehicle vehicle) =>
        StudioRegistry.Entries.FirstOrDefault(e => e.Game == vehicle.Game &&
            (e.NativeId.Equals(vehicle.Id, StringComparison.OrdinalIgnoreCase) ||
             e.NativeId.Equals(vehicle.InstalledId, StringComparison.OrdinalIgnoreCase) ||
             e.Key == "formula" && vehicle.Id == "formula_k"))?.Key;

    private static CatalogSnapshot StudioCatalog(CatalogSnapshot snapshot)
    {
        var ids = snapshot.Classes.SelectMany(c => c.Cars).Select(c => c.NativeId ?? c.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var cars = StudioRegistry.Entries.Where(e => e.Game == snapshot.Game && !ids.Contains(e.NativeId) &&
            (e.Key != "formula" || !ids.Contains("formula_k")))
            .Select(e => new CatalogCar(e.NativeId, e.Label, e.Manufacturer, e.Label, e.Year,
                null, null, null, e.Provenance, e.NativeId)).ToArray();
        return cars.Length == 0 ? snapshot : snapshot with
        {
            Classes = [..snapshot.Classes, new CatalogClass("odl-studio-local", "Modèles locaux",
                snapshot.Classes.FirstOrDefault()?.Family, "Studio 3D", cars)]
        };
    }
}
