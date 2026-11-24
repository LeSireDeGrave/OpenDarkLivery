// SPDX-License-Identifier: GPL-3.0-or-later

using System;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Conversions physiques exactes utilisées par toute la chaîne typographique.</summary>
public static class TypographyUnits
{
    public const double MillimetersPerPoint = 25.4 / 72.0;

    public static double PointsToMillimeters(double points)
    {
        if (!double.IsFinite(points))
            throw new ArgumentOutOfRangeException(nameof(points));
        return points * MillimetersPerPoint;
    }

    public static double MillimetersToPoints(double millimeters)
    {
        if (!double.IsFinite(millimeters))
            throw new ArgumentOutOfRangeException(nameof(millimeters));
        return millimeters / MillimetersPerPoint;
    }
}
