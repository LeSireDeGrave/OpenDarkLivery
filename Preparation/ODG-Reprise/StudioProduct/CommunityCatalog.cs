// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

internal sealed record CommunityCredit(string Id,int Revision,string Digest,string Authors,string License,string Source,string Finish)
{
    internal string Label=>$"{Id} v{Revision} · {Finish} · {Authors} · {License} · {Source}";
}

internal sealed record CommunityCatalog(int Schema,int Revision,CommunityCatalog.Entry[] Models)
{
    internal sealed record Mapping(string Game,string Vehicle,string Variant,string Material,int Channel);
    internal sealed record Entry(string Id,int Revision,string Make,string Model,string Variant,string Finish,
        string[] Authors,string License,string Source,string Asset,Dictionary<string,string> Files,Mapping[] Profiles);
    private static readonly JsonSerializerOptions Options=new(){
        PropertyNamingPolicy=JsonNamingPolicy.CamelCase,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties=false,RespectNullableAnnotations=true,RespectRequiredConstructorParameters=true,MaxDepth=12
    };
    private static void Require(bool ok,string field)
    {
        if(!ok)throw new InvalidDataException(AutoMeshJob.T("communityInvalid")+" · "+field);
    }
    private static bool Text(string? value)=>!string.IsNullOrWhiteSpace(value)&&value.Length<=256&&!value.Any(char.IsControl);
    private static bool Identifier(string? id)=>Text(id)&&id is not ("." or "..")&&
        id!.IndexOfAny(Path.GetInvalidFileNameChars())<0&&!id.EndsWith('.')&&id==id.Trim();
    private static bool SafePart(string part)=>Identifier(part)&&part[0]!='.'&&
        !System.Text.RegularExpressions.Regex.IsMatch(part.Split('.')[0],@"^(CON|AUX|NUL|PRN|COM[0-9]|LPT[0-9])$",System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    internal static string[] Import(string path,CancellationToken cancel)
    {
        Require(new FileInfo(path).Length is >0 and <=4194304,"JSON");
        var data=JsonSerializer.Deserialize<CommunityCatalog>(File.ReadAllBytes(path),Options);
        if(data==null||data.Schema!=1||data.Revision<1||data.Models.Length>500)
            throw new InvalidDataException(AutoMeshJob.T("communityInvalid")+" · schema");
        var root=Path.GetDirectoryName(Path.GetFullPath(path))!;
        var messages=new List<string>();
        var seen=new HashSet<string>();
        var existing=PersonalModel.List().Where(m=>m.Credit!=null).ToList();
        foreach(var entry in data.Models){
            cancel.ThrowIfCancellationRequested();
            try{
                if(entry==null)throw new InvalidDataException("models");
                Require(StudioRegistry.IsKey(entry.Id)&&seen.Add(entry.Id)&&entry.Revision>0,"id / revision");
                Require(Text(entry.Make)&&Text(entry.Model)&&Text(entry.Variant)&&Text(entry.License)&&
                    entry.Authors.Length is >0 and <=32&&entry.Authors.All(Text)&&Text(entry.Source)&&
                    Uri.TryCreate(entry.Source,UriKind.Absolute,out var uri)&&uri.Scheme=="https"&&uri.UserInfo.Length==0,"credits");
                Require(entry.Finish is "blockout" or "paint" or "showroom","finish");
                Require(entry.Files.Count is >0 and <=256&&entry.Files.ContainsKey(entry.Asset)&&
                    Path.GetExtension(entry.Asset).ToLowerInvariant() is ".glb" or ".gltf" or ".obj","asset");
                Require(entry.Profiles.Length<=64&&(entry.Finish=="blockout"||entry.Profiles.Length>0),"profiles");
                var links=new HashSet<(string,string,string,string)>();
                foreach(var p in entry.Profiles)
                    Require(p!=null&&p.Game is "ac" or "acevo" or "acr" or "ams2" or "lmu" or "pmr"&&
                        Identifier(p.Vehicle)&&Text(p.Variant)&&Text(p.Material)&&p.Channel is >=0 and <=3&&
                        links.Add((p.Game,p.Vehicle,p.Variant,p.Material)),"UV");
                var metadata=JsonSerializer.SerializeToUtf8Bytes(entry,Options);
                var digest=StudioProfile.Hash(metadata);
                var prior=existing.FirstOrDefault(m=>m.Credit!.Id==entry.Id&&m.Credit.Revision==entry.Revision);
                if(prior!=null){
                    Require(prior.Credit!.Digest==digest&&PersonalModel.Digest(prior.Mesh)==prior.Hash,"revision");
                    messages.Add("= "+prior.Name);
                    continue;
                }
                var item=Install(root,entry,metadata,digest,cancel);
                existing.Add(item);
                messages.Add("✓ "+item.Name);
            }catch(Exception e) when(e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or JsonException){
                messages.Add("× "+entry?.Id+" · "+e.Message);
            }
        }
        return messages.ToArray();
    }

    private static PersonalModel Install(string root,Entry entry,byte[] metadata,string digest,CancellationToken cancel)
    {
        // Only declared assets exist in the private input directory. No paths from the
        // catalogue are ever used as game paths, destinations or executable commands.
        var stage=Path.Combine(Studio007Start.State,"contribution-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        try{
            long budget=512L*1024*1024;
            foreach(var (name,hash) in entry.Files){
                cancel.ThrowIfCancellationRequested();
                Require(Text(name)&&name.Split('/').All(SafePart)&&!name.Contains('\\')&&
                    Path.GetExtension(name).ToLowerInvariant() is ".glb" or ".gltf" or ".obj" or ".bin" or ".mtl" or ".png" or ".jpg" or ".jpeg" or ".webp" or ".dds" or ".tga" or ".bmp","files");
                var src=root;
                foreach(var part in name.Split('/')){
                    src=Path.Combine(src,part);
                    Require(!File.GetAttributes(src).HasFlag(FileAttributes.ReparsePoint),"link");
                }
                Require(hash is {Length:64}&&hash.All(char.IsAsciiHexDigit)&&
                    (budget-=new FileInfo(src).Length)>=0,"size / SHA-256");
                var dst=Path.Combine(stage,name);
                Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                File.Copy(src,dst);
                File.SetAttributes(dst,FileAttributes.Normal);
                Require(hash.Equals(PersonalModel.Digest(dst),StringComparison.OrdinalIgnoreCase),name+" · SHA-256");
            }
            return PersonalModel.Import(Path.Combine(stage,entry.Asset),true,cancel,model=>{
                var slots=model.Atlas!.Slots;
                var targets=new List<ModelTarget>();
                var inspected=new HashSet<(int Slot,int Channel)>();
                foreach(var p in entry.Profiles){
                    var matched=slots.Where(s=>s.Name==p.Material).ToArray();
                    Require(matched.Length==1&&matched[0].Channels.Contains("TEXCOORD_"+p.Channel),p.Material);
                    var slot=matched[0];
                    targets.Add(new ModelTarget(p.Game,p.Vehicle,model.Key,"",p.Material,"","","","",Variant:p.Variant)
                        {DeclaredChannel=p.Channel});
                    if(!inspected.Add((slot.Index,p.Channel)))continue;
                    var proof=Path.Combine(stage,"analysis-"+Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(proof);
                    PersonalModel.Analyse(model.Mesh,proof,slot.Index,cancel,p.Channel);
                    var atlas=JsonSerializer.Deserialize<ModelAtlas>(File.ReadAllBytes(Path.Combine(proof,"uv.json")));
                    Require(atlas?.Ready==true&&atlas.Current.Channel==p.Channel&&atlas.Current.Missing==0&&
                        atlas.Current.EditableBody&&!slot.Protected,p.Material+" · UV"+p.Channel);
                }
                var credit=new CommunityCredit(entry.Id,entry.Revision,digest,string.Join(", ",entry.Authors),entry.License,entry.Source,entry.Finish);
                File.WriteAllBytes(model.Data("contribution.json"),metadata);
                return model with{Credit=credit,Name=$"{entry.Make} {entry.Model} · {entry.Variant} · v{entry.Revision}",
                    Card=new ModelCard(entry.Make,entry.Model,entry.Variant,"",entry.Finish,credit.Label,targets.ToArray())};
            });
        }finally{
            if(Directory.Exists(stage)&&!File.GetAttributes(stage).HasFlag(FileAttributes.ReparsePoint))Directory.Delete(stage,true);
        }
    }
}
