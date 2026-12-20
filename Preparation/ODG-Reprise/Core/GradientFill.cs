// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

public enum FillKind { None, Solid, LinearGradient, RadialGradient, StainedGlass }
public readonly record struct ColorStop(double Position, VectorColor Color) { internal InkKey? Key {get;init;} }

/// <summary>Immutable documentary paint. Three world-mm points define an affine
/// paint frame attached to the geometry. Linear uses local X; radial uses local
/// distance to (0,0). This preserves elliptical radial fills under affine resize.
/// Alpha belongs to stops; object opacity is deliberately independent.</summary>
public sealed class GradientFill : IEquatable<GradientFill>
{
    public FillKind Kind { get; }
    public Point Origin { get; }
    public Point End { get; }
    public Point Cross { get; }
    public IReadOnlyList<ColorStop> Stops { get; }
    public GradientFill(FillKind kind, Point origin, Point end, Point cross, IEnumerable<ColorStop> stops)
    {
        if (kind is not (FillKind.LinearGradient or FillKind.RadialGradient)) throw new ArgumentException("Type de dégradé invalide.");
        foreach (var p in new[] { origin, end, cross })
            if (!double.IsFinite(p.X) || !double.IsFinite(p.Y)) throw new ArgumentException("Repère de dégradé non fini.");
        var values = stops.ToArray();
        if (values.Length is < 2 or > 256 || values.Any(s => !double.IsFinite(s.Position) || s.Position is < 0 or > 1))
            throw new ArgumentException("Un dégradé requiert 2 à 256 stops entre 0 et 1.");
        Kind = kind; Origin = origin; End = end; Cross = cross;
        if (!double.IsFinite(Determinant) || Math.Abs(Determinant) < 1e-12) throw new ArgumentException("Le repère du dégradé est dégénéré.");
        Stops = Array.AsReadOnly(values.OrderBy(s => s.Position).ToArray()); // Stable for coincident stops.
    }
    private double Determinant => (End.X-Origin.X)*(Cross.Y-Origin.Y)-(End.Y-Origin.Y)*(Cross.X-Origin.X);
    public Point Local(Point world)
    {
        var x=world.X-Origin.X; var y=world.Y-Origin.Y;
        return new((x*(Cross.Y-Origin.Y)-y*(Cross.X-Origin.X))/Determinant,
            ((End.X-Origin.X)*y-(End.Y-Origin.Y)*x)/Determinant);
    }
    public Point World(double x, double y=0) => new(Origin.X+x*(End.X-Origin.X)+y*(Cross.X-Origin.X), Origin.Y+x*(End.Y-Origin.Y)+y*(Cross.Y-Origin.Y));
    public double Parameter(Point world) { var p=Local(world); return Kind==FillKind.LinearGradient?p.X:Math.Sqrt(p.X*p.X+p.Y*p.Y); }
    public VectorColor Sample(Point world) => SampleAt(Parameter(world));
    public VectorColor SampleAt(double position)
    {
        if(double.IsNaN(position))throw new ArgumentException("Position d'échantillonnage invalide.");
        if (position < Stops[0].Position) return Stops[0].Color;
        for (var i=1;i<Stops.Count;i++)
        {
            if (position >= Stops[i].Position) continue;
            var a=Stops[i-1]; var b=Stops[i]; var t=(position-a.Position)/(b.Position-a.Position);
            byte Mix(byte x,byte y)=>(byte)Math.Clamp(Math.Round(x+(y-x)*t,MidpointRounding.AwayFromZero),0,255);
            return new(Mix(a.Color.R,b.Color.R),Mix(a.Color.G,b.Color.G),Mix(a.Color.B,b.Color.B),Mix(a.Color.A,b.Color.A));
        }
        return Stops[^1].Color;
    }
    public GradientFill WithStops(IEnumerable<ColorStop> stops) => new(Kind,Origin,End,Cross,stops);
    public GradientFill WithFrame(Point origin,Point end,Point cross) => new(Kind,origin,end,cross,Stops);
    public GradientFill Transform(Func<Point,Point> transform) => WithFrame(transform(Origin),transform(End),transform(Cross));
    public static IReadOnlyList<ColorStop> DefaultStops(VectorColor color)=>Array.AsReadOnly(new[]{new ColorStop(0,color),
        new ColorStop(1,color.R+color.G+color.B>540?VectorColor.Black:new VectorColor(255,255,255))});
    public static GradientFill Create(IShape shape, FillKind kind)
    {
        var b=shape.GetWorldBounds(); var w=Math.Max(b.Width,.001); var h=Math.Max(b.Height,.001);
        var o=kind==FillKind.LinearGradient?new Point(b.MinX,b.CenterY):new Point(b.CenterX,b.CenterY);
        var e=new Point(o.X+w/(kind==FillKind.LinearGradient?1:2),o.Y);
        return new(kind,o,e,new(o.X,o.Y+h/2),DefaultStops(shape.VisualStyle.FillColor));
    }
    public bool Equals(GradientFill? other) => other!=null && Kind==other.Kind && Origin.Equals(other.Origin) && End.Equals(other.End) && Cross.Equals(other.Cross) && Stops.SequenceEqual(other.Stops);
    public override bool Equals(object? obj)=>obj is GradientFill g && Equals(g);
    public override int GetHashCode()=>HashCode.Combine(Kind,Origin,End,Cross);
}

/// <summary>Vector sampling, with target priority and explicit fallback to the
/// other enabled paint. Never folds global object opacity into color alpha.</summary>
public static class VectorColorSampler
{
    public static VectorColor? Sample(IShape shape, Point point, bool strokeTarget)
    {
        var style=shape.VisualStyle;
        VectorColor? fill=style.FillEnabled && (shape is VectorMasterShape master ? master.Geometry.IsClosed : shape is ITextShape || ShapeTopologyInspector.GetTopology(shape)==ShapeTopology.Closed)
            ?style.StainedGlass is { } glass ? glass.HitTest(point)?.Color : style.FillGradient?.Sample(point)??style.FillColor:null;
        VectorColor? stroke=style.Stroke.IsEnabled?style.Stroke.Color:null;
        return strokeTarget?stroke??fill:fill??stroke;
    }
}
