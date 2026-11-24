// SPDX-License-Identifier: GPL-3.0-or-later

using System;

namespace OpenDarkLivery.Candidate.Core;

public enum RotationPivotAnchor
{
    TopLeft, TopCenter, TopRight,
    MiddleLeft, Center, MiddleRight,
    BottomLeft, BottomCenter, BottomRight
}

/// <summary>Placement déterministe d'un pivot sur les neuf ancres des bounds monde.</summary>
public static class RotationPivotPlacement
{
    public static Point Resolve(ShapeBounds bounds, RotationPivotAnchor anchor)
    {
        var x = anchor switch
        {
            RotationPivotAnchor.TopLeft or RotationPivotAnchor.MiddleLeft or RotationPivotAnchor.BottomLeft => bounds.MinX,
            RotationPivotAnchor.TopCenter or RotationPivotAnchor.Center or RotationPivotAnchor.BottomCenter => bounds.CenterX,
            RotationPivotAnchor.TopRight or RotationPivotAnchor.MiddleRight or RotationPivotAnchor.BottomRight => bounds.MaxX,
            _ => throw new ArgumentOutOfRangeException(nameof(anchor))
        };
        var y = anchor switch
        {
            RotationPivotAnchor.TopLeft or RotationPivotAnchor.TopCenter or RotationPivotAnchor.TopRight => bounds.MinY,
            RotationPivotAnchor.MiddleLeft or RotationPivotAnchor.Center or RotationPivotAnchor.MiddleRight => bounds.CenterY,
            RotationPivotAnchor.BottomLeft or RotationPivotAnchor.BottomCenter or RotationPivotAnchor.BottomRight => bounds.MaxY,
            _ => throw new ArgumentOutOfRangeException(nameof(anchor))
        };
        return new Point(x, y);
    }
}
