// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Viewport;

/// <summary>Guards transient geometry before it reaches Avalonia's measure pipeline.</summary>
public static class LayoutGeometrySafety
{
    public static bool IsFinite(Point point) => double.IsFinite(point.X) && double.IsFinite(point.Y);

    public static bool CanMeasureLine(Point start, Point end) =>
        IsFinite(start) && IsFinite(end) && FiniteExtent(start.X, end.X) && FiniteExtent(start.Y, end.Y);

    public static bool CanMeasurePolyline(IEnumerable<Point>? points)
    {
        if (points == null) return false;
        var values = points.ToArray();
        if (values.Length < 2 || values.Any(point => !IsFinite(point))) return false;
        return FiniteExtent(values.Min(point => point.X), values.Max(point => point.X)) &&
            FiniteExtent(values.Min(point => point.Y), values.Max(point => point.Y));
    }

    public static bool IsValidSize(double width, double height) =>
        double.IsFinite(width) && double.IsFinite(height) && width >= 0 && height >= 0;

    private static bool FiniteExtent(double minimum, double maximum) =>
        double.IsFinite(minimum) && double.IsFinite(maximum) && maximum >= minimum && double.IsFinite(maximum - minimum);
}
