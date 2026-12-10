// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenDarkLivery.Candidate.Services;

internal enum KnowledgeStatus { Documented, Measured, Calculated, Estimated, Unknown }

internal sealed record VehicleDatum(string Id, string Unit, KnowledgeStatus Status, string Source,
    float? Value = null, float? Uncertainty = null, string? Scope = null, AutoMeshFormDimension? Form = null);

internal sealed record VehicleLandmark(string Id, KnowledgeStatus Status, string Source, float?[] Xyz,
    float? Uncertainty = null);

internal sealed record VehicleSection(string Id, KnowledgeStatus Status, string Source, float Z, float Width,
    float Height, float Sweep, float Camber, float? Uncertainty = null);

internal sealed record VehicleAtlasKnowledge(string Id, string File, string Source, int Width = 0, int Height = 0,
    string? FileSha256 = null, string? GuideHash = null, string? Material = null);

internal sealed record VehiclePanelPlacement(KnowledgeStatus Status, string Source, float[][] Corners, float[] Bulge);
internal sealed record VehicleAuxiliaryPanel(string Id, string Material, VehiclePanelPlacement Placement);

internal sealed record VehiclePanelKnowledge(string Id, string Atlas, KnowledgeStatus Status, string Source,
    int[] Seed, int[][]? Corners = null, string[]? Sections = null, float? Crown = null,
    VehiclePanelPlacement? Placement = null, int[][]? OpeningSeeds = null, int[]? OutlineBounds = null);

internal sealed record VehicleJointKnowledge(string Id, string First, string FirstEdge, string Second, string SecondEdge,
    string Kind, KnowledgeStatus Status, string Source);

internal sealed record VehicleKnowledge(string Game, string Vehicle, string Variant, AutoMeshBodyFamily Family,
    VehicleDatum[]? Dimensions = null, VehicleLandmark[]? Landmarks = null, VehicleSection[]? Sections = null,
    VehicleAtlasKnowledge[]? Atlases = null, VehiclePanelKnowledge[]? Panels = null, VehicleJointKnowledge[]? Joints = null,
    VehicleAuxiliaryPanel[]? AuxiliaryPanels = null)
{
    internal AutoMeshFormProfile FormProfile(DenseTarget target) => new(1, target, Family,
        (Dimensions ?? []).Where(d => d.Form.HasValue && d.Value.HasValue && d.Status != KnowledgeStatus.Unknown)
            .Select(d => new AutoMeshFormMeasure(d.Form!.Value, d.Unit == "mm" ? d.Value!.Value / 1000 : d.Value!.Value,
                string.IsNullOrWhiteSpace(d.Scope) ? d.Source : $"{d.Scope} · {d.Source}", d.Status == KnowledgeStatus.Estimated))
            .ToArray());

    internal int? ReferenceMaterial(DenseTarget target, IReadOnlyList<ModelMaterial> materials)
    {
        var matches = (Atlases ?? []).Where(atlas => atlas.Material != null && atlas.Width == target.Width
            && atlas.Height == target.Height && atlas.GuideHash != null
            && string.Equals(atlas.GuideHash, target.GuideHash, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        if (matches.Length != 1) return null;
        var indices = Enumerable.Range(0, materials.Count).Where(i =>
            matches[0].Material!.Equals(materials[i].Name, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        return indices.Length == 1 ? indices[0] : null;
    }

    internal VehicleKnowledge Merge(VehicleKnowledge local) => local with
    {
        Dimensions = Merge(Dimensions, local.Dimensions, item => item.Id),
        Landmarks = Merge(Landmarks, local.Landmarks, item => item.Id),
        Sections = Merge(Sections, local.Sections, item => item.Id),
        Atlases = Merge(Atlases, local.Atlases, item => item.Id),
        Panels = Merge(Panels, local.Panels, item => item.Id),
        Joints = Merge(Joints, local.Joints, item => item.Id),
        AuxiliaryPanels = Merge(AuxiliaryPanels, local.AuxiliaryPanels, item => item.Id)
    };

    private static T[] Merge<T>(T[]? shipped, T[]? local, Func<T, string> key) =>
        (shipped ?? []).Concat(local ?? []).GroupBy(key, StringComparer.Ordinal).Select(group => group.Last()).ToArray();

    internal void Validate()
    {
        static bool Unique<T>(T[]? values, Func<T, string> key) where T : class =>
            values == null || values.All(value => value != null && !string.IsNullOrWhiteSpace(key(value)))
                && values.Select(key).Distinct(StringComparer.Ordinal).Count() == values.Length;
        static bool Finite(float? value) => value == null || float.IsFinite(value.Value);
        static bool Hash(string? value) => value == null || value.Length == 64 && value.All(Uri.IsHexDigit);
        static bool UvPoint(int[]? value, VehicleAtlasKnowledge atlas) => value is { Length: 2 }
            && value[0] >= 0 && value[0] < atlas.Width && value[1] >= 0 && value[1] < atlas.Height;
        static bool Xyz(float[]? value) => value is { Length: 3 } && value.All(float.IsFinite);
        static bool ValidPlacement(VehiclePanelPlacement? value) => value != null && Enum.IsDefined(value.Status)
            && value.Status != KnowledgeStatus.Unknown && !string.IsNullOrWhiteSpace(value.Source)
            && value.Corners is { Length: 4 } && value.Corners.All(Xyz) && Xyz(value.Bulge);

        if (string.IsNullOrWhiteSpace(Game) || string.IsNullOrWhiteSpace(Vehicle) || string.IsNullOrWhiteSpace(Variant)
            || !Enum.IsDefined(Family) || !Unique(Dimensions, d => d.Id) || !Unique(Landmarks, d => d.Id)
            || !Unique(Sections, d => d.Id) || !Unique(Atlases, d => d.Id) || !Unique(Panels, d => d.Id) || !Unique(Joints, d => d.Id)
            || !Unique(AuxiliaryPanels, d => d.Id)
            || (AuxiliaryPanels ?? []).Any(d => string.IsNullOrWhiteSpace(d.Material) || !ValidPlacement(d.Placement))
            || (Dimensions ?? []).Any(d => !Enum.IsDefined(d.Status) || string.IsNullOrWhiteSpace(d.Source)
                || string.IsNullOrWhiteSpace(d.Unit) || !Finite(d.Value) || !Finite(d.Uncertainty) || d.Uncertainty < 0
                || (d.Status == KnowledgeStatus.Unknown) != (d.Value == null)
                || d.Form is { } form && (!Enum.IsDefined(form) || d.Unit != (form == AutoMeshFormDimension.WindscreenAngle ? "deg" : "mm")
                    || form != AutoMeshFormDimension.RoofOffset && d.Value <= 0))
            || (Dimensions ?? []).Where(d => d.Form.HasValue).GroupBy(d => d.Form).Any(g => g.Count() > 1)
            || (Landmarks ?? []).Any(d => !Enum.IsDefined(d.Status) || string.IsNullOrWhiteSpace(d.Source)
                || d.Xyz is not { Length: 3 } || d.Xyz.Any(value => !Finite(value)) || !Finite(d.Uncertainty) || d.Uncertainty < 0)
            || (Sections ?? []).Any(d => !Enum.IsDefined(d.Status) || d.Status == KnowledgeStatus.Unknown
                || string.IsNullOrWhiteSpace(d.Source) || !float.IsFinite(d.Z) || !float.IsFinite(d.Width) || d.Width <= 0
                || !float.IsFinite(d.Height) || !float.IsFinite(d.Sweep) || !float.IsFinite(d.Camber)
                || !Finite(d.Uncertainty) || d.Uncertainty < 0)
            || (Atlases ?? []).Any(d => string.IsNullOrWhiteSpace(d.File) || string.IsNullOrWhiteSpace(d.Source)
                || d.Width < 0 || d.Height < 0 || (d.Width == 0) != (d.Height == 0) || !Hash(d.FileSha256) || !Hash(d.GuideHash)))
            throw new InvalidDataException("Fiche automobile invalide.");

        var atlases = (Atlases ?? []).ToDictionary(d => d.Id);
        var sections = (Sections ?? []).Select(d => d.Id).ToHashSet(StringComparer.Ordinal);
        var panels = (Panels ?? []).Select(d => d.Id).ToHashSet(StringComparer.Ordinal);
        if ((Panels ?? []).Any(d => !Enum.IsDefined(d.Status) || string.IsNullOrWhiteSpace(d.Source)
                || !atlases.TryGetValue(d.Atlas, out var atlas) || !UvPoint(d.Seed, atlas)
                || d.Corners != null && (d.Corners.Length != 4 || d.Corners.Any(p => !UvPoint(p, atlas)))
                || d.OpeningSeeds != null && d.OpeningSeeds.Any(p => !UvPoint(p, atlas))
                || d.OutlineBounds is { } bounds && (bounds.Length != 4
                    || !UvPoint([bounds[0], bounds[1]], atlas) || !UvPoint([bounds[2], bounds[3]], atlas)
                    || bounds[0] >= bounds[2] || bounds[1] >= bounds[3] || d.Seed[0] < bounds[0]
                    || d.Seed[0] > bounds[2] || d.Seed[1] < bounds[1] || d.Seed[1] > bounds[3])
                || d.Sections != null && (d.Sections.Length != 2 || d.Sections.Any(id => !sections.Contains(id)))
                || d.Placement != null && !ValidPlacement(d.Placement)
                || !Finite(d.Crown))
            || (Joints ?? []).Any(d => !Enum.IsDefined(d.Status) || string.IsNullOrWhiteSpace(d.Source)
                || !panels.Contains(d.First) || !panels.Contains(d.Second) || d.First == d.Second
                || string.IsNullOrWhiteSpace(d.FirstEdge) || string.IsNullOrWhiteSpace(d.SecondEdge)
                || d.Kind is not ("Coincident" or "PanelGap" or "Overlap" or "Unknown")))
            throw new InvalidDataException("Panneaux ou jonctions de la fiche automobile invalides.");
    }
}

internal static class VehicleKnowledgeCatalog
{
    private sealed record Snapshot(int Schema, VehicleKnowledge[] Vehicles);
    internal static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, Converters = { new JsonStringEnumConverter() }
    };
    private static readonly Lazy<IReadOnlyDictionary<(string, string), VehicleKnowledge>> Bundled = new(Load);
    internal static IEnumerable<VehicleKnowledge> All => Bundled.Value.Values;

    internal static string Id(WorkshopVehicle vehicle) => vehicle.Reference?.Car.Id
        ?? VehicleCatalog.Find(vehicle.Game, vehicle.Category, vehicle.Id)?.Car.Id ?? vehicle.Id;
    internal static VehicleKnowledge? Find(WorkshopVehicle vehicle)
    {
        var key = (vehicle.Game, Id(vehicle));
        if (Bundled.Value.TryGetValue(key, out var value)) return value;
        return vehicle.Game == LibreCorsaProfile.GameId && LibreCorsaProfile.Templates.Any(t => t.Car == vehicle.Id)
            ? new(vehicle.Game, vehicle.Id, vehicle.Label, vehicle.Id switch
                {
                    "lc-lmdh" => AutoMeshBodyFamily.EndurancePrototype,
                    "lc25" or "lc26" => AutoMeshBodyFamily.SingleSeater,
                    _ => AutoMeshBodyFamily.CompetitionGt
                },
                Atlases: LibreCorsaProfile.Templates.Where(t => t.Car == vehicle.Id).Select(t => new VehicleAtlasKnowledge(
                    t.Layout, t.FileName, "LibreCorsaProfile", LibreCorsaProfile.AtlasSize, LibreCorsaProfile.AtlasSize,
                    t.Sha256, t.GuideHash)).ToArray())
            : null;
    }

    private static IReadOnlyDictionary<(string, string), VehicleKnowledge> Load()
    {
        using var stream = typeof(VehicleKnowledgeCatalog).Assembly.GetManifestResourceStream("ODL.VehicleKnowledge")
            ?? throw new InvalidDataException("La bibliothèque automobile embarquée est absente.");
        if (JsonSerializer.Deserialize<Snapshot>(stream, Json) is not { Schema: 1, Vehicles: not null } snapshot)
            throw new InvalidDataException("Version de bibliothèque automobile inconnue.");
        foreach (var vehicle in snapshot.Vehicles) vehicle.Validate();
        return snapshot.Vehicles.ToDictionary(vehicle => (vehicle.Game, vehicle.Vehicle));
    }
}
