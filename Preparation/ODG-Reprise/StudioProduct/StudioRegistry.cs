using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OpenDarkLivery.Candidate;

internal sealed record StudioVehicle(string Key, string Game, string Simulator, string NativeId,
    string Label, string Manufacturer, int? Year, string Provenance, string? Folder)
{
    internal string Asset(string name)
    {
        if (!StudioRegistry.IsFileName(name))
            throw new InvalidDataException("Nom de ressource Studio invalide");
        return Folder is null ? name : $"vehicles/{Key}/{name}";
    }
}

internal static class StudioRegistry
{
    internal static bool IsKey(string key) => Regex.IsMatch(key, @"\A[a-z0-9][a-z0-9-]{0,63}\z");
    internal static bool IsFileName(string name) => Regex.IsMatch(name, @"\A[a-zA-Z0-9_-]+\.[a-zA-Z0-9]+\z");
    private static readonly StudioVehicle[] BuiltIn =
    [
        new("zhonghua","ac","Assetto Corsa","snp_zhonghua_zidantou_wangan_spec",
            "Zhonghua Zidantou","Zhonghua",1994,"Snips / ZZ · mod local",null),
        new("formula","ac","Assetto Corsa","odl_007c_formula_k",
            "Formula K","Kunos",null,"SDK local",null)
    ];

    internal static IEnumerable<StudioVehicle> Entries
    {
        get
        {
            if (!File.Exists(Path.Combine(Studio007Start.Pack,"profiles.json"))) yield break;
            foreach (var known in BuiltIn) yield return known;
            var root = Path.Combine(Studio007Start.Pack, "vehicles");
            if (!Directory.Exists(root)) yield break;
            var used = BuiltIn.Select(e => (e.Game,e.NativeId)).ToHashSet();
            used.Add(("ac","formula_k"));
            foreach (var folder in Directory.EnumerateDirectories(root).Order(StringComparer.Ordinal))
            {
                var key = Path.GetFileName(folder);
                if (!IsKey(key) || BuiltIn.Any(e => e.Key == key)) continue;
                StudioVehicle? entry = null;
                try
                {
                    if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0) continue;
                    var record = Read(Path.Combine(folder, "vehicle.json"));
                    string Value(string option) => record.GetProperty(option).GetString() ?? "";
                    if (record.GetProperty("version").GetInt32() != 1 || Value("compatibility") != "qualified") continue;
                    var candidate = new StudioVehicle(key,Value("game"),Value("simulator"),Value("nativeId"),
                        Value("label"),Value("manufacturer"),null,Value("provenance"),folder);
                    if (new[] { candidate.Game,candidate.Simulator,candidate.NativeId,candidate.Label,
                            candidate.Manufacturer,candidate.Provenance }.Any(string.IsNullOrWhiteSpace))
                        continue;
                    var profile = ReadProfile(candidate);
                    if (!JsonElement.DeepEquals(profile, ReadCatalog(candidate).GetProperty("profile"))) continue;
                    foreach (var option in new[] {"mesh","texture"})
                        if (!File.Exists(Path.Combine(Studio007Start.Pack,candidate.Asset(profile.GetProperty(option).GetString()!))))
                            throw new InvalidDataException("Ressource du profil absente");
                    if (used.Add((candidate.Game.ToLowerInvariant(),candidate.NativeId.ToLowerInvariant()))) entry=candidate;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or
                    InvalidOperationException or KeyNotFoundException or ArgumentException)
                {
                    System.Diagnostics.Trace.TraceWarning("Profil Studio {0} ignoré · {1}",key,ex.Message);
                }
                if (entry is not null) yield return entry;
            }
        }
    }

    private static JsonElement Read(string path) => JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(path));
    internal static StudioVehicle? Find(string key) => Entries.FirstOrDefault(e => e.Key == key);
    internal static JsonElement ReadCatalog(StudioVehicle entry) => entry.Folder is { } folder ?
        Read(Path.Combine(folder,"catalogue.json")) :
        Read(Path.Combine(Studio007Start.Engine,"catalogue.json")).GetProperty(entry.Key);
    internal static JsonElement ReadProfile(StudioVehicle entry) => entry.Folder is { } folder ?
        Read(Path.Combine(folder,"profile.json")) :
        Read(Path.Combine(Studio007Start.Pack,"profiles.json")).GetProperty(entry.Key);
    internal static string ImagePath(StudioVehicle entry,string name) => entry.Folder is { } folder ?
        Path.Combine(folder,name+".png") :
        Path.Combine(Studio007Start.Engine,entry.Key+"-"+name+".png");
    internal static string Thumbnail(string key) => Find(key)?.Folder is { } folder ?
        Path.Combine(folder,"thumbnail.png") : Path.Combine(Studio007Start.Pack,key+"-thumb.png");
    internal static string Caption(string key) => Find(key) is { } entry ?
        $"{entry.Manufacturer} · {entry.Simulator} · Édition 3D · {entry.Provenance}" : "Studio 3D";
}
