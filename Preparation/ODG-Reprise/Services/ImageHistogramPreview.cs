// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using OpenDarkLivery.Candidate.Core;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Services;

/// <summary>Bounded source sample and reusable render target for live luminance bins.</summary>
internal sealed class ImageHistogramPreview : IDisposable
{
    internal const int MaxSamples=16384;
    internal ImagePixels Source { get; }
    private readonly SKBitmap _source,_effective;
    internal ImageHistogramPreview(ImagePixels source)
    {
        Source=source;
        var width=source.Width;var height=source.Height;
        if((long)width*height>MaxSamples)
        {
            width=Math.Min(width,Math.Clamp((int)Math.Sqrt(MaxSamples*(double)width/height),1,MaxSamples));
            height=Math.Min(height,MaxSamples/width);
        }
        using var reservation=RasterMemoryBudget.Reserve(checked(3L*width*height*4));
        _source=new SKBitmap(width,height,SKColorType.Rgba8888,SKAlphaType.Unpremul);
        try
        {
            var colors=new SKColor[width*height];var rgba=source.Rgba;
            for(var y=0;y<height;y++)for(var x=0;x<width;x++)
            {
                var sx=(int)((x+.5)*source.Width/width);var sy=(int)((y+.5)*source.Height/height);var p=(sy*source.Width+sx)*4;
                colors[y*width+x]=new SKColor(rgba[p],rgba[p+1],rgba[p+2],rgba[p+3]);
            }
            _source.Pixels=colors;_source.SetImmutable();
            _effective=new SKBitmap(width,height,SKColorType.Rgba8888,SKAlphaType.Premul);
        }
        catch {_source.Dispose();throw;}
    }
    internal int[] Calculate(ImageAdjustments visible)
    {
        // The very same color pipeline as the canvas, applied to cached samples.
        using(var canvas=new SKCanvas(_effective))
        {canvas.Clear(SKColors.Transparent);ImageAdjustmentRendering.Draw(canvas,_source,new(0,0,_source.Width,_source.Height),visible);}
        var bins=new int[256];
        foreach(var color in _effective.Pixels)
            if(color.Alpha!=0)bins[(int)Math.Round(.2126*color.Red+.7152*color.Green+.0722*color.Blue)]++;
        return bins;
    }
    public void Dispose(){_source.Dispose();_effective.Dispose();}
}
