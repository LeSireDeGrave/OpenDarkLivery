using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Media;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Views;

// Own only the transient path visuals; refreshing them leaves document controls intact.
internal sealed class PathInteractionVisuals
{
    private readonly List<Control> _controls = new();
    private readonly List<Control> _next = new();
    private readonly Dictionary<object, Avalonia.Controls.Shapes.Ellipse> _markers = new();
    private readonly HashSet<Control> _owned = new();
    private readonly MarkerBatch _batch = new();
    private readonly List<MarkerDrawing> _batchNext = new();
    internal readonly record struct MarkerDrawing(Point Center, double Diameter, IBrush Fill, IBrush Stroke, double Thickness);
    internal void AddMarker(MarkerDrawing marker)
    { if (_batchNext.Count == 0) _next.Add(_batch); _batchNext.Add(marker); }
    internal bool Owns(Control control) => _owned.Contains(control);

    public Avalonia.Controls.Shapes.Ellipse Marker(object key)
    {
        if (_markers.TryGetValue(key, out var marker)) return marker;
        InteractionPerformance.Count("PathOverlay.MarkersCreated");
        return _markers[key] = new() { IsHitTestVisible = false };
    }

    public void Add(Control control) => _next.Add(control);

    public void Refresh(Canvas canvas, Action draw)
    {
        using var timing = InteractionPerformance.Measure("PathOverlay.Refresh");
        var first = _controls.Count > 0 ? canvas.Children.IndexOf(_controls[0]) : -1;
        _next.Clear();
        _batchNext.Clear();
        var start = canvas.Children.Count;
        draw();
        _batch.Update(_batchNext);
        if (_batchNext.Count == 0 && _batchNext.Capacity > 128) _batchNext.TrimExcess();
        // Also retain the original callback contract for callers that append
        // directly to the canvas instead of staging reusable controls with Add.
        _next.AddRange(canvas.Children.Skip(start));
        var keep = _next.ToHashSet();
        foreach (var control in _controls)
            if (!keep.Contains(control)) canvas.Children.Remove(control);
        foreach (var key in _markers.Where(pair => !keep.Contains(pair.Value)).Select(pair => pair.Key).ToArray())
            _markers.Remove(key);
        first = first < 0 ? start : Math.Min(first, canvas.Children.Count);
        foreach (var control in _next)
        {
            if (first < canvas.Children.Count && canvas.Children[first] == control) { first++; continue; }
            canvas.Children.Remove(control);
            canvas.Children.Insert(first++, control);
        }
        _controls.Clear(); _controls.AddRange(_next);
        _owned.Clear();_owned.UnionWith(_controls);
    }

    // Dense markers share one retained drawing control; hit testing stays canonical.
    private sealed class MarkerBatch : Control
    {
        private MarkerDrawing[] _items = Array.Empty<MarkerDrawing>();
        private readonly Dictionary<(IBrush Brush,double Thickness),Pen> _pens = new();
        private double _x, _y;
        internal MarkerBatch() => IsHitTestVisible = false;
        internal void Update(List<MarkerDrawing> items)
        {
            if (SameItems(items)) return;
            _items = items.ToArray();
            _pens.Clear();
            if (_items.Length == 0) { InvalidateVisual(); return; }
            double minX=double.PositiveInfinity,minY=minX,maxX=double.NegativeInfinity,maxY=maxX;
            foreach (var item in _items)
            {
                var r = (item.Diameter + item.Thickness) / 2;
                minX=Math.Min(minX,item.Center.X-r); minY=Math.Min(minY,item.Center.Y-r);
                maxX=Math.Max(maxX,item.Center.X+r); maxY=Math.Max(maxY,item.Center.Y+r);
            }
            _x=minX; _y=minY; Width=maxX-minX; Height=maxY-minY;
            Canvas.SetLeft(this,minX); Canvas.SetTop(this,minY);
            InteractionPerformance.Count("PathOverlay.BatchInvalidations");
            InvalidateVisual();
        }
        private bool SameItems(List<MarkerDrawing> items)
        {
            if(items.Count!=_items.Length)return false;
            for(var i=0;i<items.Count;i++)
            {
                var a=items[i];var b=_items[i];
                if(!a.Center.X.Equals(b.Center.X)||!a.Center.Y.Equals(b.Center.Y)||!a.Diameter.Equals(b.Diameter)||
                    !Equals(a.Fill,b.Fill)||!Equals(a.Stroke,b.Stroke)||!a.Thickness.Equals(b.Thickness))return false;
            }
            return true;
        }
        public override void Render(DrawingContext context)
        {
            using var timing = InteractionPerformance.Measure("PathOverlay.BatchRender");
            foreach (var item in _items)
            {
                var radius = Math.Max(0, (item.Diameter-item.Thickness)/2);
                var key = (item.Stroke,item.Thickness);
                if (!_pens.TryGetValue(key,out var pen)) _pens[key] = pen = new Pen(item.Stroke,item.Thickness);
                context.DrawEllipse(item.Fill,pen,new Avalonia.Point(item.Center.X-_x,item.Center.Y-_y),radius,radius);
            }
            InteractionPerformance.Count("PathOverlay.BatchMarkers",_items.Length);
        }
    }

    public static void PlaceMarker(Control marker, Point center, double screenDiameter, double scale)
    {
        var diameter = EditingInteractionMetrics.ToWorldUnits(screenDiameter, scale);
        marker.Width = marker.Height = diameter;
        Canvas.SetLeft(marker, center.X - diameter / 2);
        Canvas.SetTop(marker, center.Y - diameter / 2);
    }
}
