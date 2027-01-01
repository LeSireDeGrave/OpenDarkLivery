// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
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

#if ODL_STUDIO_PRODUCT
internal sealed record CatalogOutput(string NativeId,string Format="",int Width=0,int Height=0,string Template="",string Files="")
{
    internal static CatalogOutput Describe(string game,string id)
    {
        return LiveryGames.Get(game) switch
        {
            Automobilista2Profile when Ams2Vehicle.Find(id) is {} car =>
                new(car.Id,"DDS",car.BodyWidth,car.BodyHeight,car.Template,"body.dds"),
            LeMansUltimateProfile => new(id,"TGA",Files:string.Join(" + ",LeMansUltimateProfile.Pair)),
            AssettoCorsaRallyProfile => new(id,"DDS",4096,4096,Files:"body_livery_albedo.dds"),
            PmrProfile when PmrLivery.TemplateStem(id) is {} stem => new(id,"DDS",4096,4096,stem),
            AssettoCorsaEvoProfile => new(id,"PNG",Files:"peinture-intermediaire.png (intermédiaire)"),
            AssettoCorsaProfile => new(id,"DDS"),
            _ => new(id)
        };
    }
}
#endif

internal static class LiveryGames
{
    internal static IReadOnlyList<LiveryGameProfile> Profiles { get; } =
    [
        new LeMansUltimateProfile(),
        new Automobilista2Profile(null, IsGameSelection: true),
        new AssettoCorsaEvoProfile(),
        new AssettoCorsaRallyProfile(),
        new AssettoCorsaProfile(),
        new PmrProfile()
    ];
    internal static LiveryGameProfile Get(string id, bool studioEnabled = true) =>
        id == "studio3d" ? studioEnabled
            ? new UnavailableGame(id, "Studio 3D", "Exportez le modèle en OBJ, GLB ou glTF depuis l’aperçu 3D.")
            : new UnavailableGame(id, "Projet UV", "Aucun simulateur associé à ce projet.")
        // Preserve projects created before the V1 scope change.
        : id == "iracing" ? new IRacingProfile()
        : id == LibreCorsaProfile.GameId ? new LibreCorsaProfile()
        : System.Linq.Enumerable.FirstOrDefault(Profiles, profile => profile.Id == id)
        ?? new UnavailableGame(id, id, "Profil de jeu inconnu.");
    internal static bool CanOpenDelivery(LiveryProject project) =>
        Profiles.Any(profile => profile.Id == project.Game) || Get(project).CanExport;
    internal static LiveryGameProfile Get(LiveryProject project, bool studioEnabled = true) => project.Game == "ams2"
        ? new Automobilista2Profile(Ams2Vehicle.ForProject(project)) : Get(project.Game, studioEnabled);
    private sealed record UnavailableGame(string Key, string Label, string Description) : LiveryGameProfile(Key, Label, Description);
}

internal sealed record Automobilista2Profile(Ams2Vehicle? Car, bool IsGameSelection = false) : LiveryGameProfile("ams2", "Automobilista 2",
    Car != null ? $"Texture BODY de la {Car.Name}. L’installation met à jour l’entrée BODY du slot choisi et conserve une sauvegarde."
    : IsGameSelection ? "Sélectionnez une voiture pour vérifier la disponibilité de l’export BODY DDS." : NoExport)
{
    internal const string Vehicle = "mercedes_amg_gt3_evo";
    internal const string NoExport = "Profil BODY natif manquant pour ce véhicule. Exportez la texture PNG depuis Exporter.";
    internal Automobilista2Profile() : this(Ams2Vehicle.Mercedes) { }
    internal override bool CanExport => Car != null;
    internal override string? DetectRoot()
    {
        if (WorkshopCatalog.SteamInstallation(Id) is not { Root: var root }) return null;
        if (IsGameSelection) return root;
        return Car != null && File.Exists(Path.Combine(OverrideDirectory(root, Car), Car.DistributionFile)) ? root : null;
    }

    internal override string Destination(string root, LiveryProject project)
    {
        EnsureCompatible(project);
        var car = Car!;
        if (!Ams2SlotCatalog.IsSelected(project, car))
            throw new IOException($"Choisissez le slot AMS2 de la {car.Name} dans Options du jeu.");
        var folder = OverrideDirectory(root, car);
        if (!File.Exists(Path.Combine(folder, car.DistributionFile)))
            throw new IOException("Choisissez la racine Automobilista 2 contenant le XML de distribution de la voiture.");
        return folder;
    }

    internal static string OverrideDirectory(string root, Ams2Vehicle? car = null) =>
        Path.Combine(root, "Vehicles", "Textures", "CustomLiveries", "Overrides", (car ?? Ams2Vehicle.Mercedes).AtlasOwner.Id);
    internal override (int Width, int Height) OutputSize(LiveryProject project) =>
        Car == null ? base.OutputSize(project) : (Car.BodyWidth, Car.BodyHeight);
    private string ConfigurationName => Car == Ams2Vehicle.Mercedes ? "override.xml" : Car!.UserFile;
    internal override string[] TextureNames(LiveryProject project) => Car == null ? []
        : Ams2SlotCatalog.IsSelected(project, Car) ? ["body.dds", ConfigurationName] : ["body.dds"];

    internal override void Check(LiveryProject project, ImagePixels? regions, ImagePixels? overlay, List<string> errors)
    {
        var vehicle = WorkshopCatalog.Resolve(project.Game, project.VehicleClass, project.Vehicle);
        if (CompatibilityError(project, vehicle) is { } reason)
        {
            errors.Add(reason);
            return;
        }
        var (width, height) = Car!.AtlasSize;
        if ((long)height * project.Width != (long)width * project.Height)
            errors.Add($"Le guide UV de la {vehicle.Label} doit reprendre les proportions du gabarit Reiza de {width} × {height} px.");
        if (!project.LevelsPrepared)
            errors.Add($"La correspondance du guide avec l’atlas BODY de la {vehicle.Label} reste à vérifier. Utilisez Vérifier le gabarit et les ressources.");
    }

    private string? CompatibilityError(LiveryProject project, WorkshopVehicle vehicle)
    {
        if (project.Game != Id)
            return $"Le profil {Name} est incompatible avec le projet {LiveryGames.Get(project.Game).Name} de la {vehicle.Label}.";
        if (WorkshopCatalog.Ams2TemplateConflict(vehicle, project.Template) is { } conflict) return conflict;
        if (Car == null) return $"{NoExport} ({vehicle.Label}).";
        if (!Car.MatchesId(project.Vehicle))
            return $"Le profil d’export de la {Car.Name} est incompatible avec la {vehicle.Label}.";
        var category = vehicle.Reference?.Class;
        if (category != null && !string.Equals(project.VehicleClass, category.Name, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(project.VehicleClass.Replace(" ", ""), category.Name.Replace(" ", ""), StringComparison.OrdinalIgnoreCase)
            && !string.Equals(project.VehicleClass, category.Id, StringComparison.OrdinalIgnoreCase)
            && !(Car == Ams2Vehicle.Mercedes && project.VehicleClass == "GT3"))
            return $"La catégorie {project.VehicleClass} ne correspond pas à la {vehicle.Label} ({category.Name}).";
        if (Car.OfficialPsdHash != null && Ams2Vehicle.TemplateOwner(project.Template) != Car.AtlasOwner)
            return $"Identité du template UV non vérifiée pour la {vehicle.Label}. Associez son gabarit BODY Reiza.";
        if ((Car.Package != null || Car == Ams2Vehicle.Mercedes) && project.OfficialTemplateHash != Car.OfficialPsdHash)
            return $"Associez le PSD officiel Reiza de la {vehicle.Label} pour activer son export natif.";
        if (Car.OfficialGuideHash is { } guideHash && project.GuideHash != guideHash)
            return $"Associez le filaire BODY du gabarit officiel Reiza pour la {vehicle.Label}.";
        return null;
    }

    private void EnsureCompatible(LiveryProject project)
    {
        var errors = new List<string>();
        Check(project, null, null, errors);
        if (errors.Count > 0) throw new InvalidDataException(string.Join("\n", errors));
    }

    internal override Dictionary<string, byte[]> Encode(LiveryProject project, byte[] paint, ImagePixels? regions) =>
        EncodeWithPreview(project, paint, null);

    internal Dictionary<string, byte[]> EncodeWithPreview(LiveryProject project, byte[] paint, byte[]? preview,
        string? bc3Directory = null, byte[]? bc3Body = null)
    {
        EnsureCompatible(project);
        var (width, height) = OutputSize(project);
        if ((Car == Ams2Vehicle.McLaren || bc3Body != null) && project.Ams2Slot is { } nativeSlot)
        {
            if (bc3Directory == null || bc3Body == null)
                throw new InvalidDataException("L’export BC3 exige le BODY d’origine du slot et un masque de peinture confirmé.");
            var configuration = Ams2Overrides.PrepareBc3Configuration(bc3Directory, nativeSlot, bc3Body, preview, Car!, project.Ams2ObservedSlot);
            var native = new Dictionary<string, byte[]>(StringComparer.Ordinal)
            {
                ["body.dds"] = bc3Body,
                [ConfigurationName] = configuration
            };
            if (preview != null) native.Add(Ams2Preview.ExportName, preview);
            return native;
        }
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal) { ["body.dds"] = LiveryDds.EncodeBc1(width, height, paint) };
        if (project.Ams2Slot is { } slot && Ams2SlotCatalog.IsSelected(project, Car!))
        {
            var image = preview == null ? null : new XElement("PREVIEWIMAGE", new XAttribute("PATH", Ams2Preview.ExportName));
            var document = new XElement("USER_OVERRIDES",
                new XElement("LIVERY_OVERRIDE", new XAttribute("LIVERY", slot),
                    new XAttribute("NAME", "OpenDarkLivery"), new XAttribute("BASELIVERY", "Default"),
                    image,
                    new XElement("TEXTURE", new XAttribute("NAME", "BODY"), new XAttribute("PATH", "body.dds"))));
            files[ConfigurationName] = Encoding.UTF8.GetBytes(document.ToString());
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
        var vehicle = WorkshopCatalog.Resolve(Id, project.VehicleClass, project.Vehicle);
        if (WorkshopCatalog.KnownTemplateConflict(vehicle, project.Template) is { } conflict) errors.Add(conflict);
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
    internal const string Body = "customskin.tga", Region = "customskin_region.tga";
    internal static string[] Pair => [Body, Region];
    internal override string[] TextureNames(LiveryProject project) => Pair;
    internal override string? DetectRoot()
    {
        if (!OperatingSystem.IsWindows()) return null;
        if (WorkshopCatalog.SteamInstallation(Id) is { } steam && IsGameRoot(steam.Root)) return steam.Root;
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            "Steam", "steamapps", "common", "Le Mans Ultimate");
        return IsGameRoot(root) ? root : null;
    }

    private static bool IsGameRoot(string root) => File.Exists(Path.Combine(root, "start_protected_game.exe"))
        && Directory.Exists(Path.Combine(root, "Support", "LiveryTemplates"));

    internal override string Destination(string root, LiveryProject project) => Showroom(root);
    internal static string Showroom(string root)
    {
        if (!IsGameRoot(root)) throw new IOException("Choisissez la racine Steam de Le Mans Ultimate.");
        LiveryDelivery.CheckDirectory(root);
        LiveryDelivery.CheckDirectory(Path.Combine(root, "UserData"));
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
            errors.Add("Les niveaux et protections du gabarit ne disposent pas d’une vérification enregistrée. Utilisez Vérifier le gabarit et les ressources.");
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

    internal override Dictionary<string, byte[]> Encode(LiveryProject project, byte[] paint, ImagePixels? regions) =>
        LmuDirectDelivery.EncodePair(project, paint, regions);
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

    private static bool ValidVehicle(string value) => Segments(value).All(segment =>
        segment.Length > 0 && segment == segment.Trim()
        && segment.All(c => char.IsAsciiLetterOrDigit(c) || c is ' ' or '_' or '-'));

    private static string[] Segments(string value) => value.Split('/', '\\');

    internal override string Destination(string root, LiveryProject project)
    {
        if (!ValidVehicle(project.Vehicle)) throw new IOException("Identifiant de dossier iRacing invalide.");
        var destination = Path.Combine([root, "paint", .. Segments(project.Vehicle)]);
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
