// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using Avalonia;
using OpenDarkLivery.Candidate.Core;
using ScreenPoint = Avalonia.Point;

namespace OpenDarkLivery.Candidate.Viewport;

public static class WorkspaceGuideHitTester
{
    public const double HitToleranceScreenPx = 6;

    public static WorkspaceGuide? HitTest(
        IEnumerable<WorkspaceGuide> guides,
        ScreenPoint screenPoint,
        ViewportState viewport,
        bool guidesVisible = true)
    {
        ArgumentNullException.ThrowIfNull(guides);
        ArgumentNullException.ThrowIfNull(viewport);
        if (!guidesVisible) return null;
        var world = viewport.ScreenToWorld(screenPoint);
        WorkspaceGuide? closest = null;
        var closestDistance = HitToleranceScreenPx;
        foreach (var guide in guides)
        {
            if (!guide.IsVisible) continue;
            var coordinate = guide.Orientation == GuideOrientation.Horizontal ? world.Y : world.X;
            var distance = Math.Abs(coordinate - guide.PositionMm) * viewport.EffectivePixelsPerMillimeter;
            if (distance <= closestDistance)
            {
                closest = guide;
                closestDistance = distance;
            }
        }
        return closest;
    }
}
