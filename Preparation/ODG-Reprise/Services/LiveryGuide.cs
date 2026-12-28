// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record LiveryGuideInstructions(string Template, string Verify, string Files, string Install, string Play)
{
    internal static LiveryGuideInstructions For(string game) => game switch
    {
        "pmr" => new(
            "Choisissez une voiture accessible dans votre garage PMR et son guide UV GIANTS 4096 × 4096. Pour Ford et Holden, importez aussi le ZIP AusV8 intact. Pour BMW et Porsche, localisez le jeu et ses matériaux d’origine.",
            "Vérifiez le modèle et la carrosserie au format natif de 4096 × 4096.",
            "ODL prépare le ZIP PMR avec son descripteur XML, ses matériaux DDS et sa miniature.",
            "Installez le ZIP dans le dossier mods du profil ProjectMotorRacing. Une mise à jour sauvegarde le paquet précédent.",
            "Dans PMR, activez le mod local et sélectionnez la voiture puis la livrée. ModHub utilise une publication distincte."),
        "ac" => new(
            "Sélectionnez le modèle exact dans le catalogue local. Importez le filaire de carrosserie du SDK ou du mod et, si besoin, une peinture existante.",
            "Vérifiez les proportions, le modèle et la texture de carrosserie. Un même nom de DDS peut servir à plusieurs voitures.",
            "ODL produit la carrosserie DDS et conserve les textures compatibles reçues.",
            "Fermez la session en piste ou le showroom. Créez une nouvelle livrée ou sélectionnez celle à mettre à jour. La restauration est proposée pour les versions compatibles.",
            "Dans Assetto Corsa ou Content Manager, actualisez la liste des livrées de la voiture, choisissez la nouvelle peinture puis ouvrez le showroom et vérifiez-la en piste."),
        "lmu" => new(
            "Chargez le PSD ou XCF de la voiture dans Support/LiveryTemplates. Gardez le carbone, les plaques et le calque de niveaux. Associez la carte de régions de cette voiture.",
            "Vérifiez les protections et les couleurs de la carte de régions. La Porsche RSR-19 GTE et la Porsche GT3 R LMGT3 ont des templates distincts.",
            "Exportez customskin.tga et customskin_region.tga ensemble. La carte de régions règle les matériaux.",
            "Le dossier UserData/Liveries est partagé par le showroom. Vérifiez le modèle sélectionné dans LMU avant de remplacer les deux fichiers.",
            "Dans LMU, ouvrez Teams → Liveries, sélectionnez votre équipe puis Apply to a New Car. Choisissez le modèle exact et cliquez sur RELOAD dans le showroom. Examinez les faces et les matériaux. Statut de publication ODL : non publiée. L’upload, son approbation et l’assignation à la course se font dans LMU."),
        "ams2" => new(
            "Sélectionnez le gabarit BODY Reiza du modèle exact. Hors liste assistée, extrayez le RAR puis importez le PSD ou le filaire PNG. Vérifiez le profil XML et le numéro de livrée. Pour l’Oreca 07, « Utiliser le gabarit officiel Reiza » associe le PSD et son filaire vérifié.",
            "Gardez le filaire visible dans Création pour vérifier le placement. Dans Installer la livrée, choisissez un slot attesté pour la voiture et le build. Le bouton ? explique comment afficher les identifiants en jeu.",
            "Préparez le BODY DDS. L’export d’un slot vérifié peut aussi inclure le XML et une vignette.",
            "Fermez AMS2. Relisez le slot, le dossier Overrides de cette voiture et le lien BODY qui sera remplacé. ODL conserve les fichiers précédents.",
            "Relancez AMS2. Ouvrez la sélection de véhicules, choisissez la catégorie et le modèle indiqués ici, puis sélectionnez la livrée du slot remplacé. Ouvrez le showroom et examinez l’avant, les deux flancs et l’arrière."),
        "acevo" => new(
            "Importez le dossier Kunos du modèle en conservant EXT_Skin.psd dans son dossier d’origine. Ne fusionnez pas les dossiers. Dans AC EVO, choisissez une livrée de course unie sur la bonne voiture, personnalisez-la et enregistrez-la dans Mes voitures.",
            "Dans Options du jeu, associez le vrai SavedCar au template. Vérifiez les PNG de couleur, détail et matériaux et leur liaison dans le manifeste.",
            "Le paquet natif contient external_livery.json et EXT_Skin_C.png. Joignez EXT_Skin_D.png et les autres cartes prévues pour cette livrée si vous les utilisez. Le ZIP est facultatif.",
            "Fermez AC EVO. Relisez le GUID de la voiture et le dossier ExternalLiveries de cette livrée avant de confirmer.",
            "Relancez AC EVO → Mes voitures. Ouvrez la sauvegarde liée puis la personnalisation et sélectionnez la livrée externe. Contrôlez peinture, bordures et reflets. Si nécessaire, régénérez uniquement les caches de cette livrée selon le guide Kunos."),
        "acr" => new(
            "Dans acr/Content/LiveryTemplates, consultez le Readme.pdf fourni avec votre version et chargez l’atlas carrosserie du bon modèle. Identifiez les vitrages et le bandeau séparément.",
            "Vérifiez l’identité du modèle, l’alpha et les cartes ou paramètres de matériau selon le Readme du jeu installé.",
            "Préparez body_livery_albedo.dds, livery.json, l’icône et les cartes nécessaires à ce modèle.",
            "Fermez Rally. ODL installe la livrée sous le dossier du modèle. Réinstallez depuis le même projet pour la mettre à jour. Restaurer une version remet la sauvegarde choisie.",
            "Relancez Rally et ouvrez le menu de sélection du véhicule. Sur le bon modèle, choisissez votre nouvelle livrée. Vérifiez-la au garage puis lancez une spéciale pour contrôler le rendu en situation."),
        "iracing" => new(
            "Téléchargez le PSD officiel de la voiture possédée depuis son écran de peinture. Associez le dossier paint réellement créé par iRacing pour ce modèle.",
            "Dans Options du jeu, renseignez votre identifiant pilote ou équipe et les options de numéro et d’alpha du template. Contrôlez le nom de fichier calculé.",
            "Préparez le TGA de la variante choisie. Exportez séparément la carte spéculaire si elle est utilisée.",
            "Vérifiez le dossier Documents/iRacing/paint de la voiture et le TGA de votre identifiant. ODL conserve les fichiers remplacés.",
            "Lancez une session d’essai avec la voiture exacte et le compte correspondant. Si les textures sont déjà en mémoire, rechargez les peintures avec Ctrl+R. Examinez le numéro, les sponsors et les matériaux. L’affichage local et le partage aux autres pilotes sont distincts."),
        LibreCorsaProfile.GameId => new(
            "Importez le PNG officiel de votre véhicule et de la disposition choisie.",
            "Vérifiez le véhicule, la disposition et la texture finale de 2048 × 2048 px.",
            "Le ZIP contient mod.json, le PNG de la livrée et ses crédits.",
            "Fermez LibreCorsa Desktop. ODL copie le paquet dans Documents/LibreCorsa/mods. Le ZIP peut aussi être importé depuis Mods.",
            "Relancez LibreCorsa Desktop, choisissez le véhicule exact au garage et sélectionnez la livrée installée. Examinez l'avant, les flancs et l'arrière."),
        _ => throw new ArgumentException("Jeu inconnu.", nameof(game))
    };
}

internal sealed record LiveryGuideEvent(DateTimeOffset At, string Details);
internal sealed record LiveryGuideObservation(DateTimeOffset At, bool Visible, string GameVersion, string Details, string? Capture);
internal sealed record LiveryGuideEvidence(LiveryGuideEvent? Export = null, LiveryGuideEvent? Isolated = null,
    LiveryGuideEvent? Installation = null, LiveryGuideObservation? Observation = null, int Step = -1);

internal enum Ams2InstallStep { Verify, Detect, Launch, Locate, Slot, Install, View, Thumbnail }

internal sealed record Ams2InstallProgress(Ams2InstallStep Step = Ams2InstallStep.Verify,
    string? Root = null, string? Number = null, int? Slot = null, Ams2SlotObservation? Observation = null,
    string? Variant = null, string? Artwork = null, string? Backup = null, string? Build = null,
    string? ThumbnailSource = null, string? ThumbnailBackup = null, Ams2LiveryCatalogue.Choice? CatalogueChoice = null,
    bool ManualSlot = false, bool CatalogueBatch = false);

internal sealed record GuidedDeliveryChoice(string? Root = null, string? Variant = null, AceEvoTarget? EvoTarget = null,
    string? Destination = null, string? Texture = null);

internal sealed record DeliveryBinding(string Game, string Category, string Vehicle, string Material,
    WorkshopResources Resources, int Width, int Height, string[] Outputs, AceEvoTarget? Evo, string? BodyMaterial = null);

internal static class LiveryGuideJournal
{
    internal static string Key(Document document, bool ignoreAms2Slot = false)
    {
        var s = OdlGraphMapper.Capture(document, captureBlobs: false).Scene;
        // The active layer, guide visibility and save timestamp are not part of the livery.
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            s.Id, s.Title, Livery = ignoreAms2Slot && s.Livery != null
                ? s.Livery with { Ams2Slot = null, Ams2ObservedSlot = null } : s.Livery,
            s.LayeredSource, s.Page, s.Layers, s.Objects, s.Resources
        })));
    }

    private static string Folder(Guid project) => Path.Combine(CandidatePaths.DataDirectory, "guide-livrees", project.ToString("N"));
    private static string FilePath(Guid project, string key) => Path.Combine(Folder(project), key + ".json");
    private static string PositionKey(LiveryProject project) => "position-" + Convert.ToHexString(SHA256.HashData(
        JsonSerializer.SerializeToUtf8Bytes(new { project.Game, project.Vehicle, project.VehicleClass, project.GuideHash })));

    private static string DeliveryKey(LiveryProject source, string material) =>
        "destinations-" + PositionKey(source) + "-" + Convert.ToHexString(SHA256.HashData(
            JsonSerializer.SerializeToUtf8Bytes(new { source.Model?.Sha256, source.Width, source.Height, material })));

    internal static DeliveryBinding[] Destinations(Guid id, LiveryProject source, string material)
    {
        var path = FilePath(id, DeliveryKey(source, material));
        try { return File.Exists(path) ? JsonSerializer.Deserialize<DeliveryBinding[]>(File.ReadAllBytes(path)) ?? [] : []; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return []; }
    }

    internal static void SaveDestination(Guid id, LiveryProject source, DeliveryBinding value)
    {
        var prior = Destinations(id,source,value.Material);
        Write(id,DeliveryKey(source,value.Material),new[]{value}.Concat(prior.Where(x =>
            x.Game!=value.Game || x.Vehicle!=value.Vehicle || x.Category!=value.Category ||
            x.Resources.GuideContentKey!=value.Resources.GuideContentKey)).ToArray());
    }

    internal static int ReadStep(Guid id, LiveryProject project) => Read(id, PositionKey(project)).Step;
    internal static void SaveStep(Guid id, LiveryProject project, int step) =>
        Update(id, PositionKey(project), log => log with { Step = step });

    // Legacy projects described the common atlas as LMP2. A user choice belongs
    // to this document and atlas only, never to every Oreca or to the PSD.
    internal static bool HasSharedOrecaAtlas(LiveryProject project) =>
        project.Game == "ams2" && Ams2Vehicle.Oreca.MatchesId(project.Vehicle) && project.VehicleClass == "LMP2"
        && project.GuideHash == Ams2Vehicle.Oreca.OfficialGuideHash
        && Ams2Vehicle.TemplateOwner(project.Template) == Ams2Vehicle.Oreca;

    internal static void SelectOrecaTarget(Guid id, LiveryProject project, Ams2Vehicle target)
    {
        if (!HasSharedOrecaAtlas(project) || target.AtlasOwner != Ams2Vehicle.Oreca)
            throw new InvalidDataException("Gabarit incompatible avec cette variante de l’Oreca.");
        Write(id, "ams2-target-" + PositionKey(project), target.Id);
    }

    internal static LiveryProject Ams2Target(Guid id, LiveryProject source)
    {
        if (!HasSharedOrecaAtlas(source)) return source;
        var path = FilePath(id, "ams2-target-" + PositionKey(source));
        if (!File.Exists(path)) return source;
        var target = JsonSerializer.Deserialize<string>(File.ReadAllBytes(path));
        if (target == Ams2Vehicle.Oreca.Id) return source;
        if (target != Ams2Vehicle.OrecaGen1.Id) throw new InvalidDataException("Variante de l’Oreca inconnue.");
        LiveryBasePaint Bind(LiveryBasePaint paint) =>
            paint.Game == source.Game && paint.Vehicle == source.Vehicle && paint.GuideHash == source.GuideHash
                ? paint with { Vehicle = target } : throw new InvalidDataException("Peinture incompatible avec le gabarit de l’Oreca.");
        return source with { Vehicle = target, VehicleClass = "LMP2 Gen1", Ams2Slot = null, Ams2ObservedSlot = null,
            Paint = source.Paint == null ? null : Bind(source.Paint), PaintCopies = source.PaintCopies?.Select(Bind).ToArray() };
    }

    internal static Ams2InstallProgress ReadReceived(Guid id)
    {
        var path = FilePath(id, "ams2-received");
        return File.Exists(path) ? JsonSerializer.Deserialize<Ams2InstallProgress>(File.ReadAllBytes(path)) ?? new() : new();
    }

    internal static void SaveReceived(Guid id, Ams2InstallProgress progress) => Write(id, "ams2-received", progress);

    internal static Ams2InstallProgress ReadAms2Install(Guid id, LiveryProject project)
    {
        var path = FilePath(id, "ams2-install-" + PositionKey(project));
        if (!File.Exists(path)) return new();
        return JsonSerializer.Deserialize<Ams2InstallProgress>(File.ReadAllBytes(path)) ?? new();
    }

    internal static void SaveAms2Install(Guid id, LiveryProject project, Ams2InstallProgress install) =>
        Write(id, "ams2-install-" + PositionKey(project), install);

    internal static GuidedDeliveryChoice ReadDeliveryChoice(Guid id, LiveryProject project)
    {
        var path = FilePath(id, "delivery-choice-" + PositionKey(project));
        try { return File.Exists(path) ? JsonSerializer.Deserialize<GuidedDeliveryChoice>(File.ReadAllBytes(path)) ?? new() : new(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }

    internal static void SaveDeliveryChoice(Guid id, LiveryProject project, GuidedDeliveryChoice choice) =>
        Write(id, "delivery-choice-" + PositionKey(project), choice);

    internal static LiveryGuideEvidence Read(Guid project, string key)
    {
        var file = FilePath(project, key);
        return File.Exists(file) ? JsonSerializer.Deserialize<LiveryGuideEvidence>(File.ReadAllBytes(file)) ?? new() : new();
    }

    internal static void Update(Guid project, string key, Func<LiveryGuideEvidence, LiveryGuideEvidence> change) =>
        Write(project, key, change(Read(project, key)));

    private static void Write<T>(Guid project, string key, T value)
    {
        var file = FilePath(project, key);
        var folder = Directory.CreateDirectory(Folder(project)).FullName;
        var stage = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.WriteAllBytes(stage, JsonSerializer.SerializeToUtf8Bytes(value));
            File.Move(stage, file, overwrite: true);
        }
        finally { if (File.Exists(stage)) File.Delete(stage); }
    }

    internal static string Attach(Guid project, string source)
    {
        using var input = File.OpenRead(source);
        if (input.Length is < 16 or > 24 * 1024 * 1024) throw new InvalidDataException("Choisissez une capture PNG ou JPEG de 24 Mio maximum.");
        using var codec = SKCodec.Create(input) ?? throw new InvalidDataException("Capture illisible.");
        var extension = codec.EncodedFormat switch
        {
            SKEncodedImageFormat.Png => ".png", SKEncodedImageFormat.Jpeg => ".jpg",
            _ => throw new InvalidDataException("Choisissez une capture PNG ou JPEG.")
        };
        if (codec.Info.Width <= 0 || codec.Info.Height <= 0 || (long)codec.Info.Width * codec.Info.Height > 40_000_000)
            throw new InvalidDataException("Dimensions de capture hors limites.");
        var folder = Directory.CreateDirectory(Folder(project)).FullName;
        var destination = Path.Combine(folder, Guid.NewGuid().ToString("N") + extension);
        using var original = File.OpenRead(source);
        using var output = File.Open(destination, FileMode.CreateNew);
        original.CopyTo(output);
        return destination;
    }
}
