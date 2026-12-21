// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal static class LiveryInstallationPreflight
{
    // Reuse a previous verification only for the same embedded resources and
    // vehicle profile. A filename or a matching resolution alone proves nothing.
    internal static LiveryProject? FromRegisteredResources(LiveryProject project, LiveryGameProfile profile,
        WorkshopResources? registered, ImagePixels guide, ImagePixels? regions, ImagePixels? protection)
    {
        if (guide.ContentKey != project.GuideHash || (guide.Width, guide.Height) != (project.Width, project.Height))
            return null;
        if (profile is Automobilista2Profile { Car: { OfficialGuideHash: { } known } car } &&
            known == guide.ContentKey && Ams2Vehicle.TemplateOwner(project.Template) == car.AtlasOwner)
            return NativeChecked(project with { LevelsPrepared = true, OfficialTemplateHash = car.OfficialPsdHash ?? project.OfficialTemplateHash },
                profile, regions, protection);
        if (registered is not { Prepared: true } || registered.GuideContentKey != guide.ContentKey ||
            (registered.Width, registered.Height) != (project.Width, project.Height))
            return null;
        if (profile is LeMansUltimateProfile &&
            (!Matches(registered.Regions, regions, LiveryTextures.ReadReference) ||
             !Matches(registered.Protection, protection, LiveryTextures.ReadPng) ||
             registered.PsdLevels != project.Levels)) return null;
        var proposed = project with { LevelsPrepared = true };
        if (profile is Automobilista2Profile { Car: { OfficialPsdHash: { } hash } ams2 } &&
            registered.Template?.Sha256 == hash && Ams2Vehicle.TemplateOwner(project.Template) == ams2.AtlasOwner)
            proposed = proposed with { OfficialTemplateHash = hash };
        return NativeChecked(proposed, profile, regions, protection);
    }

    internal static LiveryProject? FromOfficialTemplate(LiveryProject project, LiveryGameProfile profile,
        WorkshopVehicle vehicle, string path, ImagePixels? regions, ImagePixels? protection)
    {
        if (!File.Exists(path) || !Path.GetExtension(path).Equals(".psd", StringComparison.OrdinalIgnoreCase)) return null;
        string? psdHash = null;
        int? guideScene = null;
        if (profile is Automobilista2Profile { Car: { OfficialPsdHash: { } expected } car })
        {
            if (Ams2Vehicle.TemplateOwner(path) != car.AtlasOwner ||
                WorkshopAsset.Read(path, "Reiza").Sha256 != expected) return null;
            psdHash = expected;
            guideScene = car.OfficialGuideScene;
        }
        else if (profile is not LeMansUltimateProfile || !WorkshopCatalog.IsInstalledLmuTemplate(vehicle, path)) return null;
        var prepared = NativeWorkshopPsd.Prepare(vehicle, path, guideScene);
        var guide = LiveryTextures.ReadWorkshopGuide(prepared.Guide, profile is Automobilista2Profile);
        if (guide.ContentKey != project.GuideHash || (guide.Width, guide.Height) != (project.Width, project.Height)) return null;
        if (profile is LeMansUltimateProfile &&
            (!prepared.TemplatePrepared || !MatchesPath(prepared.Regions, regions, LiveryTextures.ReadReference) ||
             !MatchesPath(prepared.Protection, protection, LiveryTextures.ReadPng) || prepared.Levels != project.Levels)) return null;
        return NativeChecked(project with { LevelsPrepared = true, Template = Path.GetFileName(path),
            OfficialTemplateHash = psdHash ?? project.OfficialTemplateHash }, profile, regions, protection);
    }

    private static bool Matches(WorkshopAsset? asset, ImagePixels? pixels, Func<string, ImagePixels> read) =>
        asset == null ? pixels == null : asset.Matches() && MatchesPath(asset.Path, pixels, read);

    private static bool MatchesPath(string? path, ImagePixels? pixels, Func<string, ImagePixels> read) =>
        path == null ? pixels == null : pixels != null && File.Exists(path) && read(path).ContentKey == pixels.ContentKey;

    private static LiveryProject? NativeChecked(LiveryProject candidate, LiveryGameProfile profile, ImagePixels? regions, ImagePixels? protection)
    {
        var errors = new List<string>();
        profile.Check(candidate, regions, protection, errors);
        return errors.Count == 0 ? candidate : null;
    }

    internal static bool IsVerifiedReference(WorkshopVehicle vehicle, LiveryProject project, string path, WorkshopResources? registered)
    {
        bool SamePath(string first, string second) =>
            Path.GetFullPath(first).Equals(Path.GetFullPath(second), StringComparison.OrdinalIgnoreCase);
        if (registered is { Prepared: true } && registered.GuideContentKey == project.GuideHash &&
            (registered.Guide.Matches() && SamePath(path, registered.Guide.Path) ||
             registered.Template is { } template && template.Matches() && SamePath(path, template.Path))) return true;
        if (vehicle.Game == "pmr" && PmrLivery.TemplateStem(vehicle.Id) is { } stem)
            return SamePath(path, Path.Combine(PmrLivery.Resources, "UV-2.4", stem + ".png"));
        if (vehicle.Game == "acr" && WorkshopCatalog.InstalledRoot(LiveryGames.Get(vehicle.Game)) is { } root)
            return SamePath(path, Path.Combine(root, "acr", "Content", "LiveryTemplates", vehicle.Id, vehicle.Template + ".png"));
        if (vehicle.Game == "ac")
            return AcGarage.Current.Templates(vehicle.Id, null).Any(templatePath => SamePath(path, templatePath));
        return false;
    }

    internal static LiveryProject? FromVerifiedReference(LiveryProject project, LiveryGameProfile profile, WorkshopVehicle vehicle,
        string path, WorkshopResources? registered, ImagePixels? regions, ImagePixels? protection)
    {
        if (!File.Exists(path) || !IsVerifiedReference(vehicle, project, path, registered)) return null;
        // LMU's regions and protections require the stronger checks of the PSD adapter.
        if (profile is LeMansUltimateProfile or Automobilista2Profile) return null;
        var source = Path.GetExtension(path).Equals(".psd", StringComparison.OrdinalIgnoreCase)
            ? NativeWorkshopPsd.Prepare(vehicle, path).Guide : path;
        var guide = LiveryTextures.ReadWorkshopGuide(source, false);
        if (guide.ContentKey != project.GuideHash || (guide.Width, guide.Height) != (project.Width, project.Height)) return null;
        return NativeChecked(project with { LevelsPrepared = true }, profile, regions, protection);
    }

    internal static string[] InstallationFiles(LiveryGameProfile profile, LiveryProject project, bool thumbnail)
    {
        if (profile is Automobilista2Profile { Car: { } car } && project.Ams2Slot is int slot)
            return (thumbnail ? Ams2Overrides.InstallationNames(slot, car).Concat(Ams2Overrides.PreviewInstallationNames(slot, car))
                : Ams2Overrides.InstallationNames(slot, car)).Distinct(StringComparer.Ordinal).ToArray();
        return profile.TextureNames(project);
    }
}
