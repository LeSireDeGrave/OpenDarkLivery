// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Viewport;

/// <summary>Finite world-space navigation bounds; never changes a camera or document.</summary>
internal static class CanvasNavigationRange
{
    internal static bool IsFinite(ShapeBounds b)=>double.IsFinite(b.MinX)&&double.IsFinite(b.MinY)&&
        double.IsFinite(b.MaxX)&&double.IsFinite(b.MaxY)&&double.IsFinite(b.Width)&&double.IsFinite(b.Height)&&b.Width>=0&&b.Height>=0;

    internal static ShapeBounds Union(ShapeBounds a,ShapeBounds b)=>new(
        Math.Min(a.MinX,b.MinX),Math.Min(a.MinY,b.MinY),Math.Max(a.MaxX,b.MaxX),Math.Max(a.MaxY,b.MaxY));

    internal static ShapeBounds Calculate(ShapeBounds page,ShapeBounds? content,ShapeBounds visible,ShapeBounds? previous=null)
    {
        if(!IsFinite(page)||!IsFinite(visible)||visible.Width<=0||visible.Height<=0)
            throw new ArgumentOutOfRangeException(nameof(visible));
        if(previous is{} stable)
        {
            var epsilon=Math.Max(1,Math.Max(stable.Width,stable.Height))*1e-10;
            if(visible.MinX>=stable.MinX-epsilon&&visible.MaxX<=stable.MaxX+epsilon&&
                visible.MinY>=stable.MinY-epsilon&&visible.MaxY<=stable.MaxY+epsilon)return stable;
        }
        var body=content is{} bounds&&IsFinite(bounds)?Union(page,bounds):page;
        var x=Math.Max(50,page.Width/2);var y=Math.Max(50,page.Height/2);
        var work=new ShapeBounds(body.MinX-x,body.MinY-y,body.MaxX+x,body.MaxY+y);
        var aroundView=new ShapeBounds(visible.MinX-visible.Width/2,visible.MinY-visible.Height/2,
            visible.MaxX+visible.Width/2,visible.MaxY+visible.Height/2);
        var result=Union(work,aroundView);
        return previous is{} old?Union(result,old):result;
    }
}
