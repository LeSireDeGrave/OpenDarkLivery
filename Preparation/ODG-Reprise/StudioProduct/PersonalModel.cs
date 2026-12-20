// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Diagnostics;
using OpenDarkLivery.Candidate.Services;
namespace OpenDarkLivery.Candidate;

internal sealed record ModelSlot(int Index,string Name,int Channel,string[] Channels,int Missing,bool Uv,bool Protected,int Texture);
internal sealed record ModelAtlas(ModelSlot[] Slots,int Index,bool Ready,bool Ambiguous,int[]? Dimensions=null,int Revision=0,int Count=0,bool Outside=false,bool Reversed=false)
{
    internal ModelSlot Current=>Slots.First(s=>s.Index==Index);
}
internal sealed record ModelTarget(string Game,string NativeId,string ModelKey,string Template,string Materials,
    string Textures,string Format,string Destination,string Profile,bool Enabled=true,string? Evidence=null,string? Fingerprint=null,VehicleBinding? Binding=null)
{
    internal string? Signature(){
        try{
            if(!Enabled || string.IsNullOrWhiteSpace(NativeId)||!File.Exists(Template)||string.IsNullOrWhiteSpace(Materials)
                || Profile!=Game || !LiveryGames.Profiles.Any(g=>g.Id==Game&&g.CanExport&&g.Id!="iracing"))return null;
            var model=PersonalModel.Read(ModelKey);
            if(model.Atlas?.Slots.Any(s=>s.Name==Materials&&s.Uv)!=true)return null;
            var proof=new[]{Game,NativeId,ModelKey,model.Hash,PersonalModel.Digest(Template),Materials,
                Textures.Length==0?"":PersonalModel.Digest(Textures),Format,Profile,JsonSerializer.Serialize(Binding)};
            return StudioProfile.Hash(JsonSerializer.SerializeToUtf8Bytes(proof));
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException){return null;}
    }
    internal PersonalModel Workspace(){
        var source=PersonalModel.Read(ModelKey);
        if(source.Atlas is {} atlas && Materials.Length>0){
            var slot=atlas.Slots.SingleOrDefault(x=>x.Name==Materials&&x.Uv)
                ??throw new InvalidDataException("Matériau associé introuvable ou dépourvu d’UV.");
            source=source.Space(slot.Index);
        }
        if(Template.Length==0&&Textures.Length==0)return source;
        var signature=JsonSerializer.SerializeToUtf8Bytes(new[]{source.Key,Game,NativeId,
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
        var target=source with {Key=key,Owner=ModelKey,Guide=null,Game=Game,Vehicle=NativeId};
        foreach(var file in new[]{Template,Textures}.Where(x=>x.Length>0)){
            var img=LiveryTextures.ReadPng(File.ReadAllBytes(file),8192);
            if(img.Width!=dims.Width || img.Height!=dims.Height)throw new InvalidDataException("Les dimensions de la variante ne correspondent pas à l’atlas.");
        }
        if(Textures.Length>0){
            File.Copy(Textures,target.Data("original.png"),true);
            File.Copy(Textures,target.Data("square.png"),true);
            File.WriteAllText(target.Data("custom-base"),"1");
        }
        return target.Associate(Game,NativeId,Template.Length==0?null:Template);
    }
    internal string Status(){
        if(!Enabled)return "Non associé";
        if(Signature() is not string signature)return "Associé, non vérifié";
        if(Fingerprint==signature&&!string.IsNullOrWhiteSpace(Evidence))return "Compatibilité vérifiée · déclaration utilisateur";
        return "Partiellement compatible · ressources renseignées, jeu non vérifié";
    }
}
internal sealed record ModelCard(string Make,string Model,string Variant,string Year,string Category,string Description,
    ModelTarget[] Targets);

internal sealed record PersonalModel(string Key,string Name,string Hash,bool HasUv,
    string? Game=null,string? Vehicle=null,string? Guide=null,ModelCard? Card=null,string? Owner=null,string? SourceHash=null)
{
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
    internal string Assets=>Path.Combine(Folder(Owner??Key),"assets");
    internal string Mesh=>Path.Combine(Assets,"model.glb");
    internal string? Template=>Guide==null?null:Path.Combine(Folder(Key),Guide+".png");
    internal string Data(string name)=>Path.Combine(Folder(Key),name);
    internal ModelAtlas? Atlas=>File.Exists(Data("uv.json"))?JsonSerializer.Deserialize<ModelAtlas>(File.ReadAllBytes(Data("uv.json"))):null;
    internal ModelTarget[] Links=>Card?.Targets??(Game==null?[]:[new(Game,Vehicle??"",Key,"","","","PNG","","")]);
    internal bool InGame(string id)=>Links.Any(l=>l.Enabled&&l.Game==id);
    internal string Caption=>(!File.Exists(Mesh)?"Ressources incomplètes":!HasUv?"UV absentes · observation":
        Guide!=null?"Gabarit personnel":File.Exists(Data("uv.png"))?"Gabarit généré":"UV à analyser")+" · "+
        (Links.Any(x=>x.Enabled)?"Véhicule référencé · compatibilité non vérifiée":"Modèle libre · non associé");
    internal StudioVehicle Entry=>new(Key,"personal","Mes imports",Key,Name,Card?.Make??"Personnel",null,Caption,Assets,true);
    internal static PersonalModel Read(string key)
    {
        var m=JsonSerializer.Deserialize<PersonalModel>(File.ReadAllBytes(Path.Combine(Folder(key),"model.json")));
        if(m==null || m.Key!=key || string.IsNullOrWhiteSpace(m.Name) || m.Hash is not {Length:64} ||
           m.Guide!=null && (m.Guide.Length!=64 || !m.Guide.All(char.IsAsciiHexDigit)))throw new InvalidDataException("Référence invalide.");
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
    internal void Save()
    {
        var path=Path.Combine(Folder(Key),"model.json");
        var temp=path+"."+Guid.NewGuid().ToString("N");
        try{File.WriteAllBytes(temp,JsonSerializer.SerializeToUtf8Bytes(this));File.Move(temp,path,true);}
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
    internal static void Analyse(string path,string folder,int? slot,CancellationToken cancel)
    {
        var info=new ProcessStartInfo(Path.Combine(Studio007Start.Engine,"python","python.exe")){
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true,
            ArgumentList={"-I","-B",Path.Combine(Studio007Start.Root,"vehicle_uv.py"),path,folder}};
        if(slot.HasValue)info.ArgumentList.Add(slot.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        using var p=Process.Start(info)!;
        using var registration=cancel.Register(()=>{try{if(!p.HasExited)p.Kill(true);}catch(InvalidOperationException){}});
        var error=p.StandardError.ReadToEnd();
        p.WaitForExit();cancel.ThrowIfCancellationRequested();
        if(p.ExitCode!=0)throw new InvalidDataException(error.Trim().Split('\n').LastOrDefault()??"Analyse UV impossible");
    }
    internal PersonalModel Space(int index)
    {
        var parent=Owner==null?this:Read(Owner);
        if(parent.Atlas?.Index==index)return parent;
        var id=System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(parent.Key+"-"+index));
        var key="perso-"+Convert.ToHexStringLower(id.AsSpan(0,16));
        if(File.Exists(Path.Combine(Folder(key),"model.json")))return Read(key);
        Directory.CreateDirectory(Folder(key));
        Analyse(parent.Mesh,Folder(key),index,default);
        var child=parent with {Key=key,Owner=parent.Key,Guide=null};
        child=child with {HasUv=child.Atlas!.Ready};
        child.Save();
        return child;
    }
    internal PersonalModel Replace(PersonalModel prior)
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
        try{Directory.Move(staged,previous);}catch{Directory.Move(backup,previous);Save();throw;}
        return next;
    }
    internal static string Digest(string path){
        using var input=File.OpenRead(path);
        return Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(input));
    }
    internal static PersonalModel Import(string path,bool duplicate=false,CancellationToken cancel=default)
    {
        var hash=Digest(path);
        if(!duplicate && List().FirstOrDefault(m=>(m.SourceHash??m.Hash)==hash && File.Exists(m.Mesh)) is {} existing)return existing;
        var key="perso-"+Guid.NewGuid().ToString("N");
        var folder=Folder(key);
        Directory.CreateDirectory(folder);
        try{
            Analyse(path,folder,null,cancel);
            var model=new PersonalModel(key,Path.GetFileNameWithoutExtension(path).Replace('_',' '),Digest(Path.Combine(folder,"assets","model.glb")),false,SourceHash:hash);
            if(hash!=model.Hash)File.Copy(path,model.Data("source"+Path.GetExtension(path)));
            model=model with {HasUv=model.Atlas!.Ready};
            model.Save();
            return model;
        }catch{Directory.Delete(folder,true);throw;}
    }
}
