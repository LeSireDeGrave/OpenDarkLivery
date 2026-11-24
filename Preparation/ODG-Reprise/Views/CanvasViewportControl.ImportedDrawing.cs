// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Avalonia;
using Avalonia.Threading;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Views;

public partial class CanvasViewportControl
{
    private ShapeBounds? _pendingImportedDrawingBounds;
    private bool _importedFitScheduled;

    /// <summary>Show a drawing at its original coordinates, including negative WCS positions.</summary>
    public void FitImportedDrawingAfterLayout(ShapeBounds bounds)
    {
        _initialWorkspaceFitCompleted = true;
        if (_pendingImportedDrawingBounds == null) InteractionSurface.LayoutUpdated += OnImportedDrawingLayoutUpdated;
        _pendingImportedDrawingBounds = bounds;
        ScheduleImportedDrawingFit();
    }

    private void OnImportedDrawingLayoutUpdated(object? sender, EventArgs e) => ScheduleImportedDrawingFit();

    public void CancelPendingImportedFit()
    {
        _pendingImportedDrawingBounds = null;
        InteractionSurface.LayoutUpdated -= OnImportedDrawingLayoutUpdated;
    }

    private void ScheduleImportedDrawingFit()
    {
        if (_importedFitScheduled || _pendingImportedDrawingBounds == null) return;
        _importedFitScheduled = true;
        Dispatcher.UIThread.Post(() =>
        {
            _importedFitScheduled = false;
            if (_pendingImportedDrawingBounds is not { } bounds) return;
            var size = InteractionSurface.Bounds.Size;
            if (!InteractionSurface.IsMeasureValid || !InteractionSurface.IsArrangeValid || size.Width <= 0 || size.Height <= 0) return;
            CancelPendingImportedFit();
            ViewportState.FitWorldSize(Math.Max(1, bounds.Width), Math.Max(1, bounds.Height), size, WorkspaceFitMarginScreenPx);
            var center = ViewportState.WorldToScreen(new Avalonia.Point((bounds.MinX + bounds.MaxX) / 2, (bounds.MinY + bounds.MaxY) / 2));
            ViewportState.PanBy(new Avalonia.Point(size.Width / 2 - center.X, size.Height / 2 - center.Y));
            ApplyViewportTransform(); ZoomChanged?.Invoke(this, EventArgs.Empty);
        }, DispatcherPriority.Loaded);
    }
}
