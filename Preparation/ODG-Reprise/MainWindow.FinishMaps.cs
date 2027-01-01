// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private void ApplyFinish(Document doc,IEnumerable<Guid> targets,CarFinish? finish,FinishArea? area=null)
    {
        var before=doc.Finishes;
        var values=before?.Values.ToDictionary()??new Dictionary<Guid,CarFinish>();
        bool changed=false;
        foreach(var id in targets.Distinct())
        {
            if(finish==null)changed|=values.Remove(id);
            else if(values.GetValueOrDefault(id)!=finish){values[id]=finish;changed=true;}
        }
        if(!changed)return;
        var areas=(before?.Areas??[]).Where(a=>values.ContainsKey(a.Id)).ToList();
        if(area!=null&&finish!=null&&areas.All(a=>a.Id!=area.Id))areas.Add(area);
        var after=values.Count==0?null:new FinishSet(values,areas.Count==0?null:areas.ToArray()).Checked();
        void Set(FinishSet? set){doc.Finishes=set;doc.PresentationOnlyChange=true;}
        doc.History.Push(new LiveryEdit("Matériaux et finitions",()=>Set(after),()=>Set(before)));
    }

    private FinishMask[] CaptureFinishMasks(Document doc,FinishSet set,int w,int h,bool live,LiveryVariant? variant=null,FinishMask[]? previous=null,HashSet<Guid>? dirty=null)
    {
        if(set.Values.Keys.All(k=>k==Guid.Empty))return [];
        var project=doc.Livery;
        var projection=VariantProjection.Create(variant);
        var paint=project?.Paint?.Layer;
        var targets=new Dictionary<Guid,Guid>();
        var excluded=new HashSet<Guid>();
#if ODL_STUDIO_PRODUCT
        foreach(var link in doc.CaptureLinks()??[])
        {
            excluded.Add(link.Source);
            excluded.UnionWith(link.Limits?.Include??[]);excluded.UnionWith(link.Limits?.Exclude??[]);
            targets[link.Cache]=link.Source;
        }
#endif
        var runs=new List<(Guid Key,List<IShape> Elements)>();
        void Visit(IShape shape,ILayer layer,Guid inherited)
        {
            if(excluded.Contains(shape.Id)||!(projection?.Visible(shape)??shape.IsVisible)||
               ArtworkLayerRoles.ForShape(doc,layer,shape) is not (ArtworkLayerRole.Decoration or ArtworkLayerRole.BasePaint))return;
            var source=shape is LinkedCloneShape clone?clone.SourceId:targets.GetValueOrDefault(shape.Id);
            if(shape is DynamicArrayShape repeat&&set.Values.ContainsKey(repeat.Source.Id))source=repeat.Source.Id;
            var key=set.Values.ContainsKey(shape.Id)?shape.Id:source!=Guid.Empty&&set.Values.ContainsKey(source)?source:inherited;
            if(shape is IGroupShape group and not DynamicArrayShape)
            {
                foreach(var child in group.Children)Visit(child,layer,key);
                return;
            }
            if(runs.Count==0&&key==Guid.Empty)return;
            if(runs.Count==0||runs[^1].Key!=key)runs.Add((key,[]));
            runs[^1].Elements.Add(shape);
        }
        foreach(var layer in doc.Layers.OrderBy(l=>l.Id!=paint))
        {
            if(variant?.Composition?.Layers.Any(l=>l.Id==layer.Id&&!l.Visible)==true)continue;
            if(!ArtworkLayerRoles.IsCreationLayer(doc,layer))continue;
            if(live?!layer.IsVisible:project==null?!layer.IsVisibleForExport:
                !(layer.Id==paint&&project.IsExportVisible(layer)||ArtworkLayerRoles.IncludesPaintLayer(doc,project,layer,variant)))continue;
            foreach(var shape in layer.Shapes)Visit(shape,layer,set.Values.ContainsKey(layer.Id)?layer.Id:Guid.Empty);
        }
        var masks=new List<FinishMask>();
        foreach(var (key,items) in runs)
        {
            var contributors=live?items.SelectMany(GroupHierarchy.Nodes).Select(s=>s.Id).ToArray():[];
            if(previous!=null&&dirty!=null&&masks.Count<previous.Length&&previous[masks.Count] is {} cached
                &&cached.Target==key&&cached.Contributors.SequenceEqual(contributors)&&!dirty.Overlaps(contributors)
                &&!items.Any(s=>s is LinkedCloneShape||targets.ContainsKey(s.Id))){
                masks.Add(cached);
                continue;
            }
            var scene=RasterExportScene.Capture(doc,RasterExportScope.Selection,items,null,
                copy=>CreateShapeControl(copy,text=>text),frameBounds:doc.PageBounds,respectLayerVisibility:false,variant:projection,
                appearance:variant?.Composition,effectOverride:(l,e)=>variant?.Composition?.Layers.FirstOrDefault(s=>s.Id==l.Id) is {} state
                    ?e with {Opacity=state.Opacity,Graphics=state.Graphics}:e);
            var page=doc.PageBounds;
            // Keep the full UV coordinate system when reading a cropped piece of the render target.
            var bounds=items.Select(s=>s.GetWorldBounds()).ToArray();
            int left=Math.Clamp((int)Math.Floor((bounds.Min(b=>b.MinX)-page.MinX)*w/page.Width)-8,0,w);
            int top=Math.Clamp((int)Math.Floor((bounds.Min(b=>b.MinY)-page.MinY)*h/page.Height)-8,0,h);
            int right=Math.Clamp((int)Math.Ceiling((bounds.Max(b=>b.MaxX)-page.MinX)*w/page.Width)+8,0,w);
            int bottom=Math.Clamp((int)Math.Ceiling((bounds.Max(b=>b.MaxY)-page.MinY)*h/page.Height)+8,0,h);
            if(projection!=null||items.Any(s=>s is not ImageShape)){left=top=0;right=w;bottom=h;}
            if(left>=right||top>=bottom)continue;
            var area=new PixelRect(left,top,right-left,bottom-top);
            var rgba=scene.ReadTextureBytes(w,h,area);
            var alpha=new byte[rgba.Length/4];
            for(int i=0;i<alpha.Length;i++)alpha[i]=rgba[4*i+3];
            masks.Add(new(key,area,alpha){Contributors=contributors});
        }
        foreach(var area in set.Areas??[])
        {
            var m=area.Mask;
            var alpha=m.Decode();
            if((w,h)==(area.Width,area.Height))
            {
                masks.Add(new(area.Id,new PixelRect(m.X,m.Y,m.Width,m.Height),alpha));
                continue;
            }
            int left=m.X*w/area.Width,top=m.Y*h/area.Height;
            int right=((m.X+m.Width)*w+area.Width-1)/area.Width;
            int bottom=((m.Y+m.Height)*h+area.Height-1)/area.Height;
            var rect=new PixelRect(left,top,right-left,bottom-top);
            var scaled=new byte[checked(rect.Width*rect.Height)];
            for(int y=top;y<bottom;y++)
            for(int x=left;x<right;x++)
            {
                int sx=(int)((x+.5)*area.Width/w)-m.X,sy=(int)((y+.5)*area.Height/h)-m.Y;
                if((uint)sx<m.Width&&(uint)sy<m.Height)scaled[(y-top)*rect.Width+x-left]=alpha[sy*m.Width+sx];
            }
            masks.Add(new(area.Id,rect,scaled));
        }
        return masks.ToArray();
    }

    private async Task<FinishMaps> GenerateFinishes(Document doc,int w,int h,LiveryVariant? variant=null,CancellationToken cancel=default)
    {
        var set=(variant?.Composition is {} snapshot?snapshot.Finishes:doc.Finishes)??throw new InvalidOperationException("Choisissez une finition.");
        var masks=CaptureFinishMasks(doc,set,w,h,false,variant);
        var maps=await Task.Run(()=>FinishMaps.Compose(set,masks,w,h,cancel),cancel);
        if(variant?.Composition==null&&doc.Finishes!=set)throw new OperationCanceledException("Les matériaux ont changé. Relancez l’export.");
        return maps;
    }

    private static string FinishNotice(string? game)=>(game switch
    {
        "acr" or "acevo" or "lmu"=>"Converti selon le profil · rendu en jeu non vérifié. ",
        "ac" or "ams2" or "pmr"=>"Finitions Studio ODL uniquement · rendu en jeu non vérifié. ",
        _=>"Compatibilité non vérifiée. "
    })+(game switch
    {
        "lmu"=>"LMU · Régions générées sur la base noire libre. Réglez la brillance et les flocons sur le noir dans le showroom. Vert pour mat ou satiné, bleu pour chrome ou nacré, blanc pour les logos et rouge pour le carbone. Les régions existantes sont prioritaires.",
        "acr"=>"Rally · Rugosité, métal et vernis. Les cartes fournies restent prioritaires. Flocons et nacre restent dans ODL.",
        "ams2"=>"AMS2 · La base et les cartes dépendent des options du slot. Les effets ODL restent dans le projet.",
        "acevo"=>"EVO · Rugosité, métal, vernis et rugosité du vernis. Les PNG joints sont prioritaires. Flocons et nacre restent dans ODL.",
        "pmr"=>"PMR · Le paquet conserve les ressources du modèle. Les effets restent dans ODL.",
        _=>"Finitions conservées dans ODL. La texture couleur seule ne contient pas les reflets. Les effets dépendent du matériau du véhicule."
    });

    private async Task<(ImagePixels? Regions,IReadOnlyDictionary<string,byte[]>? Materials)> FinishOutput(
        Document doc,LiveryProject project,LiveryVariant? variant,ImagePixels? regions,IReadOnlyDictionary<string,byte[]>? materials)
    {
        if((variant?.Composition is {} snapshot?snapshot.Finishes:doc.Finishes)?.Active(doc)==null||project.Game is not ("acr" or "lmu" or "acevo"))return (regions,materials);
        var size=LiveryGames.Get(project).OutputSize(project);
        var maps=await GenerateFinishes(doc,size.Width,size.Height,variant);
        if(project.Game=="acr")return (regions,await Task.Run(()=>maps.Rally(materials)));
        if(project.Game=="acevo")return (regions,await Task.Run(()=>maps.Evo(materials)));
        var overlay=LiveryTextures.TechnicalImage(doc,project.ProtectedLayer,project.ProtectedHash);
        return (await Task.Run(()=>maps.Regions(regions!,overlay)),materials);
    }
}
