// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using static OpenDarkLivery.Candidate.Core.PathArrangementGeometry;

namespace OpenDarkLivery.Candidate.Core;

internal enum PathIntersectionKind { Crossing, Tangent, Endpoint, Overlap }
internal enum PathCycleRole { Exterior, Hole, Island, Unresolved }
internal sealed record PathSplitDiagnostic(string Code,string Message);
internal sealed record PathSplitBudgets(int Segments=12000,int SearchEdges=12000,int Candidates=500000,
    int Intersections=500000,int Fragments=500000,int Cycles=12000)
{
    internal void Validate()
    {
        if(Segments<1||SearchEdges<1||Candidates<1||Intersections<1||Fragments<1||Cycles<1)
            throw new ArgumentOutOfRangeException(nameof(PathSplitBudgets));
    }
}
internal sealed class PathSplitBudgetException(string stage) : InvalidOperationException("Budget géométrique dépassé : "+stage)
{ internal string Stage { get; }=stage; }

/// <summary>Detached source/style snapshot. No live document reference is retained.</summary>
internal sealed class PathSplitSegment
{
    private readonly ShapeVisualStyle style;
    internal PathSplitSegment(Guid source,Guid contour,IPathSegment segment,Guid start,Guid end,Curve curve,
        PathFillRule fillRule,bool closed,ShapeVisualStyle style,DocumentAffine sourceToDocument)
    {
        SourceId=source;ContourId=contour;SegmentId=segment.Id;StartNodeId=start;EndNodeId=end;
        Curve=curve;FillRule=fillRule;SourceClosed=closed;this.style=style.Clone();
        SourceToDocument=sourceToDocument;
    }
    public Guid SourceId { get; }
    public Guid ContourId { get; }
    public Guid SegmentId { get; }
    public Guid StartNodeId { get; }
    public Guid EndNodeId { get; }
    public PathFillRule FillRule { get; }
    public bool SourceClosed { get; }
    public DocumentAffine SourceToDocument { get; }
    public ShapeVisualStyle Style => style.Clone();
    public Point Start => Curve.A;
    public Point End => Curve.B;
    public Point? Control1 => Curve.C1;
    public Point? Control2 => Curve.C2;
    internal Curve Curve { get; }
    public Point Evaluate(double t)=>Curve.At(t);
}
internal sealed class PathSplitInput
{
    internal PathSplitInput(IEnumerable<PathSplitSegment> segments,PathSplitBudgets budgets)
    { Segments=Array.AsReadOnly(segments.ToArray());Budgets=budgets; }
    public IReadOnlyList<PathSplitSegment> Segments { get; }
    public PathSplitBudgets Budgets { get; }
}
internal sealed record PathIntersection(PathIntersectionKind Kind,PathSplitSegment A,PathSplitSegment B,
    double TA,double TB,Point Point,double? EndTA=null,double? EndTB=null,Point? EndPoint=null)
{
    public Guid? NodeA => TA==0?A.StartNodeId:TA==1?A.EndNodeId:null;
    public Guid? NodeB => TB==0?B.StartNodeId:TB==1?B.EndNodeId:null;
}
internal sealed class PathIntersectionSet
{
    internal PathIntersectionSet(PathSplitInput input,IEnumerable<PathIntersection> intersections,
        IEnumerable<PathSplitDiagnostic> diagnostics,int candidates)
    { Input=input;Intersections=Array.AsReadOnly(intersections.ToArray());Diagnostics=Array.AsReadOnly(diagnostics.ToArray());CandidateCount=candidates; }
    internal PathSplitInput Input { get; }
    public IReadOnlyList<PathIntersection> Intersections { get; }
    public IReadOnlyList<PathSplitDiagnostic> Diagnostics { get; }
    public int CandidateCount { get; }
}
internal sealed record PathSplitFragment(PathSplitSegment Source,double StartParameter,double EndParameter,
    Point Start,Point End,Point? Control1,Point? Control2)
{
    public int Orientation => EndParameter>StartParameter?1:-1;
    public PathSplitFragment Reverse()=>new(Source,EndParameter,StartParameter,End,Start,Control2,Control1);
    public Point Evaluate(double t)=>Control1 is {} c?CubicBezierGeometry.Evaluate(Start,c,Control2!.Value,End,t):Lerp(Start,End,t);
    internal Curve Curve => new(Start,End,Control1,Control2,Source.Curve.Owner);
}
internal sealed class PathSplitPieces
{
    internal PathSplitPieces(PathSplitInput input,IEnumerable<PathSplitFragment> fragments,IEnumerable<PathSplitDiagnostic> diagnostics)
    { Input=input;Fragments=Array.AsReadOnly(fragments.ToArray());Diagnostics=Array.AsReadOnly(diagnostics.ToArray()); }
    internal PathSplitInput Input { get; }
    public IReadOnlyList<PathSplitFragment> Fragments { get; }
    public IReadOnlyList<PathSplitDiagnostic> Diagnostics { get; }
}
internal sealed class PathSplitTopology
{
    internal PathSplitTopology(PathSplitPieces pieces,Arrangement graph,IEnumerable<PathSplitDiagnostic> diagnostics)
    { Pieces=pieces;Graph=graph;Nodes=Array.AsReadOnly(graph.Vertices.ToArray());Diagnostics=Array.AsReadOnly(diagnostics.ToArray());
        Sources=pieces.Input.Segments.ToDictionary(s=>s.Curve); }
    internal IReadOnlyDictionary<Curve,PathSplitSegment> Sources { get; }
    internal PathSplitPieces Pieces { get; }
    internal Arrangement Graph { get; }
    public IReadOnlyList<Point> Nodes { get; }
    public IReadOnlyList<PathSplitFragment> Edges => Pieces.Fragments;
    public IReadOnlyList<PathSplitDiagnostic> Diagnostics { get; }
}
internal sealed record PathSplitChain(IReadOnlyList<PathSplitFragment> Fragments,bool StyleConflict)
{
    // Existing canonical PathShape/persistence contract; this method does not attach
    // to a document or choose a style for a multi-source contour.
    internal ITypedPathShape MaterializeGeometry(bool closed=false)
    {
        if(Fragments.Count==0)throw new InvalidOperationException("Chaîne vide.");
        if(closed&&Fragments[^1].End.DistanceTo(Fragments[0].Start)>Epsilon)
            throw new InvalidOperationException("La topologie ne démontre pas une fermeture.");
        var positions=new List<Point>{Fragments[0].Start};positions.AddRange(Fragments.Select(f=>f.End));
        if(closed)positions.RemoveAt(positions.Count-1);
        var nodes=positions.Select(p=>new PathNode(p)).ToArray();
        var segments=Fragments.Select((f,i)=>(IPathSegment)(f.Control1 is {} c
            ?new PathCubicBezierSegment(Guid.NewGuid(),nodes[i].Id,nodes[(i+1)%nodes.Length].Id,c,f.Control2!.Value)
            :new PathLineSegment(Guid.NewGuid(),nodes[i].Id,nodes[(i+1)%nodes.Length].Id))).ToArray();
        return new PathShape(nodes,segments,closed,new StrokeStyle());
    }
}
internal sealed record PathSplitCycle(IReadOnlyList<PathSplitFragment> Fragments,double Area,int? Parent,int Depth,
    PathCycleRole Role,bool StyleConflict)
{
    public PathSplitChain Chain => new(Fragments,StyleConflict);
    public IReadOnlyList<PathSplitDiagnostic> Diagnostics => Array.AsReadOnly(
        (Role==PathCycleRole.Unresolved?new[]{new PathSplitDiagnostic("FillBoundaryUnresolved","Rôle de remplissage indéterminé ; conserver les contours et leur provenance.")}:Array.Empty<PathSplitDiagnostic>())
        .Concat(StyleConflict?new[]{new PathSplitDiagnostic("StyleConflict","Styles contributeurs incompatibles ; aucun style unique choisi.")}:Array.Empty<PathSplitDiagnostic>()).ToArray());
}
