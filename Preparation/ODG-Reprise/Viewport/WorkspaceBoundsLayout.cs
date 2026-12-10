// OpenDarkGrave
// Copyright (C) 2026 Le Sire de Grave (Pinel S)
//
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using Avalonia;
using OpenDarkLivery.Candidate.Core;
using ScreenPoint = Avalonia.Point;

namespace OpenDarkLivery.Candidate.Viewport;

/// <summary>
/// Screen-space layout of the independent document and machine bounds. Both
/// The machine stays at world origin; the document may include negative coordinates.
/// </summary>
public readonly record struct WorkspaceBoundsLayout(
    Rect WorkspaceBounds,
    Rect DocumentBounds,
    Rect VisibleWorldBounds)
{
    public static WorkspaceBoundsLayout Calculate(
        ViewportState viewportState,
        double documentWidthMm,
        double documentHeightMm,
        GraphicsWorkspaceBounds machineWorkspace,
        Size viewportSize, double documentOriginXmm = 0, double documentOriginYmm = 0)
    {
        ArgumentNullException.ThrowIfNull(viewportState);
        ArgumentNullException.ThrowIfNull(machineWorkspace);
        ValidateDimension(documentWidthMm, nameof(documentWidthMm));
        ValidateDimension(documentHeightMm, nameof(documentHeightMm));
        if (!double.IsFinite(viewportSize.Width) || !double.IsFinite(viewportSize.Height) ||
            viewportSize.Width < 0 || viewportSize.Height < 0)
            throw new ArgumentOutOfRangeException(nameof(viewportSize));

        if (!double.IsFinite(documentOriginXmm) || !double.IsFinite(documentOriginYmm))
            throw new ArgumentOutOfRangeException(nameof(documentOriginXmm));
        return new WorkspaceBoundsLayout(
            viewportState.WorldToScreenBounds(default, new(machineWorkspace.WidthMm, machineWorkspace.HeightMm)),
            viewportState.WorldToScreenBounds(new(documentOriginXmm, documentOriginYmm),
                new(documentOriginXmm + documentWidthMm, documentOriginYmm + documentHeightMm)),
            viewportState.ScreenToWorldBounds(default, new(viewportSize.Width, viewportSize.Height)));
    }

    private static void ValidateDimension(double value, string parameterName)
    {
        if (!double.IsFinite(value) || value <= 0)
            throw new ArgumentOutOfRangeException(parameterName, value, "The dimension must be finite and positive.");
    }
}
