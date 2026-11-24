// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Threading;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Explicit working-grid preparation. Never mutates documentary pixels.
/// Area sampling averages premultiplied colors; bilateral filtering keeps alpha
/// and excludes high-contrast neighbors. Coordinates remain normalized to [0,1].</summary>
internal static class VectorizationRasterPreparation
{
    internal static (int Width,int Height) Size(int width,int height,int percent)
        =>(Math.Max(1,(int)Math.Ceiling(width*percent/100d)),Math.Max(1,(int)Math.Ceiling(height*percent/100d)));
    internal static byte[] Prepare(int width,int height,ReadOnlySpan<byte> pixels,bool premultiplied,
        VectorizationOptions options,VectorizationMetrics metrics,CancellationToken token)
    {
        var (w,h)=Size(width,height,options.WorkPercent);var current=new byte[checked(w*h*4)];
        for(var y=0;y<h;y++)
        {
            token.ThrowIfCancellationRequested();var y0=y*(double)height/h;var y1=(y+1)*(double)height/h;
            for(var x=0;x<w;x++)
            {
                if((x&1023)==0)token.ThrowIfCancellationRequested();
                var x0=x*(double)width/w;var x1=(x+1)*(double)width/w;
                double r=0,g=0,b=0,a=0;
                for(var sy=(int)y0;sy<Math.Min(height,Math.Ceiling(y1));sy++)for(var sx=(int)x0;sx<Math.Min(width,Math.Ceiling(x1));sx++)
                {
                    var weight=(Math.Min(sx+1,x1)-Math.Max(sx,x0))*(Math.Min(sy+1,y1)-Math.Max(sy,y0));
                    var p=(sy*width+sx)*4;var alpha=pixels[p+3];a+=alpha*weight;
                    var colorWeight=weight*(premultiplied?255:alpha);
                    r+=pixels[p]*colorWeight;g+=pixels[p+1]*colorWeight;b+=pixels[p+2]*colorWeight;
                }
                byte Byte(double value)=>(byte)Math.Clamp((int)Math.Round(value),0,255);
                var q=(y*w+x)*4;current[q]=a>0?Byte(r/a):(byte)0;current[q+1]=a>0?Byte(g/a):(byte)0;current[q+2]=a>0?Byte(b/a):(byte)0;
                current[q+3]=Byte(a/((x1-x0)*(y1-y0)));
            }
        }
        if(options.DenoisePasses==0)return current;
        var next=new byte[current.Length];
        for(var pass=0;pass<options.DenoisePasses;pass++)
        {
            for(var y=0;y<h;y++)
            {
                token.ThrowIfCancellationRequested();
                for(var x=0;x<w;x++)
                {
                    if((x&1023)==0)token.ThrowIfCancellationRequested();
                    var p=(y*w+x)*4;var alpha=current[p+3];
                    double r=0,g=0,b=0,total=0;
                    for(var dy=-1;dy<=1;dy++)for(var dx=-1;dx<=1;dx++)
                    {
                        var sx=x+dx;var sy=y+dy;if(sx<0||sx>=w||sy<0||sy>=h)continue;
                        var q=(sy*w+sx)*4;if(current[q+3]!=alpha)continue;
                        var dr=(int)current[p]-current[q];var dg=(int)current[p+1]-current[q+1];var db=(int)current[p+2]-current[q+2];
                        var difference=dr*dr+dg*dg+db*db;if(difference>96*96)continue;
                        var weight=(dx==0?2:1)*(dy==0?2:1)/(1+difference/1024d);
                        r+=current[q]*weight;g+=current[q+1]*weight;b+=current[q+2]*weight;total+=weight;
                    }
                    next[p]=(byte)Math.Round(r/total);next[p+1]=(byte)Math.Round(g/total);next[p+2]=(byte)Math.Round(b/total);next[p+3]=alpha;
                    if(next[p]!=current[p]||next[p+1]!=current[p+1]||next[p+2]!=current[p+2])metrics.FilteredPixelVisits++;
                }
            }
            (current,next)=(next,current);
        }
        return current;
    }
}
