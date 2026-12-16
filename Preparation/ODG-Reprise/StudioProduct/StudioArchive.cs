// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.IO.Compression;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
namespace OpenDarkLivery.Candidate.Core.Persistence;

internal static class StudioArchive
{
    // Only missing, unshared derived resources qualify. Never substitute source or technical pixels.
    internal static OdlScene Repair(OdlScene scene,byte[] json,Dictionary<string,ZipArchiveEntry> entries,Dictionary<string,byte[]> blobs)
    {
        if(scene.Studio007B is not {Length:>0} links)return scene;
        JsonNode? tree=null;
        foreach(var r in scene.Resources){
            if(entries.ContainsKey(r.Path)|| !links.Any(x=>x.CacheHash==r.Id))continue;
            if(r.Width!=r.Height || r.Width is not (1024 or 2048) || r.Parts.Length!=0 || r.Originals.Length!=0 ||
               !r.Path.EndsWith(".rgba",StringComparison.Ordinal) || scene.Livery?.Width!=r.Width ||
               scene.Livery.GuideHash==r.Id || scene.Livery.ProtectedHash==r.Id)throw new InvalidDataException("Cache non réparable");
            tree??=JsonNode.Parse(json)!;
            var refs=tree["objects"]!.AsArray().Where(o=>(string?)o?["state"]?["rasterAssetId"]==r.Id).ToArray();
            if(refs.Length==0 || refs.Any(o=>!links.Any(l=>l.Cache==Guid.Parse((string)o!["id"]!) && l.CacheHash==r.Id)))
                throw new InvalidDataException("Ressource source absente");
            byte[] empty=new byte[r.Width*r.Height*4];
            // Distinct hidden RGB under zero alpha avoids collisions between provisional caches.
            Convert.FromHexString(r.Id).AsSpan(0,12).CopyTo(empty);
            for(int i=3;i<12;i+=4)empty[i]=0;
            var id=ImagePixels.TakeRgba(r.Width,r.Height,empty,r.DpiX,r.DpiY,r.OriginX,r.OriginY,r.Orientation).ContentKey;
            var path="assets/"+OdlArchive.Hash(empty)+".rgba";
            var asset=tree["resources"]!.AsArray().Single(a=>(string?)a!["id"]==r.Id)!;
            asset["path"]=path;asset["id"]=id;blobs.Add(path,empty);
            foreach(var o in refs)o!["state"]!["rasterAssetId"]=id;
        }
        return tree==null?scene:OdlArchive.Parse<OdlScene>(JsonSerializer.SerializeToUtf8Bytes(tree));
    }
}
