// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

public enum SnapTargetType { None, Guide, ObjectAnchor, ObjectCenter, ObjectEdge }
public readonly record struct SnapAxisResult(double Correction, double? TargetPosition, SnapTargetType Type)
{
    public SnapAnchor? ReferenceAnchor { get; init; }
}
public readonly record struct ShapeSnapResult(SnapAxisResult X, SnapAxisResult Y)
{
    public static ShapeSnapResult None => new(default, default);
}
public readonly record struct SnapPointResult(Point Position, SnapAnchor Anchor, double Distance);
public readonly record struct ShapeSnapOptions(bool Enabled = true, bool Guides = true, bool Objects = true)
{
    public ShapeSnapOptions() : this(true, true, true) { }
}

public sealed partial class ShapeSnapService
{
    public SnapPointResult? FindClosestAnchor(Point candidate, IEnumerable<SnapAnchor> targets, double toleranceMm)
    {
        using var performance = OpenDarkLivery.Candidate.Core.InteractionPerformance.Measure("ShapeSnapService.FindClosestAnchor");
        ArgumentNullException.ThrowIfNull(targets);
        if (!double.IsFinite(toleranceMm) || toleranceMm < 0) throw new ArgumentOutOfRangeException(nameof(toleranceMm));
        return targets.Select(anchor => new SnapPointResult(anchor.Position, anchor, candidate.DistanceTo(anchor.Position)))
            .Where(item => item.Distance <= toleranceMm)
            .OrderBy(item => item.Distance).ThenBy(item => item.Anchor.ShapeId).ThenBy(item => item.Anchor.ElementId)
            .Cast<SnapPointResult?>().FirstOrDefault();
    }
    public ShapeSnapResult Calculate(
        ShapeBounds candidateBounds,
        IEnumerable<ShapeBounds> otherVisibleBounds,
        IEnumerable<WorkspaceGuide> guides,
        double toleranceMm,
        ShapeSnapOptions options,
        IEnumerable<SnapAnchor>? sourceAnchors = null,
        IEnumerable<SnapAnchor>? targetAnchors = null)
    {
        using var performance = OpenDarkLivery.Candidate.Core.InteractionPerformance.Measure("ShapeSnapService.Calculate");
        ValidateAxisInput(otherVisibleBounds,guides,toleranceMm);
        if (!options.Enabled) return ShapeSnapResult.None;
        var sources = sourceAnchors?.ToArray() ?? Array.Empty<SnapAnchor>();
        var x=new SourceAxis(sources.Select(a=>a.Position.X).Distinct().OrderBy(v=>v).ToArray(),candidateBounds.MinX,candidateBounds.CenterX,candidateBounds.MaxX);
        var y=new SourceAxis(sources.Select(a=>a.Position.Y).Distinct().OrderBy(v=>v).ToArray(),candidateBounds.MinY,candidateBounds.CenterY,candidateBounds.MaxY);
        return CalculateAxes(otherVisibleBounds,guides,toleranceMm,options,x,y,targetAnchors);
    }
    private static void ValidateAxisInput(IEnumerable<ShapeBounds> otherVisibleBounds,IEnumerable<WorkspaceGuide> guides,double toleranceMm)
    {
        ArgumentNullException.ThrowIfNull(otherVisibleBounds);ArgumentNullException.ThrowIfNull(guides);
        if(!double.IsFinite(toleranceMm)||toleranceMm<0)throw new ArgumentOutOfRangeException(nameof(toleranceMm));
    }
    private static ShapeSnapResult CalculateAxes(IEnumerable<ShapeBounds> otherVisibleBounds,IEnumerable<WorkspaceGuide> guides,
        double toleranceMm,ShapeSnapOptions options,SourceAxis x,SourceAxis y,IEnumerable<SnapAnchor>? targetAnchors)
    {
        var targets=otherVisibleBounds.ToArray();
        var anchors = targetAnchors?.ToArray() ?? Array.Empty<SnapAnchor>();
        return new ShapeSnapResult(
            FindAxis(x,
                targets.SelectMany(BoundsX).Concat(anchors.Select(anchor => (anchor.Position.X, SnapTargetType.ObjectAnchor, (SnapAnchor?)anchor))),
                guides.Where(g => g.IsVisible && g.Orientation == GuideOrientation.Vertical), toleranceMm, options),
            FindAxis(y,
                targets.SelectMany(BoundsY).Concat(anchors.Select(anchor => (anchor.Position.Y, SnapTargetType.ObjectAnchor, (SnapAnchor?)anchor))),
                guides.Where(g => g.IsVisible && g.Orientation == GuideOrientation.Horizontal), toleranceMm, options));
    }

    private static SnapAxisResult FindAxis(
        SourceAxis sources,
        IEnumerable<(double Position, SnapTargetType Type, SnapAnchor? Anchor)> objectTargets,
        IEnumerable<WorkspaceGuide> guides,
        double tolerance, ShapeSnapOptions options)
    {
        Candidate best=default;
        if (options.Guides)
            foreach (var guide in guides)
                Consider(ref best, sources, guide.PositionMm, SnapTargetType.Guide, tolerance);
        if (options.Objects)
            foreach (var target in objectTargets)
                Consider(ref best, sources, target.Position, target.Type, tolerance, target.Anchor);
        return best.Type == SnapTargetType.None
            ? default : new SnapAxisResult(best.Target - best.Source, best.Target, best.Type) { ReferenceAnchor = best.Anchor };
    }

    private static void Consider(ref Candidate best, SourceAxis sources, double target, SnapTargetType type, double tolerance, SnapAnchor? anchor = null)
    {
        // For a fixed target only its nearest source can win the established
        // ordering. Stream that winner; keep the first reference on exact ties.
        ConsiderSource(ref best,sources.Minimum,target,type,tolerance,anchor);
        ConsiderSource(ref best,sources.Center,target,type,tolerance,anchor);
        ConsiderSource(ref best,sources.Maximum,target,type,tolerance,anchor);
        var low=0;var high=sources.Count;
        while(low<high){var middle=(low+high)/2;if(sources.At(middle).CompareTo(target)<0)low=middle+1;else high=middle;}
        if(low>0)ConsiderSource(ref best,sources.At(low-1),target,type,tolerance,anchor);
        if(low<sources.Count)ConsiderSource(ref best,sources.At(low),target,type,tolerance,anchor);
    }
    private static void ConsiderSource(ref Candidate best,double source,double target,SnapTargetType type,double tolerance,SnapAnchor? anchor)
    {
        var distance=Math.Abs(target-source);if(!(distance<=tolerance))return;
        var item=new Candidate(source,target,distance,type,anchor);
        var compare=best.Type==SnapTargetType.None?-1:Priority(type).CompareTo(Priority(best.Type));
        if(compare==0)compare=distance.CompareTo(best.Distance);
        if(compare==0)compare=target.CompareTo(best.Target);
        if(compare==0)compare=source.CompareTo(best.Source);
        if(compare<0)best=item;
    }
    private static IEnumerable<(double, SnapTargetType, SnapAnchor?)> BoundsX(ShapeBounds b)
    {
        yield return (b.CenterX, SnapTargetType.ObjectCenter, new SnapAnchor(new(b.CenterX,b.CenterY),SnapAnchorKind.Center,Guid.Empty));
        yield return (b.MinX, SnapTargetType.ObjectEdge, new SnapAnchor(new(b.MinX,b.CenterY),SnapAnchorKind.BoundsEdge,Guid.Empty));
        yield return (b.MaxX, SnapTargetType.ObjectEdge, new SnapAnchor(new(b.MaxX,b.CenterY),SnapAnchorKind.BoundsEdge,Guid.Empty));
    }
    private static IEnumerable<(double, SnapTargetType, SnapAnchor?)> BoundsY(ShapeBounds b)
    {
        yield return (b.CenterY, SnapTargetType.ObjectCenter, new SnapAnchor(new(b.CenterX,b.CenterY),SnapAnchorKind.Center,Guid.Empty));
        yield return (b.MinY, SnapTargetType.ObjectEdge, new SnapAnchor(new(b.CenterX,b.MinY),SnapAnchorKind.BoundsEdge,Guid.Empty));
        yield return (b.MaxY, SnapTargetType.ObjectEdge, new SnapAnchor(new(b.CenterX,b.MaxY),SnapAnchorKind.BoundsEdge,Guid.Empty));
    }
    private static int Priority(SnapTargetType type) => type switch
    {
        SnapTargetType.Guide => 0,
        SnapTargetType.ObjectAnchor => 1,
        SnapTargetType.ObjectCenter => 2,
        SnapTargetType.ObjectEdge => 3,
        _ => 4
    };
    private readonly record struct Candidate(double Source, double Target, double Distance, SnapTargetType Type, SnapAnchor? Anchor);
}
