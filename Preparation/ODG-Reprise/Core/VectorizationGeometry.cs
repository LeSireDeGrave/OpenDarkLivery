// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Exact tracing output, before documentary names, caches and compound
/// clones. Preview and final materialization consume the same nodes/segments.</summary>
internal sealed record VectorizationGeometry(VectorizationGeometry.Region[] Regions)
{
    internal readonly record struct Segment(int Start,int End,Point Control1=default,Point Control2=default,bool Cubic=false);
    internal sealed record Contour(Point[] Points,Segment[] Segments);
    internal sealed record Region(Contour[] Contours,VectorColor Color);
    internal IShape Materialize(CancellationToken token)
    {
        var paths=new List<IShape>();
        foreach(var region in Regions)
        {
            token.ThrowIfCancellationRequested();
            var contours=new List<ITypedPathShape>();
            foreach(var contour in region.Contours)
            {
                token.ThrowIfCancellationRequested();
                var nodes=contour.Points.Select(p=>new PathNode(p)).ToArray();
                var segments=contour.Segments.Select(s=>s.Cubic
                    ? (IPathSegment)new PathCubicBezierSegment(Guid.NewGuid(),nodes[s.Start].Id,nodes[s.End].Id,s.Control1,s.Control2)
                    : new PathLineSegment(Guid.NewGuid(),nodes[s.Start].Id,nodes[s.End].Id));
                contours.Add(new PathShape(nodes,segments,true,new StrokeStyle{IsEnabled=false}));
            }
            IShape shape=contours.Count==1?(IShape)contours[0]:new CompoundPathShape(contours){FillRule=PathFillRule.EvenOdd};
            shape.VisualStyle.FillEnabled=true;shape.VisualStyle.FillColor=region.Color;shape.VisualStyle.Stroke.IsEnabled=false;
            paths.Add(shape);
        }
        token.ThrowIfCancellationRequested();
        return paths.Count==1?paths[0]:new GroupShape(paths);
    }
}
