// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Threading;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

/// <summary>Advisory, deterministic sampling only; never admits geometry or modifies pixels.</summary>
internal sealed record VectorizationAutoPlan(int Samples,int ColorBins,double EdgeFraction,int WorkPercent)
{
    internal static VectorizationAutoPlan Inspect(ImageShape image,VectorizationOptions original,VectorizationAutoProfile profile,CancellationToken token)
    {
        var pixels=image.Pixels;var rgba=pixels.Rgba;var count=pixels.Width*pixels.Height;
        var samples=Math.Min(count,16384);Span<bool> bins=stackalloc bool[512];bins.Clear();
        var edges=0;var colors=0;
        for(var i=0;i<samples;i++)
        {
            if((i&255)==0)token.ThrowIfCancellationRequested();
            // Jitter within each stratum, then compare native neighbors: a coarse
            // downsample alone can alias repeated fine details into a flat image.
            var first=(long)i*count/samples;var end=(long)(i+1)*count/samples;
            var index=(int)(first+(uint)(i*2654435761L)%(uint)(end-first));var p=index*4;
            var bin=(rgba[p]>>5)*64+(rgba[p+1]>>5)*8+(rgba[p+2]>>5);
            if(!bins[bin]){bins[bin]=true;colors++;}
            var next=index%pixels.Width+1<pixels.Width?index+1:index;
            var below=index+pixels.Width<count?index+pixels.Width:index;
            if(Different(rgba,p,next*4)||Different(rgba,p,below*4))edges++;
        }
        var fraction=(double)edges/samples;var work=original.WorkPercent;
        var workPixels=count*Math.Pow(work/100d,2);
        if(workPixels>1_000_000&&(colors>24||fraction>.015))
        {
            var target=new[]{750000d,500000d,300000d}[(int)profile];
            work=Math.Min(work,Math.Max(10,(int)Math.Floor(100*Math.Sqrt(target/count))));
        }
        return new(samples,colors,fraction,work);
    }
    private static bool Different(ReadOnlySpan<byte> rgba,int p,int q)=>
        Math.Abs(rgba[p]-rgba[q])+Math.Abs(rgba[p+1]-rgba[q+1])+Math.Abs(rgba[p+2]-rgba[q+2])>48;
}
