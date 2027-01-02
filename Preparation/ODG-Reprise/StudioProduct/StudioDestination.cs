// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

internal sealed partial record PersonalModel
{
    internal static WorkshopVehicle VehicleFor(ModelTarget link) =>
        WorkshopCatalog.Resolve(link.Game,link.Binding?.Category??"",link.NativeId);

    internal StudioDestination Context(ModelTarget t){
        var slot=Atlas?.Current;
        var vehicle=VehicleFor(t);
        return new(t.Game,t.NativeId,t.Binding?.Category??vehicle.Category,t.Variant,t.Profile,
            slot?.Name??t.Materials,slot?.Channel??-1);
    }

    internal ModelTarget? Recover(StudioDestination? context){
        var game=context?.Game??Game;
        var vehicle=context?.Vehicle??Vehicle;
        if(string.IsNullOrEmpty(vehicle)||!LiveryGames.Profiles.Any(p=>p.Id==game))return null;
        var links=Parent.ResolveLinks(game).Where(t=>t.Enabled&&t.Game==game&&t.NativeId==vehicle&&
            t.Variant==(context?.Variant??ActiveVariant??"")).ToArray();
        var body=context?.Body??Atlas?.Current.Name;
        return links.FirstOrDefault(t=>t.Materials==body)??(context==null&&links.Length==1?links[0]:null)??
            (context==null?null:new ModelTarget(context.Game,context.Vehicle,Owner??Key,"",context.Body,"","","",context.Profile,Variant:context.Variant));
    }

    // Work on a copy. Only a confirmed edit of the vehicle card writes back to the library.
    internal ModelTarget[] ResolveLinks(string? focus=null){
        var links=Links;
        if(!links.Any(x=>x.Enabled&&x.ModelKey==Key&&(focus==null||x.Game==focus)))return links;
        Classify();
        var slots=Atlas!.Slots;
        var result=new List<ModelTarget>();
        foreach(var group in links.GroupBy(t=>(t.Game,t.NativeId,t.ModelKey,t.Variant))){
            var key=group.Key;
            if(key.ModelKey!=Key||focus!=null&&key.Game!=focus||!LiveryGames.Profiles.Any(g=>g.Id==key.Game)){
                result.AddRange(group);continue;
            }
            result.AddRange(group.Where(x=>!x.Enabled));
            var enabled=group.Where(x=>x.Enabled).Distinct().ToArray();
            if(enabled.Length==0)continue;
            var first=enabled.FirstOrDefault(x=>x.Binding!=null)??enabled[0];
            var ranked=Ranked(first).Where(s=>s.ClassifiedBody&&s.Confidence is "validée" or "élevée").ToArray();
            var best=ranked.Length==1||ranked.Length>1&&File.Exists(Preference(first))?ranked[0]:null;
            var prepared=enabled.Select(t=>{
                var current=slots.FirstOrDefault(s=>s.Name==t.Materials);
                if(best!=null&&(t.Materials.Length==0||current==null||current.Protected)&&t.Textures.Length==0&&t.Fingerprint==null&&t.UvProof==null)
                    return t with{Materials=best.Name,DeclaredChannel=null};
                return t;
            }).Distinct().ToArray();
            foreach(var body in prepared.GroupBy(t=>t.Materials)){
                var items=body.ToArray();
                var primary=items.FirstOrDefault(x=>x.UvProof!=null||x.Fingerprint!=null)??items.FirstOrDefault(x=>x.Binding!=null)??items[0];
                string[] Values(Func<ModelTarget,string> field)=>items.Select(field).Where(x=>x.Length>0).Distinct().ToArray();
                var templates=Values(x=>x.Template);
                var textures=Values(x=>x.Textures);
                var destinations=Values(x=>x.Destination);
                if(templates.Length>1||textures.Length>1||destinations.Length>1||items.Count(x=>x.UvProof!=null||x.Fingerprint!=null)>1){
                    result.AddRange(items);continue;
                }
                var merged=primary with{Binding=primary.Binding??first.Binding,Template=templates.FirstOrDefault()??"",
                    Textures=textures.FirstOrDefault()??"",Destination=destinations.FirstOrDefault()??""};
                result.Add(Complete(merged,slots.FirstOrDefault(s=>s.Name==merged.Materials)));
            }
        }
        return result.Distinct().ToArray();
    }

    internal static ModelTarget Complete(ModelTarget t,ModelSlot? slot){
        if(t.NativeId.Length==0||t.Binding is {Key:not null,Width:>0,Height:>0}||t.UvProof!=null&&t.UvProof==t.Signature()||t.Fingerprint!=null&&t.Fingerprint==t.Signature())return t;
        try{
            var vehicle=VehicleFor(t);
            var info=CatalogOutput.Describe(t.Game,t.NativeId);
            var template=t.Template;
            var registered=new WorkshopCatalog().Find(vehicle);
            if(!File.Exists(template)&&registered?.Template is {} asset&&asset.Matches())template=asset.Path;
            if(t.Game=="lmu"&&t.Fingerprint==null&&t.UvProof==null&&(!File.Exists(template)||!WorkshopCatalog.IsInstalledLmuTemplate(vehicle,template))){
                var official=WorkshopCatalog.Discover(vehicle,WorkshopCatalog.InstalledRoot(LiveryGames.Get(t.Game)),null)
                    .Where(p=>Path.GetExtension(p).Equals(".psd",StringComparison.OrdinalIgnoreCase)&&WorkshopCatalog.IsInstalledLmuTemplate(vehicle,p)).ToArray();
                if(official.Length==1)template=official[0];
            }
            int width=info.Width,height=info.Height;
            if(width==0&&File.Exists(template)){
                var ext=Path.GetExtension(template).ToLowerInvariant();
                (width,height)=UvLibrary.Dimensions(ext is ".psd" or ".xcf" or ".png"?template:StudioArtwork.View(template,t,true));
            }
            if(width==0&&vehicle.Width>0){width=vehicle.Width;height=vehicle.Height;}
            if(width==0&&registered!=null){width=registered.Width;height=registered.Height;}
            if(info.Format.Length==0)return t;
            var b=t.Binding??new VehicleBinding(null,vehicle.Label,vehicle.DisplayCategory,0,0,"","","",null,null);
            return t with{Template=template,Format=info.Format,Profile=t.Game,Binding=b with{Width=width,Height=height,
                Channel=slot==null?b.Channel:"TEXCOORD_"+(t.DeclaredChannel??slot.Channel),Codec=info.Template,Output=info.Files}};
        }catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException){return t;}
    }
}
