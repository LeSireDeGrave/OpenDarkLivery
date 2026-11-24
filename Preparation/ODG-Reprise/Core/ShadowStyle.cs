// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace OpenDarkLivery.Candidate.Core;

public enum ShadowKind { None, Sharp, Blurred }

/// <summary>Immutable appearance effect. Distances are document millimetres, in
/// document axes: positive X goes right, positive Y down. Transforms do not scale
/// or rotate these parameters. Sharp and blurred shadows retain distinct export semantics.</summary>
public sealed record ShadowStyle
{
    public const double MaximumOffsetMm = 1000;
    public const double MaximumBlurMm = 100;
    public bool Enabled { get; init; }
    public VectorColor Color { get; init; } = VectorColor.Black;
    public double Opacity { get; init; } = .5;
    public double OffsetX { get; init; } = 1.5;
    public double OffsetY { get; init; } = 1.5;
    public double Blur { get; init; } = 1;
    public ShadowKind Kind => !Enabled ? ShadowKind.None : Blur == 0 ? ShadowKind.Sharp : ShadowKind.Blurred;
    public void Validate()
    {
        if (!double.IsFinite(OffsetX) || Math.Abs(OffsetX) > MaximumOffsetMm ||
            !double.IsFinite(OffsetY) || Math.Abs(OffsetY) > MaximumOffsetMm ||
            !double.IsFinite(Blur) || Blur is < 0 or > MaximumBlurMm ||
            !double.IsFinite(Opacity) || Opacity is < 0 or > 1)
            throw new ArgumentOutOfRangeException(nameof(ShadowStyle));
    }
}
