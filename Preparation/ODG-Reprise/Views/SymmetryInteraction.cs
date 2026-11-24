// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Views;

/// <summary>Transient gesture only. The numeric axis control owns the current position.</summary>
public sealed class SymmetryAxisDrag
{
    public const double HitRadiusPixels = 7;
    public Point StartPointer { get; }
    public Point ClickPoint => _startAxis.Project(StartPointer);
    private readonly ReflectionAxis _startAxis;
    public bool HasMoved { get; private set; }
    public SymmetryAxisDrag(ReflectionAxis axis,Point pointer) { _startAxis=axis;StartPointer=pointer; }
    public static bool HitTest(ReflectionAxis axis,Point pointer,double pixelsPerMm)=>
        double.IsFinite(pixelsPerMm) && pixelsPerMm>0 && Math.Abs(axis.SignedDistance(pointer))*pixelsPerMm<=HitRadiusPixels;
    public double Move(Point pointer,double pixelsPerMm)
    {
        var vertical=_startAxis.Direction.X==0;
        var delta=vertical?pointer.X-StartPointer.X:pointer.Y-StartPointer.Y;
        HasMoved|=pointer.DistanceTo(StartPointer)*pixelsPerMm>=3;
        return (vertical?_startAxis.Origin.X:_startAxis.Origin.Y)+(HasMoved?delta:0);
    }
}

/// <summary>Read-only presentation hints; SymmetryGeometry remains the validation authority.</summary>
public sealed record SymmetryValidationHints(string? Reason,IReadOnlySet<Guid> Nodes,IReadOnlySet<Guid> Segments)
{
    public static SymmetryValidationHints Empty { get; }=new(null,new HashSet<Guid>(),new HashSet<Guid>());
    public const string CrossingReason="La demi-forme traverse l’axe. Placez toute la demi-forme du même côté de l’axe.";
    public const string AreaReason="La forme ne contient pas encore une aire exploitable.";
    public static SymmetryValidationHints Analyze(ITypedPathShape half,ReflectionAxis axis)
    {
        var tolerance=SymmetryGeometry.AxisToleranceMm;
        var positions=half.Nodes.ToDictionary(n=>n.Id,n=>n.Position);
        var bounds=new Dictionary<Guid,(double Min,double Max)>();
        foreach(var segment in half.Segments)
        {
            var a=axis.SignedDistance(positions[segment.StartNodeId]);var b=axis.SignedDistance(positions[segment.EndNodeId]);
            if(segment is PathCubicBezierSegment cubic)
            {
                var box=CubicBezierGeometry.Bounds(new(a,0),new(axis.SignedDistance(cubic.Control1),0),new(axis.SignedDistance(cubic.Control2),0),new(b,0));
                bounds[segment.Id]=(box.MinX,box.MaxX);
            }
            else bounds[segment.Id]=(Math.Min(a,b),Math.Max(a,b));
        }
        var samples=ContourGeometry.Contours(half).SelectMany(c=>ContourGeometry.Flatten(c,OffsetGeometry.CurveToleranceMm)).Select(axis.SignedDistance)
            .Concat(bounds.Values.SelectMany(b=>new[]{b.Min,b.Max})).ToArray();
        var positive=samples.Any(d=>d>tolerance);var negative=samples.Any(d=>d< -tolerance);
        if(!positive && !negative)return new(AreaReason,half.Nodes.Select(n=>n.Id).ToHashSet(),half.Segments.Select(s=>s.Id).ToHashSet());
        if(!positive || !negative)return Empty;
        var reference=half.Nodes.Select(n=>axis.SignedDistance(n.Position)).FirstOrDefault(d=>Math.Abs(d)>tolerance);
        var nodes=half.Nodes.Where(n=>axis.SignedDistance(n.Position)*Math.Sign(reference)< -tolerance).Select(n=>n.Id).ToHashSet();
        var segments=bounds.Where(b=>b.Value.Min< -tolerance && b.Value.Max>tolerance).Select(b=>b.Key).ToHashSet();
        foreach(var s in half.Segments.Where(s=>nodes.Contains(s.StartNodeId)||nodes.Contains(s.EndNodeId)))segments.Add(s.Id);
        if(segments.Count==0)foreach(var s in half.Segments)segments.Add(s.Id);
        return new(CrossingReason,nodes,segments);
    }
    public string Explain(string calculationError)=>Reason??
        (calculationError.Contains("aire",StringComparison.OrdinalIgnoreCase)||calculationError.Contains("dégénéré",StringComparison.OrdinalIgnoreCase)
            ? AreaReason+" "+calculationError:calculationError);
    public static SymmetryValidationHints HighlightClosureFailure(ITypedPathShape half,string error)
    {
        // A closure error can concern the joins, rather than crossing the axis.
        // Highlight the implicated endpoints when known; otherwise mark the
        // source contour lightly without claiming an exact intersection index.
        if(error.Contains("raccord",StringComparison.OrdinalIgnoreCase) && half.Nodes.Count>1)
            return new(null,new HashSet<Guid>{half.Nodes[0].Id,half.Nodes[^1].Id},new HashSet<Guid>());
        if(error.Contains("fermeture",StringComparison.OrdinalIgnoreCase)||error.Contains("contour",StringComparison.OrdinalIgnoreCase)||error.Contains("aire",StringComparison.OrdinalIgnoreCase))
            return new(null,new HashSet<Guid>(),half.Segments.Select(s=>s.Id).ToHashSet());
        return Empty;
    }
}
