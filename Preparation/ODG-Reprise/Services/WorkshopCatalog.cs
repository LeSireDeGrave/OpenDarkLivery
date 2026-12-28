// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record WorkshopVehicle(string Game, string Category, string Id, string Label, string? Template = null,
    int Width = 0, int Height = 0, CatalogVehicle? Reference = null, string? InstalledId = null)
{
    internal bool IsCorvette => Game == "lmu" && Id == WorkshopCatalog.Corvette.Id;
    internal bool IsMercedes => Game == "ams2" && Id == WorkshopCatalog.Mercedes.Id;
    internal bool HasAms2Export => Game == "ams2" && Ams2Vehicle.Find(Id) != null;
    internal bool IsPeugeot => Game == "acr" && Id == "Peugeot306IIMaxi";
    internal bool IsPorscheRsr => InstalledId == WorkshopCatalog.PorscheRsr.InstalledId;
    internal string DisplayCategory => Reference?.Class.Name ?? Category;
    internal string ExportStatus => Game switch
    {
        "acevo" => "Livrée externe · gabarit UV et voiture du garage requis",
        "acr" => "Export DDS BODY disponible · contrôle dans le jeu requis",
        "ac" => "Livrées locales · carrosserie DDS selon le modèle",
        "pmr" => "Paquet de livrée local · parcours validés sur Porsche 911 GT3 Cup (992)",
        "ams2" => HasAms2Export ? "BODY DDS · guide et emplacement à vérifier" : "BODY DDS à vérifier après préparation du guide et lecture du profil XML",
        "iracing" => "Profil TGA conditionnel · dossier et template requis",
        _ => "Profil natif disponible · véhicule non qualifié en jeu"
    };
    internal string Key => Game + "/" + (IsMercedes ? WorkshopCatalog.Mercedes.Category : Game == "acr" ? "Rallye" : Category)
        + "/" + (Game == "ams2" && Id == Ams2Vehicle.McLaren.Id ? Ams2Vehicle.McLaren.CatalogId : Id);
    public override string ToString() => Label;
}

internal sealed record WorkshopAsset(string Path, string Sha256, string Source)
{
    internal static WorkshopAsset Read(string path, string source)
    {
        using var file = File.OpenRead(path);
        return new(System.IO.Path.GetFullPath(path), Convert.ToHexString(SHA256.HashData(file)), source);
    }

    internal bool Matches()
    {
        try { return Read(Path, Source).Sha256 == Sha256; }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }
}

internal sealed record WorkshopResources(WorkshopAsset Guide, string GuideContentKey, int Width, int Height,
    WorkshopAsset? Paint, WorkshopAsset? Regions, WorkshopAsset? Protection, WorkshopAsset? Model,
    bool Prepared, WorkshopAsset? Template = null, WorkshopAsset? Thumbnail = null, string? PaintFolder = null,
    PsdTemplatePart[]? PsdParts = null, LiveryLevels? PsdLevels = null);

internal sealed record SimulatorSurfaceMatch(UvProfileKey Atlas, string ReferenceModelHash, int ReferenceUvSet,
    int? ReferenceMaterial, int DerivedUvSet, VehicleUvCoverage Coverage, bool ReferenceFromLibrary);

internal sealed record PreparedVehicleModel(LiveryModel Binding, string PackageHash, WorkshopAsset Origin,
    VehicleUvQualification? UvQualification = null, SimulatorSurfaceMatch? SurfaceMatch = null)
{
    internal bool IsSurfaceReference => SurfaceMatch == null && (UvQualification != null ||
        Binding.AutoMesh == null && !Binding.DenseReconstruction);
}

internal sealed class WorkshopCatalog
{
    private sealed record Data(int Version, string? SearchDirectory, Dictionary<string, WorkshopResources> Vehicles,
        Dictionary<string, WorkshopAsset>? Models = null, string? ProjectDirectory = null,
        Dictionary<string, PreparedVehicleModel>? PreparedModels = null,
        Dictionary<string, PreparedVehicleModel>? SurfaceReferences = null,
#if ODL_STUDIO_3D
        Dictionary<string, VehicleKnowledge>? Knowledge = null);
#else
        JsonElement? Knowledge = null);
#endif
    private readonly string _path;
    private readonly object _writeGate = new();

    internal WorkshopCatalog(string? dataDirectory = null) =>
        _path = Path.Combine(dataDirectory ?? CandidatePaths.DataDirectory,"workshop-catalog.json");

    internal static readonly WorkshopVehicle Corvette = new("lmu", "LMGT3", "Chevrolet Corvette Z06 LMGT3.R",
        "Chevrolet Corvette Z06 LMGT3.R · WEC", "Template_GT3_CorvetteZ06LMGT3", 4096, 4096);
    internal static readonly WorkshopVehicle Mercedes = new("ams2", "GT3 Gen 2", Automobilista2Profile.Vehicle,
        "Mercedes-AMG GT3 Evo", "AMS2_merc_amg_gt3_evo_template", 4096, 6144);
    internal static readonly WorkshopVehicle PorscheRsr = new("lmu", "GTE", "porsche-911-rsr-19",
        "Porsche 911 RSR-19", "Template_GTE_PorscheRSR", 4096, 4096, InstalledId: "Porsche_911RSR-19_2023");
    internal static readonly WorkshopVehicle PorscheGt3 = new("lmu", "LMGT3", "porsche-911-gt3-r",
        "Porsche 911 GT3 R", "Template_GT3_Porsche911LMGT3R", 4096, 4096, InstalledId: "911GT3R_2024");
    private static readonly string[] PorscheGt3TemplateSuffixes = ["_2025", "_2025_ELMS", "_2026"];
    // Exact stems from Steam's Support/LiveryTemplates. Season variants require an explicit association.
    private static readonly IReadOnlyDictionary<string, string> LmuTemplateStems = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["alpine-a424"] = "Template_HYPER_AlpineA424",
        ["aston-martin-valkyrie"] = "Template_HYPER_AstonMartinValkyrie",
        ["bmw-m-hybrid-v8"] = "Template_HYPER_BMWMHybrid",
        ["cadillac-v-series-r"] = "Template_HYPER_CadillacVSeries",
        ["ferrari-499p"] = "Template_HYPER_Ferrari499P",
        ["genesis-gmr-001"] = "Template_HYPER_GenesisGMR001",
        ["glickenhaus-scg-007"] = "Template_HYPER_GlickenhausSCG007",
        ["isotta-fraschini-tipo-6"] = "Template_HYPER_IsottaFraschiniTipo6",
        ["lamborghini-sc63"] = "Template_HYPER_LamborghiniSC63",
        ["peugeot-9x8"] = "Template_HYPER_Peugeot9x8_2023",
        ["peugeot-9x8-2024"] = "Template_HYPER_Peugeot9x8_2024",
        ["porsche-963"] = "Template_HYPER_Porsche963",
        ["toyota-gr010-hybrid"] = "Template_HYPER_ToyotaGR010",
        ["vanwall-vandervell-680"] = "Template_HYPER_Vanwall680",
        ["ford-mustang-lmgt3"] = "Template_GT3_FordMustangLMGT3",
        ["mclaren-720s-lmgt3-evo"] = "Template_GT3_McLaren720EVO",
        ["mercedes-amg-lmgt3"] = "Template_GT3_MercedesAMG_2025",
        ["bmw-m4-lmgt3"] = "Template_GT3_BMWM4LMGT3",
        ["aston-martin-vantage-amr-lmgt3"] = "Template_GT3_AstonMartinVantage",
        ["ferrari-296-lmgt3"] = "Template_GT3_Ferrari296LMGT3",
        ["lamborghini-huracan-lmgt3-evo2"] = "Template_GT3_LamborghiniHuracan",
        ["lexus-rc-f-lmgt3"] = "Template_GT3_LexusRCF",
        ["Oreca 07 Gibson"] = "Template_LMP2_Oreca07",
        // This WEC PSD contains distinct 2023 and 2024 plate groups. ELMS has its own atlas.
        ["oreca-07-gibson-2024"] = "Template_LMP2_Oreca07",
        ["Oreca 07 ELMS"] = "Template_LMP2_Oreca07_ELMS_2025",
        ["adess-ad25"] = "Template_LMP3_ADESS_AD25",
        ["duqueine-d09"] = "Template_LMP3_Duqueine_D09",
        ["ginetta-g61-lt-p325-evo"] = "Template_LMP3_Ginetta_G61Evo",
        ["ligier-js-p325"] = "Template_LMP3_Ligier_JSP325",
        ["aston-martin-vantage-amr"] = "Template_GTE_AstonMartinVantage",
        ["chevrolet-corvette-c8-r"] = "Template_GTE_CorvetteC8R",
        ["ferrari-488-gte-evo"] = "Template_GTE_Ferrari488"
    };
    internal const string IRacingMazdaId = "mx5 mx52016";
    internal const string IRacingMazdaTemplate = "Mazda MX5 2016";
    internal const string IRacingMazdaPsdHash = "CA1D78CD6E2FE42FB53406344F4AF2D075F5B3A1FC06FD6EE85A36B11868AEF2";
    internal const string IRacingRayId = "raygr22";
    internal const string IRacingRayTemplate = "Ray FF1600";
    internal const string IRacingRayPsdHash = "9E826B30138FA7FD940B84E94FAD63B7FF3F21C3DE33F2653E57EC02AA0F27D2";

    internal static string? IRacingPsdHash(string vehicle) => vehicle switch
    {
        IRacingMazdaId => IRacingMazdaPsdHash, IRacingRayId => IRacingRayPsdHash, _ => null
    };

    internal static Uri? OfficialSource(string game) => game switch
    {
        LibreCorsaProfile.GameId => LibreCorsaProfile.TemplatesSource,
        "pmr" => new("https://gdn.giants-software.com/downloads.php"),
        "lmu" => new("https://guide.lemansultimate.com/hc/en-gb/articles/13211180344719-How-to-Create-Upload-and-Manage-custom-liveries-in-Le-Mans-Ultimate"),
        "ams2" => new("https://forum.reizastudios.com/threads/ams2-user-livery-overrides.14819/"),
        "acr" => new("https://support.505games.com/hc/en/assetto-corsa-rally/articles/assetto-corsa-rally-0-6-update-steam-6"),
        "acevo" => new("https://docs.google.com/document/d/1djiHP4WTgt3l3LT41PaN7xJxW6SI4MMlRRsJNi2y-Ww/edit"),
        "iracing" => new("https://support.iracing.com/support/solutions/articles/31000133480-how-do-i-custom-paint-my-iracing-cars-"),
        _ => null
    };

    internal static Uri? Download(WorkshopVehicle vehicle) => vehicle.HasAms2Export
        ? DownloadReiza(Ams2Vehicle.Find(vehicle.Id)!)
        : vehicle.Game == "iracing" && vehicle.Id == IRacingMazdaId
            ? new("https://ir-core-sites.iracing.com/members/member_images/cars/car_templates/67_template_MX5.zip")
        : vehicle.Game == "iracing" && vehicle.Id == IRacingRayId
            ? new("https://ir-core-sites.iracing.com/members/member_images/cars/car_templates/163_template_GR22.zip")
        : vehicle.Game == "acevo" ? AceEvoGarage.OfficialFolder(vehicle.Id) : null;

    private static Uri DownloadReiza(Ams2Vehicle car) =>
        new(car.Package ?? $"https://downloads.game-automobilista2.com/AMS2/templates/{car.Template}.rar");

    internal WorkshopResources? Find(WorkshopVehicle vehicle)
        => Find(vehicle, Read().Vehicles);

    internal static WorkshopResources? Find(WorkshopVehicle vehicle, IReadOnlyDictionary<string, WorkshopResources> entries)
    {
        var entry = entries.GetValueOrDefault(vehicle.Key);
        if (entry == null && vehicle.Game == "ams2" && Ams2Vehicle.Find(vehicle.Id) is { } car)
            entry = entries.GetValueOrDefault($"{vehicle.Game}/{vehicle.Category}/{car.CatalogId}");
        if (entry == null || KnownTemplateConflict(vehicle, (entry.Template ?? entry.Guide).Path) != null) return null;
        return entry;
    }

    // Keep an explicit, intact association. Rebuild a broken one from one source at a time.
    internal WorkshopResources? ResolveGuide(WorkshopVehicle vehicle, string? installed, AcGarage? garage = null)
    {
        var saved = Find(vehicle);
        bool Recoverable(Exception ex) => ex is IOException or InvalidDataException or UnauthorizedAccessException
            or NotSupportedException or ArgumentException or JsonException;
        try
        {
            var entry = NativeResources(vehicle);
            if (entry != null && entry.Guide.Matches() && entry.Template?.Matches() != false
                && entry.Protection?.Matches() != false && entry.Regions?.Matches() != false
                && entry.PsdParts?.All(part => File.Exists(part.Path)) != false
                && AssociationConflict(vehicle, (entry.Template ?? entry.Guide).Path) == null
                && LiveryTextures.ReadWorkshopGuide(entry.Guide.Path, vehicle).ContentKey == entry.GuideContentKey)
                return entry;
        }
        catch (Exception ex) when (Recoverable(ex)) { }

        var original = saved?.Template?.Matches() == true ? saved.Template.Path : null;
        var official = garage?.Templates(vehicle.Id, null, false) ?? Discover(vehicle, installed, null, includeLibrary: false);
        var local = garage?.Templates(vehicle.Id, SearchDirectory, true) ?? Discover(vehicle, null, SearchDirectory);
        foreach (var path in official.Append(original).Concat(local).OfType<string>().Distinct(UvLibrary.PathIdentity))
        {
            if (path != original && vehicle.Game is not ("acevo" or "ac") &&
                !MatchesTemplate(vehicle, Path.GetFileNameWithoutExtension(path))) continue;
            try
            {
                if (AssociationConflict(vehicle, path) != null) continue;
                using var guard = File.OpenRead(path);
                var source = WorkshopAsset.Read(path, "Gabarit associé");
                PsdTemplateResult? result = null;
                var format = Path.GetExtension(path).ToLowerInvariant();
                if (format == ".psd")
                {
                    ValidateLmuPsd(vehicle, path);
                    if (vehicle.Game == "acevo") AceEvoGarage.ValidateTemplate(vehicle.Id, path);
                    result = NativeWorkshopPsd.Prepare(vehicle, path);
                }
                else if (format == ".xcf")
                {
                    var art = LayeredArtwork.Read(path);
                    if (XcfWorkshopTemplate.FindGuide(art) is not { } layer) continue;
                    result = XcfWorkshopTemplate.Prepare(vehicle, source, art, layer);
                }
                else if (format != ".png") continue;
                var guide = WorkshopAsset.Read(result?.Guide ?? path, $"Guide reconstruit · {Path.GetFileName(path)}");
                var pixels = LiveryTextures.ReadWorkshopGuide(guide.Path, vehicle);
                WorkshopAsset? Asset(string? file) => file == null ? null : WorkshopAsset.Read(file, guide.Source);
                return new(guide, pixels.ContentKey, pixels.Width, pixels.Height, null, Asset(result?.Regions),
                    Asset(result?.Protection), null, result?.TemplatePrepared == true, result == null ? null : source,
                    saved?.Thumbnail, saved?.PaintFolder, result?.Parts, result?.Levels);
            }
            catch (Exception ex) when (Recoverable(ex)) { }
        }
        return null;
    }

    internal WorkshopResources? NativeResources(WorkshopVehicle vehicle)
    {
        var entry = Find(vehicle);
        if (entry?.Template is not { } original || vehicle.Game != "ams2" ||
            Ams2Vehicle.Find(vehicle.Id) is not { OfficialGuideScene: int scene } car ||
            original.Sha256 != car.OfficialPsdHash || !original.Matches() || !entry.Guide.Matches()) return entry;
        var native = NativeWorkshopPsd.Prepare(vehicle, original.Path, scene);
        if (!native.TemplatePrepared) return entry;
        if (entry.Prepared && entry.Guide.Path == native.Guide && (entry.Width, entry.Height) == car.AtlasSize) return entry;
        var guide = LiveryTextures.ReadWorkshopGuide(native.Guide, true);
        // Preserve a personally selected UV layer. Only the old BODY derivative may be promoted.
        var old = LiveryTextures.ReadWorkshopGuide(entry.Guide.Path, true);
        if (!ResourceRecovery.SamePixels(old, guide) && !ResourceRecovery.LegacyBodyMatches(old, guide) &&
            !(NativeWorkshopPsd.LegacyBodyGuide(vehicle, original.Path) is { } legacy && ResourceRecovery.SamePixels(old, legacy))) return entry;
        var protection = entry.Protection;
        if (native.Protection != null)
        {
            var required = LiveryTextures.ReadPng(native.Protection);
            if (protection != null && (!protection.Matches() ||
                !(ResourceRecovery.SamePixels(LiveryTextures.ReadPng(protection.Path), required) ||
                  ResourceRecovery.LegacyBodyMatches(LiveryTextures.ReadPng(protection.Path), required)))) return entry;
            protection = WorkshopAsset.Read(native.Protection, "Protection BODY Reiza");
        }
        var result = entry with { Guide = WorkshopAsset.Read(native.Guide, "Guide BODY dérivé du PSD officiel Reiza"),
            GuideContentKey = guide.ContentKey, Width = guide.Width, Height = guide.Height, Protection = protection,
            Prepared = true, Model = entry.GuideContentKey == guide.ContentKey ? entry.Model : null };
        lock (_writeGate)
        {
            var latest = Find(vehicle);
            if (latest == null || JsonSerializer.Serialize(latest) != JsonSerializer.Serialize(entry)) return latest;
            Save(vehicle, result, preserveModel: true);
        }
        return result;
    }
    internal string? AssociationConflict(WorkshopVehicle vehicle, string path)
    {
        if (KnownTemplateConflict(vehicle, path) is { } conflict) return conflict;
        var owners = KnownVehicles.Where(item =>
            string.Equals(item.Value.Guide.Path, path, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(item.Value.Template?.Path, path, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (owners.Length == 0) return null;
        foreach (var owner in owners)
        {
            var key = owner.Key.Split('/', 3);
            if (key.Length == 3 && Resolve(key[0], key[1], key[2]).Key == vehicle.Key &&
                KnownTemplateConflict(vehicle, (owner.Value.Template ?? owner.Value.Guide).Path) == null) return null;
        }
        return "Cette ressource est associée à " + owners[0].Key + ". Choisissez le gabarit correspondant à " + vehicle.Label + ".";
    }

    internal string? SearchDirectory => Read().SearchDirectory;
    internal string? ProjectDirectory => Read().ProjectDirectory;
    internal IReadOnlyDictionary<string, WorkshopResources> KnownVehicles => Read().Vehicles;
    internal IReadOnlyDictionary<string, WorkshopAsset> KnownModels => Read().Models ?? new(StringComparer.Ordinal);
    internal IReadOnlyDictionary<string, PreparedVehicleModel> KnownPreparedModels => Read().PreparedModels ?? new(StringComparer.Ordinal);
#if ODL_STUDIO_3D
    internal VehicleKnowledge? FindKnowledge(WorkshopVehicle vehicle) => ResolveKnowledge(vehicle, Read());

    private static VehicleKnowledge? ResolveKnowledge(WorkshopVehicle vehicle, Data data)
    {
        var shipped = VehicleKnowledgeCatalog.Find(vehicle);
        var local = data.Knowledge?.GetValueOrDefault(KnowledgeKey(vehicle));
        if (local == null) return shipped;
        var merged = shipped?.Merge(local) ?? local;
        try { merged.Validate(); }
        catch (InvalidDataException) { return shipped; }
        return merged;
    }

    internal void SaveKnowledge(WorkshopVehicle vehicle, VehicleKnowledge addition)
    {
        var id = VehicleKnowledgeCatalog.Id(vehicle);
        if (addition.Game != vehicle.Game || addition.Vehicle != id)
            throw new InvalidDataException("La fiche ne correspond pas au véhicule du catalogue.");
        lock (_writeGate)
        {
            var data = Read(strict: true);
            var local = data.Knowledge ?? new(StringComparer.Ordinal);
            var key = KnowledgeKey(vehicle);
            var merged = local.GetValueOrDefault(key)?.Merge(addition) ?? addition;
            (VehicleKnowledgeCatalog.Find(vehicle)?.Merge(merged) ?? merged).Validate();
            local[key] = merged;
            Write(data with { Knowledge = local });
        }
    }

    private static string KnowledgeKey(WorkshopVehicle vehicle) => $"{vehicle.Game}/{VehicleKnowledgeCatalog.Id(vehicle)}";
#endif

    internal void SetSearchDirectory(string directory) { lock (_writeGate) Write(Read() with { SearchDirectory = directory }); }
    internal void SetProjectDirectory(string directory) { lock (_writeGate) Write(Read() with { ProjectDirectory = directory }); }
    internal void Save(WorkshopVehicle vehicle, WorkshopResources entry, bool preserveModel = false)
    {
        lock (_writeGate)
        {
            if (KnownTemplateConflict(vehicle, (entry.Template ?? entry.Guide).Path) is { } conflict)
                throw new InvalidDataException(conflict);
            var data = Read();
            if (preserveModel && data.Vehicles.GetValueOrDefault(vehicle.Key) is { Model: { } model } previous)
            {
                if (previous.GuideContentKey == entry.GuideContentKey) entry = entry with { Model = model };
                else
                {
                    var models = data.Models ?? new(StringComparer.Ordinal);
                    models.TryAdd($"{vehicle.Key}/{previous.GuideContentKey}/{model.Sha256}", model);
                    data = data with { Models = models };
                }
            }
            if (vehicle.Game == "ams2" && Ams2Vehicle.Find(vehicle.Id) is { } body)
            {
                var oldKey = $"{vehicle.Game}/{vehicle.Category}/{body.CatalogId}";
                if (oldKey != vehicle.Key && data.Vehicles.TryGetValue(oldKey, out var previousEntry) &&
                    previousEntry.Template?.Sha256 == entry.Template?.Sha256)
                {
                    if (previousEntry.Model is { } oldModel && previousEntry.GuideContentKey != entry.GuideContentKey)
                    {
                        var models = data.Models ?? new(StringComparer.Ordinal);
                        models.TryAdd($"{oldKey}/{previousEntry.GuideContentKey}/{oldModel.Sha256}", oldModel);
                        data = data with { Models = models };
                    }
                    data.Vehicles.Remove(oldKey);
                }
            }
            data.Vehicles[vehicle.Key] = entry;
            Write(data);
        }
    }

    internal WorkshopAsset? FindModel(LiveryProject project)
    {
        if (project.Model is not { } model || !model.UvConfirmed && model.UvSet == null) return null;
        var data = Read();
        if (data.Models?.GetValueOrDefault(ModelKey(project)) is { } registered) return registered;
        var resources = data.Vehicles.GetValueOrDefault(Resolve(project.Game, project.VehicleClass, project.Vehicle).Key);
        return resources?.GuideContentKey == project.GuideHash && resources.Model?.Sha256 == model.Sha256
            ? resources.Model : null;
    }

    internal void SaveModel(LiveryProject project, WorkshopAsset asset)
    {
        lock (_writeGate)
        {
            var data = Read();
            var models = data.Models ?? new(StringComparer.Ordinal);
            models[ModelKey(project)] = asset;
            Write(data with { Models = models });
        }
    }

    internal void SavePreparedModel(LiveryProject project, OdlAttachment package, WorkshopAsset origin,
        VehicleUvQualification? uvQualification = null, SimulatorSurfaceMatch? surfaceMatch = null)
    {
        if (project.Game == "studio3d" || project.Model is not { UvConfirmed: true, UvSet: not null } binding)
            throw new InvalidDataException("Le modèle doit être vérifié contre l’atlas d’un véhicule.");
        if (uvQualification is { } proof && (!UvProfileKey.For(project,(project.Width,project.Height)).Matches(proof.Plan.Atlas)
            || binding.Material != proof.Plan.Material || proof.ControlledIslands != proof.TotalIslands))
            throw new InvalidDataException("Les contrôles UV ne correspondent pas au véhicule ou à son gabarit.");
        var atlas = UvProfileKey.For(project, (project.Width, project.Height));
        if (surfaceMatch != null && (!atlas.Matches(surfaceMatch.Atlas) || binding.UvSet != surfaceMatch.DerivedUvSet))
            throw new InvalidDataException("Le transfert surfacique vise un autre gabarit ou un autre canal UV.");
        var digest = Convert.ToHexString(SHA256.HashData(package.Bytes));
        var file = ModelPackagePath(digest);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var pending = file + "." + Guid.NewGuid().ToString("N");
        lock (_writeGate)
        {
            try
            {
                if (!File.Exists(file) || WorkshopAsset.Read(file, origin.Source).Sha256 != digest)
                {
                    File.WriteAllBytes(pending, package.Bytes);
                    File.Move(pending, file, overwrite: true);
                }
                var data = Read();
                var prepared = data.PreparedModels ?? new(StringComparer.Ordinal);
                var key = VehicleAtlasKey(project);
                var next = new PreparedVehicleModel(binding, digest, origin, uvQualification, surfaceMatch);
                var references = data.SurfaceReferences;
                if (next.IsSurfaceReference)
                    references?.Remove(key);
                else if (prepared.GetValueOrDefault(key) is { IsSurfaceReference: true } previous)
                    (references ??= new(StringComparer.Ordinal))[key] = previous;
                prepared[key] = next;
                Write(data with { PreparedModels = prepared, SurfaceReferences = references });
            }
            finally { File.Delete(pending); }
        }
    }

    internal PreparedVehicleModel? FindPreparedModel(LiveryProject project) => project.Game == "studio3d" ? null
        : Read().PreparedModels?.GetValueOrDefault(VehicleAtlasKey(project));

    internal PreparedVehicleModel? FindSurfaceReference(LiveryProject project)
    {
        if (project.Game is "studio3d" or LibreCorsaProfile.GameId) return null;
        var data = Read();
        var key = VehicleAtlasKey(project);
        var active = data.PreparedModels?.GetValueOrDefault(key);
        return active is { IsSurfaceReference: true } ? active : data.SurfaceReferences?.GetValueOrDefault(key);
    }

    internal (LiveryObjMesh Mesh, OdlAttachment Package) LoadPreparedModel(PreparedVehicleModel prepared)
    {
        if (prepared.PackageHash is not { Length: 64 } digest || !digest.All(Uri.IsHexDigit)
            || prepared.Binding is not { UvConfirmed: true, UvSet: int uv })
            throw new InvalidDataException("La référence du modèle préparé est invalide.");
        var path = ModelPackagePath(digest);
        if (!File.Exists(path)) throw new FileNotFoundException("Le fichier du modèle préparé est absent.");
        var length = new FileInfo(path).Length;
        if (length <= 0 || length > Array.MaxLength)
            throw new InvalidDataException("Le modèle préparé dépasse la taille d’un tampon .NET.");
        using var memory = RasterMemoryBudget.Reserve(length);
        var bytes = File.ReadAllBytes(path);
        if (!SHA256.HashData(bytes).AsSpan().SequenceEqual(Convert.FromHexString(digest)))
            throw new InvalidDataException("Le modèle préparé a été modifié. Réimportez sa source autorisée.");
        var package = new OdlAttachment(bytes);
        var mesh = StudioModel.ReadBundle(package).Mesh(uv, prepared.Binding.Material, true);
        if (!mesh.HasActiveUvs || mesh.Sha256 != prepared.Binding.Sha256)
            throw new InvalidDataException("La carte UV du modèle préparé ne correspond plus à la référence.");
        return (mesh, package);
    }

    private string ModelPackagePath(string hash) => Path.Combine(Path.GetDirectoryName(_path)!, "vehicle-models", hash + ".odx");

    private static string VehicleAtlasKey(LiveryProject project) => VehicleAtlasKey(
        Resolve(project.Game, project.VehicleClass, project.Vehicle), project.GuideHash, project.Width, project.Height);

    internal static string VehicleAtlasKey(WorkshopVehicle vehicle, string guideHash, int width, int height) =>
        $"{vehicle.Key}/{guideHash.ToUpperInvariant()}/{width}x{height}";

    internal bool IsPreparedModelAvailable(PreparedVehicleModel? model) => model?.PackageHash is { Length: 64 } digest
        && digest.All(Uri.IsHexDigit) && File.Exists(ModelPackagePath(digest));

    internal static WorkshopAsset? UniqueModel(IReadOnlyDictionary<string, WorkshopAsset> models,
        WorkshopVehicle vehicle, string guideHash)
    {
        var prefix = $"{vehicle.Key}/{guideHash}/";
        var available = models.Where(pair => pair.Key.StartsWith(prefix, StringComparison.Ordinal)
            && File.Exists(pair.Value.Path)).Select(pair => pair.Value).Take(2).ToArray();
        return available.Length == 1 ? available[0] : null;
    }

    private static string ModelKey(LiveryProject project) =>
        Resolve(project.Game, project.VehicleClass, project.Vehicle).Key + "/" + project.GuideHash + "/" + project.Model?.Sha256;

    internal static WorkshopVehicle Resolve(string game, string category, string id)
    {
        if (game == LibreCorsaProfile.GameId && LibreCorsaProfile.Templates.FirstOrDefault(template => template.Car == id) is { } libreCorsa)
            return new(game, category, id, libreCorsa.Label, Width: LibreCorsaProfile.AtlasSize, Height: LibreCorsaProfile.AtlasSize);
        if (game == "ams2" && Ams2Vehicle.Find(id) is { } ams2) id = ams2.CatalogId;
        if (game == "lmu")
        {
            if (id.Equals(PorscheRsr.InstalledId, StringComparison.OrdinalIgnoreCase)) id = PorscheRsr.Id;
            if (id.Equals(PorscheGt3.InstalledId, StringComparison.OrdinalIgnoreCase)) id = PorscheGt3.Id;
        }
        if (VehicleCatalog.Find(game, category, id) is { } reference) return Describe(reference);
        return TechnicalVehicle(game, category, id, id);
    }

    internal static WorkshopVehicle Describe(CatalogVehicle reference)
    {
        var car = reference.Car;
        var id = car.NativeId ?? car.Id;
        if (reference.Snapshot.Game == "ams2" && Ams2Vehicle.Find(id) == null) id = car.Id;
        return TechnicalVehicle(reference.Snapshot.Game, reference.Class.Name, id, car.Name)
            with { Reference = reference, Label = car.Name };
    }

    private static WorkshopVehicle TechnicalVehicle(string game, string category, string id, string label)
    {
        if (game == Corvette.Game && id == Corvette.Id) return Corvette;
        if (game == "ac") return new(game, category, id, label, id);
        if (game == "pmr") return new(game, category, id, label, PmrLivery.TemplateStem(id), 4096, 4096);
        if (game == "ams2" && Ams2Vehicle.Find(id) is { } ams2)
            return ams2 == Ams2Vehicle.Mercedes ? Mercedes : new(game, category, ams2.Id, ams2.Name,
                ams2.Template, ams2.AtlasSize.Width, ams2.AtlasSize.Height);
        if (game == "lmu" && (id == PorscheRsr.Id || id == PorscheRsr.Label))
            return PorscheRsr with { Id = id };
        if (game == "lmu" && (id == PorscheGt3.Id || id == PorscheGt3.Label || id == "Porsche 911 GT3 R LMGT3"))
            return PorscheGt3 with { Id = id };
        if (game == "lmu" && LmuTemplateStems.TryGetValue(id, out var lmuTemplate))
            return new(game, category, id, label, lmuTemplate, 4096, 4096);
        if (game == "acr" && AssettoCorsaRallyProfile.Vehicles.Contains(id, StringComparer.Ordinal))
            return new(game, category, id, label, id + "_Body", 4096, 4096);
        if (game == "iracing" && id == IRacingMazdaId)
            return new(game, category, id, label, IRacingMazdaTemplate, 2048, 2048);
        if (game == "iracing" && id == IRacingRayId)
            return new(game, category, id, label, IRacingRayTemplate, 2048, 2048);
        if (game == "acevo" && AceEvoGarage.TemplateFolder(id) is { } evo)
            return id == AceEvoGarage.PorscheCatalogId
                ? new(game, category, id, label, evo, 4096, 4096)
                : new(game, category, id, label, evo);
        return new(game, category, id, label);
    }

    internal static bool MatchesTemplate(WorkshopVehicle vehicle, string stem) => vehicle.Template is { } template
        && (stem.Equals(template, StringComparison.OrdinalIgnoreCase)
            || (vehicle.InstalledId == PorscheGt3.InstalledId && PorscheGt3TemplateSuffixes.Any(suffix =>
                stem.Equals(template + suffix, StringComparison.OrdinalIgnoreCase))));

    internal static string? LmuTemplateConflict(WorkshopVehicle vehicle, string template)
    {
        if (vehicle.Game != "lmu") return null;
        var stem = Path.GetFileNameWithoutExtension(template);
        var owners = LmuTemplateOwners(stem).ToArray();
        return owners.Length != 0 && !owners.Any(owner => SameLmuVehicle(owner, vehicle))
            ? TemplateConflict(vehicle, owners[0], template)
            : null;
    }

    private static IEnumerable<WorkshopVehicle> LmuTemplateOwners(string stem)
    {
        foreach (var car in new[] { Corvette, PorscheRsr, PorscheGt3 })
            if (MatchesTemplate(car, stem)) yield return car;
        foreach (var (id, name) in LmuTemplateStems)
            if (stem.Equals(name, StringComparison.OrdinalIgnoreCase)) yield return Resolve("lmu", "", id);
    }

    private static bool SameLmuVehicle(WorkshopVehicle first, WorkshopVehicle second) =>
        string.Equals(first.InstalledId ?? first.Id, second.InstalledId ?? second.Id, StringComparison.OrdinalIgnoreCase);

    internal static string? Ams2TemplateConflict(WorkshopVehicle vehicle, string template) =>
        vehicle.Game == "ams2" && Ams2Vehicle.TemplateOwner(template) is { } owner && !owner.MatchesId(vehicle.Id)
        && Ams2Vehicle.Find(vehicle.Id)?.AtlasOwner != owner
            ? $"Le template « {Path.GetFileName(template)} » appartient à la {owner.Name}. Véhicule sélectionné : {vehicle.Label}."
            : null;

    internal static string? KnownTemplateConflict(WorkshopVehicle vehicle, string template) =>
        (vehicle.Game != "ams2" && (Path.GetFileName(template).StartsWith("AMS2_", StringComparison.OrdinalIgnoreCase)
            || Ams2Vehicle.Profiles.Any(body => body.OfficialPsdHash != null && string.Equals(Path.GetFileNameWithoutExtension(template), body.Template, StringComparison.OrdinalIgnoreCase)))
            ? "Gabarit AMS2 associé à un autre simulateur. Sélectionnez le gabarit du véhicule dans " + vehicle.Game + "." : null)
        ?? (vehicle.Game != "lmu" && LmuTemplateOwners(Path.GetFileNameWithoutExtension(template)).Any()
            ? "Gabarit LMU associé à un autre simulateur. Sélectionnez le gabarit de ce véhicule." : null)
        ?? LmuTemplateConflict(vehicle, template) ?? Ams2TemplateConflict(vehicle, template) ?? RallyTemplateConflict(vehicle, template)
        ?? IRacingTemplateConflict(vehicle, template);

    internal static string? IRacingTemplateConflict(WorkshopVehicle vehicle, string path, string? hash = null)
    {
        if (vehicle.Game != "iracing") return null;
        var stem = Path.GetFileNameWithoutExtension(path);
        var owner = stem.Equals(IRacingMazdaTemplate, StringComparison.OrdinalIgnoreCase) || hash == IRacingMazdaPsdHash
            ? IRacingMazdaId : stem.Equals(IRacingRayTemplate, StringComparison.OrdinalIgnoreCase) || hash == IRacingRayPsdHash
                ? IRacingRayId : null;
        return owner != null && owner != vehicle.Id
            ? TemplateConflict(vehicle, Resolve(vehicle.Game, "", owner), path) : null;
    }

    private static string? RallyTemplateConflict(WorkshopVehicle vehicle, string template)
    {
        if (vehicle.Game != "acr") return null;
        var stem = Path.GetFileNameWithoutExtension(template);
        var owner = AssettoCorsaRallyProfile.Vehicles.FirstOrDefault(id =>
            stem.Equals(id + "_Body", StringComparison.OrdinalIgnoreCase));
        return owner != null && !string.Equals(owner, vehicle.Id, StringComparison.OrdinalIgnoreCase)
            ? TemplateConflict(vehicle, Resolve(vehicle.Game, "", owner), template) : null;
    }

    internal static void ValidateLmuPsd(WorkshopVehicle vehicle, string path, string? installedRoot = null)
    {
        if (vehicle.Game != "lmu") return;
        if (LmuTemplateConflict(vehicle, path) is { } conflict) throw new InvalidDataException(conflict);
        var root = installedRoot ?? InstalledRoot(LiveryGames.Get("lmu"));
        if (root == null) return;
        var directory = Path.Combine(root, "Support", "LiveryTemplates");
        if (!Directory.Exists(directory)) return;

        var length = new FileInfo(path).Length;
        string? hash = null;
        foreach (var official in Directory.EnumerateFiles(directory, "*.psd")
            .Where(file => new FileInfo(file).Length == length))
        {
            var owners = LmuTemplateOwners(Path.GetFileNameWithoutExtension(official)).ToArray();
            if (owners.Length == 0 || owners.Any(owner => SameLmuVehicle(owner, vehicle))) continue;
            hash ??= WorkshopAsset.Read(path, "PSD").Sha256;
            if (WorkshopAsset.Read(official, "Studio 397").Sha256 == hash)
                throw new InvalidDataException(TemplateConflict(vehicle, owners[0], path));
        }
    }

    internal static bool IsInstalledLmuTemplate(WorkshopVehicle vehicle, string path)
    {
        if (vehicle.Game != "lmu" || !MatchesTemplate(vehicle, Path.GetFileNameWithoutExtension(path))
            || InstalledRoot(LiveryGames.Get("lmu")) is not { } root) return false;
        var directory = Path.Combine(root, "Support", "LiveryTemplates");
        var original = Path.Combine(directory, Path.GetFileName(path));
        if (!File.Exists(original) || new FileInfo(original).Length != new FileInfo(path).Length) return false;
        return Path.GetFullPath(original).Equals(Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase)
            || WorkshopAsset.Read(original, "Steam").Sha256 == WorkshopAsset.Read(path, "PSD").Sha256;
    }

    private static string TemplateConflict(WorkshopVehicle vehicle, WorkshopVehicle owner, string path) =>
        $"Le gabarit {Path.GetFileName(path)} correspond à {owner.Label} ({owner.Category}). "
        + $"Véhicule sélectionné · {vehicle.Label} ({vehicle.DisplayCategory}).";

    internal static string? InstalledRoot(LiveryGameProfile profile)
    {
        if (Avalonia.Application.Current is App app && app.FirstRun?.Roots?.GetValueOrDefault(profile.Id) is { } saved
            && IsInstallation(profile.Id, saved)) return saved;
        if (profile.Id == "iracing") return profile.DetectRoot();
        return SteamInstallation(profile.Id)?.Root;
    }

    internal static bool IsInstallation(string game, string path) =>
        Path.IsPathFullyQualified(path) && (game == "iracing" ? Directory.Exists(Path.Combine(path, "paint"))
            : SteamApp(game) is { } app && File.Exists(Path.Combine(path, app.Executable)));

    internal static (string Root, string Build)? SteamInstallation(string game)
        => SteamApp(game) is { } app ? SteamInstallation(app) : null;

    internal static (string Root, string Build)? Ams2DedicatedServer() =>
        SteamInstallation(("1338040", "DedicatedServerCmd.exe"));

    private static (string Root, string Build)? SteamInstallation((string AppId, string Executable) app)
    {
        if (!OperatingSystem.IsWindows()) return null;
        var (appId, executable) = app;
        var steam = SteamRoot();
        var libraries = new List<string> { steam };
        var config = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
        try
        {
            if (File.Exists(config) && new FileInfo(config).Length < 1024 * 1024)
                foreach (Match match in Regex.Matches(File.ReadAllText(config), """(?m)^\s*"path"\s*"([^"]+)"\s*$"""))
                    libraries.Add(match.Groups[1].Value.Replace(@"\\", @"\", StringComparison.Ordinal));
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        foreach (var library in libraries.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var steamApps = Path.Combine(library, "steamapps");
            try
            {
                var manifest = new FileInfo(Path.Combine(steamApps, $"appmanifest_{appId}.acf"));
                if (!manifest.Exists || manifest.Length > 1024 * 1024) continue;
                var data = File.ReadAllText(manifest.FullName);
                var folder = Field("installdir");
                var build = Field("buildid");
                if (Field("appid") != appId || string.IsNullOrWhiteSpace(folder) || folder is "." or ".."
                    || folder.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
                    || build.Length == 0 || !build.All(char.IsAsciiDigit))
                    continue;
                var root = Path.Combine(steamApps, "common", folder);
                if (File.Exists(Path.Combine(root, executable))) return (root, build);

                string Field(string key) => Regex.Match(data, "^\\s*\"" + key + "\"\\s+\"([^\"]*)\"\\s*$",
                    RegexOptions.Multiline | RegexOptions.IgnoreCase).Groups[1].Value;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return null;
    }

    internal const string Ams2ShowLiveryIds = "-showLiveryIDs";

    private static (string AppId, string Executable)? SteamApp(string game) => game switch
    {
        "lmu" => ("2399420", "Le Mans Ultimate.exe"),
        "ac" => ("244210", "acs.exe"),
        "pmr" => ("299970", "ProjectMotorRacing.exe"),
        "ams2" => ("1066890", "AMS2.exe"),
        "acr" => ("3917090", Path.Combine("acr", "Binaries", "Win64", "acr.exe")),
        "acevo" => ("3058630", "AssettoCorsaEVO.exe"),
        _ => null
    };

    [SupportedOSPlatform("windows")]
    private static string SteamRoot() =>
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam");

    internal static void LaunchSteamGame(string game, bool showAms2LiveryIds = false)
    {
        if (showAms2LiveryIds && game != "ams2") throw new ArgumentException("Option réservée à AMS2.", nameof(game));
        if (!OperatingSystem.IsWindows() || SteamApp(game) is not { } app || SteamInstallation(game) == null)
            throw new IOException("Installation Steam introuvable. Ouvrez le jeu depuis votre bibliothèque Steam.");
        if (showAms2LiveryIds && Ams2SlotCatalog.IsGameRunning())
            throw new IOException("Quittez AMS2, puis relancez-le avec les identifiants.");
        var executable = Path.Combine(SteamRoot(), "steam.exe");
        if (!File.Exists(executable)) throw new IOException("Ouvrez Steam et lancez le jeu depuis votre bibliothèque.");
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true };
        start.ArgumentList.Add("-applaunch");
        start.ArgumentList.Add(app.AppId);
        if (showAms2LiveryIds) start.ArgumentList.Add(Ams2ShowLiveryIds);
        using var launched = Process.Start(start) ?? throw new IOException("Steam n’a pas pu être lancé.");
    }

    internal static string[] Discover(WorkshopVehicle vehicle, string? installed, string? userDirectory, bool includeLibrary = true)
    {
        if (vehicle.Game == "ac") return AcGarage.Current.Templates(vehicle.Id, userDirectory, includeLibrary);
        if (vehicle.Template == null) return [];
        var roots = new List<string>();
        if (vehicle.Game == "ams2" && Ams2Vehicle.Find(vehicle.Id)?.OfficialPsdHash is { } templateHash)
            roots.Add(Path.Combine(CandidatePaths.DataDirectory, "reiza-templates", templateHash));
        if (vehicle.Game == "pmr" && vehicle.Template != null)
        {
            roots.Add(Path.Combine(PmrLivery.Resources, "UV-2.4"));
        }
        if (installed != null)
        {
            if (vehicle.Game == "lmu") roots.Add(Path.Combine(installed, "Support", "LiveryTemplates"));
            if (vehicle.Game == "acr" && AssettoCorsaRallyProfile.Vehicles.Contains(vehicle.Id, StringComparer.Ordinal))
                roots.Add(Path.Combine(installed, "acr", "Content", "LiveryTemplates", vehicle.Id));
        }
        if (userDirectory != null) roots.Add(userDirectory);
        var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 4,
            IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        var indexed = includeLibrary ? UvLibrary.KnownPaths() : Array.Empty<string>();
        roots.AddRange(indexed.Where(Directory.Exists));
        return roots.Distinct(StringComparer.OrdinalIgnoreCase).Where(Directory.Exists)
            .SelectMany(root => Directory.EnumerateFiles(root, "*", options).Take(10000))
            .Concat(indexed.Where(File.Exists))
            .Where(file => (vehicle.Game == "acevo" ? AceEvoGarage.MatchesTemplate(vehicle.Id, file)
                : MatchesTemplate(vehicle, Path.GetFileNameWithoutExtension(file)))
                && Path.GetExtension(file).ToLowerInvariant() is ".psd" or ".xcf" or ".png")
            .Distinct(UvLibrary.PathIdentity).OrderBy(path => string.Equals(Path.GetExtension(path), ".png", StringComparison.OrdinalIgnoreCase) != (vehicle.Game == "pmr")).ToArray();
    }

    internal static (int Width, int Height) PngDimensions(string path)
    {
        using var file = File.OpenRead(path);
        Span<byte> header = stackalloc byte[24];
        file.ReadExactly(header);
        if (!header.Slice(12, 4).SequenceEqual("IHDR"u8))
            throw new InvalidDataException("En-tête PNG invalide.");
        return (BinaryPrimitives.ReadInt32BigEndian(header[16..20]), BinaryPrimitives.ReadInt32BigEndian(header[20..24]));
    }

    private Data Read(bool strict = false)
    {
        try
        {
            if (File.Exists(_path))
            {
                using var catalog = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                if (JsonSerializer.Deserialize<Data>(catalog) is { Version: 1, Vehicles: not null } data) return data;
                if (strict) throw new InvalidDataException("La version du catalogue local ne permet pas cet enregistrement.");
            }
        }
        catch (JsonException) when (!strict) { }
        catch (IOException) when (!strict) { }
        catch (UnauthorizedAccessException) when (!strict) { }
        return new(1, null, new(StringComparer.Ordinal));
    }

    private void Write(Data data)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temp = _path + "." + Guid.NewGuid().ToString("N");
        try { File.WriteAllText(temp, JsonSerializer.Serialize(data)); File.Move(temp, _path, overwrite: true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
