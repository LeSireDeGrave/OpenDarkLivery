// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using OpenDarkLivery.Candidate.Core;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record AssettoCorsaRallyProfile() : LiveryGameProfile("acr", "Assetto Corsa Rally",
    "Peinture de carrosserie BC3, réglages de base et icône. Installez la livrée pendant que le jeu est fermé.")
{
    internal static readonly string[] Vehicles =
    [
        "AlfaRomeoGTA1300", "AlpineA110", "AudiQuattroGr4", "CitroenXsaraWRC", "Fiat124Abarth", "Fiat131Abarth",
        "HyundaiI20NRally2", "LanciaDeltaIntegraleEvo", "LanciaDeltaS4Evo2", "LanciaDeltaS4GroupB", "LanciaFulviaHF",
        "LanciaRally037Evo2", "LanciaStratosHF", "MiniCooperS1275", "Peugeot206", "Peugeot208Rally4", "Peugeot306IIMaxi",
        "SkodaFabiaRSRally2", "SubaruImprezaS3", "VWPoloGTIR5"
    ];
    private static readonly HashSet<string> BannerVehicles = new(StringComparer.Ordinal)
    {
        "AudiQuattroGr4", "CitroenXsaraWRC", "Fiat131Abarth", "HyundaiI20NRally2", "LanciaDeltaIntegraleEvo",
        "LanciaDeltaS4Evo2", "LanciaDeltaS4GroupB", "Peugeot206", "Peugeot208Rally4", "Peugeot306IIMaxi",
        "SkodaFabiaRSRally2", "SubaruImprezaS3", "VWPoloGTIR5"
    };

    internal static bool SupportsBanner(string vehicle) => BannerVehicles.Contains(vehicle);

    internal override bool CanExport => true;
    internal override bool InstallAsNewFolder => true;
    internal override bool PreservePaintAlpha => true;
    internal override (int Width, int Height) OutputSize(LiveryProject project) => (4096, 4096);
    internal override string[] TextureNames(LiveryProject project) => SupportsBanner(project.Vehicle)
        ? ["body_livery_albedo.dds", "livery.json", "icon.png", RallyMaterialFiles.WindowAlbedo]
        : ["body_livery_albedo.dds", "livery.json", "icon.png"];

    internal static void CompleteWindows(string vehicle, Dictionary<string, byte[]> files)
    {
        // ACR uses a visible fallback on some vehicles when the window map is missing.
        // Zero coverage is independent of UV layout. Never transfer artwork between cars.
        if (SupportsBanner(vehicle) && !files.ContainsKey(RallyMaterialFiles.WindowAlbedo))
            files.Add(RallyMaterialFiles.WindowAlbedo, EncodeNeutralWindow());
    }

    internal static byte[] EncodeNeutralWindow() => LiveryDds.EncodeTransparentBc3(4096, 4096);

    internal override string? DetectRoot()
    {
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (string.IsNullOrEmpty(documents)) return null;
        var root = Path.Combine(documents, "My Games", "acr");
        return Directory.Exists(Path.Combine(root, "Liveries")) ? root : null;
    }

    internal override string Destination(string root, LiveryProject project) => DestinationFor(root, project.Vehicle);

    internal static string GameFolder(string vehicle) => vehicle switch
    {
        "Peugeot306IIMaxi" => "Peugeot306IIMaxiKitCar",
        "LanciaDeltaS4GroupB" => "LanciaDeltaS4",
        _ => vehicle
    };

    internal static string DestinationFor(string root, string vehicle)
    {
        if (!Vehicles.Contains(vehicle, StringComparer.Ordinal))
            throw new IOException("Identifiant de voiture Rally inconnu.");
        var liveries = Path.Combine(root, "Liveries");
        var templateFolder = Path.Combine(liveries, vehicle);
        var gameFolder = Path.Combine(liveries, GameFolder(vehicle));
        if (Directory.Exists(gameFolder))
            return gameFolder;
        if (Directory.Exists(templateFolder))
            return templateFolder;
        throw new IOException("Choisissez le dossier Documents/My Games/acr avec le dossier de la voiture créé par le jeu.");
    }

    internal override void Check(LiveryProject project, ImagePixels? regions, ImagePixels? overlay, List<string> errors)
    {
        if (!Vehicles.Contains(project.Vehicle, StringComparer.Ordinal))
            errors.Add("Indiquez l’identifiant exact de la voiture figurant dans LiveryTemplates.");
        var vehicle = WorkshopCatalog.Resolve(Id, project.VehicleClass, project.Vehicle);
        if (WorkshopCatalog.KnownTemplateConflict(vehicle, project.Template) is { } conflict)
            errors.Add(conflict);
        if (project.Width != project.Height)
            errors.Add("Le guide de carrosserie Rally doit être carré.");
        if (!project.LevelsPrepared)
            errors.Add("Confirmez que le guide reprend l’atlas Body de la voiture choisie.");
    }

    internal override Dictionary<string, byte[]> Encode(LiveryProject project, byte[] paint, ImagePixels? regions) =>
        EncodeWithMaterials(project, paint, null);

    internal Dictionary<string, byte[]> EncodeWithMaterials(LiveryProject project, byte[] paint,
        IReadOnlyDictionary<string, byte[]>? materials)
    {
        if (materials?.ContainsKey(RallyMaterialFiles.WindowAlbedo) == true && !SupportsBanner(project.Vehicle))
            throw new InvalidDataException("Le jeu ne fournit pas de gabarit de bandeau pour cette voiture.");
        var (width, height) = OutputSize(project);
        var color = VectorColor.Parse(project.BaseColor);
        var parameters = new Dictionary<string, object>
        {
            ["UseStickers"] = project.Rally?.Stickers ?? true,
            ["BaseCoat_AlbedoColor"] = new { r = color.R / 255.0, g = color.G / 255.0, b = color.B / 255.0 }
        };
        if (project.Rally is { } option)
        {
            parameters["BaseCoat_Roughness"] = option.Roughness;
            parameters["BaseCoat_Metallic"] = option.Metallic;
            parameters["WindowLivery_Roughness"] = option.WindowRoughness;
        }
        using var icon = new SKBitmap(48, 48);
        for (var y = 0; y < 48; y++)
        for (var x = 0; x < 48; x++)
        {
            var source = (((2 * y + 1) * height / 96) * width + (2 * x + 1) * width / 96) * 4;
            var alpha = paint[source + 3];
            byte Blend(byte painted, byte background) => (byte)((painted * alpha + background * (255 - alpha) + 127) / 255);
            icon.SetPixel(x, y, new(Blend(paint[source], color.R), Blend(paint[source + 1], color.G), Blend(paint[source + 2], color.B)));
        }
        using var image = SKImage.FromBitmap(icon);
        using var encodedIcon = image.Encode(SKEncodedImageFormat.Png, 100) ?? throw new IOException("Encodage de l’icône impossible.");
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["body_livery_albedo.dds"] = LiveryDds.EncodeBc3(width, height, paint),
            ["livery.json"] = JsonSerializer.SerializeToUtf8Bytes(parameters),
            ["icon.png"] = encodedIcon.ToArray()
        };
        if (materials != null)
            foreach (var (name, bytes) in materials) files.Add(name, bytes);
        CompleteWindows(project.Vehicle, files);
        return files;
    }
}
