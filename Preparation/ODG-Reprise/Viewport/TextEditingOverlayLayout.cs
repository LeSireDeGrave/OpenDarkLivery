// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Linq;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Viewport;

/// <summary>Transient UI geometry for the in-place text editing outline.</summary>
public sealed record TextEditingOverlayLayout(
    IReadOnlyList<Point> WorldPoints,
    double StrokeThicknessWorld,
    double Opacity)
{
    public const double StrokeThicknessScreenPx = 1;
    public const double DefaultOpacity = .55;

    public static TextEditingOverlayLayout? Create(
        ITextShape text,
        bool isEditing,
        double effectivePixelsPerMillimeter)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!isEditing) return null;
        var points = TextRenderBounds.SelectionPoints(text).ToArray();
        if (points.Length != 4) return null;
        return new TextEditingOverlayLayout(points,
            EditingInteractionMetrics.ToWorldUnits(
                StrokeThicknessScreenPx, effectivePixelsPerMillimeter),
            DefaultOpacity);
    }
}
