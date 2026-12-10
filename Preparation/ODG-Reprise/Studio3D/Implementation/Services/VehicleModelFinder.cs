// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record VehicleModelEntry(string Name, string Tags, string Collection, string Slug, string Sha256)
{
    internal string DownloadUrl => $"https://models.vinish.dev/{Collection}/{Slug}.glb";
    internal string SourceUrl => $"https://vinish.dev/free-3d-models/{Collection}";
    internal string Credit => $"« {Name} » par vinish.dev · CC BY 4.0 · {SourceUrl} · https://creativecommons.org/licenses/by/4.0/";
    public override string ToString() => $"{Name} · {Tags}";
}

internal sealed record VehicleModelLead(string Name, Uri Source, string Evidence, string Remaining);

internal static class VehicleModelFinder
{
    private static readonly VehicleModelEntry[] Catalog =
    [
        new("Executive Sedan", "berline route", "realistic-cars", "executive-sedan",
            "EBEE0B15F33EA53442B8F0B803CCEACBA636F935BDC89B78220F4D18671B408C"),
        new("Boxy Off-Roader", "tout-terrain 4×4", "realistic-cars", "boxy-off-roader",
            "E05C64F1B8F131C1A1D88D55C506AFC008BBD5378A8523123DC006C5812ABA7E"),
        new("GT Race Car", "GT compétition circuit", "racing", "gt-race-car",
            "91D04B2FB47E2D7D2158D65ADCDBF74279AA2FB713BF5E572F36715124E955D5")
    ];

    internal static IReadOnlyList<VehicleModelLead> ForVehicle(WorkshopVehicle vehicle)
    {
        var id = vehicle.Reference?.Car.Id ?? vehicle.Id;
        return (vehicle.Game,id) switch
        {
            ("lmu","porsche-911-rsr-19") =>
            [
                new("Porsche 911 RSR-19 GTE · Le Mans Ultimate",
                    new("https://lemansultimate.com/cars/porsche-911-rsr-19/"),
                    "Variante GTE confirmée par Studio 397. PSD officiel dans l’installation LMU.",
                    "Maillage extérieur et concordance avec le PSD à obtenir auprès de Studio 397."),
                new("Porsche 911 RSR GTE (2020)",new("https://sketchfab.com/3d-models/porsche-911-rsr-gte-2020-8ed2267ab5a745f695e4ea9bf0272712"),
                    "Licence CC BY affichée sur la fiche.", "Origine de la géométrie, variante 2019 et atlas LMU à vérifier.")
            ],
            ("lmu" or "ams2", "bmw-m-hybrid-v8") =>
            [
                new("BMW M Hybrid V8 · dossier technique BMW",
                    new("https://www.press.bmwgroup.com/global/article/detail/T0407839EN/bmw-m-hybrid-v8%3A-bmw-m-motorsport-media-guide?language=en"),
                    "Dimensions et références constructeur.", "Atlas et maillage autorisé à documenter pour ce simulateur."),
                new("BMW M Hybrid V8 · piste vecarz",
                    new("https://sketchfab.com/3d-models/bmw-m-hybrid-v8-wwwvecarzcom-beac4b9b7cb9407d865fa4ad3c4ee60b"),
                    "Licence CC BY affichée. La fiche crédite un tiers pour l’actif.",
                    "Auteur du maillage initial, droits d’adaptation, variante et concordance UV à établir.")
            ],
            ("ams2","mercedes-amg-gt3-evo") or ("ams2","mercedes_amg_gt3_evo") =>
            [
                new("Mercedes-AMG GT3 Evo 2020",new("https://sketchfab.com/3d-models/mercedes-amg-gt3-evo-2020-wwwvecarzcom-39e77243109f4e5cb7134b6f31c8f619"),
                    "Licence CC BY affichée et contributeur antérieur cité.", "Origine du maillage initial et raccords avec le gabarit Reiza à vérifier.")
            ],
            ("acevo","mazda-mx-5-na-1994") =>
            [
                new("Mazda Miata MX-5 NA par Lexyc16",new("https://sketchfab.com/3d-models/mazda-miata-mx-5-na-d51fcd44b74f4daf8012c41e0400c041"),
                    "Modèle Blender sous CC BY 4.0. La fiche comporte la mention NoAI.",
                    "Millésime, dimensions de la carrosserie et atlas Kunos à vérifier."),
                new("XM-5 94 · mod Live for Speed 78B46C", new("https://www.lfs.net/files/vehmods/78B46C"),
                    "Dérivés autorisés sous CC BY. Le mod cite le modèle Lexyc16 et le portage de Federico Testa.",
                    "Obtenir une source importable et son gabarit propre. L’alignement avec l’atlas EVO reste à établir.")
            ],
            ("acr","peugeot-306-maxi-kit-car-1997") or ("acr","Peugeot306IIMaxi") =>
            [
                new("Peugeot 306 Maxi Kit Car",new("https://support.505games.com/hc/en/assetto-corsa-rally/articles/assetto-corsa-rally-0-4-update-steam-3"),
                    "Véhicule confirmé par l'éditeur. Gabarit de livrée disponible dans le jeu.", "Aucun maillage de la variante exacte avec droits d'adaptation établis."),
                new("Peugeot 306 Maxi Kit Car · gabarit Body Rally",
                    new("https://support.505games.com/hc/en/assetto-corsa-rally/articles/assetto-corsa-rally-0-6-update-steam-6"),
                    "Le guide officiel indique le dossier des gabarits de livrée.",
                    "Maillage extérieur de la variante exacte avec les UV Body à obtenir auprès de l’éditeur.")
            ],
            ("iracing","global-mazda-mx-5-cup") or ("iracing",WorkshopCatalog.IRacingMazdaId) =>
            [
                new("Global Mazda MX-5 Cup · iRacing", new("https://www.iracing.com/cars/global-mazda-mx-5-cup/"),
                    "Variante confirmée par iRacing. Gabarit de peinture fourni dans le parcours officiel.",
                    "Demander un maillage extérieur et ses UV à iRacing. La fiche du véhicule ne donne pas de droit sur la géométrie."),
                new("Mazda MX-5 2016 CUP Race Car",new("https://www.cgtrader.com/3d-models/car/racing-car/mazda-mx-5-2016-cup-race-car"),
                    "Fiche commerciale de la version Cup 2016.", "Droits pour l’usage envisagé, version actuelle du jeu et correspondance UV à vérifier.")
            ],
            _ => []
        };
    }

    internal static IReadOnlyList<VehicleModelEntry> Search(string? query)
    {
        var terms = (query ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        const CompareOptions comparison = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
        var compare = CultureInfo.InvariantCulture.CompareInfo;
        return Catalog.Where(entry => terms.All(term => compare.IndexOf($"{entry.Name} {entry.Tags}", term, comparison) >= 0)).ToArray();
    }
}
