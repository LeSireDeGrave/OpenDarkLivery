// OpenDarkGrave
// Copyright (C) 2026 Le Sire de Grave (Pinel S)
//
// SPDX-License-Identifier: GPL-3.0-or-later

using System;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>
/// Physical usable bounds of the generic machine workspace. The workspace is
/// transient and is not part of the persisted project document.
/// </summary>
public sealed class GraphicsWorkspaceBounds
{
    public const double DefaultWidthMm = 400.0;
    public const double DefaultHeightMm = 400.0;
    public const double MaxDimensionMm = 100_000.0;

    private double _widthMm;
    private double _heightMm;

    public GraphicsWorkspaceBounds(
        double widthMm = DefaultWidthMm,
        double heightMm = DefaultHeightMm)
    {
        ValidateDimension(widthMm, nameof(widthMm));
        ValidateDimension(heightMm, nameof(heightMm));
        _widthMm = widthMm;
        _heightMm = heightMm;
    }

    public double WidthMm
    {
        get => _widthMm;
        set
        {
            ValidateDimension(value, nameof(WidthMm));
            _widthMm = value;
        }
    }

    public double HeightMm
    {
        get => _heightMm;
        set
        {
            ValidateDimension(value, nameof(HeightMm));
            _heightMm = value;
        }
    }

    /// <summary>Atomically updates both usable dimensions.</summary>
    public void Set(double widthMm, double heightMm)
    {
        ValidateDimension(widthMm, nameof(widthMm));
        ValidateDimension(heightMm, nameof(heightMm));
        _widthMm = widthMm;
        _heightMm = heightMm;
    }

    private static void ValidateDimension(double value, string parameterName)
    {
        if (!double.IsFinite(value) || value <= 0 || value > MaxDimensionMm)
        {
            throw new ArgumentOutOfRangeException(
                parameterName,
                value,
                $"The dimension must be finite, greater than zero, and at most {MaxDimensionMm} mm.");
        }
    }
}
