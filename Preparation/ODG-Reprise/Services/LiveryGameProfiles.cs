// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal abstract record LiveryGameProfile(string Id, string Name, string Status)
{
    public override string ToString() => Name;
    internal virtual bool CanExport => false;
    internal virtual bool CanInstall => CanExport;
    internal virtual bool InstallAsNewFolder => false;
    internal virtual bool PreservePaintAlpha => false;
    internal virtual (int Width, int Height) OutputSize(LiveryProject project) => (project.Width, project.Height);
    internal virtual string[] TextureNames(LiveryProject project) => [];
    internal virtual string? DetectRoot() => null;
    internal virtual string Destination(string root, LiveryProject project) => throw new NotSupportedException(Status);
    internal virtual void Check(LiveryProject project, ImagePixels? regions, ImagePixels? overlay, List<string> errors)
        => errors.Add(Status);
    internal virtual Dictionary<string, byte[]> Encode(LiveryProject project, byte[] paint, ImagePixels? regions)
        => throw new NotSupportedException(Status);
}

internal static class LiveryGames
{
    internal static IReadOnlyList<LiveryGameProfile> Profiles { get; } =
    [
        new LeMansUltimateProfile(),
        new Automobilista2Profile(),
        new UnavailableGame("acevo", "Assetto Corsa EVO", "Le jeu prend en charge les livrées externes depuis la 0.8. L’adaptateur ODL reste à qualifier."),
        new AssettoCorsaRallyProfile(),
        new IRacingProfile()
    ];
    internal static LiveryGameProfile Get(string id) =>
        System.Linq.Enumerable.FirstOrDefault(Profiles, profile => profile.Id == id)
        ?? new UnavailableGame(id, id, "Profil de jeu inconnu.");
    private sealed record UnavailableGame(string Key, string Label, string Description) : LiveryGameProfile(Key, Label, Description);
}

internal sealed record Automobilista2Profile() : LiveryGameProfile("ams2", "Automobilista 2",
    "Export de la texture BODY de la Mercedes-AMG GT3 Evo. Associez le DDS à l’entrée BODY du XML d’override de la voiture. L’installation reste manuelle.")
{
    internal const string Vehicle = "mercedes_amg_gt3_evo";
    internal override bool CanExport => true;
    internal override bool CanInstall => false;
    internal override (int Width, int Height) OutputSize(LiveryProject project) => (4096, 6144);
    internal override string[] TextureNames(LiveryProject project) => ["body.dds"];

    internal override void Check(LiveryProject project, ImagePixels? regions, ImagePixels? overlay, List<string> errors)
    {
        if (!string.Equals(project.Vehicle, Vehicle, StringComparison.OrdinalIgnoreCase))
            errors.Add("L’export DDS est disponible pour la Mercedes-AMG GT3 Evo (mercedes_amg_gt3_evo).");
        if (3 * project.Width != 2 * project.Height)
            errors.Add("Le guide UV de cette voiture doit avoir le rapport 2:3 du template Reiza.");
        if (!project.LevelsPrepared)
            errors.Add("Confirmez que le guide reprend l’atlas BODY de la Mercedes-AMG GT3 Evo.");
    }

    internal override Dictionary<string, byte[]> Encode(LiveryProject project, byte[] paint, ImagePixels? regions)
    {
        var (width, height) = OutputSize(project);
        return new(StringComparer.Ordinal) { [TextureNames(project)[0]] = LiveryDds.EncodeBc1(width, height, paint) };
    }
}

internal sealed record LeMansUltimateProfile() : LiveryGameProfile("lmu", "Le Mans Ultimate",
    "Deux TGA pour le showroom. Réglez les matériaux puis utilisez Reload et Upload dans le jeu.")
{
    internal override bool CanExport => true;
    internal override string[] TextureNames(LiveryProject project) => ["customskin.tga", "customskin_region.tga"];
    internal override string? DetectRoot()
    {
        if (!OperatingSystem.IsWindows()) return null;
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            "Steam", "steamapps", "common", "Le Mans Ultimate");
        return IsGameRoot(root) ? root : null;
    }

    private static bool IsGameRoot(string root) => File.Exists(Path.Combine(root, "start_protected_game.exe"))
        && Directory.Exists(Path.Combine(root, "Support", "LiveryTemplates"));

    internal override string Destination(string root, LiveryProject project)
    {
        if (!IsGameRoot(root)) throw new IOException("Choisissez la racine Steam de Le Mans Ultimate.");
        var destination = Path.Combine(root, "UserData", "Liveries");
        if (!Directory.Exists(destination))
            throw new IOException("Ouvrez le showroom LMU pour préparer UserData/Liveries.");
        return destination;
    }

    internal override void Check(LiveryProject project, ImagePixels? regions, ImagePixels? overlay, List<string> errors)
    {
        if (!project.LevelsPrepared)
            errors.Add("Confirmez la préparation depuis le template de la voiture, Mask désactivé et Levels appliqué.");
        if (overlay == null || !overlay.HasAlpha || !HasOpaquePixel(overlay.Rgba))
            errors.Add("Fournissez un PNG transparent contenant les éléments de carrosserie protégés.");
        if (regions == null)
        {
            errors.Add("La carte de matériaux d’origine est absente ou a été modifiée.");
            return;
        }
        var rgba = regions.Rgba;
        for (var i = 0; i < rgba.Length; i += 4)
        {
            var allowed = (rgba[i], rgba[i + 1], rgba[i + 2]) is (0, 0, 0) or (255, 0, 0)
                or (0, 255, 0) or (0, 0, 255) or (255, 255, 255);
            if (allowed && rgba[i + 3] == 255) continue;
            errors.Add($"Carte matériaux à corriger au pixel ({(i / 4) % regions.Width}, {(i / 4) / regions.Width}). Utilisez noir, rouge, vert, bleu ou blanc opaques, sans anticrénelage.");
            break;
        }
    }

    private static bool HasOpaquePixel(ReadOnlySpan<byte> rgba)
    {
        for (var i = 3; i < rgba.Length; i += 4)
            if (rgba[i] == 255) return true;
        return false;
    }

    internal override Dictionary<string, byte[]> Encode(LiveryProject project, byte[] paint, ImagePixels? regions) => new(StringComparer.Ordinal)
    {
        ["customskin.tga"] = LiveryTextures.Tga(project.Width, project.Height, paint,
            rle: project.LmuShowroomFormat, alpha: true, topOrigin: !project.LmuShowroomFormat),
        ["customskin_region.tga"] = LiveryTextures.Tga(project.Width, project.Height, regions!.Rgba,
            rle: false, topOrigin: !project.LmuShowroomFormat)
    };
}

internal sealed record IRacingProfile() : LiveryGameProfile("iracing", "iRacing",
    "Peinture personnelle RGB 24 bits. Profils à alpha et cartes spéculaires indisponibles.")
{
    internal override bool CanExport => true;
    internal override string[] TextureNames(LiveryProject project) => project.CustomerId <= 0
        ? throw new IOException("Renseignez l’identifiant client iRacing d’origine.")
        : ["car_" + project.CustomerId.ToString(CultureInfo.InvariantCulture) + ".tga"];
    internal override string? DetectRoot()
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "iRacing");
        return Directory.Exists(Path.Combine(root, "paint")) ? root : null;
    }

    private static bool ValidVehicle(string value) => value.Length > 0 && value == value.Trim()
        && System.Linq.Enumerable.All(value, c => char.IsAsciiLetterOrDigit(c) || c is ' ' or '_' or '-');

    internal override string Destination(string root, LiveryProject project)
    {
        if (!ValidVehicle(project.Vehicle)) throw new IOException("Identifiant de dossier iRacing invalide.");
        var destination = Path.Combine(root, "paint", project.Vehicle);
        if (!Directory.Exists(destination))
            throw new IOException("Choisissez le dossier Documents/iRacing et lancez une session avec la voiture pour créer son dossier paint.");
        return destination;
    }

    internal override void Check(LiveryProject project, ImagePixels? regions, ImagePixels? overlay, List<string> errors)
    {
        if (!ValidVehicle(project.Vehicle) || project.CustomerId <= 0)
            errors.Add("Renseignez le dossier exact de la voiture et l’identifiant client iRacing.");
        if (project.Width > 2048 || project.Height > 2048)
            errors.Add("La peinture iRacing est limitée à 2048 × 2048 pixels.");
        if (!project.LevelsPrepared)
            errors.Add("Confirmez que le template de cette voiture utilise une peinture sans canal alpha.");
    }

    internal override Dictionary<string, byte[]> Encode(LiveryProject project, byte[] paint, ImagePixels? regions) => new(StringComparer.Ordinal)
    {
        [TextureNames(project)[0]]
            = LiveryTextures.Tga(project.Width, project.Height, paint, rle: true)
    };
}
