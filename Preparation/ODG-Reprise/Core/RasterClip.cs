// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using OpenDarkLivery.Candidate.Core.Persistence;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Immutable local vector geometry. Never exposes its mutable canonical Path.</summary>
internal sealed class RasterClip
{
    private readonly ITypedPathShape _path;
    internal RasterClip(ITypedPathShape path)
    {
        if(!path.IsClosed || ContourGeometry.Contours(path).Any(c=>!c.IsClosed))
            throw new ArgumentException("A raster clip must be closed.");
        if(!((IShape)path).DocumentTransform.IsIdentity || ContourGeometry.Contours(path).Any(c=>!((IShape)c).DocumentTransform.IsIdentity))
            throw new ArgumentException("Raster clips require normalized local geometry.");
        var mapper=new DocumentNodeMapper();
        _path=(ITypedPathShape)mapper.FromData(mapper.ToData((IShape)path));
        ((IShape)_path).DocumentTransform=DocumentAffine.Identity;
        ((IShape)_path).VisualStyle.Stroke.IsEnabled=false;
        var data=new DocumentNodeMapper().ToData((IShape)_path).Path!;
        PersistenceValidation.ValidateRasterClip(data);
        var b=((IShape)_path).GetWorldBounds();
        if(b.MinX < -GeometryConstants.Tolerance || b.MinY < -GeometryConstants.Tolerance ||
            b.MaxX > 1+GeometryConstants.Tolerance || b.MaxY > 1+GeometryConstants.Tolerance)
            throw new ArgumentException("Raster clips must stay in the normalized image rectangle.");
        using var geometry=BuildPath();using var full=new SKPath();full.AddRect(new(0,0,1,1));using var filled=new SKPath();
        if(!geometry.Op(full,SKPathOp.Intersect,filled)||filled.IsEmpty)
            throw new ArgumentException("Raster clips must contain a nonempty region.");
    }
    internal PathShapeData ToData() => new DocumentNodeMapper().ToData((IShape)_path).Path!;
    internal static RasterClip? IntersectCrop(RasterClip? clip,ImageCrop? crop)
    {
        if(crop is null)return clip;
        using var rect=new SKPath();rect.AddRect(new((float)crop.Left,(float)crop.Top,(float)crop.Right,(float)crop.Bottom));
        using var source=clip?.BuildPath() ?? new SKPath(rect);
        using var result=new SKPath();
        if(!source.Op(rect,SKPathOp.Intersect,result)||result.IsEmpty)
            throw new ArgumentException("Le recadrage ne contient aucune partie de l'image.");
        var template=new PathShape(new[]{new Point(0,0),new Point(1,0),new Point(1,1),new Point(0,1)},true);
        var path=BooleanGeometry.ReadResult(result,new(0,0),template) as ITypedPathShape
            ?? throw new ArgumentException("Recadrage vide.");
        return new RasterClip(path);
    }
    internal bool IsEvenOdd => _path is CompoundPathShape {FillRule:PathFillRule.EvenOdd};
    internal static RasterClip FromData(PathShapeData data) => new((ITypedPathShape)new DocumentNodeMapper().FromData(new(){Path=data}));
    internal SKPath BuildPath()
    {
        var result=new SKPath{FillType=_path is CompoundPathShape {FillRule:PathFillRule.EvenOdd}?SKPathFillType.EvenOdd:SKPathFillType.Winding};
        foreach(var c in ContourGeometry.Contours(_path)) { using var part=PathStrokeGeometry.Centerline(c);result.AddPath(part); }
        return result;
    }
    internal ShapeBounds Bounds(DocumentAffine placement)
    {
        var copy=(ITypedPathShape)ContourGeometry.PathCopy(_path);
        ((IShape)copy).VisualStyle.Stroke.IsEnabled=false;
        ((IShape)copy).DocumentTransform=placement;
        return ((IShape)copy).GetWorldBounds();
    }
    internal bool Contains(Point normalized, double tolerance)
    {
        using var path=BuildPath();
        if(path.Contains((float)normalized.X,(float)normalized.Y))return true;
        var copy=(IShape)ContourGeometry.PathCopy(_path);copy.VisualStyle.FillEnabled=true;copy.VisualStyle.Stroke.IsEnabled=false;
        return ShapeHitTester.HitTest(copy,normalized,tolerance);
    }
    internal double DistanceTo(Point normalized)
    {
        var copy=(IShape)ContourGeometry.PathCopy(_path);copy.VisualStyle.FillEnabled=true;copy.VisualStyle.Stroke.IsEnabled=false;
        return ShapeHitTester.DistanceTo(copy,normalized);
    }
}

/// <summary>Transient paint decisions, independent of persistent masks and object selection.</summary>
internal sealed record RasterPaintRegion(bool Skip, string? PathData, bool EvenOdd=false);
internal static class RasterComposition
{
    internal static System.Collections.Generic.Dictionary<IShape,RasterPaintRegion> Plan(System.Collections.Generic.IReadOnlyList<IShape?> shapes)
    {
        var result=new System.Collections.Generic.Dictionary<IShape,RasterPaintRegion>();
        for(var i=0;i<shapes.Count;i++)
        {
            if(shapes[i] is not ImageShape {Clip:not null} first || first.AvailablePixels is null || !first.IsVisible || first.VisualStyle.Shadow.Enabled)continue;
            using var union=first.Clip.BuildPath();
            var end=i+1;
            for(;end<shapes.Count;end++)
            {
                if(shapes[end] is not ImageShape {Clip:not null} next || !next.IsVisible || next.VisualStyle.Shadow.Enabled ||
                    !ReferenceEquals(first.AvailablePixels,next.AvailablePixels) || first.Sampling!=next.Sampling || first.PixelPlacement!=next.PixelPlacement ||
                    AffineGeometry.EffectiveTransform(first)!=AffineGeometry.EffectiveTransform(next) ||
                    !ReferenceEquals(AffineGeometry.Parent(first),AffineGeometry.Parent(next)) ||
                    first.VisualStyle.Opacity!=next.VisualStyle.Opacity || first.VisibleAdjustments!=next.VisibleAdjustments)break;
                using var path=next.Clip.BuildPath();using var intersection=new SKPath();
                if(!union.Op(path,SKPathOp.Intersect,intersection)||!intersection.IsEmpty)break;
                using var combined=new SKPath();if(!union.Op(path,SKPathOp.Union,combined))break;
                union.Reset();union.AddPath(combined);union.FillType=combined.FillType;
            }
            if(end==i+1)continue;
            using var full=new SKPath();full.AddRect(new(0,0,1,1));using var xor=new SKPath();
            var complete=union.Op(full,SKPathOp.Xor,xor)&&xor.IsEmpty;
            result[first]=new(false,complete?null:union.ToSvgPathData(),union.FillType==SKPathFillType.EvenOdd);
            for(var j=i+1;j<end;j++)result[shapes[j]!]=new(true,null);
            i=end-1;
        }
        return result;
    }
}
