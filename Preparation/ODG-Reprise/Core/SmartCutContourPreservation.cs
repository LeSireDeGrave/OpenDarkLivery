// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Keep uncontacted native contours when the partition rebuilds their boundary.</summary>
internal static class SmartCutContourPreservation
{
    internal static IShape[] Restore(IShape source, IShape blade, IReadOnlyList<IShape> pieces)
    {
        if (source is not CompoundPathShape compound || pieces.Count == 0) return pieces.ToArray();
        // Contacts are measured against the finite canonical gesture, never its infinite line.
        var input = PathSplitCore.Prepare(new[] { source, blade });
        var hits = PathSplitCore.CollectIntersections(input);
        var touched = hits.Intersections.Where(h => h.A.SourceId != h.B.SourceId)
            .SelectMany(h => new[] { h.A.ContourId, h.B.ContourId }).ToHashSet();
        var contours = pieces.Cast<ITypedPathShape>().Select(p => ContourGeometry.Contours(p).ToArray()).ToArray();
        var restored = new HashSet<(int Piece, int Contour)>();
        foreach (var original in compound.Contours.Where(c => !touched.Contains(c.Id)))
        {
            var matches = new List<(int Piece, int Contour)>();
            for (var i = 0; i < contours.Length; i++)
                for (var j = 0; j < contours[i].Length; j++)
                    if (SameBoundary(original, contours[i][j])) matches.Add((i, j));
            // A historical overlapping contour may not bound the normalized filled area.
            // Do not resurrect it. An ambiguous correspondence must never choose a neighbour.
            if (matches.Count == 0) continue;
            if (matches.Count != 1 || !restored.Add(matches[0])) throw new SmartCutRefusal("SmartCut.Ambiguous");
            var (piece, contour) = matches[0];
            contours[piece][contour] = original;
        }
        return pieces.Select((old, i) =>
        {
            if (!restored.Any(at => at.Piece == i)) return old;
            IShape result = contours[i].Length == 1 ? ContourGeometry.PathCopy(contours[i][0]) :
                new CompoundPathShape(contours[i]) { FillRule = compound.FillRule == PathFillRule.EvenOdd ? PathFillRule.EvenOdd : PathFillRule.NonZero };
            ContourGeometry.CopyStyle(old, result);
            // EvenOdd originals may have the opposite hole winding to the normalized output.
            if (result is CompoundPathShape path && compound.FillRule == PathFillRule.EvenOdd) path.FillRule = PathFillRule.EvenOdd;
            result.VisualStyle.Shadow = old.VisualStyle.Shadow;
            result.DocumentTransform = old.DocumentTransform;
            result.IsFlattened = old.IsFlattened;
            return result;
        }).ToArray();
    }

    private static bool SameBoundary(ITypedPathShape original, ITypedPathShape rebuilt)
    {
        // Partition/PathOps uses floats and may split an untouched cubic into several
        // restrictions. Compare the entire closed boundary in both directions before
        // restoring exact native nodes/controls; proximity of one point is insufficient.
        const double tolerance = StainedGlassGeometry.CurveToleranceMm;
        if (original.IsClosed != rebuilt.IsClosed) return false;
        var a = ContourGeometry.Flatten(original, tolerance / 8);
        var b = ContourGeometry.Flatten(rebuilt, tolerance / 8);
        static ShapeBounds Bounds(IReadOnlyList<Point> points) => new(points.Min(p => p.X), points.Min(p => p.Y), points.Max(p => p.X), points.Max(p => p.Y));
        var x = Bounds(a); var y = Bounds(b);
        if (Math.Abs(x.MinX-y.MinX) > tolerance || Math.Abs(x.MinY-y.MinY) > tolerance ||
            Math.Abs(x.MaxX-y.MaxX) > tolerance || Math.Abs(x.MaxY-y.MaxY) > tolerance) return false;
        bool OnBoundary(Point p, IReadOnlyList<Point> boundary)
        {
            for (var i = 1; i < boundary.Count; i++)
            {
                var start = boundary[i-1]; var end = boundary[i];
                var dx = end.X-start.X; var dy = end.Y-start.Y;
                var length = dx*dx+dy*dy;
                var t = length == 0 ? 0 : Math.Clamp(((p.X-start.X)*dx+(p.Y-start.Y)*dy)/length, 0, 1);
                if (p.DistanceTo(new Point(start.X+t*dx, start.Y+t*dy)) <= tolerance) return true;
            }
            return false;
        }
        return a.All(p => OnBoundary(p, b)) && b.All(p => OnBoundary(p, a));
    }
}
