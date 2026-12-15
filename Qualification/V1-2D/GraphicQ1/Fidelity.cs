// SPDX-License-Identifier: GPL-3.0-or-later
// Native 2D qualification only. No project reference, no writes to the installation.
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Runtime.Loader;
using System.Collections.Generic;
using System.Security.Cryptography;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.ViewModels;
using OpenDarkLivery.Candidate.Views;
using Point=OpenDarkLivery.Candidate.Core.Point;
using Path=System.IO.Path;
namespace OpenDarkLivery.Candidate.Tests;
internal static partial class Q1 {
 static partial void Compare(IReadOnlyDictionary<string,byte[]> package,byte[] pixels){
  var p=Doc.Livery!;int width=p.Width,height=p.Height;
  var decoded=key switch{
   "Endurance"=>LiveryTextures.ReadTga(new MemoryStream(package["customskin.tga"])).CopyRgba(),
   "Rallye"=>DecodeBC3(package["body_livery_albedo.dds"],width,height),
   _=>LiveryTextures.ReadPng(package.First(x=>x.Key.EndsWith(".png")).Value,width).CopyRgba()
  };
  Check(decoded.Length==pixels.Length,"Dimensions");
  long sum=0;int max=0,da=0,maxA=0,visible=0,opaque=0,clear=0;
  for(int i=0;i<decoded.Length;i+=4){
   int a=pixels[i+3];if(a==0)clear++;if(a==255)opaque++;
   int err=Math.Abs(a-decoded[i+3]);if(err>0)da++;maxA=Math.Max(maxA,err);
   if(a==0)continue;visible++;
   for(int c=0;c<3;c++){int delta=Math.Abs(pixels[i+c]-decoded[i+c]);sum+=delta;max=Math.Max(max,delta);}
  }
  Log(FormattableString.Invariant($"Export pixelsDiff={Diff(pixels,decoded)} visiblesDiff={DiffVisible(pixels,decoded)} alphaDiff={da} maxAlpha={maxA} opaques={opaque} transparents={clear} MAE_RGB={sum/(3d*visible):F6} maxRGB={max}"));
  if(key=="Endurance"){
   var regions=LiveryTextures.ReadTga(new MemoryStream(package["customskin_region.tga"])).CopyRgba();
   var source=LiveryTextures.TechnicalImage(Doc,p.RegionLayer!.Value,p.RegionHash!)!.CopyRgba();
   int differences=0;for(int i=0;i<source.Length;i+=4)if(!source.AsSpan(i,3).SequenceEqual(regions.AsSpan(i,3)))differences++;
   Log("Region RGB diff "+differences);
  }
 }
 // Independent top-level DXT5 decoder. Four color selectors and eight alpha selectors.
 static byte[] DecodeBC3(byte[] data,int w,int h){
  Check(BitConverter.ToInt32(data,12)==h&&BitConverter.ToInt32(data,16)==w&&System.Text.Encoding.ASCII.GetString(data,84,4)=="DXT5","DDS");
  byte[] result=new byte[4*w*h];int offset=128;
  Span<int> a=stackalloc int[8],c=stackalloc int[12];
  for(int y=0;y<h;y+=4)for(int x=0;x<w;x+=4,offset+=16){
   a[0]=data[offset];a[1]=data[offset+1];int m=a[0]>a[1]?7:5;a[6]=0;a[7]=255;
   for(int j=1;j<m;j++)a[j+1]=((m-j)*a[0]+j*a[1])/m;
   ulong mask=BitConverter.ToUInt64(data,offset)>>16;uint colors=BitConverter.ToUInt32(data,offset+12);
   for(int k=0;k<2;k++){
    int v=BitConverter.ToUInt16(data,offset+8+2*k),r=v>>11,g=(v>>5)&63,b=v&31;
    c[k*3]=(r<<3)|(r>>2);c[k*3+1]=(g<<2)|(g>>4);c[k*3+2]=(b<<3)|(b>>2);
   }
   for(int j=0;j<3;j++){c[j+6]=(2*c[j]+c[j+3])/3;c[j+9]=(c[j]+2*c[j+3])/3;}
   for(int j=0;j<16;j++){
    int dest=((y+j/4)*w+x+j%4)*4;
    if(x+j%4<w&&y+j/4<h){result[dest+3]=(byte)a[(int)(mask&7)];
     for(int k=0;k<3;k++)result[dest+k]=(byte)c[(int)(colors&3)*3+k];}
    colors>>=2;mask>>=3;
   }
  }
  return result;
 }
}
