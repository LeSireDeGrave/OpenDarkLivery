// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Core;
using SkiaSharp;

namespace OpenDarkLivery.Candidate;

internal static class StudioArtwork
{
    internal static async Task<string?> Pick(Window owner) =>
        (await owner.StorageProvider.OpenFilePickerAsync(new(){
            FileTypeFilter=[new("Gabarits et textures"){Patterns=["*.psd","*.xcf","*.dds","*.png","*.tga","*.tif","*.tiff","*.jpg","*.jpeg"]}]
        })).FirstOrDefault()?.TryGetLocalPath();

    // Original files stay linked. Only the Studio copy fits the mesh texture.
    internal static string View(string path,ModelTarget? link,bool guide,int width=0,int height=0)
    {
        var ext=Path.GetExtension(path).ToLowerInvariant();
        var png=path;
        if(ext!=".png"){
            var id=PersonalModel.Digest(path);
            var context=guide&&ext==".psd"?StudioProfile.Hash(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new[]{link?.Game,link?.NativeId})):"";
            var root=Path.Combine(CandidatePaths.DataDirectory,"studio-images-v1");
            Directory.CreateDirectory(root);
            png=Path.Combine(root,id+"-"+guide+(guide?"-uv2":"")+context+".png");
            if(!File.Exists(png)){
                var tmp=png+Guid.NewGuid().ToString("N");
                try{
                    Decode(path,ext,link,guide,tmp);
                    if(PersonalModel.Digest(path)!=id)throw new IOException("Le fichier a changé pendant la lecture.");
                    File.Move(tmp,png,true);
                }finally{if(File.Exists(tmp))File.Delete(tmp);}
            }
        }
        var dims=UvLibrary.Dimensions(png);
        var sourcePeak=RasterMemoryBudget.ImportPeak(dims.Width,dims.Height,new FileInfo(png).Length);
        if(guide){
            using var validation=RasterMemoryBudget.Reserve(sourcePeak,dims.Width,dims.Height);
            if(!RasterUvCoverage.UsableGuide(LiveryTextures.ReadPng(File.ReadAllBytes(png),8192)))
                throw new InvalidDataException("Le guide UV est vide, uniforme ou transparent.");
        }
        if(width==0||(dims.Width==width&&dims.Height==height))return png;
        var cache=Path.Combine(CandidatePaths.DataDirectory,"studio-images-v1");
        Directory.CreateDirectory(cache);
        var view=Path.Combine(cache,$"{PersonalModel.Digest(png)}-{width}x{height}.png");
        if(File.Exists(view))return view;
        using var memory=RasterMemoryBudget.Reserve(checked(sourcePeak+3*RasterMemoryBudget.PixelBytes(width,height)),width,height);
        using var bitmap=SKBitmap.Decode(png)??throw new InvalidDataException("Image illisible.");
        using var scaled=bitmap.Resize(new SKImageInfo(width,height),new SKSamplingOptions(SKFilterMode.Linear))
            ??throw new IOException("Aperçu 3D indisponible.");
        var pending=view+Guid.NewGuid().ToString("N");
        try{XcfWorkshopTemplate.Save(scaled,pending);File.Move(pending,view,true);}
        finally{if(File.Exists(pending))File.Delete(pending);}
        return view;
    }

    private static void Decode(string path,string ext,ModelTarget? link,bool guide,string output)
    {
        if(guide&&ext==".psd"){
            var index=PsdTemplateIndex.Read(path);
            var vehicle=link==null?null:new WorkshopVehicle(link.Game,"",link.NativeId,link.NativeId);
            if(NativeWorkshopPsd.FindGuide(index,path,vehicle) is {} layer){
                using var bitmap=NativeWorkshopPsd.Render(path,index,[layer],new(0,0,index.Width,index.Height),true);
                XcfWorkshopTemplate.Save(bitmap,output);
                return;
            }
        }
        if(LayeredArtwork.Supports(path)){
            var art=LayeredArtwork.Read(path);
            var uv=guide?XcfWorkshopTemplate.FindGuide(art):null;
            if(guide && uv==null)throw new InvalidDataException("Guide UV ambigu ou absent. Sélectionnez le calque dans la bibliothèque UV.");
            var layers=uv==null?art.Layers.Where(l=>l.Visible).ToArray():new[]{uv};
            if(layers.Length==0)throw new InvalidDataException("Aucun guide UV ou calque visible.");
            using var bitmap=XcfWorkshopTemplate.Render(layers,art.Width,art.Height);
            XcfWorkshopTemplate.Save(bitmap,output);
            return;
        }
        if(ext==".dds"){
            try{
                using var stream=File.OpenRead(path);
                var doc=DdsTexture.Import(path,stream,default);
                var pixels=doc.ActiveLayer.Shapes.OfType<ImageShape>().Single().Pixels;
                File.WriteAllBytes(output,LiveryTextures.EncodePng(pixels.Width,pixels.Height,pixels.Rgba));
            }catch(Exception e){throw new InvalidDataException("DDS non pris en charge ou illisible. "+e.Message,e);}
            return;
        }
        if(ext is not (".jpg" or ".jpeg" or ".tga" or ".tif" or ".tiff"))
            throw new InvalidDataException("Format non pris en charge. "+ext);
        using var input=File.OpenRead(path);
        RasterMemoryBudget.Ensure(checked(input.Length+RasterMemoryBudget.WorkspaceBytes));
        var settings=new ImageMagick.MagickReadSettings{Format=ext switch{
            ".tga"=>ImageMagick.MagickFormat.Tga,".jpg" or ".jpeg"=>ImageMagick.MagickFormat.Jpeg,_=>ImageMagick.MagickFormat.Tiff}};
        using var image=new ImageMagick.MagickImage();
        image.Ping(input,settings);
        int width=checked((int)image.Width), height=checked((int)image.Height);
        using var memory=RasterMemoryBudget.Reserve(RasterMemoryBudget.ImportPeak(width,height,input.Length),width,height);
        input.Position=0;
        image.Read(input,settings);
        image.AutoOrient();
        using var encoded=new FileStream(output,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        image.Write(encoded,ImageMagick.MagickFormat.Png32);
    }
}
