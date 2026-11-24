// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

public enum SmartGuideAxis { Horizontal, Vertical, Oblique }
public enum SmartGuideKind { Alignment, EqualSpacing }
public readonly record struct SmartGuideLine(SmartGuideAxis Axis, double PositionMm, SmartGuideKind Kind)
{
    public Point Anchor { get; init; }
    public Point Direction { get; init; }
    public SnapAnchor? ReferenceAnchor { get; init; }

    public double DistanceTo(Point point) => Axis switch
    {
        SmartGuideAxis.Vertical => Math.Abs(point.X - PositionMm),
        SmartGuideAxis.Horizontal => Math.Abs(point.Y - PositionMm),
        _ => Math.Abs((point.X - Anchor.X) * Direction.Y - (point.Y - Anchor.Y) * Direction.X)
    };
}
public readonly record struct SmartSpacingMarker(SmartGuideAxis Axis, double StartMm, double EndMm, double CrossPositionMm, double DistanceMm);
public readonly record struct SmartGuideResult(
    IReadOnlyList<SmartGuideLine> Lines,
    IReadOnlyList<SmartSpacingMarker> SpacingMarkers,
    IReadOnlyList<ShapeBounds> Targets,
    double? SuggestedCorrectionX,
    double? SuggestedCorrectionY)
{
    public IReadOnlyList<SnapAnchor> ReferenceTargets { get; init; } = Array.Empty<SnapAnchor>();
    public static SmartGuideResult Empty { get; } = new(Array.Empty<SmartGuideLine>(), Array.Empty<SmartSpacingMarker>(), Array.Empty<ShapeBounds>(), null, null);
}

public sealed class SmartGuideOptions
{
    public bool IsEnabled { get; init; } = true;
    public bool DetectAlignments { get; init; } = true;
    public bool DetectEqualSpacing { get; init; } = true;
}

public sealed partial class SmartGuideService
{
    // Keep the established axis ordering/deduplication. Metadata belongs to the
    // very first reference for that axis, hence survives the existing tie rule.
    public static IReadOnlyList<SmartGuideLine> ReferenceAlignmentLines(
        IEnumerable<(ShapeBounds Bounds, Guid ShapeId)> bounds, IEnumerable<SnapAnchor> anchors)
    {
        var seen = new HashSet<(SmartGuideAxis, double)>();
        var lines = new List<SmartGuideLine>();
        void Add(SmartGuideAxis axis, SnapAnchor anchor)
        {
            var position = axis == SmartGuideAxis.Vertical ? anchor.Position.X : anchor.Position.Y;
            if (seen.Add((axis, position)))
                lines.Add(new(axis, position, SmartGuideKind.Alignment) { ReferenceAnchor = anchor });
        }
        foreach (var (b, id) in bounds)
        {
            Add(SmartGuideAxis.Vertical, new(new(b.MinX,b.CenterY),SnapAnchorKind.BoundsEdge,id));
            if (b.MinX != b.MaxX)
            {
                Add(SmartGuideAxis.Vertical,new(new(b.CenterX,b.CenterY),SnapAnchorKind.Center,id));
                Add(SmartGuideAxis.Vertical,new(new(b.MaxX,b.CenterY),SnapAnchorKind.BoundsEdge,id));
            }
            Add(SmartGuideAxis.Horizontal,new(new(b.CenterX,b.MinY),SnapAnchorKind.BoundsEdge,id));
            if (b.MinY != b.MaxY)
            {
                Add(SmartGuideAxis.Horizontal,new(new(b.CenterX,b.CenterY),SnapAnchorKind.Center,id));
                Add(SmartGuideAxis.Horizontal,new(new(b.CenterX,b.MaxY),SnapAnchorKind.BoundsEdge,id));
            }
        }
        foreach (var anchor in anchors) { Add(SmartGuideAxis.Vertical,anchor); Add(SmartGuideAxis.Horizontal,anchor); }
        return lines.ToArray();
    }
    public static IReadOnlyList<SmartGuideLine> BoundsAlignmentLines(IEnumerable<ShapeBounds> bounds)
    {
        using var timing = InteractionPerformance.Measure("SmartGuides.BuildReferenceLines");
        var seen = new HashSet<SmartGuideLine>();
        var lines = new List<SmartGuideLine>();
        foreach (var b in bounds)
        {
            Add(SmartGuideAxis.Vertical,b.MinX);
            if (b.MinX != b.MaxX) { Add(SmartGuideAxis.Vertical,b.CenterX); Add(SmartGuideAxis.Vertical,b.MaxX); }
            Add(SmartGuideAxis.Horizontal,b.MinY);
            if (b.MinY != b.MaxY) { Add(SmartGuideAxis.Horizontal,b.CenterY); Add(SmartGuideAxis.Horizontal,b.MaxY); }
        }
        return lines.ToArray();
        void Add(SmartGuideAxis axis, double position)
        {
            var line = new SmartGuideLine(axis,position,SmartGuideKind.Alignment);
            if (seen.Add(line)) lines.Add(line);
        }
    }

    // One nearest reference per axis; coordinate order breaks exact distance ties.
    public SmartGuideResult CalculatePointSnap(Point point, IReadOnlyList<SmartGuideLine> references, double toleranceMm)
    {
        var result = CalculatePointAlignments(new[] { point }, references, toleranceMm);
        var lines = result.Lines.Where(line => line.Axis != SmartGuideAxis.Oblique)
            .GroupBy(line => line.Axis).Select(axis => axis.OrderBy(line => line.DistanceTo(point))
                .ThenBy(line => line.PositionMm).First()).ToArray();
        double? Correction(SmartGuideAxis axis) => lines.Where(line => line.Axis == axis)
            .Select(line => (double?)(line.PositionMm - (axis == SmartGuideAxis.Vertical ? point.X : point.Y))).FirstOrDefault();
        return result with { Lines = lines, ReferenceTargets = lines.Where(l=>l.ReferenceAnchor.HasValue)
            .Select(l=>l.ReferenceAnchor!.Value).Distinct().ToArray(), SuggestedCorrectionX = Correction(SmartGuideAxis.Vertical),
            SuggestedCorrectionY = Correction(SmartGuideAxis.Horizontal) };
    }

    // Shared point-interaction priority: workspace guides win independently on X/Y.
    public SmartGuideResult CalculatePointSnap(Point point, IReadOnlyList<SmartGuideLine> references,
        double toleranceMm, IEnumerable<WorkspaceGuide> workspaceGuides)
    {
        var smart = CalculatePointSnap(point, references, toleranceMm);
        var workspace = new ShapeSnapService().Calculate(new(point.X,point.Y,point.X,point.Y),
            Array.Empty<ShapeBounds>(), workspaceGuides, toleranceMm, new(true,true,false));
        return smart with
        {
            ReferenceTargets = smart.Lines.Where(l=>l.ReferenceAnchor.HasValue &&
                !(l.Axis == SmartGuideAxis.Vertical ? workspace.X.TargetPosition.HasValue : workspace.Y.TargetPosition.HasValue))
                .Select(l=>l.ReferenceAnchor!.Value).Distinct().ToArray(),
            SuggestedCorrectionX = workspace.X.TargetPosition.HasValue ? workspace.X.Correction : smart.SuggestedCorrectionX,
            SuggestedCorrectionY = workspace.Y.TargetPosition.HasValue ? workspace.Y.Correction : smart.SuggestedCorrectionY
        };
    }

    // Fixed reference pairs define meaningful arbitrary-angle alignments.
    // The moving point is deliberately not one of the references.
    public static IReadOnlyList<SmartGuideLine> PointAlignmentLines(IEnumerable<Point> references)
        => PointAlignmentLinesCore(references, null, 0);

    internal static IReadOnlyList<SmartGuideLine> PointAlignmentLinesNear(IEnumerable<Point> references, Point candidate, double tolerance)
        => references.TryGetNonEnumeratedCount(out var count)&&count<=PointAlignmentQuery.ExhaustiveReferenceCount
            ? PointAlignmentLinesCore(references,candidate,tolerance)
            : new PointAlignmentQuery(references).Near(candidate,tolerance);

    private static IReadOnlyList<SmartGuideLine> PointAlignmentLinesCore(IEnumerable<Point> references, Point? candidate, double tolerance)
        => PointAlignmentLinesFromUniquePoints(references.Distinct().ToArray(),candidate,tolerance);

    private static IReadOnlyList<SmartGuideLine> PointAlignmentLinesFromUniquePoints(Point[] points, Point? candidate, double tolerance)
    {
        using var timing = InteractionPerformance.Measure("PathGuides.AlignmentPairs");
        var lines = new List<SmartGuideLine>();
        var obliqueAxes = new HashSet<(Point Direction, double Offset)>();
        foreach (var point in points)
        {
            lines.Add(new(SmartGuideAxis.Vertical, point.X, SmartGuideKind.Alignment));
            lines.Add(new(SmartGuideAxis.Horizontal, point.Y, SmartGuideKind.Alignment));
        }
        for (var i = 0; i < points.Length; i++)
        for (var j = i + 1; j < points.Length; j++)
        {
            var dx = points[j].X - points[i].X;
            var dy = points[j].Y - points[i].Y;
            if (dx == 0 || dy == 0) continue; // Already represented by the X/Y guides.
            if (candidate is { } nearby)
            {
                var cross = (nearby.X-points[i].X)*dy-(nearby.Y-points[i].Y)*dx;
                var limit = tolerance*tolerance*(dx*dx+dy*dy);
                if (double.IsFinite(limit) && cross*cross > limit*(1+1e-12)) continue;
            }
            var length = double.Hypot(dx, dy);
            if (candidate is { } target && Math.Abs((target.X - points[i].X) * dy - (target.Y - points[i].Y) * dx) > tolerance * length)
                continue;
            var direction = new Point(dx / length, dy / length);
            if (direction.X < 0) direction = new Point(-direction.X, -direction.Y);
            var line = new SmartGuideLine(SmartGuideAxis.Oblique, 0, SmartGuideKind.Alignment)
            { Anchor = points[i], Direction = direction };
            if (obliqueAxes.Add((direction, line.Anchor.X * direction.Y - line.Anchor.Y * direction.X)))
                lines.Add(line);
        }
        return lines.Distinct().ToArray();
    }

    public SmartGuideResult CalculatePointAlignments(IEnumerable<Point> movingPoints,
        IReadOnlyList<SmartGuideLine> referenceLines, double toleranceMm)
    {
        if (!double.IsFinite(toleranceMm) || toleranceMm < 0)
            throw new ArgumentOutOfRangeException(nameof(toleranceMm));
        var moving = movingPoints.ToArray();
        return new SmartGuideResult(referenceLines.Where(line =>
            moving.Any(point => line.DistanceTo(point) <= toleranceMm)).ToArray(),
            Array.Empty<SmartSpacingMarker>(), Array.Empty<ShapeBounds>(), null, null);
    }

    public SmartGuideResult Calculate(ShapeBounds candidate, IEnumerable<ShapeBounds> otherBounds, double toleranceMm,
        SmartGuideOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(otherBounds);
        if (!double.IsFinite(toleranceMm) || toleranceMm < 0) throw new ArgumentOutOfRangeException(nameof(toleranceMm));
        options ??= new SmartGuideOptions();
        if (!options.IsEnabled) return SmartGuideResult.Empty;
        return CalculatePrepared(candidate, new PreparedBounds(otherBounds), toleranceMm, options);
    }

    internal SmartGuideResult CalculatePrepared(ShapeBounds candidate, PreparedBounds references, double toleranceMm, SmartGuideOptions? options = null)
    {
        using var performance = InteractionPerformance.Measure("SmartGuideService.Calculate");
        options ??= new SmartGuideOptions();
        if (!options.IsEnabled) return SmartGuideResult.Empty;
        var targets = references.Bounds;
        var lines = new List<SmartGuideLine>();
        if (options.DetectAlignments)
        {
            AddAlignments(lines, AnchorsX(candidate), targets.SelectMany(AnchorsX), SmartGuideAxis.Vertical, toleranceMm);
            AddAlignments(lines, AnchorsY(candidate), targets.SelectMany(AnchorsY), SmartGuideAxis.Horizontal, toleranceMm);
        }
        var horizontal = options.DetectEqualSpacing ? references.Spacing(candidate, true, toleranceMm) : null;
        var vertical = options.DetectEqualSpacing ? references.Spacing(candidate, false, toleranceMm) : null;
        var markers = new List<SmartSpacingMarker>();
        if (horizontal is { } h) markers.AddRange(h.Markers);
        if (vertical is { } v) markers.AddRange(v.Markers);
        var involvedTargets = targets.Where(target =>
            HasAlignment(candidate, target, toleranceMm) || horizontal is not null || vertical is not null).ToArray();
        return new SmartGuideResult(
            lines.OrderBy(line => line.Axis).ThenBy(line => line.PositionMm).ToArray(),
            markers,
            involvedTargets,
            horizontal?.Correction,
            vertical?.Correction);
    }

    private static bool MatchesAxis(double source,double minimum,double center,double maximum,double tolerance) =>
        Math.Abs(source-minimum)<=tolerance||Math.Abs(source-center)<=tolerance||Math.Abs(source-maximum)<=tolerance;
    private static bool HasAlignment(ShapeBounds candidate, ShapeBounds target, double tolerance) =>
        MatchesAxis(candidate.MinX,target.MinX,target.CenterX,target.MaxX,tolerance)||
        MatchesAxis(candidate.CenterX,target.MinX,target.CenterX,target.MaxX,tolerance)||
        MatchesAxis(candidate.MaxX,target.MinX,target.CenterX,target.MaxX,tolerance)||
        MatchesAxis(candidate.MinY,target.MinY,target.CenterY,target.MaxY,tolerance)||
        MatchesAxis(candidate.CenterY,target.MinY,target.CenterY,target.MaxY,tolerance)||
        MatchesAxis(candidate.MaxY,target.MinY,target.CenterY,target.MaxY,tolerance);

    private static void AddAlignments(List<SmartGuideLine> result, double[] sources,
        IEnumerable<double> targets, SmartGuideAxis axis, double tolerance)
    {
        var seen=new HashSet<double>();
        foreach (var target in targets)
            foreach(var source in sources)
                if(Math.Abs(source-target)<=tolerance)
                {
                    if(seen.Add(target))result.Add(new(axis,target,SmartGuideKind.Alignment));
                    break;
                }
    }

    private static double[] AnchorsX(ShapeBounds b) => new[] { b.MinX, b.CenterX, b.MaxX };
    private static double[] AnchorsY(ShapeBounds b) => new[] { b.MinY, b.CenterY, b.MaxY };
    private static double Minimum(ShapeBounds b, bool horizontal) => horizontal ? b.MinX : b.MinY;
    private static double Maximum(ShapeBounds b, bool horizontal) => horizontal ? b.MaxX : b.MaxY;
    private static double Center(ShapeBounds b, bool horizontal) => horizontal ? b.CenterX : b.CenterY;
    private static double CrossCenter(ShapeBounds b, bool horizontal) => horizontal ? b.CenterY : b.CenterX;
    private static ShapeBounds Translate(ShapeBounds b, bool horizontal, double delta) => horizontal
        ? new ShapeBounds(b.MinX + delta, b.MinY, b.MaxX + delta, b.MaxY)
        : new ShapeBounds(b.MinX, b.MinY + delta, b.MaxX, b.MaxY + delta);
    internal sealed record SpacingMatch(double Correction, IReadOnlyList<SmartSpacingMarker> Markers);
}
