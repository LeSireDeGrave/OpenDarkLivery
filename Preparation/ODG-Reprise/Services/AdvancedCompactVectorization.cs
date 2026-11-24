// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Threading;
using OpenDarkLivery.Candidate.Core;
using F=OpenDark.VectorCore.Fitting;
using T=OpenDark.VectorCore.Topology;

namespace OpenDarkLivery.Candidate.Services;

internal static class AdvancedCompactVectorization
{
    internal const string Profile="vectorcore-advanced-compact/1";
    internal static bool Available=>
#if ODG_ADVANCED_COMPACT
        true;
#else
        false;
#endif
    internal static bool IsGeneric(string? profile)=>profile==AdvancedGenericVectorization.Profile||profile==Profile;
    internal static VectorizationResult FromGraph(T.BoundaryGraph graph,F.AdvancedFittingOptions limits,bool complementary,
        DocumentAffine placement,CancellationToken token)
    {
#if ODG_ADVANCED_COMPACT
        // Qualified Core algorithms/options are reused as-is. No distance receipt is invented.
        var fitted=F.BoundaryFitter.FitAdvancedExperimental(graph,new(limits),token);
        if(!fitted.IsSuccess)throw new VectorizationException("Advanced optimisé / génération : "+string.Join("; ",fitted.Diagnostics.Select(d=>d.Message)));
        var compact=F.BoundaryFitter.CompactExperimental(fitted.Candidate!,new(limits),token);
        if(!compact.IsSuccess)throw new VectorizationException("Advanced optimisé / compactage : "+string.Join("; ",compact.Diagnostics.Select(d=>d.Message)));
        var svg=F.ExperimentalSvgExporter.Create(compact.Candidate!,new(opaqueTwoColorComplement:complementary),token);
        return FromSvg(svg.Svg,graph.Width,graph.Height,placement,token);
#else
        throw new VectorizationException("Le Core optimisé qualifié n’est pas disponible dans cette compilation.");
#endif
    }
    // Consume the qualified packaging in memory using the existing parser: no file round trip,
    // duplicate packet algorithm or regenerated fit. Grid coordinates are mapped only once.
    internal static VectorizationResult FromSvg(string svg,int width,int height,DocumentAffine placement,CancellationToken token)
    {
        var xml=SvgXml.Load(svg,token);var root=xml.DocumentElement!;
        root.SetAttribute("data-odg-world-mm","1");root.SetAttribute("width",width+"mm");root.SetAttribute("height",height+"mm");
        var parsed=SvgParser.ParseHierarchy(xml.OuterXml,new GeometryService(),new SvgParser.SvgGeometryBudget(token),token);
        Point Map(Point p)=>placement.Apply(new(p.X/width,p.Y/height));
        var regions=parsed.Select(shape=>
        {
            token.ThrowIfCancellationRequested();
            if(shape is not ITypedPathShape path||!path.IsClosed)throw new VectorizationException("Advanced optimisé : chemin fermé attendu.");
            var contours=ContourGeometry.Contours(path).Select(c=>
            {
                token.ThrowIfCancellationRequested();var index=c.Nodes.Select((n,i)=>(n.Id,i)).ToDictionary(p=>p.Id,p=>p.i);
                var points=c.Nodes.Select(n=>Map(n.Position)).ToArray();
                var segments=c.Segments.Select(s=>s switch
                {
                    PathCubicBezierSegment b=>new VectorizationGeometry.Segment(index[b.StartNodeId],index[b.EndNodeId],Map(b.Control1),Map(b.Control2),true),
                    PathLineSegment l=>new VectorizationGeometry.Segment(index[l.StartNodeId],index[l.EndNodeId]),
                    _=>throw new VectorizationException("Advanced optimisé : segment non pris en charge.")
                }).ToArray();
                return new VectorizationGeometry.Contour(points,segments);
            }).ToArray();
            return new VectorizationGeometry.Region(contours,shape.VisualStyle.FillColor);
        }).ToArray();
        return Result(regions,width,height);
    }
    internal static VectorizationResult Result(VectorizationGeometry.Region[] regions,int width,int height)
    {
        var contours=regions.SelectMany(r=>r.Contours).ToArray();int nodes=contours.Sum(c=>c.Points.Length);
        var metrics=new VectorizationMetrics{SourceWidth=width,SourceHeight=height,Width=width,Height=height,WorkPercent=100,
            RetainedRegions=regions.Length,Contours=contours.Length,Nodes=nodes,
            CubicSegments=contours.Sum(c=>c.Segments.Count(s=>s.Cubic)),PaletteColors=regions.Select(r=>r.Color).Distinct().Count(),Stage="Experimental compact result"};
        return new(null,regions.Length,contours.Length,nodes,0,false,0)
        {Geometry=regions.Length==0?null:new(regions),Metrics=metrics,ExperimentalProfile=Profile};
    }
}
