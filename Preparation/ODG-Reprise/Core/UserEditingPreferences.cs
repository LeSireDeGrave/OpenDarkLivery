// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>
/// Typed user editing preferences. The editing-guide menu updates this state;
/// visual preferences use the existing application-level store, outside documents.
/// </summary>
public sealed class UserEditingPreferences
{
    public EditingGuidePreferences EditingGuides { get; } = new();
    // Compatibility entry point: every interaction shares the same preference.
    public LineAngularConstraintPreferences LineAngularConstraint => EditingGuides.Angles;
    public bool ShowContextualInformation { get; set; } = true;
}

public sealed class EditingGuidePreferences
{
    public bool ShowSelectionFrame { get; set; } = true;
    public bool ShowHandles { get; set; } = true;
    public bool ShowNodes { get; set; } = true;
    public bool ShowBezierHandles { get; set; } = true;
    public bool ShowBezierLines { get; set; } = true;
    public bool ShowAlignment { get; set; } = true;
    public bool ShowAngles { get; set; } = true;
    public bool ShowDistances { get; set; } = true;
    public bool ShowPivot { get; set; } = true;
    [JsonIgnore]
    public LineAngularConstraintPreferences Angles { get; } = new();

    public void CopyVisibilityFrom(EditingGuidePreferences source)
    {
        ShowSelectionFrame = source.ShowSelectionFrame; ShowHandles = source.ShowHandles;
        ShowNodes = source.ShowNodes; ShowBezierHandles = source.ShowBezierHandles;
        ShowBezierLines = source.ShowBezierLines; ShowAlignment = source.ShowAlignment;
        ShowAngles = source.ShowAngles; ShowDistances = source.ShowDistances; ShowPivot = source.ShowPivot;
    }
}

public sealed class LineAngularConstraintPreferences
{
    public const double DefaultCardinalToleranceDegrees = 3;
    public const double DefaultShiftIncrementDegrees = 15;
    public static IReadOnlyList<double> SuggestedShiftIncrementsDegrees { get; } =
        new[] { 5d, 10d, 15d, 30d, 45d, 90d };

    private double _cardinalToleranceDegrees = DefaultCardinalToleranceDegrees;
    private double _shiftIncrementDegrees = DefaultShiftIncrementDegrees;
    private double _incrementDegrees = 45;

    public double IncrementDegrees
    {
        get => _incrementDegrees;
        set => _incrementDegrees = Validate(value, 0.1, 180, nameof(IncrementDegrees));
    }

    public bool IsEnabled { get; set; } = true;
    public double CardinalToleranceDegrees
    {
        get => _cardinalToleranceDegrees;
        set => _cardinalToleranceDegrees = Validate(value, 0, 45, nameof(CardinalToleranceDegrees));
    }
    public double ShiftIncrementDegrees
    {
        get => _shiftIncrementDegrees;
        set => _shiftIncrementDegrees = Validate(value, 0.1, 180, nameof(ShiftIncrementDegrees));
    }

    private static double Validate(double value, double minimum, double maximum, string name) =>
        double.IsFinite(value) && value >= minimum && value <= maximum
            ? value
            : throw new ArgumentOutOfRangeException(name);
}
