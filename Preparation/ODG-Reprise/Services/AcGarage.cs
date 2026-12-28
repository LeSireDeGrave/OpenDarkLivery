// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace OpenDarkLivery.Candidate.Services;

internal sealed class AcGarage
{
    internal sealed record Car(string Id, string Name, string Folder, string[] Guides)
    {
        internal string Skins => Path.Combine(Folder, "skins");
        public override string ToString() => $"{Name} · {Id}";
    }

    internal sealed record Skin(string Id, string Title, string Folder, string[] Dds)
    {
        public override string ToString() => $"{Title} · {Id}";
        internal string? Preview => new[] { "preview.jpg", "preview.png", "livery.png" }
            .Select(name => Path.Combine(Folder, name)).FirstOrDefault(File.Exists);
    }

    private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
    // Legacy cars have neither a DLC manifest nor a reliable author field.
    private static readonly HashSet<string> BaseCars = new("""
        abarth500 abarth500_s1 alfa_romeo_giulietta_qv alfa_romeo_giulietta_qv_le bmw_1m bmw_1m_s3
        bmw_m3_e30 bmw_m3_e30_drift bmw_m3_e30_dtm bmw_m3_e30_gra bmw_m3_e30_s1 bmw_m3_e92 bmw_m3_e92_drift
        bmw_m3_e92_s1 bmw_m3_gt2 bmw_z4 bmw_z4_drift bmw_z4_gt3 bmw_z4_s1 ferrari_312t ferrari_458
        ferrari_458_gt2 ferrari_458_s3 ferrari_599xxevo ferrari_f40 ferrari_f40_s3 ferrari_laferrari
        ks_abarth_595ss ks_abarth_595ss_s1 ks_abarth_595ss_s2 ks_alfa_33_stradale ks_alfa_giulia_qv
        ks_alfa_mito_qv ks_audi_a1s1 ks_audi_r8_plus ks_audi_sport_quattro ks_audi_sport_quattro_rally
        ks_audi_sport_quattro_s1 ks_corvette_c7_stingray ks_ford_mustang_2015 ks_lamborghini_countach_s1
        ks_lamborghini_gallardo_sl_s3 ks_lamborghini_huracan_performante ks_lamborghini_miura_sv
        ks_lamborghini_sesto_elemento ks_maserati_alfieri ks_maserati_levante ks_maserati_quattroporte
        ks_mazda_787b ks_mazda_miata ks_nissan_gtr ks_pagani_huayra_bc ks_porsche_cayenne ks_porsche_macan
        ks_porsche_panamera ks_toyota_gt86 ktm_xbow_r lotus_2_eleven lotus_2_eleven_gt4 lotus_49 lotus_98t
        lotus_elise_sc lotus_elise_sc_s1 lotus_elise_sc_s2 lotus_evora_gtc lotus_evora_gte
        lotus_evora_gte_carbon lotus_evora_gx lotus_evora_s lotus_evora_s_s2 lotus_exige_240
        lotus_exige_240_s3 lotus_exige_s lotus_exige_scura lotus_exige_s_roadster lotus_exige_v6_cup
        lotus_exos_125 lotus_exos_125_s1 mclaren_mp412c mclaren_mp412c_gt3 mercedes_sls mercedes_sls_gt3
        p4-5_2011 pagani_huayra pagani_zonda_r ruf_yellowbird shelby_cobra_427sc
        tatuusfa1
        """.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries), Names);

    private static volatile AcGarage? current;
    private static readonly object InventoryLock=new();
    private static Task? inventory;
    internal static Task PrepareAsync()
    {
        lock(InventoryLock)
        {
            if(current!=null)return Task.CompletedTask;
            if(inventory==null || inventory.IsCompleted)
                inventory=Task.Run(()=>
                {
                    var scanned=Scan();
                    System.Threading.Interlocked.CompareExchange(ref current,scanned,null);
                });
            return inventory;
        }
    }
    internal static AcGarage Current => current ??= Scan();
    internal static void Refresh(string? root = null) => current = Scan(root);
    internal static void UseInventory(AcGarage garage) => current = garage;
    internal string? Root { get; }
    internal CatalogSnapshot Catalog { get; }
    internal Dictionary<string, Car> Cars { get; } = new(Names);

    private static AcGarage Scan(string? root = null)
    {
        var steam = WorkshopCatalog.SteamInstallation("ac");
        if (root == null && (Avalonia.Application.Current as App)?.FirstRun?.Roots?.GetValueOrDefault("ac") is { } saved
            && WorkshopCatalog.IsInstallation("ac", saved)) root = saved;
        return new(root ?? steam?.Root, root == null || Names.Equals(root, steam?.Root) ? steam?.Build : null);
    }

    internal AcGarage(string? root, string? build = null, System.Threading.CancellationToken cancel = default)
    {
        Root = root;
        var entries = new List<(string Group, CatalogCar Car)>();
        if (root != null)
        {
            var sdk = Dirs(Path.Combine(root, "sdk", "dev", "skin_templates")).ToLookup(
                path => Key(Regex.Replace(Path.GetFileName(path), @"^(template |(ks|tp|bp|pp|rtr|rp|fp)_)", "", RegexOptions.IgnoreCase)));
            foreach (var dir in Dirs(Path.Combine(root, "content", "cars")))
            {
                cancel.ThrowIfCancellationRequested();
                try
                {
                    if (!Installed(dir)) continue;
                    var id = Leaf(Path.GetFileName(dir));
                    var ui = Read(Path.Combine(dir, "ui", "ui_car.json"));
                    var name = Field(ui, "name") ?? id;
                    var dlc = Field(Read(Path.Combine(dir, "ui", "dlc_ui_car.json")), "url");
                    var store = Regex.Match(dlc ?? "", @"^https?://store\.steampowered\.com/(app|dlc)/(\d{1,10})/?$");
                    var group = store.Success ? "DLC" : BaseCars.Contains(id) ? "Officiels" : "Mods et autres véhicules locaux";
                    var guides = Guides(dir, group == "Mods et autres véhicules locaux" ? [] : sdk[SdkKey(id)]);
                    Cars.Add(id, new(id, name, dir, guides));
                    entries.Add((group, new(id, name, Field(ui, "brand"), null, null, null, id,
                        store.Success ? $"https://store.steampowered.com/{store.Groups[1]}/{store.Groups[2]}/" : null, null, id)));
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException) { }
            }
        }
        Catalog = new(1, "ac", build ?? "local", DateTime.Today.ToString("yyyy-MM-dd"),
            "https://store.steampowered.com/app/244210/", "Inventaire local. Vérifiez l’accès aux DLC dans le jeu.",
            entries.GroupBy(x => x.Group).OrderBy(g => g.Key == "Officiels" ? 0 : g.Key == "DLC" ? 1 : 2)
                .Select(g => new CatalogClass(g.Key, g.Key, null, null, g.Select(x => x.Car).OrderBy(x => x.Name).ToArray())).ToArray());
    }

    private static string Key(string value) => string.Concat(value.Where(char.IsAsciiLetterOrDigit)).ToLowerInvariant();
    private static string SdkKey(string id) => Key(id.StartsWith("ks_", StringComparison.OrdinalIgnoreCase) ? id[3..] : id) switch
    {
        "bmwm3gt2" => "m3gt2", "bmwm3e30" => "m3e30", "bmwm3e92" => "m3e92",
        "ferrari458" => "ferrari458italia", "mercedessls" => "mercedersslsamg", "mercedesslsgt3" => "mercedersslsgt3",
        "p452011" => "p45competizione", "tatuusfa1" => "tatuusfa01", "shelbycobra427sc" => "shelbycobra",
        "alfaromeo155v6" => "alfaromeo155v6ti", "alfaromeogta" => "alfaromeogiuliagta",
        "mercedesc9" => "saubermercedesc9", "bmwm235iracing" => "bmwm235i", "toyotacelicast185" => "toyotacelica",
        "fordmustang2015" => "fordmustang", "glickenhausscg003" => "glickenhousescg003",
        "mclaren650gt3" => "mclaren650sgt3", "maseratigtmcgt4" => "maseratimcgt4",
        "lamborghiniaventadorsv" => "lamborghiniaventador", "maseratilevante" => "maseratilevantes",
        "rufrt12r" => "rufrt12", "rufrt12rawd" => "rufrt12awd", "maserati250f6cyl" => "maserati2506cyl",
        var key => key
    };

    internal static string Leaf(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || ReceivedLiveryFiles.SafeName(name) != name || Path.GetFileName(name) != name)
            throw new InvalidDataException("Nom de fichier ou de livrée invalide.");
        return name;
    }

    private static bool Installed(string dir) => Directory.Exists(Path.Combine(dir, "skins"))
        && Files(dir, "*.kn5").Any(f => !Names.Equals(Path.GetFileName(f), "collider.kn5") && new FileInfo(f).Length > 0);

    internal static void CheckRoot(string root)
    {
        LiveryDelivery.CheckDirectory(Path.Combine(root, "content", "cars"));
        if (!File.Exists(Path.Combine(root, "acs.exe"))) throw new IOException("Sélectionnez le dossier Assetto Corsa contenant acs.exe.");
    }

    internal Car Require(string id)
    {
        CheckRoot(Root ?? throw new IOException("Assetto Corsa non détecté. Sélectionnez son dossier en mode manuel."));
        if (!Cars.TryGetValue(id, out var car) || !Installed(car.Folder))
            throw new IOException("Modèle absent ou incomplet. Vérifiez son installation dans Assetto Corsa.");
        LiveryDelivery.CheckDirectory(car.Skins);
        return car;
    }

    private static readonly EnumerationOptions Local = new() { AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true };
    private static string[] Paths(string dir, string pattern, bool directories)
    {
        if (!Directory.Exists(dir)) return [];
        try
        {
            LiveryDelivery.CheckDirectory(dir);
            return directories ? Directory.GetDirectories(dir, pattern, Local) : Directory.GetFiles(dir, pattern, Local);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }
    private static string[] Dirs(string dir) => Paths(dir, "*", true);
    private static string[] Files(string dir, string pattern = "*") => Paths(dir, pattern, false);

    private static string[] Guides(string dir, IEnumerable<string> sdk)
    {
        string[] local = ["template", "templates", "skin_templates", "skins/template", "skins/templates", "ui/templates"];
        return sdk.Concat(local.Select(x => Path.Combine(dir, x))).SelectMany(folder => Files(folder))
            .Concat(Files(dir).Where(f => Path.GetExtension(f).ToLowerInvariant() is ".psd" or ".xcf"
                || Regex.IsMatch(Path.GetFileNameWithoutExtension(f), @"(?i)(^|[_ -])(uv|template|wireframe)($|[_ -])")))
            .Where(IsGuide).Distinct(Names).OrderByDescending(f => LikelyBody(Path.GetFileName(f))).ThenBy(f => f).ToArray();
    }
    internal static bool IsGuide(string path) => Path.GetExtension(path).ToLowerInvariant() is ".psd" or ".xcf" or ".png"
        && !Regex.IsMatch(Path.GetFileNameWithoutExtension(path), @"(?i)(glass|banner|rims?|tyres?|wheels?|helmets?|gloves?|suit|crew|preview|_map$|_nm$)");
    internal string[] Templates(string id, string? additional, bool includeLibrary = false)
    {
        if (!Cars.TryGetValue(id, out var car)) return [];
        IEnumerable<string> guides = car.Guides;
        if (additional != null)
            guides = guides.Concat(Files(Path.Combine(additional, car.Id)).Where(IsGuide))
                .Concat(Files(additional).Where(f => IsGuide(f) && Names.Equals(Path.GetFileNameWithoutExtension(f), id)));
        if (includeLibrary)
            guides = guides.Concat(UvLibrary.KnownPaths().Where(f => File.Exists(f) && IsGuide(f)
                && (Names.Equals(Path.GetFileNameWithoutExtension(f), id) || Names.Equals(Path.GetFileName(Path.GetDirectoryName(f)), id))));
        return guides
            .Distinct(Names).ToArray();
    }
    internal static bool LikelyBody(string name) =>
        Regex.IsMatch(Path.GetFileNameWithoutExtension(name), "(?i)(skin|livery|body|carpaint|car_paint|exterior_diffuse)")
        && !Regex.IsMatch(name, @"(?i)(map|_nm|normal|glass|rim|tyre|wheel|banner|detail|shadow|specular|_ao|_mask|_damage|_blur|_decals)");

    internal static Skin[] Skins(Car car) => Dirs(car.Skins)
        .Where(dir => !Path.GetFileName(dir).StartsWith('_'))
        .Select(dir => new Skin(Path.GetFileName(dir), Field(Read(Path.Combine(dir, "ui_skin.json")), "skinname") ?? Path.GetFileName(dir),
            dir, Files(dir, "*.dds").Select(f => Path.GetFileName(f)).ToArray()))
        .Where(s => s.Dds.Length != 0 || s.Preview != null).OrderBy(s => s.Id).ToArray();

    internal static string[] Bodies(Car car, Skin[] skins)
    {
        var stems = car.Guides.Select(Path.GetFileNameWithoutExtension).ToHashSet(Names);
        return skins.SelectMany(s => s.Dds).Where(n => LikelyBody(n) || stems.Contains(Path.GetFileNameWithoutExtension(n)))
            .GroupBy(n => n, Names).OrderByDescending(g => stems.Contains(Path.GetFileNameWithoutExtension(g.Key)))
            .ThenByDescending(g => g.Count()).Select(g => g.Key).ToArray();
    }

    private static string Read(string path)
    {
        if (!File.Exists(path)) return "";
        try
        {
            using var input = ReceivedLiveryFiles.OpenLocal(path);
            if (input.Length <= ReceivedLiveryFiles.XmlLimit) return new StreamReader(input, Encoding.UTF8).ReadToEnd();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { }
        return "";
    }

    // Kunos descriptions often contain unescaped line breaks. Only parse individual string values.
    internal static string? Field(string data, string key)
    {
        var match = Regex.Match(data, "\"" + key + "\"\\s*:\\s*(\"(?:[^\"\\\\\\r\\n]|\\\\.){1,300}\")", RegexOptions.IgnoreCase);
        if (!match.Success) return null;
        try
        {
            var value = JsonSerializer.Deserialize<string>(match.Groups[1].Value)?.Trim();
            return value is { Length: > 0 and <= 100 } && !value.Any(char.IsControl) ? value : null;
        }
        catch (JsonException) { return null; }
    }
}
