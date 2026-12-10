// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Views;

public partial class CanvasViewportControl
{
    internal static readonly TimeSpan ImportFeedbackDuration = TimeSpan.FromMilliseconds(1500);
    internal ShapeBounds? ImportFeedbackBounds { get; private set; }
    private ShapeBounds? _pendingImportFeedback;
    private bool _importFeedbackScheduled;
    private readonly DispatcherTimer _importFeedbackTimer = new() { Interval = ImportFeedbackDuration };

    public void ShowImportFeedback(ShapeBounds bounds)
    {
        ClearImportFeedback();
        CancelPendingImportedFit();
        if (!double.IsFinite(bounds.MinX) || !double.IsFinite(bounds.MinY) ||
            !double.IsFinite(bounds.MaxX) || !double.IsFinite(bounds.MaxY)) return;
        _initialWorkspaceFitCompleted = true;
        _pendingImportFeedback = bounds;
        InteractionSurface.LayoutUpdated += OnImportFeedbackLayoutUpdated;
        ScheduleImportFeedback();
    }

    public void ClearImportFeedback()
    {
        _pendingImportFeedback = null;
        InteractionSurface.LayoutUpdated -= OnImportFeedbackLayoutUpdated;
        _importFeedbackTimer.Stop();
        _importFeedbackTimer.Tick -= OnImportFeedbackElapsed;
        if (ImportFeedbackBounds == null) return;
        ImportFeedbackBounds = null;
        RedrawTransformationOverlay();
    }

    private void OnImportFeedbackElapsed(object? sender, EventArgs e) => ClearImportFeedback();
    private void OnImportFeedbackLayoutUpdated(object? sender, EventArgs e) => ScheduleImportFeedback();

    private void ScheduleImportFeedback()
    {
        if (_importFeedbackScheduled || _pendingImportFeedback == null) return;
        _importFeedbackScheduled = true;
        Dispatcher.UIThread.Post(() =>
        {
            _importFeedbackScheduled = false;
            if (_pendingImportFeedback is not { } bounds) return;
            var size = InteractionSurface.Bounds.Size;
            if (!InteractionSurface.IsMeasureValid || !InteractionSurface.IsArrangeValid ||
                size.Width <= 0 || size.Height <= 0) return;
            _pendingImportFeedback = null;
            InteractionSurface.LayoutUpdated -= OnImportFeedbackLayoutUpdated;
            var frame = ViewportState.WorldToScreenBounds(new(bounds.MinX, bounds.MinY), new(bounds.MaxX, bounds.MaxY));
            // A partially visible import is already locatable: preserve the camera.
            if (frame.Right < 0 || frame.Left > size.Width || frame.Bottom < 0 || frame.Top > size.Height)
            {
                static double Pan(double min, double max, double extent)
                {
                    const double margin = 12;
                    // Oversize imports retain zoom and are centered on the off-screen axis.
                    if (max - min > extent - 2 * margin) return extent / 2 - (min + max) / 2;
                    return max < margin ? margin - min : min > extent - margin ? extent - margin - max : 0;
                }
                ViewportState.PanBy(new(Pan(frame.Left, frame.Right, size.Width), Pan(frame.Top, frame.Bottom, size.Height)));
                ApplyViewportTransform();
                ZoomChanged?.Invoke(this, EventArgs.Empty);
            }
            ImportFeedbackBounds = bounds;
            _importFeedbackTimer.Tick += OnImportFeedbackElapsed;
            _importFeedbackTimer.Start();
            RedrawTransformationOverlay();
        }, DispatcherPriority.Loaded);
    }

    private void DrawImportFeedback()
    {
        if (ImportFeedbackBounds is not { } bounds) return;
        var projected = ViewportState.WorldToScreenBounds(new(bounds.MinX, bounds.MinY), new(bounds.MaxX, bounds.MaxY));
        var size = InteractionSurface.Bounds.Size;
        // Keep the outline locatable even when the import spans the entire viewport.
        var left = Math.Max(2, projected.Left - 4); var top = Math.Max(2, projected.Top - 4);
        var right = Math.Min(size.Width - 2, projected.Right + 4); var bottom = Math.Min(size.Height - 2, projected.Bottom + 4);
        if (right <= left || bottom <= top) return;
        var frame = new Avalonia.Controls.Shapes.Rectangle
        {
            Name = "ImportFeedbackFrame", Width = right - left,
            Height = bottom - top, Stroke = GetSemanticBrush("AccentBrush"),
            StrokeThickness = 3, RadiusX = 4, RadiusY = 4, IsHitTestVisible = false, Focusable = false
        };
        Canvas.SetLeft(frame, left); Canvas.SetTop(frame, top);
        InteractionOverlayCanvas.Children.Add(frame);
    }
}
