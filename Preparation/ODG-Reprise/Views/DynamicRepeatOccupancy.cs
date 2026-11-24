// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using OpenDarkLivery.Candidate.Core;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Views;

/// <summary>Read-only advisory analysis using the existing vector converter, stroker and PathOps.
/// Never expands documentary objects and never participates in the technical refusal policy.</summary>
internal static class DynamicRepeatOccupancy
{
    internal sealed record Result(bool Outside,bool Overlap,bool Complete,ShapeBounds Bounds);
    internal static SKMatrix Matrix(DocumentAffine m)=>new(){ScaleX=(float)m.A,SkewX=(float)m.C,TransX=(float)m.E,
        SkewY=(float)m.B,ScaleY=(float)m.D,TransY=(float)m.F,Persp2=1};
    private static void Union(SKPath result,SKPath piece)
    {if(result.IsEmpty)result.AddPath(piece);else {using var combined=new SKPath();if(!result.Op(piece,SKPathOp.Union,combined))throw new InvalidOperationException("Advisory union unavailable.");result.Reset();result.AddPath(combined);}}
    private static void Paint(SKPath result,IShape shape,DocumentAffine transform)
    {
        var path=ShapeAreaGeometry.NativePath(shape);
        using var line=new SKPath();
        foreach(var contour in ContourGeometry.Contours(path)) {using var part=PathStrokeGeometry.Centerline(contour);line.AddPath(part);}
        line.FillType=ShapeAreaGeometry.IsEvenOdd(path)?SKPathFillType.EvenOdd:SKPathFillType.Winding;
        if(shape.VisualStyle.FillEnabled){using var fill=new SKPath(line);fill.Transform(Matrix(transform));Union(result,fill);}
        var stroke=shape.VisualStyle.Stroke;
        if(stroke.IsEnabled && stroke.Width>0)
        {
            using var paint=new SKPaint {Style=SKPaintStyle.Stroke,StrokeWidth=(float)stroke.Width,StrokeCap=(SKStrokeCap)(int)stroke.Cap,
                StrokeJoin=(SKStrokeJoin)(int)stroke.LineJoin,StrokeMiter=(float)stroke.MiterLimit};
            var pattern=stroke.EffectiveDashPattern;
            using var effect=pattern.Count==0?null:SKPathEffect.CreateDash((pattern.Count%2==0?pattern:pattern.Concat(pattern)).Select(x=>(float)x).ToArray(),(float)stroke.DashOffset);
            paint.PathEffect=effect;using var outline=new SKPath();if(!paint.GetFillPath(line,outline))throw new InvalidOperationException("Advisory stroke unavailable.");outline.Transform(Matrix(transform));Union(result,outline);
        }
    }
    private static SKPath Source(DynamicArrayShape array,out bool complete)
    {
        var result=new SKPath();complete=true;
        foreach(var leaf in GroupHierarchy.VisibleLeaves(array.Source))
        {
            if(leaf.VisualStyle.Opacity<=0)continue;
            try
            {
            var m=AffineGeometry.EffectiveTransform(leaf);
            if(leaf is CompoundPathShape compound && compound.Contours.Any(c=>!c.DocumentTransform.IsIdentity)) {complete=false;continue;}
            if(leaf.VisualStyle.Shadow.Enabled || leaf.VisualStyle.StainedGlass!=null || leaf.VisualStyle.Stroke.StartMarker!=StrokeMarker.None || leaf.VisualStyle.Stroke.EndMarker!=StrokeMarker.None)
            {complete=false;continue;}
            if(leaf is ImageShape image)
            {
                // The image object's footprint is its rectangular frame, independently of alpha.
                using var frame=new SKPath();var p=image.Points.Select(m.Apply).ToArray();frame.MoveTo((float)p[0].X,(float)p[0].Y);
                foreach(var point in p.Skip(1))frame.LineTo((float)point.X,(float)point.Y);frame.Close();Union(result,frame);continue;
            }
            if(leaf is ITextShape text)
            {
                if(text.PathBinding!=null){complete=false;continue;}
                try {foreach(var outline in new TextToPathConverter(null).Convert(text))Paint(result,outline,m);}
                catch(InvalidOperationException){complete=false;}
            }
            else if(leaf is ITypedPathShape || ShapeToPathConverter.CanConvert(leaf))Paint(result,leaf,m);
            else {complete=false;}
            }
            catch(Exception e) when(e is InvalidOperationException or ArgumentException or NotSupportedException or BooleanGeometryException)
            {complete=false;}
        }
        return result;
    }
    internal static Result Analyse(DynamicArrayShape array,ShapeBounds page)
    {
        using var source=Source(array,out var complete);
        if(source.IsEmpty)return new(false,false,complete,default);
        var outer=AffineGeometry.EffectiveTransform(array);var inverse=outer.Inverse();var placement=array.CreatePlacementProvider();
        SKPath Occurrence(long i){var p=new SKPath(source);p.Transform(Matrix(outer*placement(i)*inverse));return p;}
        var entries=new List<(long Index,SKRect Bounds)>();SKRect? bounds=null;
        for(long i=0;i<array.Parameters.Occurrences;i++) {using var p=Occurrence(i);var b=p.TightBounds;entries.Add((i,b));bounds=bounds is {} old?SKRect.Union(old,b):b;}
        var all=bounds!.Value;var outside=(all.Left<page.MinX-GeometryConstants.Tolerance || all.Top<page.MinY-GeometryConstants.Tolerance ||
            all.Right>page.MaxX+GeometryConstants.Tolerance || all.Bottom>page.MaxY+GeometryConstants.Tolerance);
        // Sweep the instance bounds first; only actual candidate pairs invoke the existing PathOps.
        entries.Sort((a,b)=>a.Bounds.Left.CompareTo(b.Bounds.Left));var overlap=false;
        for(var i=0;i<entries.Count&&!overlap;i++)
        for(var j=i+1;j<entries.Count && entries[j].Bounds.Left<entries[i].Bounds.Right;j++)
        {
            var a=entries[i];var b=entries[j];
            if(b.Bounds.Top>=a.Bounds.Bottom || b.Bounds.Bottom<=a.Bounds.Top)continue;
            using var first=Occurrence(a.Index);using var second=Occurrence(b.Index);using var intersection=new SKPath();
            if(!first.Op(second,SKPathOp.Intersect,intersection)){complete=false;continue;}
            if(!intersection.IsEmpty)
            {
                // Contacts alone have no filled region; use the existing area reader/integral.
                try {if(BooleanGeometry.ReadResult(intersection,new(0,0),array.Source) is ITypedPathShape path)
                    overlap=BooleanGeometry.FilledArea(path)>GeometryConstants.Tolerance*GeometryConstants.Tolerance;}
                catch(BooleanGeometryException){complete=false;}
            }
            if(overlap)break;
        }
        return new(outside,overlap,complete,new(all.Left,all.Top,all.Right,all.Bottom));
    }
    internal static bool CanAdjustRadius(DynamicArrayShape array)
    {
        var s=array.Source;var p=array.Parameters;
        if(p.Mode!=DynamicRepeatMode.Circular || s is IGroupShape || !s.VisualStyle.FillEnabled || s.VisualStyle.Shadow.Enabled || s.VisualStyle.StainedGlass!=null ||
            s.VisualStyle.Stroke.IsEnabled || s.DocumentTransform.A!=1 || s.DocumentTransform.D!=1 || s.DocumentTransform.B!=0 || s.DocumentTransform.C!=0 ||
            s.Type is not (ShapeType.Rectangle or ShapeType.Circle) || s is IRoundedPolygonShape rounded && rounded.RoundedGeometry.Corners.Any(c=>c.Radius>0))return false;
        var b=array.SourceBounds;var first=array.CirclePosition(0);
        return (s.Type!=ShapeType.Circle || Math.Abs(b.Width-b.Height)<GeometryConstants.Tolerance) &&
            Math.Abs(b.CenterX-first.X)<GeometryConstants.Tolerance && Math.Abs(b.CenterY-first.Y)<GeometryConstants.Tolerance;
    }
    internal static double MinimumRadius(DynamicArrayShape array)
    {
        if(!CanAdjustRadius(array))throw new InvalidOperationException("Unsupported exact radius adjustment.");
        var p=array.Parameters;var b=array.SourceBounds;var radius=0d;
        if(p.InstanceCount<=1)return 0;
        if(array.Source.Type==ShapeType.Circle)
        {
            var step=p.TotalAngle==360?360d/p.InstanceCount:Math.Min(p.TotalAngle/(p.InstanceCount-1),360-p.TotalAngle);
            return b.Width/(2*Math.Sin(step*Math.PI/360));
        }
        var vertices=array.Source.Points.Select(array.Source.DocumentTransform.Apply).Select(v=>new Core.Point(v.X-b.CenterX,v.Y-b.CenterY)).ToArray();
        var oriented=Enumerable.Range(0,p.InstanceCount).Select(i=>vertices.Select(DocumentAffine.Rotation(p.FollowRotation?DynamicArrayShape.InstanceAngle(p,i):0).Apply).ToArray()).ToArray();
        var positions=Enumerable.Range(0,p.InstanceCount).Select(i=>{var angle=(p.StartAngle+DynamicArrayShape.InstanceAngle(p,i))*Math.PI/180;return new Core.Point(Math.Cos(angle),Math.Sin(angle));}).ToArray();
        var diameterSquared=b.Width*b.Width+b.Height*b.Height;
        for(var i=0;i<(p.FollowRotation?1:p.InstanceCount);i++)for(var j=i+1;j<p.InstanceCount;j++)
        {
            var delta=new Core.Point(positions[i].X-positions[j].X,positions[i].Y-positions[j].Y);
            if((delta.X*delta.X+delta.Y*delta.Y)*radius*radius>=diameterSquared)continue;
            var vi=oriented[i];var vj=oriented[j];
            var pair=double.PositiveInfinity;
            foreach(var v in new[]{vi,vj})for(var k=0;k<4;k++)
            {
                var edge=new Core.Point(v[(k+1)%4].X-v[k].X,v[(k+1)%4].Y-v[k].Y);var axis=new Core.Point(-edge.Y,edge.X);
                double Dot(Core.Point point)=>point.X*axis.X+point.Y*axis.Y;
                var distance=Math.Abs(Dot(delta));if(distance<GeometryConstants.Tolerance)continue;
                var extent=Math.Max(vi.Max(Dot)-vj.Min(Dot),vj.Max(Dot)-vi.Min(Dot));pair=Math.Min(pair,extent/distance);
            }
            radius=Math.Max(radius,pair);
        }
        return radius;
    }
}
