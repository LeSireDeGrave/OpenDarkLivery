// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal enum ResourceRecoveryState { Verified, Recoverable, Unverified, Incompatible }

internal sealed record ResourceReference(ImagePixels Guide, ImagePixels? Regions, ImagePixels? Protection,
    LiveryLevels? Levels, string? OfficialHash, string? Template = null, ImagePixels? LegacyProtection = null);

internal sealed record ResourceRecovery(ResourceRecoveryState State, LiveryProject Project,
    ImagePixels? Guide = null, ImagePixels? Regions = null, ImagePixels? Protection = null, string? Issue = null)
{
    internal static ResourceRecovery Resolve(LiveryProject project, LiveryGameProfile profile, ResourceReference reference,
        ImagePixels? guide, ImagePixels? regions, ImagePixels? protection)
    {
        ResourceRecovery Reject(string message) => new(ResourceRecoveryState.Incompatible, project, Issue: message);
        bool Size(ImagePixels pixels) => (pixels.Width, pixels.Height) == (project.Width, project.Height);
        if (profile is Automobilista2Profile { Car: { } body } && reference.OfficialHash != null &&
            reference.OfficialHash == body.OfficialPsdHash && guide != null && LegacyBodyMatches(guide, reference.Guide))
        {
            // Legacy archives retain their coordinate system. Verify the reduced pixels against the original.
            var mask = reference.Protection;
            if (mask != null) mask = protection != null && LegacyBodyMatches(protection, mask)
                ? protection : LiveryTextures.Reduce(mask, guide.Width, guide.Height);
            reference = reference with { Guide = guide, Protection = mask };
        }
        if (!Size(reference.Guide) || (guide == null ? reference.Guide.ContentKey != project.GuideHash : !SamePixels(guide, reference.Guide)))
            return Reject("Le contenu UV ne correspond pas à la référence du véhicule.");
        if (guide != null && guide.ContentKey != project.GuideHash)
            return Reject("L'empreinte du guide UV intégré a changé.");
        if (project.OfficialTemplateHash != null && reference.OfficialHash != null && project.OfficialTemplateHash != reference.OfficialHash)
            return Reject("Le gabarit officiel enregistré correspond à une autre version de la ressource.");

        ImagePixels? Recover(ImagePixels? current, string? hash, ImagePixels? expected, ImagePixels? legacy = null)
        {
            if (current != null)
            {
                if (!Size(current) || hash != null && current.ContentKey != hash)
                    throw new InvalidDataException("Une ressource technique intégrée diffère de son empreinte ou de sa résolution.");
                if (legacy != null && expected != null && SamePixels(current, legacy)) return expected;
                return current;
            }
            if (expected == null || !Size(expected)) return null;
            if (hash == null || hash == expected.ContentKey || hash == legacy?.ContentKey) return expected;
            throw new InvalidDataException("Une ressource technique manquante possède une empreinte différente de la référence locale.");
        }

        try
        {
            var recoveredGuide = guide ?? reference.Guide;
            var recoveredRegions = Recover(regions, project.RegionHash, reference.Regions);
            var recoveredProtection = Recover(protection, project.ProtectedHash, reference.Protection, reference.LegacyProtection);
            if (reference.Protection != null && (recoveredProtection == null || !ContainsProtection(recoveredProtection, reference.Protection)))
                return Reject("La protection intégrée ne couvre pas les éléments obligatoires de la référence.");
            var candidate = project with
            {
                Template = reference.Template ?? project.Template,
                GuideHash = recoveredGuide.ContentKey, RegionHash = recoveredRegions?.ContentKey,
                ProtectedHash = recoveredProtection?.ContentKey,
                LevelsPrepared = true, OfficialTemplateHash = reference.OfficialHash ?? project.OfficialTemplateHash,
                Levels = project.Levels ?? reference.Levels
            };
            // A missing resource must be restored before the project is validated.
            var (target, targetProfile) = GuidedInstallationPolicy.ResourceTarget(candidate, profile);
            var errors = new List<string>();
            targetProfile.Check(target, recoveredRegions, recoveredProtection, errors);
            if (errors.Count != 0) return Reject(string.Join("\n", errors));
            return new(ResourceRecoveryState.Recoverable, candidate, recoveredGuide, recoveredRegions, recoveredProtection);
        }
        catch (InvalidDataException error) { return Reject(error.Message); }
    }

    internal static bool LegacyBodyMatches(ImagePixels legacy, ImagePixels native)
    {
        if ((legacy.Width, legacy.Height) != (2730, 4095) || (native.Width, native.Height) != (4096, 6144)) return false;
        if (SamePixels(legacy, LiveryTextures.Reduce(native, legacy.Width, legacy.Height))) return true;
        using var bitmap = new SkiaSharp.SKBitmap(new SkiaSharp.SKImageInfo(native.Width, native.Height,
            SkiaSharp.SKColorType.Rgba8888, SkiaSharp.SKAlphaType.Unpremul));
        native.Rgba.CopyTo(bitmap.GetPixelSpan());
        using var scaled = bitmap.Resize(new SkiaSharp.SKImageInfo(legacy.Width, legacy.Height),
            new SkiaSharp.SKSamplingOptions(SkiaSharp.SKFilterMode.Linear));
        if (scaled == null) return false;
        using var png = scaled.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        return SamePixels(legacy, LiveryTextures.ReadPng(png.ToArray(), 6144));
    }

    internal static bool SamePixels(ImagePixels first, ImagePixels second)
    {
        if ((first.Width, first.Height) != (second.Width, second.Height)) return false;
        var a = first.Rgba;
        var b = second.Rgba;
        if (a.SequenceEqual(b)) return true;
        for (var i = 0; i < a.Length; i += 4)
            if (a[i + 3] != b[i + 3] || a[i + 3] != 0 && !a.Slice(i, 3).SequenceEqual(b.Slice(i, 3))) return false;
        return true;
    }

    private static bool ContainsProtection(ImagePixels current, ImagePixels required)
    {
        if ((current.Width, current.Height) != (required.Width, required.Height)) return false;
        var a = current.Rgba;
        var b = required.Rgba;
        for (var i = 0; i < a.Length; i += 4)
            if (b[i + 3] != 0 && !a.Slice(i, 4).SequenceEqual(b.Slice(i, 4))) return false;
        return true;
    }

    internal static ResourceReference? Registered(WorkshopResources? registered, LiveryGameProfile profile)
    {
        if (registered is not { Prepared: true } || !registered.Guide.Matches()) return null;
        // LMU needs the official PSD extraction, including the mandatory plate groups.
        if (profile is LeMansUltimateProfile) return null;
        var guide = LiveryTextures.ReadWorkshopGuide(registered.Guide.Path, profile is Automobilista2Profile);
        if (guide.ContentKey != registered.GuideContentKey) return null;
        ImagePixels? Read(WorkshopAsset? asset, Func<string, ImagePixels> reader) => asset?.Matches() == true ? reader(asset.Path) : null;
        return new(guide, Read(registered.Regions, LiveryTextures.ReadReference), Read(registered.Protection, LiveryTextures.ReadPng),
            registered.PsdLevels, registered.Template?.Matches() == true ? registered.Template.Sha256 : null);
    }

    internal static ResourceReference? Official(LiveryProject project, LiveryGameProfile profile, WorkshopVehicle vehicle,
        string path, WorkshopResources? registered)
    {
        if (!File.Exists(path)) return null;
        if (profile is LeMansUltimateProfile || profile is Automobilista2Profile)
        {
            if (!Path.GetExtension(path).Equals(".psd", StringComparison.OrdinalIgnoreCase)) return null;
            var hash = WorkshopAsset.Read(path, "PSD").Sha256;
            int? scene = null;
            if (profile is Automobilista2Profile { Car: { } car })
            {
                if (hash != car.OfficialPsdHash || Ams2Vehicle.TemplateOwner(path) != car.AtlasOwner) return null;
                scene = car.OfficialGuideScene;
            }
            else if (!WorkshopCatalog.IsInstalledLmuTemplate(vehicle, path)) return null;
            var prepared = NativeWorkshopPsd.Prepare(vehicle, path, scene);
            if (profile is LeMansUltimateProfile && !prepared.TemplatePrepared) return null;
            var guidePixels = LiveryTextures.ReadWorkshopGuide(prepared.Guide, profile is Automobilista2Profile);
            var overlay = prepared.Protection == null ? null : LiveryTextures.ReadPng(prepared.Protection);
            if (profile is Automobilista2Profile && (project.Width, project.Height) == (2730, 4095) &&
                NativeWorkshopPsd.LegacyBodyGuide(vehicle, path) is { } previous && previous.ContentKey == project.GuideHash)
            {
                guidePixels = previous;
                if (overlay != null) overlay = LiveryTextures.Reduce(overlay, previous.Width, previous.Height);
            }
            return new(guidePixels,
                prepared.Regions == null ? null : LiveryTextures.ReadReference(prepared.Regions),
                overlay, prepared.Levels, hash,
                Path.GetFileName(path), prepared.LegacyProtection == null ? null : LiveryTextures.ReadPng(prepared.LegacyProtection));
        }
        if (!LiveryInstallationPreflight.IsVerifiedReference(vehicle, project, path, registered)) return null;
        var source = Path.GetExtension(path).Equals(".psd", StringComparison.OrdinalIgnoreCase)
            ? NativeWorkshopPsd.Prepare(vehicle, path).Guide : path;
        return new(LiveryTextures.ReadWorkshopGuide(source, false), null, null, null, null);
    }
}
