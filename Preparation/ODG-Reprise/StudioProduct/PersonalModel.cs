// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

internal sealed record PersonalModel(string Key,string Name,string Hash,bool HasUv,
    string? Game=null,string? Vehicle=null,string? Guide=null)
{
    internal static string Root=>Path.Combine(Studio007Start.State,"Modeles");
    internal static bool IsPersonal(string key)=>key.StartsWith("perso-",StringComparison.Ordinal)
        && Guid.TryParseExact(key[6..],"N",out _);
    internal static string Folder(string key)=>IsPersonal(key)?Path.Combine(Root,key):throw new InvalidDataException();
    internal string Assets=>Path.Combine(Folder(Key),"assets");
    internal string Mesh=>Path.Combine(Assets,"model.glb");
    internal string? Template=>Guide==null?null:Path.Combine(Folder(Key),Guide+".png");
    internal string Caption=>(HasUv?"UV présentes":"Sans UV · observation")+" · "+
        (Guide==null?"sans gabarit":"gabarit personnel")+" · "+(Vehicle==null?"sans véhicule":Game+" / "+Vehicle);
    internal StudioVehicle Entry=>new(Key,"personal","Mes imports",Key,Name,"Personnel",null,Caption,Assets,true);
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
        if(Directory.Exists(Root))
        foreach(var dir in Directory.EnumerateDirectories(Root,"perso-*"))
        {
            try{items.Add(Read(Path.GetFileName(dir)));}
            catch(Exception e) when(e is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
            {System.Diagnostics.Trace.TraceWarning("Modèle indisponible. {0}",e.Message);}
        }
        return items.ToArray();
    }
    private void Save()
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
            if(image.Width!=image.Height)throw new InvalidDataException("Choisissez un gabarit carré. Le fichier original reste intact.");
            next=next with {Guide=StudioProfile.Hash(bytes)};
            if(!File.Exists(next.Template))File.WriteAllBytes(next.Template!,bytes);
        }
        next.Save();
        return next;
    }
    internal static PersonalModel Import(string path)
    {
        using var input=File.OpenRead(path);
        using var reader=new BinaryReader(input);
        JsonDocument Metadata()
        {
            if(Path.GetExtension(path).Equals(".gltf",StringComparison.OrdinalIgnoreCase))return JsonDocument.Parse(input);
            if(input.Length<24 || reader.ReadUInt32()!=0x46546C67 || reader.ReadUInt32()!=2 || reader.ReadUInt32()!=input.Length)
                throw new InvalidDataException("Choisissez un fichier GLB 2.0 autonome.");
            var size=reader.ReadUInt32();
            if(size>input.Length-20 || size>int.MaxValue || reader.ReadUInt32()!=0x4E4F534A)throw new InvalidDataException("GLB incomplet.");
            return JsonDocument.Parse(reader.ReadBytes((int)size));
        }
        using var json=Metadata();
        var root=json.RootElement;
        if(root.GetProperty("asset").GetProperty("version").GetString()!="2.0")
            throw new InvalidDataException("Format glTF 2.0 attendu.");
        foreach(var name in new[]{"buffers","images"})
            if(root.TryGetProperty(name,out var sources))
                foreach(var source in sources.EnumerateArray())
                    if(source.TryGetProperty("uri",out var uri) && uri.GetString()?.StartsWith("data:",StringComparison.Ordinal)!=true)
                        throw new InvalidDataException("Incorporez les ressources externes dans le GLB.");
        var meshes=root.GetProperty("meshes").EnumerateArray().SelectMany(m=>m.GetProperty("primitives").EnumerateArray())
            .Where(p=>!p.TryGetProperty("mode",out var mode)||mode.GetInt32() is 4 or 5 or 6).ToArray();
        if(meshes.Length==0)throw new InvalidDataException("Aucune surface dans le modèle.");
        input.Position=0;
        var hash=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(input));
        var existing=List().FirstOrDefault(m=>m.Hash==hash && File.Exists(m.Mesh));
        if(existing!=null)return existing;
        var model=new PersonalModel("perso-"+Guid.NewGuid().ToString("N"),Path.GetFileNameWithoutExtension(path),hash,
            meshes.Any(p=>p.GetProperty("attributes").TryGetProperty("TEXCOORD_0",out _)));
        Directory.CreateDirectory(model.Assets);
        try
        {
            input.Position=0;
            using(var output=File.Create(model.Mesh))input.CopyTo(output);
            model.Save();
            return model;
        }
        catch{if(File.Exists(model.Mesh))File.Delete(model.Mesh);throw;}
    }
}
