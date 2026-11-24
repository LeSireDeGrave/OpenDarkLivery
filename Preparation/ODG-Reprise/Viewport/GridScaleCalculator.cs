using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Viewport;

public sealed record GridLine(double WorldValue, double ScreenPosition, bool IsMajor);

public sealed record GridLayout(
    double MajorStep,
    double MinorStep,
    bool ShowsMinorLines,
    IReadOnlyList<GridLine> Lines);

/// <summary>
/// Réutilise strictement les graduations des règles et filtre les mineures trop serrées.
/// </summary>
public static class GridScaleCalculator
{
    public const double MinimumMinorSpacingPixels = 10.0;

    public static GridLayout Calculate(
        double screenLength,
        double effectivePixelsPerMillimeter,
        double screenOrigin)
    {
        var ruler = RulerScaleCalculator.Calculate(
            screenLength,
            effectivePixelsPerMillimeter,
            screenOrigin);
        var showsMinorLines = ruler.MinorStep * effectivePixelsPerMillimeter >=
                              MinimumMinorSpacingPixels;
        var lines = ruler.Ticks
            .Where(tick => tick.IsMajor || showsMinorLines)
            .Select(tick => new GridLine(tick.WorldValue, tick.ScreenPosition, tick.IsMajor))
            .ToArray();
        return new GridLayout(
            ruler.MajorStep,
            ruler.MinorStep,
            showsMinorLines,
            lines);
    }
}
