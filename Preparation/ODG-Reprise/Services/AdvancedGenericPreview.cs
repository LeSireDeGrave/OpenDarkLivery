// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal enum AdvancedPreviewRoute { Monochrome, FlatColor, ContinuousColor }

// Display-only working geometry. Deliberately NOT a VectorizationResult or a
// VectorCoreDetachedResult: it has no receipt and cannot enter Apply/session.
internal sealed record AdvancedPreviewDraft(VectorizationGeometry Geometry,
    AdvancedGenericPlan Plan, AdvancedPreviewRoute Route, int Width, int Height);

internal static class AdvancedGenericPreview
{
    // Retain the largest admitted draft cost, not a mode-specific resolution.
    internal const int MaximumWorkingPixels=384*384;

    internal static int WorkingPercent(ImageShape source,DocumentAffine world,int displayWidth,int displayHeight)
    {
        var (_,scale)=VectorizationPreview.Frame(source,world,displayWidth,displayHeight);
        var x=Math.Sqrt(world.A*world.A+world.B*world.B)/source.Pixels.Width;
        var y=Math.Sqrt(world.C*world.C+world.D*world.D)/source.Pixels.Height;
        // Resolve the denser document axis at display density, without source
        // upsampling or increasing the previous peak draft cost.
        double requested=Math.Min(1,scale*Math.Max(x,y));
        double bounded=Math.Min(requested,Math.Sqrt(MaximumWorkingPixels/((double)source.Pixels.Width*source.Pixels.Height)));
        int percent=Math.Clamp((int)Math.Floor(100*bounded),1,100);
        while(percent>1)
        {
            var (w,h)=VectorizationRasterPreparation.Size(source.Pixels.Width,source.Pixels.Height,percent);
            if((long)w*h<=MaximumWorkingPixels)break;
            percent--;
        }
        return percent;
    }
    private sealed class Rectangle(int left,int right,int top,VectorColor color)
    {
        internal int Left=left,Right=right,Top=top,Bottom=top+1;
        internal VectorColor Color=color;
    }

    internal static AdvancedPreviewDraft Prepare(ImageShape source,
        VectorCoreVectorizationAdapter.Captured capture,AdvancedGenericPlan plan,
        DocumentAffine placement,CancellationToken token)
        =>Prepare(source,capture,plan,placement,placement,384,224,token);

    internal static AdvancedPreviewDraft Prepare(ImageShape source,
        VectorCoreVectorizationAdapter.Captured capture,AdvancedGenericPlan plan,
        DocumentAffine placement,DocumentAffine world,int displayWidth,int displayHeight,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var route=plan.IsMonochrome?AdvancedPreviewRoute.Monochrome:
            plan.StructuralPalette?AdvancedPreviewRoute.FlatColor:AdvancedPreviewRoute.ContinuousColor;
        // Display sampling only. It never changes the source, final analysis,
        // requested palette, working resolution or geometric proof budget.
        int percent=WorkingPercent(source,world,displayWidth,displayHeight);
        var (w,h)=VectorizationRasterPreparation.Size(source.Pixels.Width,source.Pixels.Height,percent);
        // Covers worst-case alternating one-pixel runs, their dictionaries,
        // rectangles, contour points and four line segments per rectangle.
        using var memory=RasterMemoryBudget.Reserve(checked(1024L*w*h+RasterMemoryBudget.WorkspaceBytes),w,h);
        var prepared=plan.IsMonochrome?AdvancedMonochromePreparation.Prepare(capture,source.Pixels.Width,source.Pixels.Height,plan,token):capture;
        var sampled=VectorizationRasterPreparation.Prepare(source.Pixels.Width,source.Pixels.Height,prepared.Pixels,false,
            new(){WorkPercent=percent},new(),token);
        var rectangles=new List<Rectangle>();
        var previous=new Dictionary<(int Left,int Right,VectorColor Color),Rectangle>();
        var row=new VectorColor[w];
        for(int y=0;y<h;y++)
        {
            token.ThrowIfCancellationRequested();
            var current=new Dictionary<(int Left,int Right,VectorColor Color),Rectangle>();
            VectorColor Color(int x)
            {
                var c=AdvancedPaletteQuality.Effective(sampled,y*w+x,plan.Options,plan.AutomaticEdgeCoverage);
                if(c.A==0)return new(0,0,0,0);
                int best=0,distance=int.MaxValue;
                for(int j=0;j<plan.Palette.Length;j++)
                {
                    var p=plan.Palette[j];int r=c.R-p.R,g=c.G-p.G,b=c.B-p.B,d=r*r+g*g+b*b;
                    if(d<distance){best=j;distance=d;}
                }
                var chosen=plan.Palette[best];return new(chosen.R,chosen.G,chosen.B,c.A);
            }
            for(int x=0;x<w;x++)
            {
                if((x&1023)==0)token.ThrowIfCancellationRequested();
                row[x]=Color(x);
            }
            for(int left=0;left<w;)
            {
                token.ThrowIfCancellationRequested();var color=row[left];int right=left+1;
                while(right<w&&row[right]==color)right++;
                if(color.A!=0&&plan.Options.IgnoredColor!=color)
                {
                    var key=(left,right,color);
                    if(previous.TryGetValue(key,out var rectangle))rectangle.Bottom=y+1;
                    else {rectangle=new(left,right,y,color);rectangles.Add(rectangle);}
                    current.Add(key,rectangle);
                }
                left=right;
            }
            previous=current;
        }
        var regions=new VectorizationGeometry.Region[rectangles.Count];
        for(int i=0;i<regions.Length;i++)
        {
            if((i&1023)==0)token.ThrowIfCancellationRequested();var r=rectangles[i];
            Point Map(int x,int y)=>placement.Apply(new(x/(double)w,y/(double)h));
            var contour=new VectorizationGeometry.Contour(
                [Map(r.Left,r.Top),Map(r.Right,r.Top),Map(r.Right,r.Bottom),Map(r.Left,r.Bottom)],
                [new(0,1),new(1,2),new(2,3),new(3,0)]);
            regions[i]=new([contour],r.Color);
        }
        return new(new(regions),plan,route,w,h);
    }
}
