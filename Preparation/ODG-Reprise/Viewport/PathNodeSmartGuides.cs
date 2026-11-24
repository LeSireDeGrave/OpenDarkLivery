// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Viewport;

// Adapt nodes and the existing shape bounds to the shared alignment service.
public static class PathNodeSmartGuides
{
    public const double ToleranceScreenPixels = 8;
    // A readable local crossing, rather than a fan. This is a display budget;
    // positional snap still sees every reference and retains its priorities.
    internal const int ObliqueVisualLimit = 2;
    internal const double MinimumObliqueAngleDegrees = 12;

    internal static IReadOnlyList<SmartGuideLine> SelectVisualObliques(
        IEnumerable<SmartGuideLine> lines,Point[] moving,double scale)
    {
        var result=new List<SmartGuideLine>(ObliqueVisualLimit);
        if(moving.Length==0)return result;
        var parallel=Math.Cos(MinimumObliqueAngleDegrees*Math.PI/180);
        foreach(var line in lines.Where(l=>l.Axis==SmartGuideAxis.Oblique)
            .OrderBy(l=>Math.Max(0,moving.Min(l.DistanceTo)*scale-1e-6)))
        {
            if(result.Any(other=>Math.Abs(other.Direction.X*line.Direction.X+other.Direction.Y*line.Direction.Y)>parallel))continue;
            result.Add(line);if(result.Count==ObliqueVisualLimit)break;
        }
        return result;
    }

    public static IReadOnlyList<SmartGuideLine> ReferenceLines(IDocument document, PathNodeEditingInteraction editing)
    {
        // The existing shape-guide provider owns bounds and excludes the edited
        // shape (and an ancestor whose moving bounds would be a self-reference).
        var bounds = ShapeMoveSmartGuides.ReferenceBounds(document, new IShape[] { editing.Path });
        var nodes = editing.Path.Nodes.Where(node => !editing.SelectedNodeIds.Contains(node.Id))
            .Select(node => AffineGeometry.ToWorld(editing.Path, node.Position))
            .Concat(document.Layers.Where(layer => layer.IsVisible).SelectMany(layer => layer.Shapes)
                .SelectMany(VisiblePaths).Where(path => !ReferenceEquals(path, editing.Path))
                .SelectMany(path => ShapeSnapAnchorProvider.GetAnchors(path)).Select(anchor => anchor.Position));
        return SmartGuideService.BoundsAlignmentLines(bounds.Concat(nodes.Select(point =>
            new ShapeBounds(point.X, point.Y, point.X, point.Y))));
    }

    private static IEnumerable<ITypedPathShape> VisiblePaths(IShape shape)
    {
        if (!shape.IsVisible) yield break;
        if (shape is ITypedPathShape path) yield return path;
        if (shape is IGroupShape group)
            foreach (var child in group.Children.SelectMany(VisiblePaths)) yield return child;
    }
    public static SmartGuideResult Calculate(SmartGuideService service,
        PathNodeEditingInteraction? editing, double pixelsPerMillimeter, bool enabled = true)
    {
        if (editing?.IsDragging != true) return SmartGuideResult.Empty;
        if (!enabled) return SmartGuideResult.Empty with { ReferenceTargets = editing.SnapReferenceTargets };
        if (!double.IsFinite(pixelsPerMillimeter) || pixelsPerMillimeter <= 0)
            throw new ArgumentOutOfRangeException(nameof(pixelsPerMillimeter));
        editing.BeginAlignmentFeedback();
        using var timing=InteractionPerformance.Measure("PathGuides.Feedback");
        var moving=editing.DragNodes
            .Select(n=>AffineGeometry.ToWorld(editing.Path,n.Position)).ToArray();
        var tolerance=ToleranceScreenPixels/pixelsPerMillimeter;
        var alignments=editing.AlignmentLinesNear(moving,tolerance);
        var visibleObliques=SelectVisualObliques(alignments,moving,pixelsPerMillimeter);
        InteractionPerformance.Count("PathGuides.Visual.Candidates",alignments.Count(l=>l.Axis==SmartGuideAxis.Oblique));
        InteractionPerformance.Count("PathGuides.Visual.Obliques",visibleObliques.Count);
        if (editing.DragSmartGuideLines is { } references)
        {
            var point = AffineGeometry.ToWorld(editing.Path, editing.DragNodes.First(node => node.Id == editing.PrimaryDragNodeId).Position);
            var feedback = service.CalculatePointSnap(point, references, ToleranceScreenPixels / pixelsPerMillimeter);
            var oblique = service.CalculatePointAlignments(moving,
                visibleObliques,tolerance);
            return feedback with { Lines = feedback.Lines.Concat(oblique.Lines).ToArray(),
                ReferenceTargets = editing.SnapReferenceTargets };
        }
        return service.CalculatePointAlignments(moving,alignments.Where(l=>l.Axis!=SmartGuideAxis.Oblique).Concat(visibleObliques).ToArray(),tolerance) with {ReferenceTargets=editing.SnapReferenceTargets};
    }
}
