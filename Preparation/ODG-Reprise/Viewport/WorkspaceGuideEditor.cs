// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using Avalonia;
using OpenDarkLivery.Candidate.Core;
using ScreenPoint = Avalonia.Point;

namespace OpenDarkLivery.Candidate.Viewport;

public static class WorkspaceGuideEditor
{
    public static WorkspaceGuide Create(GuideOrientation orientation, ScreenPoint screenPoint, ViewportState viewport)
    {
        ArgumentNullException.ThrowIfNull(viewport);
        var world = viewport.ScreenToWorld(screenPoint);
        return new WorkspaceGuide(orientation,
            orientation == GuideOrientation.Horizontal ? world.Y : world.X);
    }

    public static bool Move(WorkspaceGuide guide, ScreenPoint screenPoint, ViewportState viewport)
    {
        ArgumentNullException.ThrowIfNull(guide);
        ArgumentNullException.ThrowIfNull(viewport);
        if (guide.IsLocked) return false;
        var world = viewport.ScreenToWorld(screenPoint);
        guide.PositionMm = guide.Orientation == GuideOrientation.Horizontal ? world.Y : world.X;
        return true;
    }
}
