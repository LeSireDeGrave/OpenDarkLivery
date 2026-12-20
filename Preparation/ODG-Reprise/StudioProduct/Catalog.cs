using System;
using System.Linq;
using OpenDarkLivery.Candidate.Services;
namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private static string? StudioKey(WorkshopVehicle vehicle) =>
        StudioRegistry.Entries.FirstOrDefault(e => !e.Standalone && e.Game == vehicle.Game &&
            (e.NativeId.Equals(vehicle.Id, StringComparison.OrdinalIgnoreCase) ||
             e.NativeId.Equals(vehicle.InstalledId, StringComparison.OrdinalIgnoreCase) ||
             e.Key == "formula" && vehicle.Id == "formula_k"))?.Key;

    // The simulator adapter owns membership. StudioKey enriches existing entries only.
    private static CatalogSnapshot StudioCatalog(CatalogSnapshot snapshot)=>snapshot;
}
