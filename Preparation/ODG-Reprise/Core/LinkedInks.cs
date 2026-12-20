// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using OpenDarkLivery.Candidate.ViewModels;

namespace OpenDarkLivery.Candidate.Core;

public sealed record InkKey(Guid Id,string Name);
internal sealed record GlobalInk(Guid Id,string Name,string Hex)
{
    internal InkKey Key=>new(Id,Name);
    internal static GlobalInk New(string name,string hex)=>new(Guid.NewGuid(),string.IsNullOrWhiteSpace(name)?hex:name.Trim(),VectorColor.Parse(hex).ToHex());
}

public sealed partial class Document
{
    internal GlobalInk[] GlobalColors=[];
    internal string? InkWarning;
    internal bool InkRgbOnly,InkMetadataOnly;
    internal long InkRevision;
    internal Guid[]? InkMaskChanges;
}

// Negative channels denote solid paints. Nonnegative channels identify gradient stops.
internal readonly record struct InkSlot(IShape Shape,int Channel)
{
    public const int Background=-3,Fill=-2,Stroke=-1;
    internal (VectorColor Color,InkKey? Key) Read()
    {
        var s=Shape.VisualStyle;
        if(Channel==Background)return (VectorColor.Parse(s.Pattern!.Background),s.Pattern.Key);
        if(Channel==Fill)return (s.FillColor,s.FillKey);
        if(Channel==Stroke)return (s.Stroke.Color,s.Stroke.Key);
        var stop=s.FillGradient!.Stops[Channel];
        return (stop.Color,stop.Key);
    }
    internal void Write((VectorColor Color,InkKey? Key) ink)
    {
        var s=Shape.VisualStyle;
        if(Channel==Background){s.Pattern=s.Pattern! with{Background=ink.Color.ToHex(),Key=ink.Key};return;}
        if(Channel==Fill){s.FillColor=ink.Color;s.FillKey=ink.Key;}
        else if(Channel==Stroke){s.Stroke.Color=ink.Color;s.Stroke.Key=ink.Key;}
        else{
            var paint=s.FillGradient!;
            var stops=paint.Stops.ToArray();
            stops[Channel]=stops[Channel] with{Color=ink.Color,Key=ink.Key};
            s.FillGradient=paint.WithStops(stops);
        }
    }
}

internal static class LinkedInks
{
    internal static IEnumerable<InkSlot> Slots(IEnumerable<IShape> roots,bool hidden=true,bool locked=true,bool enabledOnly=false)
    {
        foreach(var shape in roots)
        {
            if(shape is LinkedCloneShape or ImageShape || !hidden&&!shape.IsVisible || !locked&&shape.IsLocked)continue;
            if(shape is IGroupShape group){
                foreach(var child in Slots(group.Children,hidden,locked,enabledOnly))yield return child;
                continue;
            }
            var style=shape.VisualStyle;
            if(!enabledOnly||style.Stroke.IsEnabled)yield return new(shape,InkSlot.Stroke);
            if(enabledOnly&&!style.FillEnabled)continue;
            if(style.Pattern!=null)yield return new(shape,InkSlot.Background);
            if(style.FillGradient is {} gradient)
                for(int i=0;i<gradient.Stops.Count;i++)yield return new(shape,i);
            if(!enabledOnly&&style.FillKey!=null || style.FillGradient==null&&style.StainedGlass==null&&ShapePropertiesViewModel.CanFill(shape))
                yield return new(shape,InkSlot.Fill);
        }
    }
    internal static IEnumerable<InkSlot> All(Document doc)=>Slots(doc.Layers.SelectMany(l=>l.Shapes));
    internal static GlobalInk[]? ForSave(Document doc)=>doc.GlobalColors.Length==0?null:doc.GlobalColors;
    internal static void Restore(Document doc,GlobalInk[]? colors)
    {
        var map=new Dictionary<Guid,GlobalInk>();
        foreach(var c in colors??[])
            if(c==null||c.Id==Guid.Empty||string.IsNullOrWhiteSpace(c.Name)||!VectorColor.TryParse(c.Hex,out _)||!map.TryAdd(c.Id,c))
                throw new InvalidDataException("Définition de couleur liée invalide ou dupliquée.");
        doc.GlobalColors=colors??[];
        foreach(var slot in All(doc))
        {
            var value=slot.Read();
            if(value.Key is not {} key)continue;
            if(!map.TryGetValue(key.Id,out var color)){
                doc.InkWarning="Liaison manquante. Couleur locale conservée.";
                slot.Write((value.Color,null));
            }else if(key!=color.Key||value.Color!=VectorColor.Parse(color.Hex))slot.Write((VectorColor.Parse(color.Hex),color.Key));
        }
    }
    internal static GlobalInk[] Import(Document doc,IShape[] copies)
    {
        var rows=doc.GlobalColors.ToList();
        var remap=new Dictionary<Guid,GlobalInk>();
        foreach(var slot in Slots(copies)){
            var (color,key)=slot.Read();
            if(key==null)continue;
            if(!remap.TryGetValue(key.Id,out var row)){
                row=rows.FirstOrDefault(c=>c.Id==key.Id);
                if(row==null||row.Name!=key.Name||row.Hex!=color.ToHex()){
                    var added=GlobalInk.New(key.Name,color.ToHex());
                    if(row==null&&key.Id!=Guid.Empty)added=added with{Id=key.Id};
                    rows.Add(row=added);
                }
                remap[key.Id]=row;
            }
            slot.Write((VectorColor.Parse(row.Hex),row.Key));
        }
        return rows.ToArray();
    }
    internal static void Commit(Document doc,string title,GlobalInk[] next,IEnumerable<InkSlot> slots,
        GlobalInk? link=null,VectorColor? plain=null,bool activate=false)
    {
        var old=doc.GlobalColors;
        var changes=slots.Distinct().Select(slot=>{
            var before=slot.Read();
            var after=(Color:link!=null?VectorColor.Parse(link.Hex):plain??before.Color,Key:link?.Key);
            var style=slot.Shape.VisualStyle;
            bool enable=activate&&(slot.Channel==InkSlot.Stroke?!style.Stroke.IsEnabled:!style.FillEnabled);
            return (slot,before,after,enable);
        }).Where(x=>x.before!=x.after||x.enable).ToArray();
        if(changes.Length==0&&old.SequenceEqual(next))return;
        bool rgbOnly=changes.All(x=>!x.enable&&x.before.Color.A==x.after.Color.A);
        bool metadataOnly=changes.All(x=>!x.enable&&x.before.Color==x.after.Color);
        var dirty=changes.Where(x=>x.enable||x.before.Color.A!=x.after.Color.A).Select(x=>x.slot.Shape.Id).Distinct().ToArray();
        void Apply(bool forward)
        {
            doc.GlobalColors=forward?next:old;
            foreach(var d in changes){
                d.slot.Write(forward?d.after:d.before);
                if(d.enable){
                    if(d.slot.Channel==InkSlot.Stroke)d.slot.Shape.VisualStyle.Stroke.IsEnabled=forward;
                    else d.slot.Shape.VisualStyle.FillEnabled=forward;
                }
            }
            doc.InkRgbOnly=rgbOnly;doc.InkMetadataOnly=metadataOnly;doc.InkMaskChanges=dirty;
        }
        doc.History.Push(new UndoableAction(title,()=>Apply(false),()=>Apply(true)));
    }
    internal static void Edit(Document doc,GlobalInk next)
    {
        var uses=All(doc).Where(s=>s.Read().Key?.Id==next.Id);
        Commit(doc,"Modifier la couleur liée",doc.GlobalColors.Select(c=>c.Id==next.Id?next:c).ToArray(),uses,next);
    }
    internal static InkSlot[] Matches(Document doc,IShape[] selection,int scope,VectorColor source,bool fill,bool stroke,bool stops,bool hidden,bool locked,bool preserve)
    {
        var selected=selection.Where(s=>scope!=2||s is IGroupShape).SelectMany(GroupHierarchy.Leaves).ToHashSet();
        return doc.Layers.Where(l=>(scope!=1||l==doc.ActiveLayer)&&(hidden||l.IsVisible)&&(locked||!l.IsLocked))
            .SelectMany(l=>Slots(l.Shapes,hidden,locked,true))
            .Where(s=>(scope is 1 or 3||selected.Contains(s.Shape))&&
                (s.Channel switch{InkSlot.Fill or InkSlot.Background=>fill,InkSlot.Stroke=>stroke,_=>stops}))
            .Where(s=>{var v=s.Read();return v.Color==source&&(!preserve||v.Key!=null);}).ToArray();
    }
}
