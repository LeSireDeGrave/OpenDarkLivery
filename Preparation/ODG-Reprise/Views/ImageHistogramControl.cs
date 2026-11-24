// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace OpenDarkLivery.Candidate.Views;

/// <summary>Draws the sampled histogram owned by the shared image view model.</summary>
internal sealed class ImageHistogramControl : Control
{
    private int[]? _bins;
    internal ImageHistogramControl(){Height=42;ClipToBounds=true;IsHitTestVisible=false;}
    internal void SetBins(int[]? bins)
    {
        if(ReferenceEquals(bins,_bins))return;
        _bins=bins;InvalidateVisual();
    }
    public override void Render(DrawingContext context)
    {
        if(_bins==null)return;var max=_bins.Max();if(max==0)return;
        var width=Bounds.Width/256;
        for(var i=0;i<256;i++){var height=Bounds.Height*_bins[i]/max;context.DrawRectangle(Brushes.Gray,null,new Rect(i*width,Bounds.Height-height,Math.Max(1,width),height));}
    }
}
