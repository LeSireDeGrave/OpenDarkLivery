// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record Ams2Vehicle(string Id, string CatalogId, string Name, string Template, string? OfficialPsdHash = null)
{
    internal static readonly Ams2Vehicle Mercedes = new(Automobilista2Profile.Vehicle, "mercedes-amg-gt3-evo",
        "Mercedes-AMG GT3 Evo", "AMS2_merc_amg_gt3_evo_template");
    internal static readonly Ams2Vehicle McLaren = new("mclaren_720s_gt3_evo", "mclaren-720s-gt3-evo",
        "McLaren 720S GT3 Evo", "AMS2_mclaren_720s_gt3_evo_template",
        "5C85DBE45D59AE42F152C1A108B8F086CC79B5B45B027F6C19632CA3BB1D8735");
    private static readonly Ams2Vehicle[] Supported = [Mercedes, McLaren];
    private static readonly Ams2Vehicle[] KnownTemplates =
    [
        .. Supported,
        new("mclaren_720s_gt3", "mclaren-720s-gt3", "McLaren 720S GT3", "AMS2_mclaren_720s_gt3_template")
    ];

    internal string UserFile => Id + ".xml";
    internal string DistributionFile => Id + "_dist.xml";

    internal bool MatchesId(string id) =>
        id.Equals(Id, StringComparison.OrdinalIgnoreCase) || id.Equals(CatalogId, StringComparison.OrdinalIgnoreCase);

    internal static Ams2Vehicle? Find(string id) => Supported.FirstOrDefault(car => car.MatchesId(id));

    internal static Ams2Vehicle? TemplateOwner(string path)
    {
        var stem = Path.GetFileNameWithoutExtension(path).Replace('-', '_').Replace(' ', '_');
        return KnownTemplates.FirstOrDefault(car => stem.Equals(car.Template, StringComparison.OrdinalIgnoreCase)
            || stem.StartsWith(car.Template + "_", StringComparison.OrdinalIgnoreCase)
            || stem.Equals(car.Id, StringComparison.OrdinalIgnoreCase)
            || stem.StartsWith(car.Id + "_", StringComparison.OrdinalIgnoreCase));
    }
}
