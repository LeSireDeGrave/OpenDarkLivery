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
        WorkspaceGuide? closest = null;
        var closestDistance = HitToleranceScreenPx;
        foreach (var guide in guides)
        {
            if (!guide.IsVisible) continue;
            var screen = viewport.WorldToScreen(guide.Orientation == GuideOrientation.Horizontal
                ? new ScreenPoint(0, guide.PositionMm) : new ScreenPoint(guide.PositionMm, 0));
            var distance = guide.Orientation == GuideOrientation.Horizontal
                ? Math.Abs(screenPoint.Y - screen.Y) : Math.Abs(screenPoint.X - screen.X);
            if (distance <= closestDistance)
            {
                closest = guide;
                closestDistance = distance;
            }
        }
        return closest;
    }
}
