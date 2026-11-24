// OpenDarkGrave
// Copyright (C) 2026 Le Sire de Grave (Pinel S)
//
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using Avalonia;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Viewport;

/// <summary>
/// Fits the current machine workspace in a viewport. Dimensions are read from
/// the supplied mutable workspace on every call; no machine extent is cached.
/// </summary>
public static class WorkspaceViewportFitter
{
    public static void Fit(
        ViewportState viewportState,
        GraphicsWorkspaceBounds machineWorkspace,
        Size viewportSize,
        double screenMargin)
    {
        ArgumentNullException.ThrowIfNull(viewportState);
        ArgumentNullException.ThrowIfNull(machineWorkspace);
        viewportState.FitWorldSize(
            machineWorkspace.WidthMm,
            machineWorkspace.HeightMm,
            viewportSize,
            screenMargin);
        viewportState.SetCurrentZoomAsReference();
    }
}
