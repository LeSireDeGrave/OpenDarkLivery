// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Globalization;
using System.Text.Json;

namespace OpenDarkLivery.Candidate.Core;

internal enum FinishKind { Gloss, Satin, Matte, Metal, Pearl, Chrome, Carbon, Custom }

// Colour and opacity stay on the artwork. All PBR sliders except weave orientation are percentages.
internal sealed record FinishGrain(int Width,int Height,byte[] Samples);
internal sealed record CarFinish(FinishKind Kind,int Rough,int Metal,int Coat,int CoatRough,
    int Reflect=50,int Strength=60,int GrainSize=32,int Density=46,int Angle=35,string Tint="#FFF1C9",FinishGrain? Texture=null)
{
    internal static readonly string[] Names=["Brillant","Satiné","Mat","Métallisé","Nacré","Chrome","Carbone","Personnalisé"];
    internal string Title=>Names[(int)Kind];
    internal static readonly CarFinish[] Presets=[
        new(FinishKind.Gloss,22,2,100,6),new(FinishKind.Satin,44,6,22,38),new(FinishKind.Matte,88,0,0,80),
        new(FinishKind.Metal,26,52,100,12,65,75),new(FinishKind.Pearl,28,21,95,11,60,78,Tint:"#A0CAFF"),
        new(FinishKind.Chrome,9,97,12,9,100,82,Tint:"#EFF5FF"),new(FinishKind.Carbon,44,16,100,9,55,94,35),
        new(FinishKind.Custom,36,15,54,24)];
    internal void Validate()
    {
        if(!Enum.IsDefined(Kind)||Angle is <0 or >180 ||
            new[]{Rough,Metal,Coat,CoatRough,Reflect,Strength,GrainSize,Density}.Any(x=>x is <0 or >100)
            || Tint is not {Length:7} || Tint[0]!='#' || !int.TryParse(Tint.AsSpan(1),NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture,out _)
            || Texture is {} t && (t.Width<=0 || t.Height<=0 || t.Samples==null || (long)t.Width*t.Height!=t.Samples.Length))
            throw new InvalidDataException("Paramètres de finition incorrects.");
    }
}

internal sealed record FinishArea(Guid Id,int Width,int Height,OpenDarkLivery.Candidate.Services.UvProfileMask Mask);
internal sealed record FinishSet(Dictionary<Guid,CarFinish> Values,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    FinishArea[]? Areas=null)
{
    internal FinishSet Checked()
    {
        if(Values==null || Values.Count==0 || Values.Values.Any(v=>v==null))throw new InvalidDataException("Matériaux incomplets.");
        foreach(var f in Values.Values)f.Validate();
        var seen=new HashSet<Guid>();
        foreach(var area in Areas??[])
            if(area==null||area.Id==Guid.Empty||!seen.Add(area.Id)||!Values.ContainsKey(area.Id)
                ||area.Width is <=0 or >32768||area.Height is <=0 or >32768
                ||area.Mask==null||!area.Mask.Fits(area.Width,area.Height))
                throw new InvalidDataException("Zone de finition incorrecte.");
        return this;
    }
    internal FinishSet? Active(Document doc)
    {
        var ids=doc.Layers.SelectMany(l=>l.Shapes.SelectMany(GroupHierarchy.Nodes).Select(s=>s.Id).Append(l.Id)).Append(Guid.Empty).ToHashSet();
        foreach(var area in Areas??[])ids.Add(area.Id);
        var active=Values.Where(p=>ids.Contains(p.Key)).ToDictionary();
        return active.Count==0?null:new FinishSet(active,Areas);
    }
    internal CarFinish? Resolve(Document doc,ILayer layer,IShape? shape)
    {
        if(shape!=null)
        {
            if(Values.TryGetValue(shape.Id,out var own))return own;
            if(shape is LinkedCloneShape clone&&Values.TryGetValue(clone.SourceId,out var linked))return linked;
            if(DocumentHierarchyLocator.Find(doc,shape) is {} item)
                foreach(var group in item.Ancestors.Reverse())if(Values.TryGetValue(group.Id,out var parent))return parent;
        }
        return Values.GetValueOrDefault(layer.Id)??Values.GetValueOrDefault(Guid.Empty);
    }
}

internal sealed record FinishPreset(Guid Id,string Name,string Category,bool Favorite,CarFinish Material);
internal static class FinishLibrary
{
    internal static string PathName=>Path.Combine(CandidatePaths.DataDirectory,"materials-v1.json");
    internal static FinishPreset[] Load(string? path=null)
    {
        if(path==null&&!File.Exists(PathName))return [];
        using var stream=File.OpenRead(path??PathName);
        using var memory=RasterMemoryBudget.Reserve(checked(stream.Length*4),1,1);
        var items=JsonSerializer.Deserialize<FinishPreset[]>(stream)??throw new InvalidDataException();
        foreach(var item in items)
        {
            if(item==null||item.Id==Guid.Empty||string.IsNullOrWhiteSpace(item.Name)||item.Category==null||item.Material==null)
                throw new InvalidDataException("Matériau incomplet.");
            item.Material.Validate();
        }
        return items;
    }
    internal static void Save(FinishPreset[] entries,string? destination=null,bool replace=true)
    {
        var path=destination??PathName;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            using(var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write))JsonSerializer.Serialize(file,entries);
            File.Move(temp,path,replace);
        }
        finally { File.Delete(temp); }
    }
}
