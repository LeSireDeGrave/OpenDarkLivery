// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Avalonia;
using Avalonia.Controls;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Viewport;
using Point = Avalonia.Point;

namespace OpenDarkLivery.Candidate.Views;

public partial class CanvasViewportControl
{
    private readonly Viewbox _templateOrientationHost;
    private ViewportState.Camera? _hiddenCamera;
    internal void SuspendTabCamera() => _hiddenCamera = ViewportState.CaptureCamera();
    internal void ResumeTabCamera()
    {
        if (_hiddenCamera is not { } camera) return;
        _hiddenCamera = null;
        ViewportState.RestoreCamera(camera);
        ApplyViewportTransform();
        ZoomChanged?.Invoke(this, EventArgs.Empty);
    }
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
        ViewportState.AnchorAt(new(bounds.CenterX, bounds.CenterY),
            new(InteractionSurface.Bounds.Width / 2, InteractionSurface.Bounds.Height / 2));
        ApplyViewportTransform();ZoomChanged?.Invoke(this,EventArgs.Empty);return true;
    }

    internal bool SetViewOrientation(int turns)
    {
        if (turns == ViewportState.QuarterTurns) return false;
        var area = InteractionSurface.Bounds;
        ViewportState.SetQuarterTurns(turns, new(area.Width / 2, area.Height / 2));
        _navigationDomain = null;
        ApplyViewportTransform();
        return true;
    }

    internal void SetTemplateOrientationControls(Control? controls)
    {
        _templateOrientationHost.Child = controls;
        _templateOrientationHost.IsVisible = controls != null;
    }
}
