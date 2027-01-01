// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record RecentProjectCard(string PathName,string Title,string Vehicle,string Game,
    string Simulator,string Mode,string? Thumbnail,bool Exists)
{
    internal static RecentProjectCard Read(string path)
    {
        string? title=null,name=null,vehicle=null,category=null,template=null,thumbnail=null;
        string game="";
        bool exists=File.Exists(path),livery=false,model=false,complete=false;
        var mode=exists?"État 2D/3D inconnu":"Fichier introuvable";
        try
        {
            if(exists)
            {
                // Metadata precedes the scene. Never deserialize layers, geometry or binary assets.
                using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
                using var archive=new ZipArchive(input,ZipArchiveMode.Read);
                var document=archive.GetEntry("document.json")??throw new InvalidDataException();
                using var stream=document.Open();
                var bytes=new byte[(int)Math.Min(document.Length,256*1024)];
                stream.ReadExactly(bytes);
                var reader=new Utf8JsonReader(bytes,bytes.Length==document.Length,default);
                bool identity=false;
                while(reader.Read())
                {
                    if(reader.TokenType==JsonTokenType.EndObject){
                        if(reader.CurrentDepth==2)identity=false;
                        if(reader.CurrentDepth==1&&livery){complete=true;livery=false;}
                    }
                    if(reader.TokenType!=JsonTokenType.PropertyName||reader.CurrentDepth>3)continue;
                    var field=reader.GetString();
                    int depth=reader.CurrentDepth;
                    if(depth==1&&field is "layers" or "objects")break;
                    if(!reader.Read())break;
                    var value=reader.TokenType==JsonTokenType.String?reader.GetString():null;
                    if(depth==1){
                        if(field=="livery")livery=reader.TokenType==JsonTokenType.StartObject;
                        if(field=="title"){title=value;break;}
                    }else if(depth==2&&livery){
                        switch(field){
                            case "game": game=value??"";break;
                            case "vehicle": vehicle=value;break;
                            case "vehicleClass": category=value;break;
                            case "template": template=value;break;
                            case "model": model=reader.TokenType==JsonTokenType.StartObject;break;
                            case "identity": identity=reader.TokenType==JsonTokenType.StartObject;break;
                        }
                    }else if(depth==3&&identity){
                        if(field=="name")name=value;
                        if(field=="thumbnail")thumbnail=value;
                    }
                }
                if(game=="studio3d"||model)mode="3D";
                else if(complete||title!=null)mode="2D";
                if(game=="studio3d"){
                    vehicle=template;
                    game=LiveryGames.Profiles.FirstOrDefault(g=>g.Name==category||g.Id==category||(!string.IsNullOrEmpty(category)&&g.Name.StartsWith(category+" (",StringComparison.Ordinal)))?.Id??"";
                }else if(!string.IsNullOrWhiteSpace(vehicle)&&LiveryGames.Profiles.Any(g=>g.Id==game))
                    vehicle=WorkshopCatalog.Resolve(game,category??"",vehicle).Label;
                if(string.IsNullOrWhiteSpace(thumbnail)||!Path.IsPathFullyQualified(thumbnail)||
                    thumbnail.StartsWith(@"\\")||thumbnail.StartsWith("//")||
                    Path.GetExtension(thumbnail).ToLowerInvariant() is not (".png" or ".jpg" or ".jpeg")||!File.Exists(thumbnail))
                    thumbnail=null;
            }
        }
        catch(Exception e) when(e is IOException or InvalidDataException or UnauthorizedAccessException or
            JsonException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            thumbnail=null;
            mode="Métadonnées indisponibles";
        }
        var label=!string.IsNullOrWhiteSpace(name)?name:!string.IsNullOrWhiteSpace(title)?title:Path.GetFileNameWithoutExtension(path);
        return new(path,label,string.IsNullOrWhiteSpace(vehicle)?"Véhicule non renseigné":vehicle,game,
            LiveryGames.Profiles.FirstOrDefault(g=>g.Id==game)?.Name??"Simulateur non déterminé",mode,thumbnail,exists);
    }
}
