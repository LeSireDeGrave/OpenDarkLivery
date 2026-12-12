// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal static class AceEvoGarage
{
    internal const string SaveExtension = ".carfinalstatewithconsumable";
    internal const string SaveHelp = "Dans Mes voitures, choisissez le modèle exact et une finition standard ou une livrée de course unie. Personnalisez et sauvegardez la voiture, fermez AC EVO puis actualisez le garage dans ODL.";
    internal const string TemplatesUrl = "https://drive.google.com/drive/folders/1_Chr0B0DqgzDfcXlbS4mKDclIcsZbxpF";
    internal const string PorscheCatalogId = "porsche-911-gt3-cup-992-2021";
    internal const string PorscheModel = "ks_porsche_992_gt3_cup";
    private static readonly Guid SavedGamesFolder = new("4c5c32ff-bb9d-43b0-b5b4-2d72e54eaaa4");

    internal enum Compatibility { VerifiedTemplateProfile, Conditional, Unverified, Incompatible }
    private static readonly Regex StockSkin = new(@"(?<![A-Z0-9_])EXT_SKIN\.material(?![A-Z0-9_])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    internal sealed record SavedCar(string Model, Guid Id, string Profile, DateTime SavedUtc, string Path,
        Compatibility Status)
    {
        internal bool KnownIncompatible => Status == Compatibility.Incompatible;
        internal bool CanAssociate => Status is Compatibility.VerifiedTemplateProfile or Compatibility.Conditional;
        public override string ToString() => $"{Vehicle(Model)?.Label ?? Model} · {SavedUtc.ToLocalTime():g} · {Id.ToString("D")[..8]} · {CompatibilityLabel(Status)}";
    }

    internal static string CompatibilityLabel(Compatibility status) => status switch
    {
        Compatibility.VerifiedTemplateProfile => "Compatible techniquement · rendu en jeu à vérifier",
        Compatibility.Conditional => "Compatible sous conditions · finition standard détectée",
        Compatibility.Incompatible => "Non compatible · finition spéciale détectée",
        _ => "Non vérifié · sauvegarde ou gabarit compatible à confirmer"
    };

    internal static string CatalogStatus(string vehicle, IEnumerable<SavedCar> garage)
    {
        var model = NativeId(vehicle);
        var cars = garage.Where(car => car.Model == model).ToArray();
        return cars.Any(car => car.CanAssociate)
            ? CompatibilityLabel(cars.First(car => car.CanAssociate).Status)
            : cars.Length > 0 && cars.All(car => car.KnownIncompatible)
                ? "Non compatible · sauvegardes locales en finition spéciale"
                : CompatibilityLabel(Compatibility.Unverified);
    }

    // Catalogue IDs stay stable while Kunos' garage keys and PSD folder names remain exact.
    private static readonly (string Catalog, string? Model, string? Template)[] Models =
    [
        ("abarth-695-biposto-2022", "ks_abarth_695_biposto", "Abarth_695_Biposto"),
        ("audi-r8-lms-gt2", "ks_audi_r8_lms_gt2", "Audi_R8_LMS_GT2"),
        ("audi-r8-lms-gt3-evo-ii", "ks_audi_r8_lms_gt3_evo_2", "Audi_R8_LMS_GT3_EvoII"),
        ("audi-r8-lms-gt4-evo", "ks_audi_r8_lms_gt4_evo", "Audi_R8_LMS_GT4_Evo"),
        ("bmw-m2-cs-racing-2020", "ks_bmw_m2_cs_racing", "BMW_M2_CS_Racing"),
        ("bmw-m3-sport-evo-e30", "ks_bmw_m3_e30_evo_iii", "BMW_M3_E30_EVO_III"),
        ("bmw-m3-e46-csl-2003", "ks_bmw_m3_e46_csl", "BMW_M3_E46_CSL"),
        ("bmw-m4-gt3-evo", "ks_bmw_m4_gt3", "BMW_M4_GT3_Evo"),
        ("caterham-seven-academy-racer", "ks_caterham_academy", "Caterham_Academy"),
        ("chevrolet-camaro-zl1-2022", "ks_chevrolet_camaro_zl1", "Chevrolet_Camaro_ZL1"),
        ("dallara-exp", "ks_dallara_exp", "Dallara_EXP"),
        ("dallara-stradale", "ks_dallara_stradale_coupe", "Dallara_Stradale"),
        ("ferrari-288-gto", "ks_ferrari_288_gto", "Ferrari_288_GTO"),
        ("ferrari-296-gt3", "ks_ferrari_296_gt3", "Ferrari_296_GT3"),
        ("ferrari-296-gtb-2021", "ks_ferrari_296_gtb", "Ferrari_296_GTB"),
        ("ferrari-488-challenge-evo-2021", "ks_ferrari_488_challenge_evo", "Ferrari_488_Challenge_Evo"),
        ("ferrari-daytona-sp3-2021", "ks_ferrari_daytona_sp3", "Ferrari_Daytona_SP3"),
        ("ferrari-f2004", "ks_ferrari_f2004", null),
        ("ferrari-f40-lm-1993", "ks_ferrari_f40_lm", "Ferrari_F40_LM"),
        ("ferrari-sf-25-2025", "ks_ferrari_sf_25", null),
        ("ford-escort-rs-cosworth-1994", "ks_ford_escort_rs_cosworth", "Ford_Escort_RS_Cosworth"),
        ("ford-mustang-gt3", "ks_ford_mustang_gt3", "Ford_Mustang_GT3"),
        ("hyundai-i30-n-hatchback-2021", "ks_hyundai_i30_n_hb", "Hyundai_i30_N_HB"),
        ("ktm-x-bow-gt4", "ks_ktm_x_bow_gt4", "KTM_X_Bow_GT4"),
        ("lamborghini-countach", "ks_lamborghini_countach", "Lamborghini_Countach"),
        ("lamborghini-huracan-sto-2021", "ks_lamborghini_huracan_sto", "Lamborghini_Huracan_STO"),
        ("lamborghini-huracan-super-trofeo-evo2", "ks_lamborghini_huracan_st_evo2", "Lamborghini_Huracan_ST_Evo2"),
        ("maserati-gt2-2023", "ks_maserati_mc20_gt2", "Maserati_MC20_GT2"),
        ("mazda-mx-5-na-1994", "ks_mazda_mx5_na", "Mazda_MX5_NA"),
        ("mazda-mx5-nd-cup-2017", "ks_mazda_mx5_nd_cup", "Mazda_MX5_ND_Cup"),
        ("mercedes-amg-gt2-2023", "ks_mercedes_amg_gt2", null),
        ("peugeot-205-t16-1984", "ks_peugeot_205_t16", "Peugeot_205_T16"),
        ("porsche-718-cayman-gt4-clubsport", "ks_porsche_718_cayman_gt4_cs_mr", "Porsche_718_Cayman_GT4_CS_MR"),
        ("porsche-718-cayman-gt4-rs-2024", "ks_porsche_718_cayman_gt4_rs", "Porsche_718_Cayman_GT4_RS"),
        ("porsche-911-turbo-3-6-964-1993", "ks_porsche_964_turbo_3_6", "Porsche_964_Turbo_3_6"),
        (PorscheCatalogId, PorscheModel, "Porsche_992_GT3_Cup"),
        ("porsche-911-992-gt3-rs", "ks_porsche_992_gt3_rs", "Porsche_992_GT3_RS"),
        ("porsche-992-gt3-r-rennsport", "ks_porsche_992_gt3_r_rennsport", "Porsche_992_GT3_R_Rennsport"),
        ("renault-5-gt-turbo-1990", "ks_renault_5_gt_turbo", "Renault_5_GT_Turbo"),
        ("toyota-ae86", "ks_toyota_ae86_sprinter_trueno", "Toyota_AE86"),
        ("toyota-gr86-2024", "ks_toyota_gr86", "Toyota_GR86"),
        ("toyota-supra-turbo-rz-1998", "ks_toyota_supra_mkiv", "Toyota_Supra_MKIV"),
        ("volkswagen-golf-8-gti-clubsport-2022", "ks_volkswagen_golf_gti_mk8", "Volkswagen_Golf_8_GTI_Clubsport"),
        ("alfa-romeo-75-1-8-turbo-evoluzione-1987", "ks_alfa_romeo_75_turbo_evo", "Alfa_Romeo_75_Turbo_Evo"),
        ("alfa-romeo-giulia-gtam-2021", "ks_alfa_romeo_giulia_gtam", "Alfa_Romeo_Giulia_GTAm"),
        ("alfa-romeo-giulia-sprint-gta-1965", null, "Alfa_Romeo_Giulia_Sprint_GTA"),
        ("alfa-romeo-junior-elettrica-veloce-2024", null, "Alfa_Romeo_Junior"),
        ("alpine-a110-s-2020", "ks_alpine_a110_s", "Alpine_A110_S"),
        ("alpine-a290-beta-2023", null, "Alpine_A290_B"),
        ("audi-r8-v10-performance-quattro", "ks_audi_r8_v10_performance", "Audi_R8_V10_performance_quattro"),
        ("audi-rs-3-sportback-2022", "ks_audi_rs_3_sportback", "Audi_RS_3_Sportback"),
        ("audi-rs-6-avant", "ks_audi_rs_6_avant", "Audi_RS_6_Avant"),
        ("audi-sport-quattro-1983", null, "Audi_Sport_Quattro"),
        ("bmw-m2-coupe-g87", null, "BMW_M2_G82"),
        ("bmw-m4-csl-g82-2022", "ks_bmw_m4_csl", "BMW_M4_CSL"),
        ("bmw-m8-competition-2022", null, "BMW_M8_Competition"),
        ("caterham-485-csr", null, "Caterham_485_CSR"),
        ("nissan-datsun-240z-s30", null, "Datsun_240Z"),
        ("honda-nsx-r-1992", "ks_honda_nsx_r", "Honda_NSX_R"),
        ("honda-s-2000-2003", "ks_honda_s2000_ap1", "Honda_S2000_AP1"),
        ("ktm-x-bow-gt2", null, "KTM_X_Bow_GT2"),
        ("lotus-emira-2021", null, "Lotus_Emira"),
        ("lotus-exige-v6-cup-2014", "ks_lotus_exige_v6_cup", "Lotus_Exige_V6_Cup"),
        ("mazda-rx-7-fd-spirit-r-type-a", "ks_mazda_rx7_fd", "Mazda_RX7_FD"),
        ("mercedes-benz-190e-amg-2-5-16-evo-ii", null, "Mercedes_190E_Evo_II"),
        ("mini-john-cooper-s-mk-vi-1990", null, "Mini_John_Cooper_Special_Mk6"),
        ("porsche-935", null, "Porsche_935"),
        ("porsche-991ii-gt2-rs-clubsport-evo", null, "Porsche_991II_GT2_RS_Clubsport"),
        ("volkswagen-golf-8-r", "ks_volkswagen_golf_r_mk8", "Volkswagen_Golf_8_R"),
        ("volkswagen-golf-gti-mk1", null, "Volkswagen_Golf_Mk1_GTI")
    ];

    private static readonly Lazy<Dictionary<string, string>> PublishedFolders = new(() =>
    {
        using var source = typeof(AceEvoGarage).Assembly.GetManifestResourceStream("ODL.AceEvoTemplateFolders.json")
            ?? throw new InvalidDataException("Catalogue des dossiers de gabarits Kunos manquant.");
        return JsonSerializer.Deserialize<Dictionary<string, string>>(source)
            ?? throw new InvalidDataException("Catalogue des dossiers de gabarits Kunos invalide.");
    });

    internal static string? NativeId(string catalogId) =>
        Models.FirstOrDefault(row => row.Catalog == catalogId || row.Model == catalogId).Model;
    internal static string? ModelHint(string name) =>
        Models.FirstOrDefault(row => string.Equals(row.Model, name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(row.Catalog, name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(row.Template, name, StringComparison.OrdinalIgnoreCase)).Model;
    internal static string? TemplateFolder(string catalogId) =>
        Models.FirstOrDefault(row => row.Catalog == catalogId || row.Model == catalogId).Template;

    internal static Uri? OfficialFolder(string catalogId) =>
        TemplateFolder(catalogId) is { } folder && PublishedFolders.Value.TryGetValue(folder, out var url)
        && Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && uri.Host == "drive.google.com"
            ? uri : null;

    internal static WorkshopVehicle? Vehicle(string model)
    {
        var id = Models.FirstOrDefault(row => row.Model == model).Catalog;
        return id != null && VehicleCatalog.Find("acevo", "", id) is { } match ? WorkshopCatalog.Describe(match) : null;
    }

    internal static bool MatchesTemplate(string vehicle, string path) =>
        TemplateFolder(vehicle) is { } folder
        && string.Equals(Path.GetFileName(Path.GetDirectoryName(path)), folder, StringComparison.OrdinalIgnoreCase)
        && string.Equals(Path.GetFileName(path), "EXT_Skin.psd", StringComparison.OrdinalIgnoreCase);

    internal static void ValidateTemplate(string vehicle, string path)
    {
        if (!string.Equals(Path.GetFileName(path), "EXT_Skin.psd", StringComparison.OrdinalIgnoreCase)) return;
        var folder = Path.GetFileName(Path.GetDirectoryName(path));
        if (Models.Any(row => row.Template != null && row.Template.Equals(folder, StringComparison.OrdinalIgnoreCase))
            && !MatchesTemplate(vehicle, path))
            throw new InvalidDataException("Ce EXT_Skin.psd est dans le dossier Kunos d’un autre modèle.");
    }

    internal static string? DetectRoot()
    {
        if (!OperatingSystem.IsWindows()) return null;
        var result = SHGetKnownFolderPath(SavedGamesFolder, 0, IntPtr.Zero, out var pointer);
        try
        {
            var savedGames = result == 0 ? Marshal.PtrToStringUni(pointer) : null;
            if (string.IsNullOrEmpty(savedGames)) return null;
            var root = Path.Combine(savedGames, "ACE");
            return Directory.Exists(Path.Combine(root, "ProfileData")) ? root : null;
        }
        finally { Marshal.FreeCoTaskMem(pointer); }
    }

    internal static SavedCar[] Read(string root)
    {
        var profiles = Path.Combine(root, "ProfileData");
        if (!Directory.Exists(profiles)) return [];
        var options = new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true };
        var cars = new List<SavedCar>();
        foreach (var profile in Directory.EnumerateDirectories(profiles, "*", options))
        {
            var folder = Path.Combine(profile, "OpenData", "SavedCars");
            if (!Directory.Exists(folder) || !OrdinaryDirectory(Path.Combine(profile, "OpenData")) || !OrdinaryDirectory(folder)) continue;
            foreach (var path in Directory.EnumerateFiles(folder, "*" + SaveExtension, options))
            {
                var stem = Path.GetFileNameWithoutExtension(path);
                if (stem.Length <= 37 || stem[^37] != '_' || !Guid.TryParseExact(stem.AsSpan(stem.Length - 36), "D", out var id)
                    || id == Guid.Empty || !AceEvoTarget.ValidModel(stem[..^37]) || new FileInfo(path).Length == 0) continue;
                var model = stem[..^37];
                try
                {
                    cars.Add(new(model, id, Path.GetFileName(profile), File.GetLastWriteTimeUtc(path), path, ReadCompatibility(model, path)));
                }
                catch (IOException) { /* The game can replace a SavedCar while the garage is being read. */ }
                catch (UnauthorizedAccessException) { /* Leave inaccessible saves out of the selectable garage. */ }
            }
        }
        return cars.OrderBy(car => Vehicle(car.Model)?.Label ?? car.Model).ThenByDescending(car => car.SavedUtc).ToArray();
    }

    internal static SavedCar? Find(string? root, AceEvoTarget? target) =>
        root != null && target?.CarGuid is { } id
            ? Read(root).FirstOrDefault(car => car.Id == id && car.Model == target.NativeModel && car.Profile == target.Profile
                && car.CanAssociate)
            : null;

    private static Compatibility ReadCompatibility(string model, string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length > 128 * 1024) return Compatibility.Unverified;
        var bytes = new byte[(int)stream.Length];
        stream.ReadExactly(bytes);
        var data = Encoding.ASCII.GetString(bytes);
        if (data.Contains("EXT_SKIN_PRESENTATION", StringComparison.OrdinalIgnoreCase)
            || model == "ks_toyota_gr86" && (data.Contains("EXT_SKIN_TRUENO.material", StringComparison.OrdinalIgnoreCase)
                || data.Contains("EXT_SKIN_HAKONE.material", StringComparison.OrdinalIgnoreCase))
            || model == "ks_toyota_supra_mkiv" && data.Contains("EXT_SKIN_DRIFT.material", StringComparison.OrdinalIgnoreCase))
            return Compatibility.Incompatible;
        if (TemplateFolder(model) == null || !StockSkin.IsMatch(data))
            return Compatibility.Unverified;
        return model == PorscheModel
            ? Compatibility.VerifiedTemplateProfile : Compatibility.Conditional;
    }

    private static bool OrdinaryDirectory(string path) =>
        (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0;

    [DllImport("shell32.dll", ExactSpelling = true)]
    private static extern int SHGetKnownFolderPath(in Guid folderId, uint flags, IntPtr token, out IntPtr path);
}
