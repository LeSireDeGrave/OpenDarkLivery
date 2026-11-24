// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Avalonia;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Viewport;
using Point = Avalonia.Point;

namespace OpenDarkLivery.Candidate.Views;

public partial class CanvasViewportControl
{
    public double MinimumZoomPercentage=>OpenDarkLivery.Candidate.Viewport.ViewportState.MinZoom/ViewportState.ReferenceZoom*100;
    public double MaximumZoomPercentage=>OpenDarkLivery.Candidate.Viewport.ViewportState.MaxZoom*100;
    public bool SetZoomPercentage(double percentage)
    {
        if(!double.IsFinite(percentage)||percentage<=0)return false;
        ZoomAtViewportCenter(Math.Clamp(percentage,MinimumZoomPercentage,MaximumZoomPercentage)*ViewportState.ReferenceZoom/100/ViewportState.Zoom);
        return true;
    }
    public bool FitWorldBounds(ShapeBounds bounds,double margin=32)
    {
        if(!double.IsFinite(bounds.MinX)||!double.IsFinite(bounds.MinY)||!double.IsFinite(bounds.Width)||!double.IsFinite(bounds.Height)||
            bounds.Width<0||bounds.Height<0||bounds.Width+bounds.Height<=0||InteractionSurface.Bounds.Width<=0||InteractionSurface.Bounds.Height<=0)return false;
        var width=Math.Max(bounds.Width,1);var height=Math.Max(bounds.Height,1);
        ViewportState.FitWorldSize(width,height,InteractionSurface.Bounds.Size,margin);
        if(ViewportState.Zoom>ViewportState.MaximumZoom)
            ViewportState.ZoomAt(new Point(InteractionSurface.Bounds.Width/2,InteractionSurface.Bounds.Height/2),ViewportState.MaximumZoom/ViewportState.Zoom);
        ViewportState.PanBy(new Point(-(bounds.CenterX-width/2)*ViewportState.EffectivePixelsPerMillimeter,
            -(bounds.CenterY-height/2)*ViewportState.EffectivePixelsPerMillimeter));
        ApplyViewportTransform();ZoomChanged?.Invoke(this,EventArgs.Empty);return true;
    }
}
