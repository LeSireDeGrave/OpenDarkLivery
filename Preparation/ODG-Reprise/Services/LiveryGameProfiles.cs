// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Xml.Linq;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal abstract record LiveryGameProfile(string Id, string Name, string Status)
{
    public override string ToString() => Name;
    internal virtual bool CanExport => false;
    internal virtual bool CanInstall => CanExport;
    internal virtual bool InstallAsNewFolder => false;
    internal virtual bool PreservePaintAlpha => false;
    internal virtual bool PreserveAlpha(LiveryProject project) => PreservePaintAlpha;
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
        new AssettoCorsaEvoProfile(),
        new AssettoCorsaRallyProfile(),
        new IRacingProfile()
    ];
    internal static LiveryGameProfile Get(string id) =>
        System.Linq.Enumerable.FirstOrDefault(Profiles, profile => profile.Id == id)
        ?? new UnavailableGame(id, id, "Profil de jeu inconnu.");
    private sealed record UnavailableGame(string Key, string Label, string Description) : LiveryGameProfile(Key, Label, Description);
}

internal sealed record Automobilista2Profile() : LiveryGameProfile("ams2", "Automobilista 2",
    "Texture BODY de la Mercedes-AMG GT3 Evo. L’installation met à jour la seule entrée BODY du slot choisi et conserve une sauvegarde.")
{
    internal const string Vehicle = "mercedes_amg_gt3_evo";
    internal override bool CanExport => true;
    internal override string? DetectRoot()
    {
        if (!OperatingSystem.IsWindows()) return null;
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            "Steam", "steamapps", "common", "Automobilista 2");
        return File.Exists(Path.Combine(OverrideDirectory(root), Ams2Overrides.TemplateFile)) ? root : null;
    }

    internal override string Destination(string root, LiveryProject project)
    {
        if (project.Ams2Slot == null || !string.Equals(project.Vehicle, Vehicle, StringComparison.OrdinalIgnoreCase))
            throw new IOException("Choisissez le slot AMS2 de la Mercedes-AMG GT3 Evo dans Options du jeu.");
        var folder = OverrideDirectory(root);
        if (!File.Exists(Path.Combine(folder, Ams2Overrides.TemplateFile)))
            throw new IOException("Choisissez la racine Automobilista 2 contenant le XML de distribution de la voiture.");
        return folder;
    }

    internal static string OverrideDirectory(string root) =>
        Path.Combine(root, "Vehicles", "Textures", "CustomLiveries", "Overrides", Vehicle);
    internal override (int Width, int Height) OutputSize(LiveryProject project) => (4096, 6144);
    internal override string[] TextureNames(LiveryProject project) => Ams2SlotCatalog.IsKnown(project.Ams2Slot)
        ? ["body.dds", "override.xml"] : ["body.dds"];

    internal override void Check(LiveryProject project, ImagePixels? regions, ImagePixels? overlay, List<string> errors)
    {
        if (!string.Equals(project.Vehicle, Vehicle, StringComparison.OrdinalIgnoreCase))
            errors.Add("L’export DDS est disponible pour la Mercedes-AMG GT3 Evo (mercedes_amg_gt3_evo).");
        if (3 * project.Width != 2 * project.Height)
            errors.Add("Le guide UV de cette voiture doit avoir le rapport 2:3 du template Reiza.");
        if (!project.LevelsPrepared)
            errors.Add("Confirmez que le guide reprend l’atlas BODY de la Mercedes-AMG GT3 Evo.");
    }

    internal override Dictionary<string, byte[]> Encode(LiveryProject project, byte[] paint, ImagePixels? regions) =>
        EncodeWithPreview(project, paint, null);

    internal Dictionary<string, byte[]> EncodeWithPreview(LiveryProject project, byte[] paint, byte[]? preview)
    {
        var (width, height) = OutputSize(project);
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal) { ["body.dds"] = LiveryDds.EncodeBc1(width, height, paint) };
        if (project.Ams2Slot is { } slot && Ams2SlotCatalog.IsKnown(slot))
        {
            var image = preview == null ? null : new XElement("PREVIEWIMAGE", new XAttribute("PATH", Ams2Preview.ExportName));
            var document = new XElement("USER_OVERRIDES",
                new XElement("LIVERY_OVERRIDE", new XAttribute("LIVERY", slot),
                    new XAttribute("NAME", "OpenDarkLivery"), new XAttribute("BASELIVERY", "Default"),
                    image,
                    new XElement("TEXTURE", new XAttribute("NAME", "BODY"), new XAttribute("PATH", "body.dds"))));
            files["override.xml"] = Encoding.UTF8.GetBytes(document.ToString());
        }
        if (preview != null)
        {
            Ams2Preview.Validate(preview);
            files.Add(Ams2Preview.ExportName, preview);
        }
        return files;
    }
}

internal sealed record AssettoCorsaEvoProfile() : LiveryGameProfile("acevo", "Assetto Corsa EVO",
    "Livrée externe liée à une voiture sauvegardée. Redémarrez AC EVO après le transfert et choisissez la livrée dans la personnalisation.")
{
    internal override bool CanExport => true;
    internal override string? DetectRoot() => AceEvoGarage.DetectRoot();
    internal override bool PreserveAlpha(LiveryProject project) => project.AceEvo?.CarGuid == null;
    internal override string[] TextureNames(LiveryProject project) => project.AceEvo?.CarGuid == null
        ? ["peinture-intermediaire.png"] : [AceEvoTextures.Manifest, AceEvoTextures.Color];
    internal override void Check(LiveryProject project, ImagePixels? regions, ImagePixels? overlay, List<string> errors)
    {
        if (project.AceEvo is not { CarGuid: not null } target) return;
        if (AceEvoGarage.NativeId(project.Vehicle) != target.NativeModel)
            errors.Add("Le modèle de la voiture sauvegardée ne correspond pas au gabarit du projet.");
        if (!AceEvoTextures.ValidDimension(project.Width) || !AceEvoTextures.ValidDimension(project.Height))
            errors.Add("L’atlas AC EVO doit avoir des dimensions en puissances de deux jusqu’à 4096 px.");
    }
    internal override Dictionary<string, byte[]> Encode(LiveryProject project, byte[] paint, ImagePixels? regions) =>
        EncodeWithMaps(project, paint, null);

    internal Dictionary<string, byte[]> EncodeWithMaps(LiveryProject project, byte[] paint, IReadOnlyDictionary<string, byte[]>? optional) =>
        project.AceEvo?.CarGuid == null
        ? new(StringComparer.Ordinal) { ["peinture-intermediaire.png"] = LiveryTextures.EncodePng(project.Width, project.Height, paint) }
        : AceEvoTextures.Encode(project, paint, optional);
}

internal sealed record LeMansUltimateProfile() : LiveryGameProfile("lmu", "Le Mans Ultimate",
    "Deux TGA pour le showroom. Dans LMU, utilisez Reload pour lire les fichiers locaux et contrôler les matériaux. Upload est une action serveur distincte.")
{
    internal static readonly string ShowroomDirectory = Path.Combine("UserData", "Liveries");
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
        var destination = Path.Combine(root, ShowroomDirectory);
        if (!Directory.Exists(destination))
            throw new IOException("Ouvrez le showroom LMU pour préparer UserData/Liveries.");
        return destination;
    }

    internal override void Check(LiveryProject project, ImagePixels? regions, ImagePixels? overlay, List<string> errors)
    {
        var vehicle = WorkshopCatalog.Resolve(Id, project.VehicleClass, project.Vehicle);
        if (WorkshopCatalog.LmuTemplateConflict(vehicle, project.Template) is { } conflict) errors.Add(conflict);
        if (!project.LevelsPrepared)
            errors.Add("Confirmez que les niveaux et les protections du template de la voiture ont été vérifiés.");
        if (overlay == null || !overlay.HasAlpha || !HasOpaquePixel(overlay.Rgba))
            errors.Add("Fournissez un PNG transparent contenant les éléments de carrosserie protégés.");
        if (regions == null)
        {
            errors.Add("La carte de matériaux d’origine est absente ou a été modifiée.");
            return;
        }
        var invalid = LiveryTextures.FirstInvalidLmuRegionPixel(regions);
        if (invalid >= 0)
            errors.Add($"Carte matériaux à corriger au pixel ({invalid % regions.Width}, {invalid / regions.Width}). Utilisez noir, rouge, vert, bleu ou blanc opaques, sans anticrénelage.");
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
    "Peintures pilote et équipe, numéro personnalisé et canal alpha selon le template. Cartes spéculaires séparées.")
{
    internal override bool CanExport => true;
    internal override bool PreserveAlpha(LiveryProject project) => project.IRacing?.Alpha == true;
    internal override string[] TextureNames(LiveryProject project) => project.CustomerId <= 0
        ? throw new IOException("Renseignez l’identifiant pilote ou équipe iRacing.")
        : ["car_" + (project.IRacing?.CustomNumber == true ? "num_" : "") + (project.IRacing?.Team == true ? "team_" : "")
            + project.CustomerId.ToString(CultureInfo.InvariantCulture) + ".tga"];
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
            errors.Add("Renseignez le dossier exact de la voiture et l’identifiant pilote ou équipe iRacing.");
        if (project.Width != project.Height || project.Width is not (1024 or 2048))
            errors.Add("La carrosserie iRacing doit être carrée, en 1024 ou 2048 pixels selon son template.");
        if (!project.LevelsPrepared)
            errors.Add("Confirmez les options de peinture indiquées sur le template iRacing.");
    }

    internal override Dictionary<string, byte[]> Encode(LiveryProject project, byte[] paint, ImagePixels? regions) => new(StringComparer.Ordinal)
    {
        [TextureNames(project)[0]]
            = LiveryTextures.Tga(project.Width, project.Height, paint, rle: true, alpha: PreserveAlpha(project))
    };
}
