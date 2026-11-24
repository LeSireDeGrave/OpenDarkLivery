// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Core;

public static partial class BooleanGeometry
{
    /// <summary>Read-only area of the existing non-zero filled path, using PathOps for overlaps/holes
    /// and the existing exact polynomial integral. Same local precision limits as Boolean tools.</summary>
    internal static double FilledArea(ITypedPathShape source)
    {
        var contours = ContourGeometry.Contours(source).ToArray();
        var bounds = ((IShape)source).GetWorldBounds(); var origin = new Point(bounds.CenterX, bounds.CenterY);
        using var path = BuildPath(contours, origin); using var simplified = new SKPath();
        if (!path.Simplify(simplified)) throw new BooleanGeometryException("Surface non calculable.");
        using var winding = ToCoreWinding(simplified);
        using var iterator = winding.CreateRawIterator(); var points = new SKPoint[4];
        SKPoint first = default, last = default; double area = 0;
        static double Edge(SKPoint a, SKPoint b) => ((double)a.X * b.Y - (double)a.Y * b.X) / 2;
        while (true)
        {
            var verb = iterator.Next(points);
            switch (verb)
            {
                case SKPathVerb.Done: return Math.Abs(area);
                case SKPathVerb.Move: first = last = points[0]; break;
                case SKPathVerb.Line: area += Edge(points[0], points[1]); last = points[1]; break;
                case SKPathVerb.Quad: area += CurveArea(points, true); last = points[2]; break;
                case SKPathVerb.Cubic: area += CurveArea(points, false); last = points[3]; break;
                case SKPathVerb.Close: area += Edge(last, first); last = first; break;
                default: throw new BooleanGeometryException("Surface non prise en charge.");
            }
        }
    }
}
