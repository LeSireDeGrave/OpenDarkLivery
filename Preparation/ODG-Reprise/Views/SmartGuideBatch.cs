// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Views;

// Dense guide feedback is one visual; every detected line keeps its own dash and emphasis.
internal sealed class SmartGuideBatch : Control
{
    internal readonly record struct Segment(Avalonia.Point Start, Avalonia.Point End, double Thickness, double Opacity);
    private IBrush _brush = Brushes.Transparent;
    private (StreamGeometry Geometry, double Thickness, double Opacity)[] _geometry = Array.Empty<(StreamGeometry,double,double)>();
    internal void Update(IReadOnlyList<Segment> segments, IBrush brush, Size size)
    {
        _brush = brush; Width = size.Width; Height = size.Height;
        // Dense secondary feedback is coalesced at the existing screen interaction
        // tolerance. Keep exact representative coordinates and the primary axis.
        // All reference axes still participate in detection; no snap is quantized.
        var cell = EditingInteractionMetrics.ScreenHitTolerancePx;
        var visible = segments.DistinctBy(s => (Math.Round(s.Start.X/cell),Math.Round(s.Start.Y/cell),
            Math.Round(s.End.X/cell),Math.Round(s.End.Y/cell),s.Thickness,s.Opacity)).ToArray();
        InteractionPerformance.Count("PathGuides.VisibleStrokes",visible.Length);
        _geometry = visible.GroupBy(s => (s.Thickness,s.Opacity)).Select(group =>
        {
            var geometry = new StreamGeometry();
            using (var context = geometry.Open())
                foreach (var segment in group)
                {
                    context.BeginFigure(segment.Start, false);
                    context.LineTo(segment.End);
                    context.EndFigure(false);
                }
            return (geometry,group.Key.Thickness,group.Key.Opacity);
        }).ToArray();
        IsHitTestVisible = false; InvalidateVisual();
    }
    public override void Render(DrawingContext context)
    {
        using var timing = InteractionPerformance.Measure("PathGuides.BatchRender");
        var thin = new Pen(_brush, 1, new DashStyle(new[] { 3d, 3d }, 0));
        var thick = new Pen(_brush, 2, new DashStyle(new[] { 3d, 3d }, 0));
        foreach (var group in _geometry)
        {
            using var opacity = context.PushOpacity(group.Opacity);
            context.DrawGeometry(null,group.Thickness == 2 ? thick : thin,group.Geometry);
        }
    }

    // Linear projections reach their extrema on the convex hull. No path geometry is changed.
    internal static Core.Point[] ProjectionHull(IEnumerable<Core.Point> source)
    {
        var points = source.Distinct().OrderBy(p => p.X).ThenBy(p => p.Y).ToArray();
        if (points.Length < 3) return points;
        var hull = new List<Core.Point>();
        double Cross(Core.Point a, Core.Point b, Core.Point c) => (b.X-a.X)*(c.Y-a.Y)-(b.Y-a.Y)*(c.X-a.X);
        foreach (var point in points)
        {
            while (hull.Count >= 2 && Cross(hull[^2],hull[^1],point) <= 0) hull.RemoveAt(hull.Count-1);
            hull.Add(point);
        }
        var lower = hull.Count;
        for (var i = points.Length-2; i >= 0; i--)
        {
            while (hull.Count > lower && Cross(hull[^2],hull[^1],points[i]) <= 0) hull.RemoveAt(hull.Count-1);
            hull.Add(points[i]);
        }
        hull.RemoveAt(hull.Count-1);
        return hull.ToArray();
    }
}
