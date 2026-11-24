// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Viewport;

/// <summary>
/// Owns the lifetime of visuals recreated for each drawing-canvas frame.
/// </summary>
public static class DrawingCanvasFramePolicy
{
    public static void RemovePrevious<T>(ICollection<T> visuals, params T?[] preserved) where T : class
    {
        ArgumentNullException.ThrowIfNull(visuals);
        foreach (var visual in visuals.Where(visual => !preserved.Any(item => ReferenceEquals(visual, item))).ToArray())
            visuals.Remove(visual);
    }
}
