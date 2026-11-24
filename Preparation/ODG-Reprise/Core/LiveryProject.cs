// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using OpenDarkLivery.Candidate.Core.Persistence;

namespace OpenDarkLivery.Candidate.Core;

internal sealed record LiveryZone(string Name, double U, double V, double Width, double Height,
    bool Protected, string? Surface = null);
internal sealed record LiveryModel(string Path, string Sha256, bool UvConfirmed);
internal sealed record LiveryVariant(string Name, string Driver, string Number, string Country, string Sponsor, string Category);
internal sealed record LiverySymmetry(string Source, string Target, bool MirrorU, bool MirrorV)
{
    internal (double U, double V) Map(LiveryZone source, LiveryZone target, double u, double v)
    {
        var horizontal = (u - source.U) / source.Width;
        var vertical = (v - source.V) / source.Height;
        if (horizontal is < 0 or > 1 || vertical is < 0 or > 1)
            throw new ArgumentException("Le centre de la sélection doit se trouver dans la zone de départ.");
        return (target.U + (MirrorU ? 1 - horizontal : horizontal) * target.Width,
            target.V + (MirrorV ? 1 - vertical : vertical) * target.Height);
    }
}
internal sealed record LiveryLevels(int InputBlack, int InputWhite, double Gamma, int OutputBlack, int OutputWhite)
{
    internal static readonly LiveryLevels Neutral = new(0, 255, 1, 0, 255);
    internal bool IsValid => InputBlack is >= 0 and < 255 && InputWhite > InputBlack && InputWhite <= 255
        && double.IsFinite(Gamma) && Gamma is >= .1 and <= 10 && OutputBlack is >= 0 and <= 255
        && OutputWhite >= OutputBlack && OutputWhite <= 255;
}
internal sealed record LiveryProject(string Game, string Vehicle, string VehicleClass, string Template, int Width, int Height,
    Guid GuideLayer, Guid? RegionLayer, Guid? ProtectedLayer, bool LevelsPrepared,
    LiveryZone[] Zones, LiveryModel? Model, LiveryVariant[] Variants, string GuideHash,
    string? RegionHash, string? ProtectedHash, string Category = "", int CustomerId = 0,
    string BaseColor = "#FFFFFF", LiveryLevels? Levels = null, LiverySymmetry[]? Symmetries = null,
    bool LmuShowroomFormat = false)
{
    internal bool IsTechnical(Guid id) => id == GuideLayer || id == RegionLayer || id == ProtectedLayer;

    internal void Validate()
    {
        static bool Text(string? value) => value is { Length: <= 256 };
        static bool Hash(string? value) => value is { Length: 64 } && value.All(Uri.IsHexDigit);
        if (!Text(Game) || !Text(Vehicle) || !Text(VehicleClass) || !Text(Template) || !Text(Category)
            || string.IsNullOrWhiteSpace(Game) || string.IsNullOrWhiteSpace(Vehicle) || string.IsNullOrWhiteSpace(Template)
            || Width is < 1 or > 4096 || Height is < 1 or > 4096 || GuideLayer == Guid.Empty
            || RegionLayer == Guid.Empty || ProtectedLayer == Guid.Empty || RegionLayer == GuideLayer
            || ProtectedLayer == GuideLayer || (RegionLayer.HasValue && RegionLayer == ProtectedLayer)
            || !Hash(GuideHash) || (RegionLayer.HasValue ? !Hash(RegionHash) : RegionHash != null)
            || (ProtectedLayer.HasValue ? !Hash(ProtectedHash) : ProtectedHash != null)
            || BaseColor is not { Length: 7 } || BaseColor[0] != '#' || !BaseColor.Skip(1).All(Uri.IsHexDigit)
            || Levels is { IsValid: false }
            || CustomerId < 0 || Zones is not { Length: <= 256 } || Variants is not { Length: <= 128 }
            || Zones.Any(z => z == null || !Text(z.Name) || (z.Surface != null && !Text(z.Surface))
                || !double.IsFinite(z.U) || !double.IsFinite(z.V) || !double.IsFinite(z.Width) || !double.IsFinite(z.Height)
                || z.U < 0 || z.V < 0 || z.Width <= 0 || z.Height <= 0 || z.U + z.Width > 1 || z.V + z.Height > 1)
            || Variants.Any(v => v == null || !Text(v.Name) || !Text(v.Driver) || !Text(v.Number)
                || !Text(v.Country) || !Text(v.Sponsor) || !Text(v.Category))
            || (Symmetries is { } pairs && (pairs.Length > 256 || pairs.Any(pair => pair == null
                || !Text(pair.Source) || !Text(pair.Target) || pair.Source == pair.Target
                || Zones.Count(z => z.Name == pair.Source) != 1 || Zones.Count(z => z.Name == pair.Target) != 1)))
            || (Model is { } m && (m.Path is not { Length: > 0 and <= 4096 }
                || !Hash(m.Sha256))))
            throw new InvalidDataException("Métadonnées de livrée invalides.");
    }

    // Normalized UV origin is the upper left of the texture. OBJ V is converted at import.
    internal (double U, double V) CanvasToUv(ShapeBounds page, double x, double y) =>
        ((x - page.MinX) / page.Width, (y - page.MinY) / page.Height);
}
