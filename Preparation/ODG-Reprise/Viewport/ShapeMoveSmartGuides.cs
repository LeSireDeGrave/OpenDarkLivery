// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Viewport;

public static class ShapeMoveSmartGuides
{
    public static ShapeBounds[] ReferenceBounds(IDocument document, IEnumerable<IShape> moving, Func<IShape, bool>? include = null)
    {
        var excluded = moving.ToHashSet();
        return document.Layers.Where(layer => layer.IsVisible).SelectMany(layer => layer.Shapes)
            .Where(shape => shape.IsVisible && (include?.Invoke(shape) ?? true) && !excluded.Contains(shape) &&
                (shape is not IGroupShape group || !excluded.Any(item => GroupHierarchy.Contains(group, item))))
            .Select(shape => shape.GetWorldBounds()).ToArray();
    }

    // Display only. Existing snapping is calculated independently by the drag handler.
    public static SmartGuideResult Calculate(SmartGuideService service, ShapeBounds candidate,
        IReadOnlyList<ShapeBounds> targets, double pixelsPerMillimeter, bool enabled = true)
        => Calculate(service,candidate,new SmartGuideService.PreparedBounds(targets),pixelsPerMillimeter,enabled);

    internal static SmartGuideResult Calculate(SmartGuideService service,ShapeBounds candidate,
        SmartGuideService.PreparedBounds references,double pixelsPerMillimeter,bool enabled=true)
    {
        if (!enabled) return SmartGuideResult.Empty;
        if (!double.IsFinite(pixelsPerMillimeter) || pixelsPerMillimeter <= 0)
            throw new ArgumentOutOfRangeException(nameof(pixelsPerMillimeter));
        var tolerance = 8 / pixelsPerMillimeter;
        var result = service.CalculatePrepared(candidate, references, tolerance,
            new SmartGuideOptions { DetectEqualSpacing = false });
        var lines = result.Lines.Select(line => (Line: line, Distance: references.AlignmentDistance(line,candidate)))
            .Where(match => match.Distance <= tolerance).GroupBy(match => match.Line.Axis)
            .Select(axis => axis.OrderBy(match => match.Distance).ThenBy(match => match.Line.PositionMm).First().Line)
            .ToArray();
        return result with { Lines = lines };
    }
}
