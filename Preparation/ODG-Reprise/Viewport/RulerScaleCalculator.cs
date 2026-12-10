using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Viewport;

public sealed record RulerTick(double WorldValue, double ScreenPosition, bool IsMajor);

public sealed record RulerLayout(
    double MajorStep,
    double MinorStep,
    double FirstMajorValue,
    IReadOnlyList<RulerTick> Ticks);

/// <summary>
/// Calcule des graduations millimétriques lisibles dans la famille 1/2/5 × 10ⁿ.
/// </summary>
public static class RulerScaleCalculator
{
    public const double TargetMajorSpacingPixels = 80.0;

    public static RulerLayout Calculate(
        double screenLength,
        double effectivePixelsPerMillimeter,
        double screenOrigin, bool reverse = false)
    {
        if (reverse)
        {
            var layout = Calculate(screenLength, effectivePixelsPerMillimeter, screenLength - screenOrigin);
            return layout with { Ticks = layout.Ticks.Reverse().Select(tick =>
                tick with { ScreenPosition = screenLength - tick.ScreenPosition }).ToArray() };
        }
        ValidateFinite(screenLength, nameof(screenLength));
        ValidateFinite(effectivePixelsPerMillimeter, nameof(effectivePixelsPerMillimeter));
        ValidateFinite(screenOrigin, nameof(screenOrigin));
        if (screenLength < 0)
            throw new ArgumentOutOfRangeException(nameof(screenLength));
        if (effectivePixelsPerMillimeter <= 0)
            throw new ArgumentOutOfRangeException(nameof(effectivePixelsPerMillimeter));

        var majorStep = ChooseMajorStep(effectivePixelsPerMillimeter);
        var minorStep = majorStep / 5.0;
        var worldMinimum = -screenOrigin / effectivePixelsPerMillimeter;
        var worldMaximum = (screenLength - screenOrigin) / effectivePixelsPerMillimeter;
        var firstMajor = Math.Ceiling(worldMinimum / majorStep) * majorStep;
        var firstMinor = Math.Ceiling(worldMinimum / minorStep) * minorStep;
        var ticks = new List<RulerTick>();

        for (var value = firstMinor; value <= worldMaximum + minorStep * 1e-9; value += minorStep)
        {
            var normalizedValue = Math.Abs(value) < minorStep * 1e-9 ? 0 : value;
            var majorRatio = normalizedValue / majorStep;
            var isMajor = Math.Abs(majorRatio - Math.Round(majorRatio)) < 1e-8;
            var screenPosition = screenOrigin + normalizedValue * effectivePixelsPerMillimeter;
            if (double.IsFinite(screenPosition))
                ticks.Add(new RulerTick(normalizedValue, screenPosition, isMajor));
        }

        return new RulerLayout(majorStep, minorStep, firstMajor, ticks);
    }

    public static double ChooseMajorStep(double effectivePixelsPerMillimeter)
    {
        ValidateFinite(effectivePixelsPerMillimeter, nameof(effectivePixelsPerMillimeter));
        if (effectivePixelsPerMillimeter <= 0)
            throw new ArgumentOutOfRangeException(nameof(effectivePixelsPerMillimeter));

        var desiredWorldStep = TargetMajorSpacingPixels / effectivePixelsPerMillimeter;
        var magnitude = Math.Pow(10, Math.Floor(Math.Log10(desiredWorldStep)));
        var candidates = new[] { magnitude, 2 * magnitude, 5 * magnitude, 10 * magnitude };
        var best = candidates[0];
        var bestDistance = Math.Abs(best * effectivePixelsPerMillimeter - TargetMajorSpacingPixels);
        foreach (var candidate in candidates)
        {
            var distance = Math.Abs(candidate * effectivePixelsPerMillimeter - TargetMajorSpacingPixels);
            if (distance < bestDistance)
            {
                best = candidate;
                bestDistance = distance;
            }
        }

        return best;
    }

    private static void ValidateFinite(double value, string parameterName)
    {
        if (!double.IsFinite(value))
            throw new ArgumentOutOfRangeException(parameterName);
    }
}
