// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

internal enum VectorizationComplexityLevel { Reasonable, Heavy, CropRecommended }

/// <summary>Common advisory policy, independent of UI and manufacturing backends.
/// These are editing heuristics, never safety limits or a laser suitability guarantee.</summary>
internal sealed record VectorizationComplexity(VectorizationComplexityLevel Level,int UsefulWidth,int UsefulHeight,
    int WorkingWidth,int WorkingHeight,double WidthMm,double HeightMm,double UsefulAreaMm2,
    int? Regions,int? Nodes,bool Estimated)
{
    internal bool Fragmented {get;init;}
    internal const int FluidNodes=10000,FluidRegions=512;
    internal static VectorizationComplexity Evaluate(ImageShape image,DocumentAffine world,VectorizationOptions options,
        VectorizationResult? result=null,VectorizationMetrics? failure=null)
    {
        var b=image.Clip?.Bounds(DocumentAffine.Identity)??new ShapeBounds(0,0,1,1);
        var w=Math.Max(1,(int)Math.Ceiling(image.Pixels.Width*b.Width));
        var h=Math.Max(1,(int)Math.Ceiling(image.Pixels.Height*b.Height));
        var physicalW=Math.Sqrt(world.A*world.A+world.B*world.B)*b.Width;
        var physicalH=Math.Sqrt(world.C*world.C+world.D*world.D)*b.Height;
        var area=Math.Abs(world.A*world.D-world.B*world.C)*b.Width*b.Height;
        var m=result?.Metrics??failure;
        var regions=result?.Regions??(m?.Components>0?m.Components:(int?)null);
        var nodes=result?.Nodes??(m?.GraphEdges>0?m.GraphEdges:(int?)null);
        var ww=Math.Max(1,(int)Math.Ceiling(w*options.WorkPercent/100d));
        var wh=Math.Max(1,(int)Math.Ceiling(h*options.WorkPercent/100d));
        if(m is {Width:>0,Height:>0,ForegroundPixels:>0})
            area=Math.Min(area,Math.Abs(world.A*world.D-world.B*world.C)*m.ForegroundPixels/((double)m.Width*m.Height));
        var level=VectorizationComplexityLevel.Reasonable;
        if(nodes>=FluidNodes||regions>=FluidRegions||result==null&&(long)ww*wh>=2000000)level=VectorizationComplexityLevel.Heavy;
        if(failure!=null||nodes>=30000||regions>=2000||regions>=FluidRegions&&area/regions<.01)
            level=VectorizationComplexityLevel.CropRecommended;
        return new(level,w,h,ww,wh,physicalW,physicalH,area,regions,nodes,result==null)
            {Fragmented=options.Mode==VectorizationMode.Color&&result?.Metrics is {SmallRegions:>=8} quality&&quality.SmallRegions*2>=result.Regions};
    }
    internal static bool NeedsFluidDrag(IEnumerable<IShape> roots)
    {
        var nodes=0;var regions=0;
        foreach(var leaf in roots.SelectMany(GroupHierarchy.Leaves))
        {
            if(leaf is not ITypedPathShape path)continue;
            regions++;nodes+=path is CompoundPathShape compound?compound.Contours.Sum(c=>c.Nodes.Count):path.Nodes.Count;
            if(nodes>=FluidNodes||regions>=FluidRegions)return true;
        }
        return false;
    }
}
