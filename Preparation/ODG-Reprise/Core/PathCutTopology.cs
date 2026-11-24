// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Generic;
using System.Linq;
using System;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Only for the normalized, non-overlapping silhouette supplied by PathDivision.</summary>
internal static class PathCutTopology
{
    // Return original rings grouped into material components, only when their
    // boundaries already describe canonical non-overlapping filled geometry.
    // Historical crossing/overlapping contours still need the existing PathOps
    // normalization; they must not be resurrected as independent material.
    internal static ITypedPathShape[]? SourceComponents(ITypedPathShape source)
    {
        if(source.Nodes.Any(n=>n.CornerRadius>0))return null;
        var input=PathSplitCore.Prepare(new IShape[]{source});
        if(PathSplitCore.CollectIntersections(input).Intersections.Any(h=>
            h.Kind is PathIntersectionKind.Crossing or PathIntersectionKind.Overlap))return null;
        var contours=ContourGeometry.Contours(source).ToArray();
        var depths=NestingDepths(source);
        var bounds=source.GetWorldBounds();var origin=new Point(bounds.CenterX,bounds.CenterY);
        var areas=contours.Select(c=>
        {
            var nodes=c.Nodes.ToDictionary(n=>n.Id,n=>n.Position);
            var edges=c.Segments.Select(s=>
            {
                var curve=new PathArrangementGeometry.Curve(nodes[s.StartNodeId],nodes[s.EndNodeId],
                    s is PathCubicBezierSegment a?a.Control1:null,s is PathCubicBezierSegment b?b.Control2:null,"");
                return new PathArrangementGeometry.Half(0,0,0,curve,0,1);
            }).ToArray();
            return PathArrangementGeometry.CurvedArea(edges,new[]{nodes[c.Segments[0].StartNodeId]});
        }).ToArray();
        var paths=contours.Select(c=>BooleanGeometry.BuildPath(new[]{c},origin)).ToArray();
        try
        {
            var parent=Enumerable.Range(0,contours.Length).Select(i=>Enumerable.Range(0,contours.Length)
                .FirstOrDefault(j=>depths[j]==depths[i]-1&&Contains(paths[j],paths[i]),-1)).ToArray();
            if(Enumerable.Range(0,contours.Length).Any(i=>areas[i]==0||
                parent[i]>=0&&Math.Sign(areas[i])==Math.Sign(areas[parent[i]])))return null;
            return Enumerable.Range(0,contours.Length).Where(i=>depths[i]%2==0).Select(i=>
            {
                var members=new[]{i}.Concat(Enumerable.Range(0,contours.Length).Where(j=>parent[j]==i)).ToArray();
                ITypedPathShape component=members.Length==1?(ITypedPathShape)ContourGeometry.PathCopy(contours[i]):
                    new CompoundPathShape(members.Select(j=>contours[j])){FillRule=PathFillRule.NonZero};
                ContourGeometry.CopyStyle(source,component);component.VisualStyle.Shadow=source.VisualStyle.Shadow;
                return component;
            }).ToArray();
        }
        finally{foreach(var path in paths)path.Dispose();}
    }

    internal static IReadOnlySet<int> PassiveHoleContours(ITypedPathShape source, IReadOnlyList<StainedGlassPath> cuts)
    {
        if (source is not CompoundPathShape compound) return new HashSet<int>();
        // Classify the stored rings BEFORE an arrangement walks their faces. An
        // XOR hole can touch its outer ring: walking that graph first produces
        // exterior material cycles and loses the original hole's role entirely.
        var depths = NestingDepths(compound);
        var indices = Enumerable.Range(0, depths.Length).Where(i => depths[i] % 2 == 1).ToArray();
        if (cuts.Count == 0) return indices.ToHashSet();
        var sources = new IShape[] { compound }.Concat(cuts.Select(c => (IShape)c.ToPath())).ToArray();
        var contacts = PathSplitCore.CollectIntersections(PathSplitCore.Prepare(sources));
        var touched = contacts.Intersections.Where(h => h.A.SourceId != h.B.SourceId)
            .SelectMany(h => new[] { h.A, h.B }).Where(s => s.SourceId == compound.Id)
            .Select(s => s.ContourId).ToHashSet();
        return indices.Where(i => !touched.Contains(compound.Contours[i].Id)).ToHashSet();
    }

    internal static int[] NestingDepths(ITypedPathShape source)
    {
        var contours = ContourGeometry.Contours(source).ToArray();
        var bounds = source.GetWorldBounds();
        var origin = new Point(bounds.CenterX, bounds.CenterY);
        var paths = contours.Select(c => BooleanGeometry.BuildPath(new[] { c }, origin)).ToArray();
        try
        {
            return paths.Select((path, i) => paths.Where((other, j) => i != j &&
                Contains(other, path) && !Contains(path, other)).Count()).ToArray();
        }
        finally { foreach (var path in paths) path.Dispose(); }
    }

    internal static bool Contains(SKPath outer, SKPath inner)
    {
        using var outside = new SKPath();
        if (!inner.Op(outer, SKPathOp.Difference, outside))
            throw new InvalidOperationException("La hiérarchie des contours de coupe est ambiguë.");
        return outside.IsEmpty;
    }
}
