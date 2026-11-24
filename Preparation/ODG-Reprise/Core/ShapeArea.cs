// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Informational geometric area in mm², independent of paint/stroke and document state.</summary>
public static class ShapeArea
{
    public static double? Calculate(IShape? source)
    {
        if (source == null || source is IGroupShape or ITextShape) return null;
        try
        {
            var shape = source is LinkedCloneShape clone ? clone.Materialize() : source;
            if (ShapeAreaGeometry.Topology(shape) != ShapeTopology.Closed) return null;
            if (shape.Type is ShapeType.Circle or ShapeType.Ellipse) return Math.PI * shape.Width * shape.Height / 4;
            if (shape is IRoundedPolygonShape rounded)
            {
                // Boundary shoelace plus exact circular segment area. Canonical corners already
                // include rotation, scale, clamped radii and reflected sweep direction.
                var corners = rounded.RoundedGeometry.Corners; double area = 0;
                var origin = corners[0].TangentIn;
                double Edge(Point a, Point b) => ((a.X-origin.X)*(b.Y-origin.Y)-(a.Y-origin.Y)*(b.X-origin.X))/2;
                for (var i = 0; i < corners.Count; i++)
                {
                    var c = corners[i]; var next = corners[(i+1)%corners.Count];
                    area += Edge(c.TangentIn, c.TangentOut) + Edge(c.TangentOut, next.TangentIn);
                    area += c.Radius*c.Radius*(c.SweepAngle-Math.Sin(c.SweepAngle))/2;
                }
                return Math.Abs(area);
            }
            return BooleanGeometry.FilledArea(ShapeAreaGeometry.NativePath(shape));
        }
        catch (Exception e) when (e is BooleanGeometryException or ArgumentException or InvalidOperationException or NotSupportedException or OverflowException)
        { return null; }
    }
}
