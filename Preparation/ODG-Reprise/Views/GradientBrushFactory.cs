// SPDX-License-Identifier: GPL-3.0-or-later
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Media;
using OpenDarkLivery.Candidate.Core;
using WorldPoint=OpenDarkLivery.Candidate.Core.Point;

namespace OpenDarkLivery.Candidate.Views;

internal static class GradientBrushFactory
{
    private sealed class Entry { public Matrix Matrix; public IBrush? Brush; }
    private static readonly ConditionalWeakTable<GradientFill,Entry> Cache=new();
    public static IBrush Create(GradientFill paint, Rect bounds, System.Func<WorldPoint,WorldPoint>? toLocal=null)
    {
        var o=toLocal?.Invoke(paint.Origin)??paint.Origin;
        var e=toLocal?.Invoke(paint.End)??paint.End;
        var c=toLocal?.Invoke(paint.Cross)??paint.Cross;
        // Absolute gradient coordinates already belong to the drawing geometry.
        // Subtracting its bounds shifts world-coordinate Paths a second time.
        var matrix=new Matrix(e.X-o.X,e.Y-o.Y,c.X-o.X,c.Y-o.Y,o.X,o.Y);
        var entry=Cache.GetOrCreateValue(paint);
        if(entry.Brush!=null && entry.Matrix==matrix)return entry.Brush;
        entry.Matrix=matrix;return entry.Brush=Build(paint, new MatrixTransform(matrix)).ToImmutable();
    }
    internal static IBrush CreateTransformed(GradientFill paint, Transform transform)
    {
        var o=paint.Origin; var e=paint.End; var c=paint.Cross;
        var frame = new MatrixTransform(new Matrix(e.X-o.X,e.Y-o.Y,c.X-o.X,c.Y-o.Y,o.X,o.Y));
        var group = new TransformGroup(); group.Children.Add(frame); group.Children.Add(transform);
        return Build(paint, group);
    }
    private static GradientBrush Build(GradientFill paint, Transform transform)
    {
        GradientBrush brush=paint.Kind==FillKind.LinearGradient
            ?new LinearGradientBrush { StartPoint=new(0,0,RelativeUnit.Absolute),EndPoint=new(1,0,RelativeUnit.Absolute) }
            :new RadialGradientBrush { Center=new(0,0,RelativeUnit.Absolute),GradientOrigin=new(0,0,RelativeUnit.Absolute),RadiusX=new(1,RelativeUnit.Absolute),RadiusY=new(1,RelativeUnit.Absolute) };
        brush.TransformOrigin=new(0,0,RelativeUnit.Absolute);brush.Transform=transform;
        foreach(var stop in paint.Stops)brush.GradientStops.Add(new GradientStop(Color.FromArgb(stop.Color.A,stop.Color.R,stop.Color.G,stop.Color.B),stop.Position));
        return brush;
    }
    public static WorldPoint TextLocal(ITextShape text,WorldPoint p)
    {
        var v=ReflectionGeometry.RotateVector(new(p.X-text.PositionX,p.Y-text.PositionY),-ReflectionGeometry.VisualRotation(text));
        return new(v.X/text.ScaleX+text.Width/text.ScaleX/2,v.Y/(text.ScaleY*(text.Reflection.FlipY?-1:1))+text.Height/text.ScaleY/2);
    }
}
