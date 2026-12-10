// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Threading;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Viewport;
using Point = Avalonia.Point;

namespace OpenDarkLivery.Candidate.Views;

public partial class CanvasViewportControl
{
    private ScrollBar _horizontalNavigation=null!,_verticalNavigation=null!;
    private bool _syncingNavigation,_navigationBoundsDirty=true,_navigationRefreshQueued;
    private ShapeBounds _navigationPage=new(0,0,Document.DefaultWidthMm,Document.DefaultHeightMm);
    private ShapeBounds? _navigationContent,_navigationDomain;
    private double _navigationScale;
    private Size _navigationSize;
    internal Func<ShapeBounds?>? NavigationContentBounds { get; set; }

    private void InitializeNavigation()
    {
        _horizontalNavigation=this.FindControl<ScrollBar>("CanvasHorizontalScrollBar")!;
        _verticalNavigation=this.FindControl<ScrollBar>("CanvasVerticalScrollBar")!;
        foreach(var bar in new[]{_horizontalNavigation,_verticalNavigation})
        {
            bar.ValueChanged+=(_,_)=>NavigateFromScrollBar(bar);
            bar.KeyDown+=OnNavigationKeyDown;
        }
    }
    internal void InvalidateNavigationBounds()
    {
        _navigationBoundsDirty=true;
        if(_navigationRefreshQueued)return;
        _navigationRefreshQueued=true;
        Dispatcher.UIThread.Post(()=>
        {
            _navigationRefreshQueued=false;
            if(VisualRoot!=null)RefreshNavigation();
        },DispatcherPriority.Background);
    }
    private void SetNavigationPage(double width,double height,double x,double y)
    {
        var page=new ShapeBounds(x,y,x+width,y+height);
        if(page==_navigationPage)return;
        _navigationPage=page;_navigationDomain=null;InvalidateNavigationBounds();
    }
    private void RefreshNavigation()
    {
        if(_syncingNavigation||_horizontalNavigation==null||InteractionSurface.Bounds.Width<=0||InteractionSurface.Bounds.Height<=0)return;
        var size=InteractionSurface.Bounds.Size;var scale=ViewportState.EffectivePixelsPerMillimeter;
        var topLeft=ViewportState.WorldToView(ViewportState.ScreenToWorld(default));
        var width=size.Width/scale;var height=size.Height/scale;
        var visible=new ShapeBounds(topLeft.X,topLeft.Y,topLeft.X+width,topLeft.Y+height);
        _syncingNavigation=true;
        try
        {
            if(_navigationBoundsDirty)
            {
                _navigationContent=NavigationContentBounds?.Invoke();_navigationBoundsDirty=false;_navigationDomain=null;
            }
            if(scale!=_navigationScale||size!=_navigationSize)_navigationDomain=null;
            _navigationDomain=CanvasNavigationRange.Calculate(InView(_navigationPage),
                _navigationContent is { } content ? InView(content) : null, visible, _navigationDomain);
            _navigationScale=scale;_navigationSize=size;
            var domain=_navigationDomain.Value;
            Update(_horizontalNavigation,domain.MinX,domain.MaxX-width,width,topLeft.X);
            Update(_verticalNavigation,domain.MinY,domain.MaxY-height,height,topLeft.Y);
        }
        finally{_syncingNavigation=false;}
        ShapeBounds InView(ShapeBounds bounds)
        {
            var a = ViewportState.WorldToView(new(bounds.MinX, bounds.MinY));
            var b = ViewportState.WorldToView(new(bounds.MaxX, bounds.MaxY));
            return new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));
        }
        void Update(ScrollBar bar,double min,double max,double viewport,double value)
        {
            bar.Minimum=min;bar.Maximum=Math.Max(min,max);bar.ViewportSize=viewport;
            bar.SmallChange=16/scale;bar.LargeChange=viewport*.9;bar.Value=value;
        }
    }
    private void PanViewport(Point delta)
    {
        if(delta==default)return;
        ViewportState.PanBy(delta);ApplyViewportTransform();
    }
    private void NavigateFromScrollBar(ScrollBar bar)
    {
        if(_syncingNavigation||!double.IsFinite(bar.Value))return;
        var at=ViewportState.WorldToView(ViewportState.ScreenToWorld(default));var scale=ViewportState.EffectivePixelsPerMillimeter;
        PanViewport(bar.Orientation==Orientation.Horizontal?new Point((at.X-bar.Value)*scale,0):new Point(0,(at.Y-bar.Value)*scale));
    }
    private void OnNavigationKeyDown(object? sender,KeyEventArgs e)
    {
        if(sender is not ScrollBar bar||!bar.IsFocused||e.KeyModifiers!=KeyModifiers.None)return;
        var horizontal=bar.Orientation==Orientation.Horizontal;
        if(e.Key==(horizontal?Key.Left:Key.Up))bar.Value-=bar.SmallChange;
        else if(e.Key==(horizontal?Key.Right:Key.Down))bar.Value+=bar.SmallChange;
        else if(e.Key==Key.Home)bar.ScrollToHome();
        else if(e.Key==Key.End)bar.ScrollToEnd();
        else return; // PageUp/PageDown, track, repeat and drag stay native Avalonia.
        e.Handled=true;
    }
}
