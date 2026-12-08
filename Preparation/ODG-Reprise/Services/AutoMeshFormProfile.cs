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
    private const string PorscheSource = "Porsche Newsroom · 911 RSR 2019, caractéristiques techniques · https://newsroom.porsche.com/en_AU/motorsports/media-guide/race-cars/porsche-911-rsr.html";
    private const string PeugeotKit = "FIA A-5510 · extension kit 11/01 VK (1995), cotes historiques à vérifier sur la variante choisie · https://historicdb.fia.com/sites/default/files/car_attachment/1601048401/homologation_form_number_5510_group_n.pdf";
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true, Converters = { new JsonStringEnumConverter() }
    };

    internal static AutoMeshFormProfile Default(DenseTarget atlas, WorkshopVehicle vehicle)
    {
        if (vehicle.Game == "lmu" && vehicle.IsPorscheRsr)
            return new(1, atlas, AutoMeshBodyFamily.CompetitionGt,
            [
                new(AutoMeshFormDimension.Length, 4.593f, PorscheSource + " · hors appendices"),
                new(AutoMeshFormDimension.Width, 2.050f, PorscheSource + " · largeur carrosserie à l'essieu arrière"),
                new(AutoMeshFormDimension.Wheelbase, 2.513f, PorscheSource),
                new(AutoMeshFormDimension.FrontFenderWidth, 2.042f, PorscheSource + " · largeur hors tout aux ailes avant"),
                new(AutoMeshFormDimension.RearFenderWidth, 2.050f, PorscheSource + " · largeur hors tout aux ailes arrière"),
                new(AutoMeshFormDimension.FrontTyreDiameter, .68f, PorscheSource + " · dimension nominale Michelin"),
                new(AutoMeshFormDimension.RearTyreDiameter, .71f, PorscheSource + " · dimension nominale Michelin"),
                new(AutoMeshFormDimension.FrontTyreWidth, .30f, PorscheSource + " · dimension nominale Michelin"),
                new(AutoMeshFormDimension.RearTyreWidth, .31f, PorscheSource + " · dimension nominale Michelin"),
                new(AutoMeshFormDimension.FrontRimDiameter, .4572f, PorscheSource),
                new(AutoMeshFormDimension.RearRimDiameter, .4572f, PorscheSource)
            ]);
        if (vehicle.Game == "acr" && vehicle.IsPeugeot)
            return new(1, atlas, AutoMeshBodyFamily.RallyHatchback,
            [
                new(AutoMeshFormDimension.Width, 1.835f, PeugeotKit, Estimated: true),
                new(AutoMeshFormDimension.FrontFenderWidth, 1.835f, PeugeotKit, Estimated: true),
                new(AutoMeshFormDimension.RearFenderWidth, 1.816f, PeugeotKit, Estimated: true)
            ]);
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
