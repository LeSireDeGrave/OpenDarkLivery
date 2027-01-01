// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

internal sealed class StudioProfile
{
    internal readonly string Key, Label, Mesh, Sha, Atlas, Mask, Material, Codec, FileName, BaseHash;
    private readonly string entryGame;
    internal readonly int Triangles;
    internal readonly int Tile;
    internal int Size {get;private set;}
    internal int Height {get;private set;}
    internal IslandMap? Islands;
    internal readonly ImagePixels Base, Guide, Guard;
    internal readonly byte[] Protection;
    internal static string Hash(byte[] bytes)=>OdlArchive.Hash(bytes);
    internal readonly WorkshopTiming? Timing;
    internal readonly PersonalModel? Personal;
    private readonly bool LockedSurface;
    internal readonly bool CustomBase;
    internal StudioProfile(string key, WorkshopTiming? timing=null,System.Threading.CancellationToken cancellation=default)
    {
        Timing=timing;
        Key=key;
        if(PersonalModel.IsPersonal(key))
        {
            Personal=PersonalModel.Read(key);
            Label=Personal.Name;
            entryGame="Essai personnel";
            Mesh=key+"/model.glb";
            using var stream=File.OpenRead(Personal.Mesh);
            Sha=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(stream));
            if(Sha!=Personal.Hash)throw new InvalidDataException("Le modèle personnel a changé.");
            timing?.Mark("meshAtlasVerified");
            var cachedAtlas=Personal.Atlas;
            if(cachedAtlas is not {Revision:2})
                PersonalModel.Analyse(Personal.Mesh,PersonalModel.Folder(key),cachedAtlas?.Index??-999,cancellation);
            else if(cachedAtlas.OrientationVersion==0 && cachedAtlas.Ready)
                PersonalModel.Analyse(Personal.Mesh,PersonalModel.Folder(key),null,cancellation,orientationOnly:true);
            Personal.Classify();
            var atlas=Personal.Atlas!;
            CustomBase=File.Exists(Personal.Data("custom-base"));
            LockedSurface=(atlas.Current.Protected||!atlas.Slots.Any(s=>s.ClassifiedBody))&&!File.Exists(Personal.Data("editable"));
            ImagePixels LoadPersonal(string file)=>LiveryTextures.ReadPng(File.ReadAllBytes(Personal.Data(file)),8192);
            ImagePixels? template=atlas.Ready?LoadPersonal("uv.png"):null;
            if(Personal.Template is string path){
                var bytes=File.ReadAllBytes(path);
                if(Hash(bytes)!=Personal.Guide)throw new InvalidDataException("Gabarit personnel modifié.");
                template=LiveryTextures.ReadPng(bytes,8192);
            }
            Size=template?.Width??2048;Height=template?.Height??Size;
            var empty=ImagePixels.FromRgba(Size,Height,new byte[checked(Size*Height*4)]);
            Guide=template??empty;
            Guard=empty;
            Base=empty;
            Protection=[];
            if(atlas.Ready){
                var original=LoadPersonal("original.png");
                if(original.Width==Size && original.Height==Height)Base=original;
                var mask=LoadPersonal("mask.png");
                if(mask.Width==Size&&mask.Height==Height){
                    Protection=mask.CopyRgba();
                    Islands=new IslandMap(Personal,Size,Height);
                }
            }
            BaseHash=Base.ContentKey;Mask=Guard.ContentKey;
            Atlas=Guide.ContentKey;
            Material=atlas.Current.Name;
            Label=Personal.Name+" · "+Material;
            FileName="surface-"+atlas.Index+".png";
            Codec="RGBA";
            timing?.Mark("uvReady");
            return;
        }
        var entry=StudioRegistry.Find(key) ?? throw new InvalidDataException("Profil Studio indisponible");
        Label=entry.Label;
        entryGame=entry.Simulator;
        var catalog=StudioRegistry.ReadCatalog(entry);
        var p=catalog.GetProperty("profile");
        var browser=StudioRegistry.ReadProfile(entry);
        timing?.Mark("profiles");
        if(!JsonElement.DeepEquals(p,browser))throw new InvalidDataException("Profils de calcul et de rendu différents");
        string Field(string name)=>p.GetProperty(name).GetString()!;
        Size=Height=p.GetProperty("size").GetInt32();
        Mesh=entry.Asset(Field("mesh"));Sha=Field("sha");Atlas=Field("atlas");Material=Field("material");Codec=Field("export");FileName=Field("filename");
        Triangles=catalog.GetProperty("triangles").GetInt32();
        Tile=p.GetProperty("tile").GetInt32();
        Mask=catalog.GetProperty("mask").GetString()!;
        BaseHash=catalog.GetProperty("pixels").GetString()!;
        string FileHash(string resource)
        {
            cancellation.ThrowIfCancellationRequested();
            using var file=new FileStream(Path.Combine(Studio007Start.Pack,resource),FileMode.Open,
                FileAccess.Read,FileShare.Read,128*1024,FileOptions.SequentialScan);
            return Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(file));
        }
        if(FileHash(Mesh)!=Sha ||
           FileHash(entry.Asset(Field("texture")))!=Atlas ||
           Field("channel")!="TEXCOORD_0" || Field("mask")!="unique-coverage" || p.GetProperty("tile").GetInt32()!=1)
            throw new InvalidDataException("Le couple maillage et atlas a changé");
        timing?.Mark("meshAtlasVerified");
        ImagePixels Load(string name){
            cancellation.ThrowIfCancellationRequested();
            timing?.Mark(name+"Start");
            var bytes=File.ReadAllBytes(StudioRegistry.ImagePath(entry,name));
            if(Hash(bytes)!=catalog.GetProperty("files").GetProperty(name).GetString()) throw new InvalidDataException("Ressource modifiée "+name);
            var pixels=LiveryTextures.ReadPng(bytes);
            timing?.Mark(name);
            return pixels;
        }
        if (Environment.ProcessorCount>=4 && Size<=2048 && !Avalonia.Threading.Dispatcher.UIThread.CheckAccess())
        {
            var images=new ImagePixels[3];
            try
            {
                Parallel.Invoke(new ParallelOptions { CancellationToken=cancellation },
                    ()=>images[0]=Load("base"),()=>images[1]=Load("guide"),()=>images[2]=Load("guard"));
            }
            catch(AggregateException error) { throw error.GetBaseException(); }
            (Base,Guide,Guard)=(images[0],images[1],images[2]);
        }
        else { Base=Load("base");Guide=Load("guide");Guard=Load("guard"); }
        cancellation.ThrowIfCancellationRequested();
        Protection=Guard.CopyRgba();
        timing?.Mark("uvReady");
    }
    internal ImageShape? Original(Document doc) => doc.Layers.SelectMany(layer => layer.Shapes)
        .OfType<ImageShape>().FirstOrDefault(image => image.AvailablePixels?.ContentKey == BaseHash);

    internal ILayer? BodyLayer(Document doc)
    {
        if(doc.Livery?.Model?.Islands?.BodyLayer is Guid id)return doc.Layers.FirstOrDefault(l=>l.Id==id);
        var original=Original(doc);
        return original==null?null:doc.Layers.FirstOrDefault(l=>l.Shapes.Contains(original));
    }
    internal bool ShowSource(Document doc)=>Personal!=null&&!CustomBase&&BodyLayer(doc) is {IsVisible:true} layer
        && layer.Shapes.OfType<ImageShape>().Any(s=>s.IsVisible&&s.AvailablePixels?.ContentKey==BaseHash);

    internal Document Create(ModelTarget? destination=null)
    {
        destination ??= Personal?.Recover(null);
        var doc=new Document{Title=Label+" · Studio 3D"};
        doc.PageBounds=new ShapeBounds(0,0,Base.WidthMm,Base.HeightMm);
        doc.ActiveLayer.Name="Décoration";
        Layer ImageLayer(string name,ImagePixels pixels,bool show){
            var layer=new Layer(name){IsLocked=true,IsVisible=show};
            layer.AddShape(new ImageShape(pixels,new Core.Point(doc.PageBounds.CenterX,doc.PageBounds.CenterY),name:name){IsLocked=true});
            doc.AddLayer(layer);
            return layer;
        }
        var paint=ImageLayer("Livrée d’origine",Base,true);
        doc.Layers.Move(doc.Layers.IndexOf(paint),0);
        var guide=ImageLayer("Guide UV",Guide,Personal!=null);
        var guard=ImageLayer("Zones protégées",Guard,false);
        doc.Livery=new("studio3d",Key,destination?.Binding?.Category??entryGame,Label,Size,Height,guide.Id,null,guard.Id,false,[],
            new LiveryModel(Mesh,Sha,Personal==null,Personal?.Atlas?.Current.Channel??0,Islands:Personal==null?null:
                new IslandSettings(Guid.NewGuid(),BodyLayer:paint.Id,Destination:destination==null?null:Personal.Context(destination))),[],Guide.ContentKey,null,Guard.ContentKey);
        doc.Livery.Validate();
        ShapeEditPolicy.LockInitialArtwork(doc);
        return doc;
    }
    internal void Validate(Document doc)
    {
        var p=doc.Livery!;
        if(Personal!=null)
        {
            if(p.Model is not {UvConfirmed:false} model || model.Sha256!=Sha || model.Path!=Mesh ||
                doc.Links007B.Any())
                throw new InvalidDataException("Modèle d’essai incompatible.");
            if(p.Width!=Size||p.Height!=Height)Islands=null;
            Size=p.Width;Height=p.Height;
            return;
        }
        if(p.Model is not { UvConfirmed:true,UvSet:0 } m || m.Sha256!=Sha || m.Path!=Mesh ||
           p.Width!=Size || p.Height!=Size || p.GuideHash!=Guide.ContentKey || p.ProtectedHash!=Guard.ContentKey ||
           LiveryTextures.TechnicalImage(doc,p.ProtectedLayer,p.ProtectedHash)==null ||
           LiveryTextures.TechnicalImage(doc,p.GuideLayer,p.GuideHash)==null)
            throw new InvalidDataException("Atlas ou protection du projet incompatible");
    }
    internal bool Allowed(double u,double v) => Personal==null && u>=0 && v>=0 && u<1 && v<1 &&
        Protection[4*((int)(v*Size)*Size+(int)(u*Size))+3]==0;
    internal void Protect(byte[] rgba)
    {
        if(Personal!=null){
            if(LockedSurface){Array.Clear(rgba);return;}
            if(Protection.Length==rgba.Length)
                for(int offset=0;offset<rgba.Length;offset+=4)
                    if(Protection[offset]==0)Array.Clear(rgba,offset,4);
            return;
        }
        for(int i=0;i<rgba.Length;i+=4)
            if(Protection[i+3]!=0)Buffer.BlockCopy(Protection,i,rgba,i,4);
    }
}

internal sealed record StudioHit(double[] Point,double[] Direction,double[] Uv,int Face,string Node);
internal sealed record ProjectionRecipe(int Version,Guid Document,Guid Source,Guid Cache,string Vehicle,string Mesh,
    string Atlas,string Mask,StudioHit Hit,double Width,double Angle,double Distance,bool Perspective,string SourceHash,Guid Id,string Material,string Channel,Guid Guard,double Height,string? CacheHash=null,ProjectionLimits? Limits=null,string? LimitHash=null);
internal sealed record ProjectionLimits(Guid[] Include,Guid[] Exclude,double[][] Panels)
{
    internal ProjectionLimits Prune(System.Collections.Generic.HashSet<Guid> ids)=>this with {
        Include=Include.Where(ids.Contains).ToArray(),Exclude=Exclude.Where(ids.Contains).ToArray()};
    internal bool Invalid(ProjectionRecipe[] links)=>Panels.Length>128 || Panels.Any(p=>p.Length!=2||p.Any(v=>v<0||v>=1)) ||
        Include.Concat(Exclude).Any(id=>links.Any(r=>r.Cache==id));
}

public partial class MainWindow
{
    private RasterExportScene StudioScene(Document doc, StudioProfile car,bool export,LiveryVariant? variant=null)
    {
        var p=doc.Livery!;
        if(!IsLiveryPageAligned(doc,p))throw new InvalidDataException("Rétablissez le cadre UV d’origine");
        var links=doc.CaptureLinks()??[];
        var sources=links.SelectMany(x=>new[]{x.Source}.Concat(x.Limits?.Include??[]).Concat(x.Limits?.Exclude??[])).ToHashSet();
        if(!export&&_studio007?.Doc==doc&&_studio007.SeamHidden is {} hidden)sources.UnionWith(hidden);
        if (car.ShowSource(doc) && !export && !LayerComposition.RequiresComposition(p) &&
            car.Original(doc) is { } original && original.DocumentTransform.IsIdentity &&
            original.RotationDegrees == 0 && original.Clip == null && original.GetWorldBounds().Equals(doc.PageBounds))
            sources.Add(original.Id);
        return CapturePaintScene(doc,p,variant,l=>l.Shapes.Where(s=>!sources.Contains(s.Id)),matchWorkingVisibility:!export);
    }

    private byte[] StudioPixels(Document doc, StudioProfile car,bool export=false)
    {
        var p=doc.Livery!;
        var rgba=StudioScene(doc,car,export).ReadTextureBytes(p.Width,p.Height,new PixelRect(0,0,p.Width,p.Height));
        return FinishStudioPixels(doc,p,car,export,rgba);
    }

    private static byte[] FinishStudioPixels(Document doc,LiveryProject p, StudioProfile car,bool export,byte[] rgba)
    {
        var pixels = car.Personal != null ? rgba : LiveryTextures.Composite(
            ImagePixels.TakeRgba(p.Width,p.Height,rgba,96,96,ImageDpiOrigin.Fallback,ImageDpiOrigin.Fallback,ImageOrientation.Normal),
            null,p.BaseColor,p.Levels);
        car.Protect(pixels);
        if(car.Personal!=null){
            var clip=car.Islands?.Mask(p.Model?.Islands);
            var body=car.BodyLayer(doc);
            var original=body!=null&&(export?body.IsVisibleForExport:body.IsVisible)&&(export||!car.ShowSource(doc))
                ?body.Shapes.OfType<ImageShape>().FirstOrDefault(s=>s.IsVisible)?.AvailablePixels?.CopyRgba():null;
            for(int i=0;i<pixels.Length;i+=4)
                if(clip!=null&&clip[i/4]==0 || car.Protection.Length==pixels.Length&&car.Protection[i]==0){
                    if(original?.Length==pixels.Length)Buffer.BlockCopy(original,i,pixels,i,4);
                    else Array.Clear(pixels,i,4);
                }
        }
        return pixels;
    }

    private (string? inc,string? exc,string? hash) RenderLimits(Document doc,StudioProfile car,ProjectionLimits? limits)
    {
        if(limits==null)return (null,null,null);
        var n=car.Size;
        string? Plane(Guid[] ids){
            if(ids.Length==0)return null;
            var scene=RasterExportScene.Capture(doc,RasterExportScope.Selection,doc.Layers.SelectMany(l=>l.Shapes).Where(s=>ids.Contains(s.Id)).ToList(),null,
                copy=>CreateShapeControl(copy,text=>text),frameBounds:doc.PageBounds,respectLayerVisibility:false);
            return Convert.ToBase64String(scene.EncodeTexture(n,n));
        }
        var a=Plane(limits.Include);var b=Plane(limits.Exclude);
        return (a,b,StudioProfile.Hash(JsonSerializer.SerializeToUtf8Bytes(new{a,b,limits})));
    }
    private byte[] SourcePng(Document doc, IShape source)
    {
        var scene=RasterExportScene.Capture(doc,RasterExportScope.Selection,[source],null,
             copy=>CreateShapeControl(copy,text=>text),respectLayerVisibility:false);
        double factor=1024/Math.Max(scene.Bounds.Width,scene.Bounds.Height);
        return scene.EncodeTexture(Math.Max(1,(int)Math.Round(factor*scene.Bounds.Width)),Math.Max(1,(int)Math.Round(factor*scene.Bounds.Height)));
    }

    private async Task<(ProjectionRecipe recipe,JsonElement result)> Project007(StudioPane pane,IShape source,StudioHit hit,
        double width,double angle,bool perspective, ImageShape? previous=null,bool derived=false,ProjectionLimits? limits=null)
    {
        var doc=pane.Doc;var car=pane.Car;
        if(!car.Allowed(hit.Uv[0],hit.Uv[1]))throw new InvalidDataException("Emplacement protégé");
        if(!doc.Layers.Any(l=>l.Shapes.Contains(source)&&ArtworkLayerRoles.ForLayer(doc,l)==ArtworkLayerRole.Decoration)
            || (!derived && IsEffectivelyLocked(source)))throw new InvalidDataException("Sélectionnez un graphisme éditable du document");
        var before=doc.Links007B;
        var prior=previous==null?null:before.Single(r=>r.Cache==previous.Id);
        if(before.Any(r=>r.Cache==source.Id))throw new InvalidDataException("Choisissez la source de cette projection.");
        limits??=prior?.Limits;
        var masks=RenderLimits(doc,car,limits);
        var src=SourcePng(doc,source);
        var digest=StudioProfile.Hash(src);
        var result=await pane.Worker.Request(new{op="project",key=car.Key,point=hit.Point,direction=hit.Direction,
            include=masks.inc,exclude=masks.exc,panels=limits?.Panels,width,angle,distance=8.0,perspective,source=Convert.ToBase64String(src),useGpu=pane.UseGpu.IsChecked==true,compare=Studio007Start.Proof!=null});
        if(before!=doc.Links007B || _studio007!=pane || doc!=_viewModel!.Document || !doc.Layers.Any(l=>l.Shapes.Contains(source)) ||
           StudioProfile.Hash(SourcePng(doc,source))!=digest)
            throw new InvalidOperationException("La source a changé, relancez la projection");

        var pixels=LiveryTextures.ReadPng(result.GetProperty("data").GetBytesFromBase64());
        var image=previous??new ImageShape(pixels,new Core.Point(doc.PageBounds.CenterX,doc.PageBounds.CenterY),name:"Projection · "+source.Name);
        var layer=previous==null?new Layer("Projection 3D · "+source.Name):doc.Layers.Single(l=>l.Shapes.Contains(image));
        var old=image.Pixels;
        var recipe=new ProjectionRecipe(1,doc.OdlId,source.Id,image.Id,car.Key,car.Sha,car.Atlas,car.Mask,
            hit,width,angle,8,perspective,digest,prior?.Id??Guid.NewGuid(),car.Material,"TEXCOORD_0",doc.Livery!.ProtectedLayer!.Value,result.GetProperty(result.GetProperty("used").GetString()!).GetProperty("pose")[3].GetDouble(),pixels.ContentKey,limits,masks.hash);
        if(previous==null)layer.AddShape(image);
        void Change(bool apply){
            var links=doc.Links007B.Where(r=>r.Id!=recipe.Id);
            var active=apply?recipe:prior;
            doc.Links007B=active==null?links.ToArray():doc.Links007B.Any(r=>r.Id==recipe.Id)?doc.Links007B.Select(r=>r.Id==recipe.Id?active:r).ToArray():links.Append(active).ToArray();
            if(previous==null){if(apply)doc.AddLayer(layer);else doc.RemoveLayer(layer);}
            else image.SetEmbedded(apply?pixels:old);
            doc.NotifyModified();RedrawShapes();_objectBrowser?.RefreshTree();
            pane.Handles(active);
        }
        if(derived)Change(true);
        else doc.History.Push(new UndoableAction("Projection 3D",()=>Change(false),()=>Change(true)));
        return (recipe,result);
    }

    private async Task Rebuild007(StudioPane pane,IShape shape)
    {
        var r=pane.Doc.CaptureLinks()?.LastOrDefault(r=>r.Source==shape.Id||r.Cache==shape.Id)
            ??throw new InvalidOperationException("Sélectionnez une projection ou sa source.");
        await UpdateLink(pane,r,r.Hit,r.Width,r.Angle,r.Perspective,false);
    }

    private async Task UpdateLink(StudioPane pane,ProjectionRecipe r,StudioHit hit,double width,double angle,bool perspective,bool derived)
    {
        var all=pane.Doc.Layers.SelectMany(l=>l.Shapes).ToArray();
        var source=all.Single(s=>s.Id==r.Source);
        var cache=(ImageShape)all.Single(s=>s.Id==r.Cache);
        if(!derived && IsEffectivelyLocked(cache))throw new InvalidOperationException("Projection verrouillée.");
        await Project007(pane,source,hit,width,angle,perspective,cache,derived,r.Limits);
    }

    private async Task SyncSources(StudioPane pane)
    {
        foreach(var r in pane.Doc.CaptureLinks()??[]){
            if(r.Mask!=pane.Car.Mask || r.Atlas!=pane.Car.Atlas || r.Material!=pane.Car.Material)
                throw new InvalidDataException("Profil de projection incompatible");
            var source=pane.Doc.Layers.SelectMany(l=>l.Shapes).Single(s=>s.Id==r.Source);
            var cache=(ImageShape)pane.Doc.Layers.SelectMany(l=>l.Shapes).Single(s=>s.Id==r.Cache);
            if(RenderLimits(pane.Doc,pane.Car,r.Limits).hash!=r.LimitHash || StudioProfile.Hash(SourcePng(pane.Doc,source))!=r.SourceHash || (r.CacheHash!=null && cache.Pixels.ContentKey!=r.CacheHash))
                await UpdateLink(pane,r,r.Hit,r.Width,r.Angle,r.Perspective,true);
        }
    }
}
