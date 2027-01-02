// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

// Only this adapter may issue a capability for a verified revision.
// Inventory, user annotations and Knowledge are never an authority.
internal sealed record NativeFile(string File,string Sha);
internal sealed record NativeSource(string Game,string Id,string Title,string Folder,NativeFile Mesh,
    string Material,string Diffuse,string Atlas,int Size,string Author,string License,string Origin,
    string Variant,string? Thumbnail,NativeFile[] Skin,string[] Exclusions,NativeFile? Paint=null)
{
    internal string Identity => Game+"/"+Id+"/"+(Paint?.Sha??Mesh.Sha);
    internal string Preview=>Path.Combine(Studio007Start.State,"NativeThumbnails",(Paint?.Sha??Mesh.Sha)+".png");
    internal void RememberPreview(byte[] pixels){
        if(pixels.Length is <8 or >1000000||!pixels.AsSpan(0,8).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10}))return;
        try{
            Directory.CreateDirectory(Path.GetDirectoryName(Preview)!);
            var temp=Preview+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{File.WriteAllBytes(temp,pixels);File.Move(temp,Preview,true);}
            finally{File.Delete(temp);}
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException){Trace.TraceWarning(e.Message);}
    }
    internal bool Verify() => Directory.Exists(Folder) && !File.GetAttributes(Folder).HasFlag(FileAttributes.ReparsePoint)
        && Skin.Append(Mesh).Concat(Paint is null?Array.Empty<NativeFile>():new[]{Paint}).All(item=>{
        string path=Folder;
        foreach(var part in item.File.Split('/')){
            path=Path.Combine(path,part);
            if(!Path.Exists(path)||File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))return false;
        }
        return new FileInfo(path).Length<=268435456 && PersonalModel.Digest(path).Equals(item.Sha,StringComparison.OrdinalIgnoreCase);
    });
}

internal abstract class NativeAdapter(string game,string format,string marker,string rights)
{
    internal string Game=>game;
    internal string Format=>format;
    internal string Rights=>rights;
    internal string? Root {get;private set;}
    internal bool Found {get;private set;}
    internal Dictionary<string,string[]> Variants {get;}=new(StringComparer.OrdinalIgnoreCase);
    internal List<NativeSource> Available {get;}=[];
    internal string? Problem {get;private set;}
    internal static NativeAdapter[] Detect(CancellationToken cancel)
    {
        NativeAdapter[] adapters=[new AcNative(),new EvoNative(),new RallyNative(),new MadnessNative(),new LeMansNative(),new MotorNative()];
        foreach(var a in adapters){
            cancel.ThrowIfCancellationRequested();
            try{
                a.Root=WorkshopCatalog.InstalledRoot(LiveryGames.Get(a.Game));
                if(a.Root==null)continue;
                a.Found=Path.Exists(Path.Combine(a.Root,a.Marker));
                a.Scan(a.Root,cancel);
            }catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or JsonException){
                a.Problem=e.Message;
            }
        }
        return adapters;
    }
    private string Marker=>marker;
    protected virtual void Scan(string root,CancellationToken cancel){}
    protected static IEnumerable<string> Dirs(string folder)=>Directory.Exists(folder)?
        Directory.EnumerateDirectories(folder,"*",new EnumerationOptions{AttributesToSkip=FileAttributes.ReparsePoint,IgnoreInaccessible=true}):[];
    protected void Folders(string root,string relative,string pattern,CancellationToken cancel){
        foreach(var folder in Dirs(Path.Combine(root,relative))){
            cancel.ThrowIfCancellationRequested();
            var files=Directory.EnumerateFiles(folder,pattern).Select(p=>Path.GetFileName(p)).ToArray();
            if(files.Length>0)Variants[Path.GetFileName(folder)]=files;
        }
    }
    internal virtual Task<NativeSession> Acquire(NativeSource source,CancellationToken cancel)=>throw new NotSupportedException(Format);
    private sealed class EvoNative():NativeAdapter("acevo","KSPKG · MESH · MATERIAL · TEXTURE","content.kspkg","KUNOS · EULA §5.B / §6.C")
    {
        protected override void Scan(string root,CancellationToken cancel)=>Folders(root,"mods/content/cars","*.mesh",cancel);
    }
    private sealed class RallyNative():NativeAdapter("acr","IoStore · UASSET","acr/Content/Paks","505 Games · EULA §5.B / §6.C")
    {
        protected override void Scan(string root,CancellationToken cancel)=>Folders(root,"acr/Content/LiveryTemplates","*.png",cancel);
    }
    private sealed class MadnessNative():NativeAdapter("ams2","CRD · VHF · MEB · MTX · BFF","Pakfiles","Reiza · "+AutoMeshJob.T("nativeRights"))
    {
        protected override void Scan(string root,CancellationToken cancel)
        {
            var packed=new Dictionary<string,string[]>(StringComparer.OrdinalIgnoreCase);
            foreach(var dir in new[]{"Pakfiles","Pakfiles.x64"}){
                var packages=Path.Combine(root,dir,"Vehicles");
                if(!Directory.Exists(packages))continue;
                foreach(var group in Directory.EnumerateFiles(packages,"*.bff").GroupBy(p=>{
                    var name=Path.GetFileNameWithoutExtension(p);
                    foreach(var suffix in new[]{"_Cockpit","_Livery"})
                        if(name.EndsWith(suffix,StringComparison.OrdinalIgnoreCase))return name[..^suffix.Length];
                    return name;
                },StringComparer.OrdinalIgnoreCase))
                    packed[group.Key]=packed.GetValueOrDefault(group.Key,[]).Concat(group.Select(p=>dir+"/"+Path.GetFileName(p))).ToArray();
            }
            foreach(var folder in Dirs(Path.Combine(root,"Vehicles"))){
                cancel.ThrowIfCancellationRequested();
                var files=new List<string>();
                foreach(var path in Directory.EnumerateFiles(folder)){
                    var type=Path.GetExtension(path).ToLowerInvariant();
                    if(type is not (".crd" or ".meb" or ".mtx" or ".vhf"))continue;
                    files.Add(Path.GetFileName(path));
                    if(type==".crd"&&packed.TryGetValue(Path.GetFileNameWithoutExtension(path),out var names))
                        files.AddRange(names);
                }
                if(files.Count!=0)Variants[Path.GetFileName(folder)]=files.OrderBy(x=>x,StringComparer.Ordinal).ToArray();
            }
        }
    }
    private sealed class MotorNative():NativeAdapter("pmr","I3D · SHAPES","data/vehicles","Straight4 · EULA §3.1 / §8.7")
    {
        protected override void Scan(string root,CancellationToken cancel)=>Folders(root,"data/vehicles","*.i3d",cancel);
    }
    private sealed class LeMansNative():NativeAdapter("lmu","MFT · MAS · GMT","Installed/Vehicles","Studio 397 · EULA §2.1")
    {
        protected override void Scan(string root,CancellationToken cancel){
            foreach(var folder in Dirs(Path.Combine(root,"Installed/Vehicles"))){
                cancel.ThrowIfCancellationRequested();
                var versions=LmuManifest.Releases(folder,cancel);
                if(versions.Length>0)Variants[Path.GetFileName(folder)]=versions;
            }
        }
    }
    internal sealed class AcNative():NativeAdapter("ac","KN5 · DDS","content/cars","AC · "+AutoMeshJob.T("nativeRights"))
    {
        internal static IEnumerable<NativeSource> Profiles(string root)
        {
            const string id="snp_zhonghua_zidantou_wangan_spec";
            var folder=Path.Combine(root,"content/cars",id);
            var original=new NativeSource("ac",id,"Zhonghua Zidantou · Wangan Spec",folder,
                new("zhonghua.kn5","915e2abd385aa10413eb719dd0d862f43208ab39fa35b3761b85a3f788e49a4e"),
                "EXT_BODY","BODY_D.dds","10c9466c4bcf05d672a8dd2b4afdb7bc74dad4a00afca8c5e562dca3b35c575f",1024,
                "Snips · ZZ · Draik","CC BY-NC 4.0","https://www.overtake.gg/downloads/1994-zhonghua-zidantou-chb6401ta.44059/",
                "Automation Red",Path.Combine(folder,"skins/AUTOMATIONRED/preview.jpg"),
                [new("skins/AUTOMATIONRED/metal_detail.dds","f11ebe2da8b870ef36cc8a331928ebd4d144308ed3d6826d6567c1a6615f792b")],
                ["EXT_WIPER","EXT_WIPERBLADE","EXT_WIPERARM","EXT_WIPERBASE"]);




            yield return original;
            var sdk=Path.Combine(root,"sdk/dev/content/cars/formula_k");
            const string skin="604ea5293926da91a25e70e5aeed34fde30c54880616f54b2b1f8b112945d21f";
            yield return new("ac","formula_k","Formula K",sdk,new("formula_K.kn5","da77ac7f1ac23aaf0e29b71e04206f649864df763b27d876c78f88ff661a296f"),
                "RT_Skin","SkinBase.dds",skin,2048,"Kunos Simulazioni","SDK",
                "https://store.steampowered.com/news/posts/?appids=244210&enddate=1405696985&feed=steam_community_announcements",
                "Formula K · SDK",Path.Combine(sdk,"skins/formula_K/preview.jpg"),[new("skins/formula_K/SkinBase.dds",skin)],[]);
        }
        internal static NativeSource? Match(WorkshopVehicle car)
        {
            if(car.Game!="ac" || WorkshopCatalog.InstalledRoot(LiveryGames.Get("ac")) is not {} root)return null;
            return Profiles(root).FirstOrDefault(p=>p.Id==car.Id && p.Verify());
        }
        protected override void Scan(string root,CancellationToken cancel){
            foreach(var car in AcGarage.Current.Cars.Values){
                cancel.ThrowIfCancellationRequested();
                Variants[car.Id]=AcGarage.Skins(car).Select(s=>s.Title).ToArray();
            }
            foreach(var p in Profiles(root)){
                cancel.ThrowIfCancellationRequested();
                if(p.Verify())Available.Add(p);
            }
        }
        internal override Task<NativeSession> Acquire(NativeSource source,CancellationToken cancel)
            =>NativeSession.ConvertAsync(source,cancel);
    }
}

internal sealed class NativeSession : IDisposable
{
    private readonly string folder=Path.Combine(Studio007Start.State,"NativeSessions",Guid.NewGuid().ToString("N"));
    internal readonly NativeSource Source;
    internal string Assets=>Path.Combine(folder,"assets");
    internal string Mesh=>Path.Combine(Assets,"model.glb");
    internal int Slot {get;private set;}
    internal StudioVehicle Entry=>new("native-"+Path.GetFileName(folder),Source.Game,"Assetto Corsa",Source.Id,
        Source.Title+" · "+Source.Variant,Source.Author,null,Source.License,Assets);
    private NativeSession(NativeSource source)=>Source=source;

    internal static async Task<NativeSession> ConvertAsync(NativeSource request,CancellationToken cancel)
    {
        var root=WorkshopCatalog.InstalledRoot(LiveryGames.Get("ac"))??throw new InvalidDataException("AC");
        var source=NativeAdapter.AcNative.Profiles(root).Single(p=>p.Identity==request.Identity);
        if(!source.Verify())throw new InvalidDataException(AutoMeshJob.T("nativeChanged"));
        var session=new NativeSession(source);
        try{
            Directory.CreateDirectory(session.folder);
            var json=Path.Combine(session.folder,"input.json");
            var spec=new {source.Folder,source.Mesh.File,source.Mesh.Sha,source.Material,source.Diffuse,source.Atlas,
                          source.Size,source.Skin,source.Paint,exclude=source.Exclusions};
            await File.WriteAllBytesAsync(json,JsonSerializer.SerializeToUtf8Bytes(spec,new JsonSerializerOptions{PropertyNamingPolicy=JsonNamingPolicy.CamelCase}),cancel);
            var info=new ProcessStartInfo(Path.Combine(Studio007Start.Engine,"python","python.exe")){
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true,RedirectStandardOutput=true,
                ArgumentList={"-I","-B","-X","utf8",Path.Combine(Studio007Start.Root,"native_kn5.py"),json}};
            using var proc=Process.Start(info)??throw new IOException("Python");
            using var reg=cancel.Register(()=>{try{if(!proc.HasExited)proc.Kill(true);}catch(InvalidOperationException){}});
            var error=proc.StandardError.ReadToEndAsync();
            var output=proc.StandardOutput.ReadToEndAsync();
            await proc.WaitForExitAsync();
            await output;
            var reason=await error;
            cancel.ThrowIfCancellationRequested();
            if(proc.ExitCode!=0)throw new InvalidDataException(reason.Trim().Split('\n').LastOrDefault()??"KN5");
            RemovePrivate(Path.Combine(session.folder,"build"));
            var evidence=JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(Path.Combine(session.Assets,"profile.json")));
            session.Slot=evidence.GetProperty("slot").GetInt32();



            return session;
        }catch(Exception e){
            session.Dispose();



            if(e is not OperationCanceledException)Trace.TraceWarning("ODL · {0} · {1}",source.Game,e.GetType().Name);

            throw;
        }
    }
    internal PersonalModel WorkingCopy(CancellationToken cancel)
    {
        var digest=PersonalModel.Digest(Mesh);
        var key="perso-"+StudioProfile.Hash(System.Text.Encoding.UTF8.GetBytes("native-v1/"+Source.Identity+"/"+digest))[..32];
        var target=PersonalModel.Folder(key);
        if(Directory.Exists(target)){
            var prior=PersonalModel.Read(key);
            if(prior.Hash!=digest||PersonalModel.Digest(prior.Mesh)!=digest||prior.Atlas?.Current.Name!=Source.Material)
                throw new InvalidDataException(AutoMeshJob.T("nativeChanged"));
            return prior;
        }
        Directory.CreateDirectory(PersonalModel.Root);
        var staging=Path.Combine(PersonalModel.Root,"native-"+Guid.NewGuid().ToString("N"));
        try{
            Directory.CreateDirectory(Path.Combine(staging,"assets"));
            var path=Path.Combine(staging,"assets","model.glb");
            File.Copy(Mesh,path);
            PersonalModel.Analyse(path,staging,Slot,cancel,0);
            var atlas=JsonSerializer.Deserialize<ModelAtlas>(File.ReadAllBytes(Path.Combine(staging,"uv.json")));
            if(atlas?.Ready!=true||atlas.Current.Name!=Source.Material||!atlas.Current.EditableBody)
                throw new InvalidDataException("UV · "+Source.Material);
            var link=new ModelTarget(Source.Game,Source.Id,key,"",Source.Material,"","PNG","","",Variant:Source.Variant);
            var model=new PersonalModel(key,Entry.Label,digest,true,Source.Game,Source.Id,Card:new(
                Source.Title.Split(' ')[0],Source.Title,Source.Variant,"","KN5",Source.Author+" · "+Source.License+" · "+Source.Origin,[link]),
                SourceHash:Source.Mesh.Sha);
            File.WriteAllBytes(Path.Combine(staging,"model.json"),JsonSerializer.SerializeToUtf8Bytes(model));
            File.WriteAllText(Path.Combine(staging,"category-"+Slot+".txt"),"Carrosserie");
            cancel.ThrowIfCancellationRequested();
            Directory.Move(staging,target);
            return PersonalModel.Read(key);
        }finally{RemovePrivate(staging);}
    }
    private static void RemovePrivate(string path){
        if(!Directory.Exists(path))return;
        if(File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))throw new IOException(path);
        Directory.Delete(path,true);
    }
    public void Dispose(){
        try{RemovePrivate(folder);}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException){Trace.TraceWarning(e.Message);}
    }
}
