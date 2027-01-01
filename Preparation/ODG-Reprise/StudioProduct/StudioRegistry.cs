using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OpenDarkLivery.Candidate;

internal sealed record StudioVehicle(string Key, string Game, string Simulator, string NativeId,
    string Label, string Manufacturer, int? Year, string Provenance, string? Folder, bool Standalone=false)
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

    private static readonly string Root=Path.Combine(Studio007Start.Pack,"vehicles");
    private static readonly string[] Metadata=["vehicle.json","profile.json","catalogue.json"];
    private sealed record Cached(StudioVehicle Vehicle,long[] Stamps);
    private static volatile StudioVehicle[]? snapshot;
    private static readonly object Gate=new();
    private static System.Threading.Tasks.Task? refresh;
    internal static IEnumerable<StudioVehicle> Entries => snapshot ?? BuiltIn.Where(HasBuiltInResources).ToArray();

    // A distribution without personal SDK examples must not advertise missing models.
    private static bool HasBuiltInResources(StudioVehicle vehicle)
    {
        try
        {
            var profile=ReadProfile(vehicle);
            return new[]{"mesh","texture"}.All(field =>
                profile.TryGetProperty(field,out var value) && value.GetString() is {} name &&
                IsFileName(name) && File.Exists(Path.Combine(Studio007Start.Pack,name))) &&
                File.Exists(ImagePath(vehicle,"guide"));
        }
        catch(Exception ex) when(Recoverable(ex)){return false;}
    }

    // Historical local aliases point to the exact key of an existing source model.
    // Hide only those duplicate cards, without promoting their simulator or UV compatibility.
    internal static StudioVehicle[] DistinctSources(IEnumerable<StudioVehicle> entries)
    {
        var items = entries.ToArray();
        var sources = items.Where(e => !e.Standalone).Select(e => e.Key).ToHashSet(StringComparer.Ordinal);
        return items.Where(e => !e.Standalone || !sources.Contains(e.NativeId)).ToArray();
    }

    // The catalog is only a discovery aid. Never accept its paths or use it to authorize editing.
    internal static System.Threading.Tasks.Task EnsureIndex(bool force=false)
    {
        lock(Gate)
        {
            if(refresh==null || force && refresh.IsCompleted)
                refresh=System.Threading.Tasks.Task.Run(BuildIndex);
            return refresh;
        }
    }

    private static bool Recoverable(Exception ex)=>ex is IOException or UnauthorizedAccessException or
        JsonException or InvalidOperationException or KeyNotFoundException or ArgumentException or InvalidDataException;

    private static void BuildIndex()
    {
        var timing=WorkshopTiming.Begin("studio-index");
        var result=new List<StudioVehicle>(BuiltIn.Where(HasBuiltInResources));
        var path=Path.Combine(Studio007Start.State,"studio-index-v2.json");
        var previous=new Dictionary<string,Cached>();
        var next=new Dictionary<string,Cached>();
        var hits=0;
        try
        {
            if(File.Exists(path))previous=JsonSerializer.Deserialize<Dictionary<string,Cached>>(File.ReadAllBytes(path))??new();
        }
        catch(Exception ex) when(Recoverable(ex)){System.Diagnostics.Trace.TraceWarning("Index Studio illisible. {0}",ex.Message);}
        timing?.Mark("cache");
        var used=BuiltIn.Select(e=>(e.Game,e.NativeId)).ToHashSet();
        used.Add(("ac","formula_k"));
        try
        {
            if(Directory.Exists(Root))
            foreach(var folder in Directory.EnumerateDirectories(Root).Order(StringComparer.Ordinal))
            {
                var key=Path.GetFileName(folder);
                if(!IsKey(key)||BuiltIn.Any(e=>e.Key==key))continue;
                try
                {
                    if((File.GetAttributes(folder)&FileAttributes.ReparsePoint)!=0)continue;
                    var stamps=Metadata.Select(name=>File.GetLastWriteTimeUtc(Path.Combine(folder,name)).Ticks).ToArray();
                    StudioVehicle? entry;
                    if(previous.TryGetValue(key,out var item) && item is {Vehicle:{ } cached,Stamps:not null}
                       && cached.Key==key && cached.Folder==folder && item.Stamps.SequenceEqual(stamps)
                       && !string.IsNullOrEmpty(cached.NativeId) && !string.IsNullOrEmpty(cached.Game))
                    {
                        entry=cached;
                        hits++;
                    }
                    else
                    {
                        entry=Find(key);
                        if(entry==null)continue;
                        var profile=ReadProfile(entry);
                        if(!JsonElement.DeepEquals(profile,ReadCatalog(entry).GetProperty("profile")))continue;
                        if(!new[]{"mesh","texture"}.All(option=>File.Exists(Path.Combine(Studio007Start.Pack,
                            entry.Asset(profile.GetProperty(option).GetString()!)))))continue;
                    }
                    next[key]=new(entry,stamps);
                    if(used.Add((entry.Game.ToLowerInvariant(),entry.NativeId.ToLowerInvariant())))result.Add(entry);
                }
                catch(Exception ex) when(Recoverable(ex)){System.Diagnostics.Trace.TraceWarning("Profil Studio {0} ignore. {1}",key,ex.Message);}
            }
            snapshot=result.ToArray();
            timing?.Mark("indexed");
            if(next.Count!=previous.Count || hits!=next.Count)
            {
                Directory.CreateDirectory(Studio007Start.State);
                var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
                try { File.WriteAllBytes(temp,JsonSerializer.SerializeToUtf8Bytes(next));File.Move(temp,path,true); }
                finally{if(File.Exists(temp))File.Delete(temp);}
            }
        }
        catch(Exception ex) when(Recoverable(ex)){System.Diagnostics.Trace.TraceWarning("Parc Studio inaccessible. {0}",ex.Message);}
        timing?.Complete(new {hits,count=result.Count});
    }

    private static JsonElement Read(string path) => JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(path));
    internal static StudioVehicle? Find(string key)
    {
        if(!IsKey(key) || !File.Exists(Path.Combine(Studio007Start.Pack,"profiles.json")))return null;
        if(BuiltIn.FirstOrDefault(e=>e.Key==key) is { } known)return HasBuiltInResources(known)?known:null;
        var folder=Path.Combine(Root,key);
        if(!Directory.Exists(folder)||(File.GetAttributes(folder)&FileAttributes.ReparsePoint)!=0)return null;
        var record=Read(Path.Combine(folder,"vehicle.json"));
        string Value(string option)=>record.GetProperty(option).GetString()??"";
        if(record.GetProperty("version").GetInt32()!=1 || Value("compatibility")!="qualified")return null;
        var local=Value("simulator")=="Bibliothèque 3D locale";
        var native=!local && record.TryGetProperty("sourceNativeId",out var source) &&
            source.GetString() is { Length:>0 } original ? original:Value("nativeId");
        var candidate=new StudioVehicle(key,Value("game"),Value("simulator"),native,
            Value("label"),Value("manufacturer"),null,Value("provenance"),folder,
            local);
        if(new[]{candidate.Game,candidate.Simulator,candidate.NativeId,candidate.Label,
            candidate.Manufacturer,candidate.Provenance}.Any(string.IsNullOrWhiteSpace))return null;
        return candidate;
    }
    internal static JsonElement ReadCatalog(StudioVehicle entry) => entry.Folder is { } folder ?
        Read(Path.Combine(folder,"catalogue.json")) :
        Read(Path.Combine(Studio007Start.Engine,"catalogue.json")).GetProperty(entry.Key);
    internal static JsonElement ReadProfile(StudioVehicle entry) => entry.Folder is { } folder ?
        Read(Path.Combine(folder,"profile.json")) :
        Read(Path.Combine(Studio007Start.Pack,"profiles.json")).GetProperty(entry.Key);
    internal static string ImagePath(StudioVehicle entry,string name) => entry.Folder is { } folder ?
        Path.Combine(folder,name+".png") :
        Path.Combine(Studio007Start.Engine,entry.Key+"-"+name+".png");
    internal static string Thumbnail(string key) => Entries.FirstOrDefault(e=>e.Key==key)?.Folder is { } folder ?
        Path.Combine(folder,"thumbnail.png") : Path.Combine(Studio007Start.Pack,key+"-thumb.png");
    internal static string Caption(string key) => Entries.FirstOrDefault(e=>e.Key==key) is { } entry ?
        $"{entry.Manufacturer} · {entry.Simulator} · {(entry.Label.Contains("non calibré",StringComparison.OrdinalIgnoreCase)?"Aperçu non calibré":"Modèle 3D disponible")} · {entry.Provenance}" : "Studio 3D";
}
