// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal enum GuidedInstallRoute { None, Ac, Evo, Rally, Ams2, Lmu, Pmr }

internal static class GuidedInstallationPolicy
{
    internal static GuidedInstallRoute Route(LiveryGameProfile profile) =>
        !profile.CanInstall || !LiveryGames.Profiles.Any(active => active.Id == profile.Id) ? GuidedInstallRoute.None :
        profile switch
        {
            AssettoCorsaProfile => GuidedInstallRoute.Ac,
            AssettoCorsaEvoProfile => GuidedInstallRoute.Evo,
            AssettoCorsaRallyProfile => GuidedInstallRoute.Rally,
            Automobilista2Profile => GuidedInstallRoute.Ams2,
            LeMansUltimateProfile => GuidedInstallRoute.Lmu,
            PmrProfile => GuidedInstallRoute.Pmr,
            _ => GuidedInstallRoute.None
        };

    // The AC body and EVO SavedCar are chosen by their own existing assistants.
    // Atlas/resource checks run before that choice, without prematurely requiring it.
    internal static (LiveryProject Project, LiveryGameProfile Profile) ResourceTarget(LiveryProject project, LiveryGameProfile profile) =>
        profile switch
        {
            AssettoCorsaProfile => (project, new AssettoCorsaProfile("BODY.dds")),
            AssettoCorsaEvoProfile => (project with { AceEvo = null }, profile),
            _ => (project, profile)
        };

    internal static bool HasDefiniteVariant(LiveryProject project, string? remembered) =>
        project.Variants.Length == 0 || remembered != null &&
        (remembered.Length == 0 || project.Variants.Any(variant => variant.Name == remembered));
}
