// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Viewport;

// Value-only anchors can also represent object centers, pivots or selection bounds.
public readonly record struct AlignmentAnchor(Guid Id, Point Position);
public sealed record AlignmentGuideMatch(SmartGuideLine Line, AlignmentAnchor Reference, Point Candidate);

/// <summary>Read-only visual detection. No corrected position and no dependency on snapping or documents.</summary>
public static class AlignmentGuideDetector
{
    public const double TolerancePixels = 6;
    public static IReadOnlyList<AlignmentGuideMatch> Detect(Point candidate, IEnumerable<AlignmentAnchor> references,
        double pixelsPerMm, double tolerancePixels = TolerancePixels)
    {
        if (!double.IsFinite(pixelsPerMm) || pixelsPerMm <= 0 || !double.IsFinite(tolerancePixels) || tolerancePixels < 0)
            throw new ArgumentOutOfRangeException(nameof(pixelsPerMm));
        var result = new List<AlignmentGuideMatch>();
        foreach (var anchor in references)
        {
            if (Math.Abs(candidate.X - anchor.Position.X) * pixelsPerMm <= tolerancePixels)
                result.Add(new(new(SmartGuideAxis.Vertical, anchor.Position.X, SmartGuideKind.Alignment), anchor, candidate));
            if (Math.Abs(candidate.Y - anchor.Position.Y) * pixelsPerMm <= tolerancePixels)
                result.Add(new(new(SmartGuideAxis.Horizontal, anchor.Position.Y, SmartGuideKind.Alignment), anchor, candidate));
        }
        return result;
    }
    public static IReadOnlyList<AlignmentGuideMatch> ForPath(IEnumerable<PathNode> nodes, IEnumerable<Guid> movingIds, double pixelsPerMm)
    {
        var moving = movingIds.ToHashSet();
        var snapshot = nodes.Select(n => new AlignmentAnchor(n.Id, n.Position)).ToArray();
        var references = snapshot.Where(n => !moving.Contains(n.Id)).ToArray();
        return snapshot.Where(n => moving.Contains(n.Id)).SelectMany(n => Detect(n.Position, references, pixelsPerMm)).ToArray();
    }
}
