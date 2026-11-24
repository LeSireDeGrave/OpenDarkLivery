// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using OpenDarkLivery.Candidate.Core.Persistence;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Geometry-only adapter. Pixels and persistent pieces are untouched during preview.</summary>
internal static class RasterSmartCut
{
    internal static IShape NativeRegion(ImageShape image)
    {
        var path = LocalRegion(image);
        ReflectionGeometry.TransformPath(path, image.PixelPlacement.Apply);
        ((IShape)path).VisualStyle.Stroke.IsEnabled = false;
        return (IShape)path;
    }
    private static ITypedPathShape LocalRegion(ImageShape image) => image.Clip is { } clip
            ? (ITypedPathShape)new DocumentNodeMapper().FromData(new() { Path = clip.ToData() })
            : new PathShape(new[] { new Point(0,0), new Point(1,0), new Point(1,1), new Point(0,1) }, true);

    internal static SmartCutPlan Calculate(SmartCutSession session, IReadOnlyList<SmartCutSource> sources, SmartCutMode mode)
    {
        // An image is always the target, never the cutter, regardless of selection order.
        if (sources.Count != 2 || sources.Count(s => s.Original is ImageShape) != 1)
            throw new SmartCutRefusal(mode == SmartCutMode.Shape ? "SmartCut.ShapeSelection" : "SmartCut.PathSelection");
        var target = sources.Single(s => s.Original is ImageShape);
        var cutter = sources.Single(s => s != target);
        var image = (ImageShape)target.Original;
        var localCutter = (ITypedPathShape)ContourGeometry.PathCopy((ITypedPathShape)cutter.Copy);
        ReflectionGeometry.TransformPath(localCutter, ((target.World * image.PixelPlacement).Inverse() * cutter.World).Apply);
        IShape[] regions;
        if (mode == SmartCutMode.Path)
        {
            if (!PathDivision.IsBlade(cutter.Copy)) throw new SmartCutRefusal("SmartCut.PathSelection");
            var localSource = (IShape)LocalRegion(image); localSource.VisualStyle.Stroke.IsEnabled = false;
            regions = PathDivision.Calculate(localSource, (IShape)localCutter).ToArray();
        }
        else
        {
            if (mode != SmartCutMode.Shape || !PathDivision.IsTarget(cutter.Copy))
                throw new SmartCutRefusal("SmartCut.ShapeSelection");
            // PathOps works on local geometry only; alpha never participates in topology.
            using var source = image.Clip?.BuildPath() ?? UnitRectangle();
            using var blade = BooleanGeometry.BuildPath(ContourGeometry.Contours(localCutter), new(0,0));
            if (ShapeAreaGeometry.IsEvenOdd(cutter.Copy)) blade.FillType = SKPathFillType.EvenOdd;
            using var inside = new SKPath(); using var outside = new SKPath();
            if (!source.Op(blade, SKPathOp.Intersect, inside) || !source.Op(blade, SKPathOp.Difference, outside))
                throw new SmartCutRefusal("SmartCut.Ambiguous");
            if (inside.IsEmpty) throw new SmartCutRefusal("SmartCut.NoEffect");
            // A covering cutter produces one useful side, never an empty remainder.
            regions = (outside.IsEmpty ? new[] { inside } : new[] { inside, outside }).Select(p => BooleanGeometry.ReadResult(p, new(0,0), target.Copy)
                ?? throw new SmartCutRefusal("SmartCut.NoEffect")).ToArray();
        }
        if (regions.Length == 0 || mode == SmartCutMode.Path && regions.Length < 2) throw new SmartCutRefusal("SmartCut.NoEffect");
        var previews = regions.Select(region => ContourGeometry.PathCopy((ITypedPathShape)region)).ToArray();
        foreach (var region in previews)
        {
            ReflectionGeometry.TransformPath((ITypedPathShape)region, image.PixelPlacement.Apply);
            region.DocumentTransform = image.DocumentTransform;
            region.VisualStyle.Stroke.IsEnabled = false;
        }
        return new(session, new[] { new SmartCutReplacement(target, previews, Raster: true, RasterRegions: regions.Cast<ITypedPathShape>().ToArray()) });
    }

    private static SKPath UnitRectangle() { var path = new SKPath(); path.AddRect(new(0,0,1,1)); return path; }

    internal static SmartCutPlan CalculateGestures(SmartCutSession transaction,SmartCutSource target,IReadOnlyList<PathShape> gestures)
    {
        var image=(ImageShape)target.Original;
        var source=(IShape)LocalRegion(image);
        var toLocal=(target.World*image.PixelPlacement).Inverse();
        var boundaries=gestures.Select(g=>
        {
            var copy=(ITypedPathShape)ContourGeometry.PathCopy(g);
            ReflectionGeometry.TransformPath(copy,toLocal.Apply);
            return StainedGlassPath.FromPath(copy,g.Id);
        }).ToArray();
        // One arrangement of the original source and all boundaries. Never feed
        // a previous preview/reconstructed mask back into the next calculation.
        var partition=StainedGlassGeometry.CalculateCutPartition(source,boundaries);
        var original=StainedGlassGeometry.CalculateCutPartition(source,Array.Empty<StainedGlassPath>());
        if(partition.Regions.Count<=original.Regions.Count)throw new SmartCutRefusal("SmartCut.NoEffect");
        var regions=partition.Regions.Select(r=>r.ToPath()).ToArray();
        var previews=regions.Select(r=>ContourGeometry.PathCopy(r)).ToArray();
        foreach(var p in previews)
        {
            ReflectionGeometry.TransformPath((ITypedPathShape)p,image.PixelPlacement.Apply);
            p.DocumentTransform=image.DocumentTransform;p.VisualStyle.Stroke.IsEnabled=false;
        }
        return new(transaction,new[]{new SmartCutReplacement(target,previews,Raster:true,RasterRegions:regions)});
    }

    internal static SmartCutReplacement Materialize(SmartCutReplacement replacement)
    {
        if (!replacement.Raster) return replacement;
        var source = (ImageShape)replacement.Source.Original;
        var regions = replacement.RasterRegions!;
        var pieces = regions.Select(region =>
        {
            // All-cover retains the exact existing mask, including the absence of an
            // outer clip: adding rectangle antialiasing would change transformed edges.
            var mask = regions.Count == 1 ? source.Clip : new RasterClip(region);
            var piece = (ImageShape)source.Clone(); piece.SetClip(mask);
            return (IShape)piece;
        }).ToArray();
        return replacement with { Pieces = pieces, Raster = false, RasterRegions = null };
    }
}
