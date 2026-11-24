// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Tracks canonical regeneration of parametric geometry. Corresponding
/// vertices define its affine change; a topology change deliberately rebases the
/// paint to the new bounds. Ordinary path transforms use their exact transform.</summary>
internal sealed class GradientGeometry : IDisposable
{
    private readonly IShape _shape;
    private readonly GradientFill? _paint;
    private readonly StainedGlassFill? _glass;
    private readonly Point[] _before;
    private GradientGeometry(IShape shape) { _shape=shape; _paint=shape.VisualStyle.FillGradient; _glass=shape.VisualStyle.StainedGlass; _before=shape.Points.ToArray(); }
    public static IDisposable? Track(IShape shape)=>(shape.VisualStyle.FillGradient==null && shape.VisualStyle.StainedGlass==null) || shape.Points.Count<2?null:new GradientGeometry(shape);
    public void Dispose()
    {
        var after=_shape.Points;
        if (after.Count<2 || _before.SequenceEqual(after)) return;
        var a=0; var b=Enumerable.Range(1,_before.Length-1).MaxBy(i=>_before[0].DistanceTo(_before[i]));
        double Area(int i)=>(_before[b].X-_before[a].X)*(_before[i].Y-_before[a].Y)-(_before[b].Y-_before[a].Y)*(_before[i].X-_before[a].X);
        var c=Enumerable.Range(0,_before.Length).MaxBy(i=>Math.Abs(Area(i)));
        if (_before.Length==after.Count && Math.Abs(Area(c))>1e-10)
        {
            var oldFrame=new GradientFill(FillKind.LinearGradient,_before[a],_before[b],_before[c],_paint?.Stops??GradientFill.DefaultStops(VectorColor.Black));
            var newFrame=new GradientFill(FillKind.LinearGradient,after[a],after[b],after[c],_paint?.Stops??GradientFill.DefaultStops(VectorColor.Black));
            Point Map(Point p) {var local=oldFrame.Local(p);return newFrame.World(local.X,local.Y);}
            _shape.VisualStyle.FillGradient=_paint?.Transform(Map);
            _shape.VisualStyle.StainedGlass=_glass?.Transform(Map);
        }
        else
        {
            var minX=_before.Min(p=>p.X);var minY=_before.Min(p=>p.Y);
            var w=_before.Max(p=>p.X)-minX;var h=_before.Max(p=>p.Y)-minY;
            var bounds=_shape.GetWorldBounds();
            if(w>1e-10 && h>1e-10 && bounds.Width>1e-10 && bounds.Height>1e-10)
                {
                Point Map(Point p)=>new(bounds.MinX+(p.X-minX)*bounds.Width/w,bounds.MinY+(p.Y-minY)*bounds.Height/h);
                _shape.VisualStyle.FillGradient=_paint?.Transform(Map);
                _shape.VisualStyle.StainedGlass=_glass?.Transform(Map);
            }
        }
    }
}
