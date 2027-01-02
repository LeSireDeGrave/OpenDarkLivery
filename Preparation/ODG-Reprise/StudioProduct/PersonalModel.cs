// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Diagnostics;
using OpenDarkLivery.Candidate.Services;
namespace OpenDarkLivery.Candidate;

internal sealed record ModelSlot(int Index,string Name,int Channel,string[] Channels,int Missing,bool Uv,bool Protected,int Texture,
    int Score=0,string? Category=null,string? Confidence=null,int Parts=0,double Exposure=0,int[]? Pixels=null)

{
    internal string Summary=>$"{Name} · {Category} ({Confidence}) · {Parts} primitives · UV {Channel}";
    internal static bool BodyCategory(string? category)=>category is "Carrosserie" or "Aérodynamique" or "Ailerons";
    internal bool EditableBody=>Uv&&!Protected&&!Technical;
    internal bool ClassifiedBody=>EditableBody&&BodyCategory(Category);
    internal ModelSlot ClassifyAs(string category)=>this with{
        Category=category,Confidence="validée",Protected=Protected||Technical||!(BodyCategory(category)||category=="Non déterminé")};
    internal bool Technical=>System.Text.RegularExpressions.Regex.IsMatch(Name,
        @"glass|tire|tyre|wheel|light|window|headlamp|rubber|rim|interior|cockpit|windscreen|windshield|brake|normal|roughness|metallic(?![ _.-]?paint)|occlusion|(?:^|[_ .-])(?:orm|nrm|ao)(?:$|[_ .-])",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase);
}
internal sealed record ModelAtlas(ModelSlot[] Slots,int Index,bool Ready,bool Ambiguous,int[]? Dimensions=null,int Revision=0,int Count=0,bool Outside=false,bool Reversed=false,int OrientationVersion=0)
{
    internal ModelSlot Current=>Slots.First(s=>s.Index==Index);
}
internal enum ModelCompatibility { Unassociated, Unverified, Partial, Verified }
internal sealed record ModelTarget(string Game,string NativeId,string ModelKey,string Template,string Materials,
    string Textures,string Format,string Destination,string Profile,bool Enabled=true,string? Evidence=null,string? Fingerprint=null,VehicleBinding? Binding=null,string Variant="",string? UvProof=null,bool? UvMatch=null)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public int? DeclaredChannel {get;init;}
    internal string? Signature(){
        try{
            if(!Enabled || string.IsNullOrWhiteSpace(NativeId)||!File.Exists(Template)||string.IsNullOrWhiteSpace(Materials)
                || Profile!=Game || !LiveryGames.Profiles.Any(g=>g.Id==Game&&g.CanExport&&g.Id!="iracing"))return null;
            var model=PersonalModel.Read(ModelKey);
            if(model.Atlas?.Slots.Any(s=>s.Name==Materials&&s.Uv)!=true)return null;
            var proof=new[]{Game,NativeId,Variant,ModelKey,model.Hash,PersonalModel.Digest(Template),Materials,
                Textures.Length==0?"":PersonalModel.Digest(Textures),Format,Profile,JsonSerializer.Serialize(Binding)};
            if(DeclaredChannel is {} channel)proof=[..proof,"TEXCOORD_"+channel];
            return StudioProfile.Hash(JsonSerializer.SerializeToUtf8Bytes(proof));
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException){return null;}
    }
    internal PersonalModel Workspace()=>WorkspaceFor(null,null);
    internal PersonalModel WorkspaceFor(int? index,int? channel){
        var source=PersonalModel.Read(ModelKey);
        if(index is int selected)source=source.Space(selected,channel??DeclaredChannel);
        else if(source.Atlas is {} atlas && Materials.Length>0){
            var slot=atlas.Slots.SingleOrDefault(x=>x.Name==Materials&&x.Uv)
                ??throw new InvalidDataException("Matériau associé introuvable ou dépourvu d’UV.");
            source=source.Space(slot.Index,DeclaredChannel);
        }
        if(Template.Length==0&&Textures.Length==0&&NativeId.Length==0)return source;
        var signature=JsonSerializer.SerializeToUtf8Bytes(new[]{"uv2",source.Key,source.Hash,Game,NativeId,Materials,Variant,
            Template.Length>0?PersonalModel.Digest(Template):"",Textures.Length>0?PersonalModel.Digest(Textures):""});
        var key="perso-"+Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(signature).AsSpan(0,16));
        string folder=PersonalModel.Folder(key);
        if(File.Exists(Path.Combine(folder,"model.json")))return PersonalModel.Read(key);
        var metadata=source.Atlas??throw new InvalidDataException("Ouvrez d’abord le modèle libre pour analyser ses UV.");
        if(!metadata.Ready)throw new InvalidDataException("Canal UV inexploitable.");
        var dims=LiveryTextures.ReadPng(File.ReadAllBytes(source.Data("uv.png")),int.MaxValue);
        Directory.CreateDirectory(folder);
        foreach(var file in new[]{"uv.json","uv.png","mask.png","triangles.bin","triangles.png","faces.json","overlap.png","original.png","editable"})
            if(File.Exists(source.Data(file)))File.Copy(source.Data(file),Path.Combine(folder,file),true);
        var target=source with {Key=key,Owner=ModelKey,Guide=null,Game=Game,Vehicle=NativeId,ActiveVariant=Variant};
        var guide=Template.Length==0?null:StudioArtwork.View(Template,this,true,dims.Width,dims.Height);
        if(Textures.Length>0){
            var texture=StudioArtwork.View(Textures,this,false,dims.Width,dims.Height);
            File.Copy(texture,target.Data("original.png"),true);
            File.Copy(texture,target.Data("square.png"),true);
            File.WriteAllText(target.Data("custom-base"),"1");
        }
        return target.Associate(Game,NativeId,guide);
    }
    internal ModelCompatibility Compatibility(){
        if(!Enabled)return ModelCompatibility.Unassociated;
        if(Signature() is not string signature)return ModelCompatibility.Unverified;
        return Fingerprint==signature&&!string.IsNullOrWhiteSpace(Evidence)?ModelCompatibility.Verified:ModelCompatibility.Partial;
    }
    internal string Status()=>Compatibility() switch{
        ModelCompatibility.Unassociated=>"Non associé",
        ModelCompatibility.Unverified=>"Associé, non vérifié",
        ModelCompatibility.Verified=>"Compatibilité vérifiée · déclaration utilisateur",
        _=>"Associé · essai expérimental, compatibilité UV et jeu non vérifiée"
    };
}
internal sealed record ModelCard(string Make,string Model,string Variant,string Year,string Category,string Description,
    ModelTarget[] Targets);

internal sealed partial record PersonalModel(string Key,string Name,string Hash,bool HasUv,
    string? Game=null,string? Vehicle=null,string? Guide=null,ModelCard? Card=null,string? Owner=null,string? SourceHash=null,string? ActiveVariant=null,string? CommonSource=null,string? RegistryKey=null)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public CommunityCredit? Credit {get;init;}
    private static string Legacy=>Path.Combine(Studio007Start.State,"Modeles");
    internal static string Root {
        get {
            if(Studio007Start.Proof!=null)return Legacy;
            var cars=new DirectoryInfo(Path.Combine(Studio007Start.Pack,"vehicles"));
            if(!cars.Exists)return Legacy;
            var target=cars.ResolveLinkTarget(true);
            return target==null?Legacy:Path.Combine(Path.GetDirectoryName(target.FullName)!,"Modeles");
        }
    }
    internal static bool IsPersonal(string key)=>key.StartsWith("perso-",StringComparison.Ordinal)
        && Guid.TryParseExact(key[6..],"N",out _);
    internal static string Folder(string key)
    {
        if(!IsPersonal(key))throw new InvalidDataException();
        var primary=Path.Combine(Root,key);
        return !Directory.Exists(primary)&&Directory.Exists(Path.Combine(Legacy,key))?Path.Combine(Legacy,key):primary;
    }
    internal string Assets=>Path.GetDirectoryName(Mesh)!;
    internal string Mesh{
        get{
            if(RegistryKey==null)return Path.Combine(Folder(Owner??Key),"assets","model.glb");
            var entry=StudioRegistry.Find(RegistryKey)??throw new InvalidDataException("Modèle du catalogue indisponible.");
            var file=StudioRegistry.ReadProfile(entry).GetProperty("mesh").GetString()!;
            if(!file.EndsWith(".glb",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Maillage GLB attendu.");
            return Path.Combine(Studio007Start.Pack,entry.Asset(file));
        }
    }

    // Only the editable card and the existing atlas cache belong to the user.
    internal static PersonalModel Reference(StudioVehicle entry){
        var prior=List().FirstOrDefault(m=>m.RegistryKey==entry.Key);
        if(prior!=null)return prior;
        var key="perso-"+Guid.NewGuid().ToString("N");
        var model=new PersonalModel(key,entry.Label,"",false,RegistryKey:entry.Key);
        var mesh=model.Mesh;
        Directory.CreateDirectory(Folder(key));
        Analyse(mesh,Folder(key),-999,default);
        model=model with{Hash=Digest(mesh),HasUv=model.Atlas!.Ready};
        model.Save();
        return model;
    }
    internal string? Template=>Guide==null?null:Path.Combine(Folder(Key),Guide+".png");
    internal string Data(string name)=>Path.Combine(Folder(Key),name);
    private string Report=>Path.Combine(Studio007Start.State,"surfaces-v1",Hash.ToLowerInvariant()+".json");
    private ModelAtlas? Raw=>File.Exists(Data("uv.json"))?JsonSerializer.Deserialize<ModelAtlas>(File.ReadAllBytes(Data("uv.json"))):null;
    internal PersonalModel Parent=>Owner==null?this:Read(Owner);
    internal void Classify(){
        if(File.Exists(Report))return;
        if(Digest(Mesh)!=Hash)throw new InvalidDataException("Modèle modifié, réimportez la source.");
        var slots=Parent.Raw?.Slots;
        if(slots==null||slots.Any(s=>s.Category==null)){
            var info=new ProcessStartInfo(Path.Combine(Studio007Start.Engine,"python","python.exe")){
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,
                ArgumentList={"-I","-B",Path.Combine(Studio007Start.Root,"vehicle_uv.py"),Mesh,Folder(Key),"report"}};
            using var proc=Process.Start(info)!;
            var err=proc.StandardError.ReadToEndAsync();
            var json=proc.StandardOutput.ReadToEnd();
            proc.WaitForExit();
            if(proc.ExitCode!=0)throw new InvalidDataException(err.Result);
            slots=JsonSerializer.Deserialize<ModelSlot[]>(json)!;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(Report)!);
        var tmp=Report+Guid.NewGuid().ToString("N");
        File.WriteAllBytes(tmp,JsonSerializer.SerializeToUtf8Bytes(slots));
        File.Move(tmp,Report,true);
    }
    internal ModelAtlas? Atlas{
        get{
            if(Raw is not {} a)return null;
            var report=File.Exists(Report)?JsonSerializer.Deserialize<ModelSlot[]>(File.ReadAllBytes(Report))!:a.Slots;
            foreach(var s in a.Slots.Select((slot,n)=>(slot,n))){
                var m=report.FirstOrDefault(x=>x.Index==s.slot.Index)??s.slot;
                var file=Path.Combine(Folder(Owner??Key),"category-"+m.Index+".txt");
                var category=File.Exists(file)?File.ReadAllText(file):null;
                if(category!=null&&category!="Non classé")m=m.ClassifyAs(category);
                a.Slots[s.n]=m with{Channel=s.slot.Channel,Uv=s.slot.Uv,Missing=s.slot.Missing,Protected=m.Protected||m.Technical};
            }
            return a;
        }
    }
    internal string Preference(ModelTarget? t)=>Parent.Data("body-"+StudioProfile.Hash(JsonSerializer.SerializeToUtf8Bytes(new[]{Hash,t?.Game,t?.NativeId,t?.Variant,t?.Materials}))+".txt");
    internal ModelSlot[] Ranked(ModelTarget? t){
        Classify();
        var pref=Preference(t);
        var saved=File.Exists(pref)?File.ReadAllText(pref):"";
        return Atlas!.Slots.OrderByDescending(s=>s.ClassifiedBody)
            .ThenByDescending(s=>s.Index.ToString()==saved).ThenByDescending(s=>s.Confidence=="validée")
            .ThenByDescending(s=>s.Name==t?.Materials).ThenByDescending(s=>s.Score).ToArray();
    }
    internal PersonalModel OpenSurface(ModelTarget? t,ModelSlot slot,int? channel=null){
        if(t==null)return Space(slot.Index,channel);
        var target=t.Materials==slot.Name?t:t with{Materials=slot.Name,DeclaredChannel=null,Template="",Textures="",UvProof=null,Fingerprint=null};
        return target.WorkspaceFor(slot.Index,channel);
    }
    internal ModelTarget[] Links=>Card?.Targets??(Game==null?[]:[new(Game,Vehicle??"",Key,"","","","PNG","","")]);
    internal bool InGame(string id)=>Links.Any(l=>l.Enabled&&l.Game==id);
    internal string Caption=>(!File.Exists(Mesh)?"Ressources incomplètes":!HasUv?"UV absentes · observation":
        Guide!=null?"Gabarit personnel":File.Exists(Data("uv.png"))?"Gabarit généré":"UV à analyser")+" · "+
        (Links.Any(x=>x.Enabled)?"Véhicule référencé · compatibilité non vérifiée":"Modèle libre · non associé");
    internal StudioVehicle Entry=>new(Key,"personal","Mes imports",Key,Name,Card?.Make??"Personnel",null,Caption,Assets,true);
    internal static PersonalModel Read(string key)
    {
        var bytes=File.ReadAllBytes(Path.Combine(Folder(key),"model.json"));
        var m=JsonSerializer.Deserialize<PersonalModel>(bytes);
        if(m==null || m.Key!=key || string.IsNullOrWhiteSpace(m.Name) || m.Hash is not {Length:64} ||
           m.Guide!=null && (m.Guide.Length!=64 || !m.Guide.All(char.IsAsciiHexDigit)))throw new InvalidDataException("Référence invalide.");
        m.savedKey=key;
        m.savedDigest=StudioProfile.Hash(bytes);
        return m;
    }
    internal static PersonalModel[] List()
    {
        var items=new List<PersonalModel>();
        foreach(var root in new[]{Root,Legacy}.Distinct(StringComparer.OrdinalIgnoreCase))
        if(Directory.Exists(root))
        foreach(var dir in Directory.EnumerateDirectories(root,"perso-*"))
        {
            try{var item=Read(Path.GetFileName(dir)); if(item.Owner==null)items.Add(item);}
            catch(Exception e) when(e is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
            {System.Diagnostics.Trace.TraceWarning("Modèle indisponible. {0}",e.Message);}
        }
        return items.DistinctBy(x=>x.Key).ToArray();
    }
    private string? savedKey, savedDigest;
    private static T WithCardLock<T>(string key,Func<T> action)
    {
        using var mutex=new Mutex(false,"ODL-PersonalModel-"+key);
        try{if(!mutex.WaitOne(TimeSpan.FromSeconds(5)))throw new IOException("Fiche occupée. Actualisez la bibliothèque.");}
        catch(AbandonedMutexException){ /* The previous writer used atomic publication. */ }
        try{return action();}finally{mutex.ReleaseMutex();}
    }
    internal static void Rename(string key,string name)=>WithCardLock(key,()=>{
        if(string.IsNullOrWhiteSpace(name))throw new InvalidDataException("Nom de fiche vide.");
        var current=Read(key);
        var card=System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllBytes(current.Data("model.json")))!.AsObject();
        card[nameof(Name)]=name;
        current.WriteCard(JsonSerializer.SerializeToUtf8Bytes(card));
        return true;
    });
    internal void Save()=>WithCardLock(Key,()=>{WriteCard();return true;});
    private void WriteCard(byte[]? document=null)
    {
        var path=Path.Combine(Folder(Key),"model.json");
        var temp=path+"."+Guid.NewGuid().ToString("N");
        if(File.Exists(path) ? savedKey!=Key || savedDigest!=StudioProfile.Hash(File.ReadAllBytes(path)) : savedKey==Key)
            throw new IOException("La fiche a changé. Actualisez la bibliothèque avant de réessayer.");
        var bytes=document??JsonSerializer.SerializeToUtf8Bytes(this);
        try{File.WriteAllBytes(temp,bytes);File.Move(temp,path,true);savedKey=Key;savedDigest=StudioProfile.Hash(bytes);}
        finally{if(File.Exists(temp))File.Delete(temp);}
    }
    internal PersonalModel Associate(string? game,string? vehicle,string? png)
    {
        var next=this with {Game=game,Vehicle=vehicle};
        if(png!=null)
        {
            var bytes=File.ReadAllBytes(png);
            var image=LiveryTextures.ReadPng(bytes,8192);
            if(Atlas?.Dimensions is [var w,var h] && (image.Width!=w||image.Height!=h))throw new InvalidDataException("Dimensions différentes de la texture.");
            next=next with {Guide=StudioProfile.Hash(bytes)};
            if(!File.Exists(next.Template))File.WriteAllBytes(next.Template!,bytes);
        }
        next.Save();
        return next;
    }
    internal static void Analyse(string path,string folder,int? slot,CancellationToken cancel,int? channel=null,bool orientationOnly=false)
    {
        var info=new ProcessStartInfo(Path.Combine(Studio007Start.Engine,"python","python.exe")){
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true,
            ArgumentList={"-I","-B",Path.Combine(Studio007Start.Root,"vehicle_uv.py"),path,folder}};
        if(orientationOnly)info.ArgumentList.Add("orientation");
        else if(slot.HasValue)info.ArgumentList.Add(slot.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if(channel.HasValue)info.ArgumentList.Add(channel.Value.ToString());
        using var p=Process.Start(info)!;
        using var registration=cancel.Register(()=>{try{if(!p.HasExited)p.Kill(true);}catch(InvalidOperationException){}});
        var error=p.StandardError.ReadToEnd();
        p.WaitForExit();cancel.ThrowIfCancellationRequested();
        if(p.ExitCode!=0)throw new InvalidDataException(error.Trim().Split('\n').LastOrDefault()??"Analyse UV impossible");
    }
    internal PersonalModel Space(int index,int? channel=null)
    {
        var parent=Owner==null?this:Read(Owner);
        if(channel==null&&parent.Atlas?.Index==index)return parent;
        var id=System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(parent.Key+"-"+index+(channel==null?"":"-uv"+channel)));
        var key="perso-"+Convert.ToHexStringLower(id.AsSpan(0,16));
        if(File.Exists(Path.Combine(Folder(key),"model.json")))return Read(key);
        Directory.CreateDirectory(Folder(key));
        Analyse(parent.Mesh,Folder(key),index,default,channel);
        var child=parent with {Key=key,Owner=parent.Key,Guide=null};
        child=child with {HasUv=child.Atlas!.Ready};
        child.Save();
        return child;
    }
    internal PersonalModel Replace(PersonalModel prior)=>WithCardLock(prior.Key,()=>ReplaceCurrent(Read(prior.Key)));
    private PersonalModel ReplaceCurrent(PersonalModel prior)
    {
        if(prior.Hash!=Hash){
            // Preserve stable references from existing documents when external buffers changed.
            var revision=this with {Card=prior.Card,Name=prior.Name+" · révision"};
            revision.Save();return revision;
        }
        var previous=Folder(prior.Key);
        var backup=Path.Combine(Path.GetDirectoryName(previous)!,"archive-"+prior.Key+"-"+Guid.NewGuid().ToString("N"));
        var next=prior with {HasUv=HasUv,SourceHash=SourceHash};
        if(prior.Template is string template)File.Copy(template,Data(Path.GetFileName(template)),true);
        var staged=Folder(Key);
        if(Path.GetPathRoot(staged)!=Path.GetPathRoot(previous))throw new IOException("Volumes distincts. Importez comme variante.");
        File.WriteAllBytes(Data("model.json"),JsonSerializer.SerializeToUtf8Bytes(next));
        Directory.Move(previous,backup);
        try{Directory.Move(staged,previous);}catch{Directory.Move(backup,previous);File.WriteAllBytes(Data("model.json"),JsonSerializer.SerializeToUtf8Bytes(this));throw;}
        return Read(prior.Key);
    }
    internal static string Digest(string path){
        using var input=File.OpenRead(path);
        return Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(input));
    }
    internal static PersonalModel Import(string path,bool duplicate=false,CancellationToken cancel=default,
        Func<PersonalModel,PersonalModel>? prepare=null)
    {
        var hash=Digest(path);
        var revisions=duplicate?Array.Empty<PersonalModel>():List().Where(m=>(m.SourceHash??m.Hash)==hash && File.Exists(m.Mesh)).ToArray();
        // The importer copies an autonomous GLB byte-for-byte. External resources always require packing.
        if(Path.GetExtension(path).Equals(".glb",StringComparison.OrdinalIgnoreCase) &&
            revisions.FirstOrDefault(m=>m.Hash==hash) is {} standalone)return standalone;
        var key="perso-"+Guid.NewGuid().ToString("N");
        var folder=Folder(key);
        Directory.CreateDirectory(folder);
        try{
            Analyse(path,folder,null,cancel);
            var model=new PersonalModel(key,Path.GetFileNameWithoutExtension(path).Replace('_',' '),Digest(Path.Combine(folder,"assets","model.glb")),false,SourceHash:hash);
            if(revisions.FirstOrDefault(m=>m.Hash==model.Hash) is {} identical){
                Directory.Delete(folder,true);
                return identical;
            }
            if(hash!=model.Hash)File.Copy(path,model.Data("source"+Path.GetExtension(path)));
            model=model with {HasUv=model.Atlas!.Ready};
            if(prepare!=null)model=prepare(model);
            cancel.ThrowIfCancellationRequested();
            model.Save();
            return model;
        }catch{Directory.Delete(folder,true);throw;}
    }
}
