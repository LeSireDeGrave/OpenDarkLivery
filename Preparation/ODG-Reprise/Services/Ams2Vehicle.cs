// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record Ams2Vehicle(string Id, string CatalogId, string Name, string Template,
    string? OfficialPsdHash = null, int BodyWidth = 4096, int BodyHeight = 6144,
    bool AcceptObservedSlots = false, int? OfficialGuideScene = null, string? OfficialGuideHash = null,
    int? GuideWidth = null, int? GuideHeight = null, string? Package = null)
{
    internal static readonly Ams2Vehicle Mercedes = new(Automobilista2Profile.Vehicle, "mercedes-amg-gt3-evo",
        "Mercedes-AMG GT3 Evo", "AMS2_merc_amg_gt3_evo_template",
        "0C6AD601B727F5F952D26A8C7FAF766405D6A60F49290A019B9AA70635A6D9B6",
        BodyHeight: 4096, AcceptObservedSlots: true, OfficialGuideScene: 6, GuideWidth: 4096, GuideHeight: 6144);
    internal static readonly Ams2Vehicle McLaren = new("mclaren_720s_gt3_evo", "mclaren-720s-gt3-evo",
        "McLaren 720S GT3 Evo", "AMS2_mclaren_720s_gt3_evo_template",
        "5C85DBE45D59AE42F152C1A108B8F086CC79B5B45B027F6C19632CA3BB1D8735",
        BodyHeight:4096, GuideWidth:4096, GuideHeight:6144, AcceptObservedSlots:true);
    internal static readonly Ams2Vehicle Oreca = new("oreca_07", "oreca-07", "Oreca 07",
        "AMS2_oreca_07_template", "9F1763DEF9A460C189781B0A26E75E9E0F0A64F9E9F4DD486B9E17BA141A1FBA",
        BodyHeight: 4096, AcceptObservedSlots: true, OfficialGuideScene: 5,
        OfficialGuideHash: "6D5848F816492DFF478AD1C901B825543DAD98AC819171A0DB17014130A1B198");
    // The shared BODY atlas and distribution file do not imply shared overrides.
    internal static readonly Ams2Vehicle OrecaGen1 = Oreca with { Id = "oreca_07_g1", CatalogId = "oreca-07-gen1" };
    internal Ams2Vehicle AtlasOwner => this == OrecaGen1 ? Oreca : this;
    private static readonly Ams2Vehicle[] Supported = [Mercedes, McLaren, Oreca, .. ReadOfficialProfiles()];
    private static readonly Ams2Vehicle[] KnownTemplates =
    [
        .. Supported,
        new("mclaren_720s_gt3", "mclaren-720s-gt3", "McLaren 720S GT3", "AMS2_mclaren_720s_gt3_template")
    ];

    internal string UserFile => Id + ".xml";
    internal string DistributionFile => AtlasOwner.Id + "_dist.xml";
    internal (int Width, int Height) AtlasSize => (GuideWidth ?? BodyWidth, GuideHeight ?? BodyHeight);
    internal static IReadOnlyList<Ams2Vehicle> Profiles => Supported;

    internal bool MatchesId(string id) =>
        id.Equals(Id, StringComparison.OrdinalIgnoreCase) || id.Equals(CatalogId, StringComparison.OrdinalIgnoreCase);

    internal static Ams2Vehicle? Find(string id) => OrecaGen1.MatchesId(id) ? OrecaGen1 : Supported.FirstOrDefault(car => car.MatchesId(id));

    internal static Ams2Vehicle? ForProject(Core.LiveryProject project)
    {
        if (Find(project.Vehicle) is { } known) return known;
        if (!project.LevelsPrepared || project.OfficialTemplateHash == null) return null;
        var vehicle = VehicleCatalog.Find("ams2", project.VehicleClass, project.Vehicle);
        if (vehicle?.Car.NativeId is not { Length: > 0 } id || !id.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-'))
            return null;
        var reference = new WorkshopCatalog().Find(WorkshopCatalog.Describe(vehicle));
        if (reference is not { Prepared: true, Template: { } source } || source.Sha256 != project.OfficialTemplateHash ||
            reference.GuideContentKey != project.GuideHash || (project.Width, project.Height) != (reference.Width, reference.Height))
            return null;
        if (WorkshopCatalog.SteamInstallation("ams2") is not { } game) return null;
        var directory = Path.Combine(game.Root, "Vehicles", "Textures", "CustomLiveries", "Overrides", id);
        try
        {
            var size = Ams2SlotCatalog.ReadBodySpec(Path.Combine(directory, id + "_dist.xml"));
            return new(id, vehicle.Car.Id, vehicle.Car.Name, Path.GetFileNameWithoutExtension(source.Path),
                BodyWidth: size.Width, BodyHeight: size.Height, GuideWidth: project.Width, GuideHeight: project.Height,
                AcceptObservedSlots: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    internal static Ams2Vehicle? TemplateOwner(string path)
    {
        var stem = Path.GetFileNameWithoutExtension(path).Replace('-', '_').Replace(' ', '_');
        return KnownTemplates.FirstOrDefault(car => Exact(car.Template) || Exact(car.Id))
            ?? KnownTemplates.OrderByDescending(car => Math.Max(car.Template.Length, car.Id.Length))
                .FirstOrDefault(car => Prefix(car.Template) || Prefix(car.Id));

        bool Exact(string value) => stem.Equals(value.Replace('-', '_').Replace(' ', '_'), StringComparison.OrdinalIgnoreCase);
        bool Prefix(string value) => stem.StartsWith(value.Replace('-', '_').Replace(' ', '_') + "_", StringComparison.OrdinalIgnoreCase);
    }

    private static Ams2Vehicle[] ReadOfficialProfiles()
    {
        using var source = typeof(Ams2Vehicle).Assembly.GetManifestResourceStream("ODL.Ams2BodyProfiles.json")
            ?? throw new InvalidDataException("Catalogue des gabarits Reiza manquant.");
        var profiles = JsonSerializer.Deserialize<Ams2Vehicle[]>(source, new JsonSerializerOptions
            { PropertyNameCaseInsensitive = true }) ?? throw new InvalidDataException("Catalogue Reiza invalide.");
        if (profiles.Select(car => car.CatalogId).Distinct(StringComparer.Ordinal).Count() != profiles.Length
            || profiles.Select(car => car.Id).Distinct(StringComparer.Ordinal).Count() != profiles.Length
            || profiles.Any(car => car.Id.Length == 0 || !car.Id.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-')
                || car.OfficialPsdHash is not { Length: 64 } hash || !hash.All(Uri.IsHexDigit)
                || car.Template.Length == 0 || car.AtlasSize is not (>= 1024 and <= 6144, >= 1024 and <= 6144)
                || car.BodyWidth is not (2048 or 4096) || car.BodyHeight is not (2048 or 4096)
                || !Uri.TryCreate(car.Package, UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps
                || url.Host != "downloads.game-automobilista2.com"))
            throw new InvalidDataException("Spécification de gabarit Reiza invalide.");
        return profiles.Select(car => car with { AcceptObservedSlots = true }).ToArray();
    }
}
