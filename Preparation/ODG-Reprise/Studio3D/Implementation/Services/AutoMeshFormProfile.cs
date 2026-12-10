// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenDarkLivery.Candidate.Services;

internal enum AutoMeshBodyFamily { CompetitionGt, EndurancePrototype, SingleSeater, RallyHatchback, Sedan, Coupe, Touring }
internal enum AutoMeshFormDimension
{
    Length, Width, Height, Wheelbase, FrontTrack, RearTrack, FrontOverhang, RearOverhang, RoofHeight, RoofOffset,
    WindscreenAngle, FrontFenderWidth, RearFenderWidth, FrontTyreDiameter, RearTyreDiameter, FrontTyreWidth, RearTyreWidth,
    FrontRimDiameter, RearRimDiameter
}

internal sealed record AutoMeshFormMeasure(AutoMeshFormDimension Dimension, float Value, string Source, bool Estimated = false);
internal sealed record AutoMeshFormProfile(int Schema, DenseTarget Atlas, AutoMeshBodyFamily Family,
    AutoMeshFormMeasure[] Measures, bool MarksOnOuterHub = true, bool ConstrainHeight = false)
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true, Converters = { new JsonStringEnumConverter() }
    };

    internal static AutoMeshFormProfile Default(DenseTarget atlas, WorkshopVehicle vehicle, VehicleKnowledge? knowledge = null)
    {
        if ((knowledge ?? VehicleKnowledgeCatalog.Find(vehicle)) is { } known)
            return known.FormProfile(atlas);
        var category = vehicle.DisplayCategory;
        var family = vehicle.Game == "acr" ? AutoMeshBodyFamily.RallyHatchback
            : category.Contains("GT", StringComparison.OrdinalIgnoreCase) ? AutoMeshBodyFamily.CompetitionGt
            : category.Contains("Prototype", StringComparison.OrdinalIgnoreCase)
                || category.Contains("Hypercar", StringComparison.OrdinalIgnoreCase)
                || category.Contains("LMP", StringComparison.OrdinalIgnoreCase) ? AutoMeshBodyFamily.EndurancePrototype
            : category.Contains("Formula", StringComparison.OrdinalIgnoreCase)
                || category.Contains("Monoplace", StringComparison.OrdinalIgnoreCase) ? AutoMeshBodyFamily.SingleSeater
            : AutoMeshBodyFamily.Touring;
        return new(1, atlas, family, []);
    }

    internal static AutoMeshFormProfile Read(string path, DenseTarget target)
    {
        using var input = File.OpenRead(path);
        var profile = JsonSerializer.Deserialize<AutoMeshFormProfile>(input, Json)
            ?? throw new InvalidDataException("Profil automobile vide.");
        profile.Validate(target);
        return profile;
    }

    internal byte[] Encode() => JsonSerializer.SerializeToUtf8Bytes(this, Json);

    internal void Validate(DenseTarget target)
    {
        if (Schema != 1 || Atlas == null || Atlas with { CellSize = target.CellSize } != target
            || !Enum.IsDefined(Family) || Measures == null
            || Measures.Any(m => m == null || !Enum.IsDefined(m.Dimension) || !float.IsFinite(m.Value)
                || m.Dimension != AutoMeshFormDimension.RoofOffset && m.Value <= 0
                || m.Dimension == AutoMeshFormDimension.WindscreenAngle && m.Value >= 90
                || string.IsNullOrWhiteSpace(m.Source))
            || Measures.Select(m => m.Dimension).Distinct().Count() != Measures.Length)
            throw new InvalidDataException("Le profil automobile ou ses cotes ne correspondent pas au véhicule et au gabarit de cette session.");
    }

    internal AutoMeshFormMeasure? Measure(AutoMeshFormDimension key) => Measures.FirstOrDefault(m => m.Dimension == key);

    internal static string Name(AutoMeshBodyFamily family) => family switch
    {
        AutoMeshBodyFamily.CompetitionGt => "GT de compétition",
        AutoMeshBodyFamily.EndurancePrototype => "Prototype d’endurance",
        AutoMeshBodyFamily.SingleSeater => "Monoplace",
        AutoMeshBodyFamily.RallyHatchback => "Compacte de rallye",
        AutoMeshBodyFamily.Sedan => "Berline",
        AutoMeshBodyFamily.Coupe => "Coupé",
        _ => "Voiture de tourisme"
    };
}
