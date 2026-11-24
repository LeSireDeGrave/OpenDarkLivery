// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>UI projection of the existing matrix, not a second canonical transform.
/// X is the tilt of its Y axis; Y is the tilt of its X axis, modulo reflection.</summary>
public static class AffineShear
{
    public const double MaximumDegrees = 85;
    public static double Angle(DocumentAffine matrix, bool horizontal) =>
        Math.Atan(horizontal ? matrix.C / matrix.D : matrix.B / matrix.A) * 180 / Math.PI;

    public static DocumentAffine Delta(bool horizontal, double factor, Point pivot) =>
        DocumentAffine.Around(pivot, horizontal ? DocumentAffine.ShearX(factor) : DocumentAffine.ShearY(factor));

    public static DocumentAffine ToAngle(DocumentAffine matrix, bool horizontal, double degrees, Point pivot)
    {
        if (!double.IsFinite(degrees) || Math.Abs(degrees) > MaximumDegrees)
            throw new ArgumentException("L'inclinaison doit être comprise entre -85° et 85°.");
        var denominator = horizontal ? matrix.D : matrix.A;
        if (Math.Abs(denominator) < 1e-9)
            throw new ArgumentException("Cet axe est à 90° ; utilisez l'autre axe ou la rotation avant de modifier cette valeur.");
        var current = horizontal ? matrix.C / matrix.D : matrix.B / matrix.A;
        return Delta(horizontal, Math.Tan(degrees * Math.PI / 180) - current, pivot);
    }

    public static ShapeBounds Bounds(IEnumerable<IShape> shapes)
    {
        var bounds = shapes.Select(s => s.GetWorldBounds()).ToArray();
        return new(bounds.Min(b => b.MinX), bounds.Min(b => b.MinY), bounds.Max(b => b.MaxX), bounds.Max(b => b.MaxY));
    }
    public static Point Pivot(IReadOnlyList<IShape> shapes, Point? collective = null)
    {
        if (shapes.Count == 1 && shapes[0] is not IGroupShape)
            return AffineGeometry.ToWorld(shapes[0], new(shapes[0].RotationPivotX, shapes[0].RotationPivotY));
        if (shapes.Count == 1 && shapes[0] is GroupShape { AffinePivot: { } pivot } group)
            return AffineGeometry.ToWorld(group, pivot);
        var bounds = Bounds(shapes);
        return collective ?? new(bounds.CenterX, bounds.CenterY);
    }
}
