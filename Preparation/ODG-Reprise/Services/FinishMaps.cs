// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record FinishMask(Guid Target,PixelRect Area,byte[] Alpha){ internal Guid[] Contributors {get;init;}=[]; }
internal sealed record FinishMaps(int Width,int Height,byte[] Surface,byte[] Effects,CarFinish[] Palette)
{
    internal static readonly string[] Channels=["Rugosité","Métallisation","Vernis","Rugosité du vernis","Réflexion"];
    internal static byte Unit(int n)=>(byte)((n*255+50)/100);
    internal static FinishMaps Compose(FinishSet set,FinishMask[] masks,int w,int h,CancellationToken cancel)
    {
        using var budget=RasterMemoryBudget.Reserve(checked(8L*w*h),w,h);
        var keys=masks.Select(m=>m.Target).Prepend(Guid.Empty).Distinct().ToArray();
        var palette=keys.Select(k=>set.Values.GetValueOrDefault(k)??CarFinish.Presets[0]).Distinct().ToArray();
        if(palette.Length>65536)throw new IOException("Trop de finitions pour l’index 16 bits.");
        var planes=new FinishMaps(w,h,new byte[checked(4*w*h)],new byte[checked(4*w*h)],palette);
        Paint(Guid.Empty,new PixelRect(0,0,w,h),null);
        foreach(var mask in masks)Paint(mask.Target,mask.Area,mask.Alpha);
        return planes;

        void Paint(Guid id,PixelRect area,byte[]? alpha)
        {
            var f=set.Values.GetValueOrDefault(id)??CarFinish.Presets[0];
            int index=Array.IndexOf(palette,f);
            int rough=Unit(f.Rough),metal=Unit(f.Metal),coat=Unit(f.Coat),coatRough=Unit(f.CoatRough),reflect=Unit(f.Reflect);
            var p=planes.Surface;var fx=planes.Effects;
            Parallel.For(area.Y,area.Bottom,new ParallelOptions{CancellationToken=cancel},y=>{
                for(int x=area.X,i=4*(y*w+area.X);x<area.Right;x++,i+=4)
                {
                    int a=alpha?[(y-area.Y)*area.Width+x-area.X]??255;
                    if(a==0)continue;
                    var r=rough;
                    if(f.Texture is {} tex)
                    {
                        var tx=(int)((long)x*tex.Width/w);
                        var ty=(int)((long)y*tex.Height/h);
                        r=Math.Clamp(r+(tex.Samples[ty*tex.Width+tx]-128)*f.Strength/100,0,255);
                    }
                    static byte Mix(int old,int value,int weight)=>(byte)((value*weight+old*(255-weight)+127)/255);
                    p[i]=Mix(p[i],r,a);p[i+1]=Mix(p[i+1],metal,a);
                    p[i+2]=Mix(p[i+2],coat,a);p[i+3]=Mix(p[i+3],coatRough,a);
                    fx[i]=Mix(fx[i],reflect,a);
                    if(a>=128){fx[i+1]=(byte)index;fx[i+2]=(byte)(index>>8);fx[i+3]=(byte)(id==Guid.Empty?0:255);}
                }
            });
        }
    }

    internal byte[] Channel(int channel)
    {
        var result=new byte[Surface.Length];
        for(int i=0;i<result.Length;i+=4)
        {
            var value=channel==4?Effects[i]:Surface[i+channel];
            result[i]=result[i+1]=result[i+2]=value;result[i+3]=255;
        }
        return result;
    }

    internal object Message(CancellationToken token,byte[]? protection,int side)
    {
        string Pack(byte[] bytes)
        {
            token.ThrowIfCancellationRequested();
            using var stream=new MemoryStream();
            using(var zip=new GZipStream(stream,CompressionLevel.Fastest,true))zip.Write(bytes);
            return Convert.ToBase64String(stream.GetBuffer(),0,(int)stream.Length);
        }
        string? guard=null;
        if(protection!=null)
        {
            var alpha=new byte[side*side];
            for(int i=0;i<alpha.Length;i++)alpha[i]=protection[i*4+3];
            guard=Pack(alpha);
        }
        return new {op="finish",size=Width,side,guard,surface=Pack(Surface),effects=Pack(Effects),
            palette=Palette.Select(f=>new{kind=(int)f.Kind,strength=f.Strength,tint=f.Tint,size=f.GrainSize,density=f.Density,angle=f.Angle}).ToArray()};
    }

    // LMU uses exact categorical colours. Never touch the supplied map or an official protected texel.
    internal ImagePixels Regions(ImagePixels source,ImagePixels? protection)
    {
        if(source.Width!=Width||source.Height!=Height)throw new InvalidDataException("Dimensions de régions différentes.");
        var data=source.CopyRgba();
        var overlay=protection==null?ReadOnlySpan<byte>.Empty:protection.Rgba;
        if(!overlay.IsEmpty&&overlay.Length!=data.Length)throw new InvalidDataException("Masque de protection incompatible.");
        for(int i=0;i<data.Length;i+=4)
        {
            if(Effects[i+3]==0||!overlay.IsEmpty&&overlay[i+3]!=0||data[i]!=0||data[i+1]!=0||data[i+2]!=0)continue;
            var kind=Palette[Effects[i+1]+256*Effects[i+2]].Kind;
            if(kind==FinishKind.Metal)continue;
            if(kind==FinishKind.Carbon)data[i]=255;
            else if(kind is FinishKind.Matte or FinishKind.Satin)data[i+1]=255;
            else if(kind==FinishKind.Chrome || kind==FinishKind.Pearl)data[i+2]=255;
            else data[i]=data[i+1]=data[i+2]=255;
        }
        return ImagePixels.TakeRgba(Width,Height,data,96,96,ImageDpiOrigin.Fallback,ImageDpiOrigin.Fallback,ImageOrientation.Normal);
    }

    internal Dictionary<string,byte[]> Evo(IReadOnlyDictionary<string,byte[]>? imported)
    {
        var result=imported?.ToDictionary()??new Dictionary<string,byte[]>();
        for(int channel=0;channel<AceEvoTextures.Pbr.Length;channel++)
        {
            var file=AceEvoTextures.Pbr[channel].File;
            if(result.ContainsKey(file))continue;
            var bytes=LiveryTextures.EncodePng(Width,Height,Channel(channel));
            AceEvoTextures.VerifyPng(file,bytes,Width,Height,null);
            result.Add(file,bytes);
        }
        return result;
    }

    internal Dictionary<string,byte[]> Rally(IReadOnlyDictionary<string,byte[]>? imported)
    {
        var result=imported?.ToDictionary()??new Dictionary<string,byte[]>();
        foreach(var (suffix,channel) in new[]{("roughness",0),("metallic",1),("coat_mask",2)})
        {
            var name="body_livery_"+suffix+".dds";
            if(result.Keys.Any(x=>x.Equals(name,StringComparison.OrdinalIgnoreCase)))continue;
            result.Add(name,RallyMaterialFiles.Prepare(name,LiveryTextures.EncodePng(Width,Height,Channel(channel)),true));
        }
        return result;
    }
}
