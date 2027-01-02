// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace OpenDarkLivery.Candidate;

// Public component manifests describe the install. They never authorize asset access.
internal static class LmuManifest
{
    internal static string[] Releases(string folder,CancellationToken cancel)
    {
        var result=new List<string>();
        var id=Path.GetFileName(folder);
        var manifests=new List<(string Version,string Signature,string? Parent)>();
        foreach(var dir in Directory.EnumerateDirectories(folder,"*",new EnumerationOptions{AttributesToSkip=FileAttributes.ReparsePoint})){
            cancel.ThrowIfCancellationRequested();
            var version=Path.GetFileName(dir);
            var path=Path.Combine(dir,id+".mft");
            if(!File.Exists(path)||new FileInfo(path).Length>1024*1024||File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)){
                if(Directory.EnumerateFiles(dir,"*.mas").Any())result.Add(version+" · MAS");
                continue;
            }
            var fields=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach(var line in File.ReadLines(path)){
                var pair=line.Split('=',2);
                if(pair.Length==2)fields[pair[0].Trim()]=pair[1].Trim();
            }
            var file=fields.GetValueOrDefault("MASFile","").Split(' ')[0];
            if(!id.Equals(fields.GetValueOrDefault("Name"),StringComparison.OrdinalIgnoreCase)
                ||version!=fields.GetValueOrDefault("Version")||string.IsNullOrEmpty(file)||file!=Path.GetFileName(file)
                ||!file.EndsWith(".mas",StringComparison.OrdinalIgnoreCase)||!File.Exists(Path.Combine(dir,file))
                ||!fields.TryGetValue("Signature",out var signature)||signature.Length==0){
                result.Add(version+" · MFT ?");
                continue;
            }
            manifests.Add((version,signature,fields.GetValueOrDefault("BaseSignature")));
        }
        foreach(var m in manifests){
            string? parent=m.Parent==null?null:manifests.FirstOrDefault(x=>x.Signature==m.Parent).Version;
            result.Add(m.Parent==null?m.Version:(parent??"?")+" → "+m.Version);
        }
        return result.OrderBy(x=>x,StringComparer.Ordinal).ToArray();
    }
}
