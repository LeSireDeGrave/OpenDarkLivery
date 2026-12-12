// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal static class KnownLiveryTexture
{
    // Both fingerprints were verified against the Wireframe in the user's LMU Oreca XCF.
    private const string Oreca2025 = "AE3E0F106580DBDACC3D1C22579C7F9B32AFC420F7DB07C3C4BC860916148966";
    private const string OrecaCorbeau = "2DE29B622E11F63CDC289FB388643D6543584A8825F1D2E3739C8136830CB953";

    internal static string? Warning(ImagePixels? pixels, string game, string vehicle, string category)
    {
        if (game == "studio3d" || pixels is not { Width: 1254, Height: 1254 }
            || pixels.ContentKey is not (Oreca2025 or OrecaCorbeau)) return null;

        if (game == "lmu" && (string.Equals(vehicle, "Oreca 07 Gibson", StringComparison.OrdinalIgnoreCase)
            || string.Equals(vehicle, "oreca-07-gibson", StringComparison.OrdinalIgnoreCase)
            || string.Equals(vehicle, "oreca-07-gibson-2024", StringComparison.OrdinalIgnoreCase))) return null;

        var target = WorkshopCatalog.Resolve(game, category, vehicle);
        return $"Texture complète identifiée par empreinte. Atlas Oreca 07 WEC de Le Mans Ultimate incompatible avec « {target.Label} » dans {LiveryGames.Get(game).Name}.";
    }

    internal static string? Warning(ImagePixels? pixels, LiveryProject? target) => target is null ? null
        : Warning(pixels, target.Game, target.Vehicle, target.VehicleClass);
}
