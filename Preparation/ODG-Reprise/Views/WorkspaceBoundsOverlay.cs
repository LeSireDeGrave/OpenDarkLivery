// OpenDarkGrave
// Copyright (C) 2026 Le Sire de Grave (Pinel S)
//
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Viewport;

namespace OpenDarkLivery.Candidate.Views;

/// <summary>Lightweight, non-interactive rendering of machine and document bounds.</summary>
public sealed class WorkspaceBoundsOverlay : Control
{
    private ViewportState? _viewportState;
    private double _documentWidthMm = Document.DefaultWidthMm;
    private double _documentHeightMm = Document.DefaultHeightMm;
    private double _documentOriginXmm, _documentOriginYmm;
    private GraphicsWorkspaceBounds _graphicsWorkspace = new();
    private ISolidColorBrush? _liveryPaint;

    public DocumentBackgroundMode DocumentBackground { get; private set; } = DocumentBackgroundMode.Light;
    public IBrush DocumentBackgroundBrush => _liveryPaint ?? (DocumentBackground == DocumentBackgroundMode.Dark
        ? GetBrush("DocumentDarkFillBrush") : SemanticThemeResource.GetBrush(this, "CanvasLightPageBrush", fallbackBrush: LightDocumentBrush));
    private static readonly IBrush LightDocumentBrush = new SolidColorBrush(Color.FromRgb(224, 224, 224));
    private static readonly IBrush LightGridBrush = new SolidColorBrush(Color.FromRgb(160, 160, 160));
    private static readonly IBrush DarkGridBrush = new SolidColorBrush(Color.FromRgb(100, 100, 100));

    public void SetDocumentBackground(DocumentBackgroundMode mode)
    {
        if (mode is not (DocumentBackgroundMode.Light or DocumentBackgroundMode.Dark))
            throw new ArgumentOutOfRangeException(nameof(mode));
        DocumentBackground = mode;
        InvalidateVisual();
    }

    internal void SetLiveryPaint(Color? color)
    {
        if (_liveryPaint?.Color == color) return;
        _liveryPaint = color.HasValue ? new SolidColorBrush(color.Value) : null;
        InvalidateVisual();
    }

    internal static bool IsDarkPaint(Color color) => color.R * .2126 + color.G * .7152 + color.B * .0722 < 145;

    public void SetViewportState(ViewportState viewportState)
    {
        _viewportState = viewportState ?? throw new ArgumentNullException(nameof(viewportState));
        InvalidateVisual();
    }

    public void SetDocumentSize(double widthMm, double heightMm, double originXmm = 0, double originYmm = 0)
    {
        // Layout validates without coupling this transient view to persistence.
        _ = WorkspaceBoundsLayout.Calculate(
            _viewportState ?? new ViewportState(), widthMm, heightMm, _graphicsWorkspace, Bounds.Size, originXmm, originYmm);
        _documentWidthMm = widthMm;
        _documentHeightMm = heightMm;
        _documentOriginXmm = originXmm; _documentOriginYmm = originYmm;
        InvalidateVisual();
    }

    public void SetGraphicsWorkspace(GraphicsWorkspaceBounds graphicsWorkspace)
    {
        _graphicsWorkspace = graphicsWorkspace ?? throw new ArgumentNullException(nameof(graphicsWorkspace));
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (_viewportState == null)
            return;

        var layout = WorkspaceBoundsLayout.Calculate(
            _viewportState, _documentWidthMm, _documentHeightMm, _graphicsWorkspace, Bounds.Size, _documentOriginXmm, _documentOriginYmm);
        var workspaceFill = GetBrush("GraphicsWorkspaceFillBrush");
        var workspaceBorder = GetBrush("GraphicsWorkspaceBorderBrush");
        var documentFill = DocumentBackgroundBrush;
        var documentBorder = GetBrush("DocumentBorderBrush");

        context.DrawRectangle(workspaceFill, new Pen(workspaceBorder, 1, dashStyle: DashStyle.Dash), layout.WorkspaceBounds);
        var page = layout.DocumentBounds;
        context.DrawRectangle(documentFill, null, page);
        // The document fill is opaque. Preserve the existing grid outside it and
        // draw matching world-aligned lines with local contrast only inside it.
        using (context.PushClip(page.Intersect(new Rect(Bounds.Size))))
        {
            var flag = SemanticThemeResource.GetBrush(this, "CanvasRacingPageFlagBrush", fallbackBrush: Brushes.Transparent);
            if (_liveryPaint == null && flag != Brushes.Transparent)
            {
                var width = Math.Min(page.Width * .68, 520);
                var height = Math.Min(page.Height * .35, 270);
                context.DrawRectangle(flag, null, new Rect(page.Right - width, page.Bottom - height, width, height));
            }
            var dark = _liveryPaint is { } paint ? IsDarkPaint(paint.Color) : DocumentBackground == DocumentBackgroundMode.Dark;
            var gridBrush = dark ? DarkGridBrush : LightGridBrush;
            var surface = dark ? "CanvasDarkPage" : "CanvasLightPage";
            AdaptiveGridControl.DrawLines(context, Bounds.Size, _viewportState,
                SemanticThemeResource.GetBrush(this, surface + "GridMajorBrush", fallbackBrush: gridBrush),
                SemanticThemeResource.GetBrush(this, surface + "GridMinorBrush", fallbackBrush: gridBrush),
                SemanticThemeResource.GetBrush(this, surface + "OriginBrush", "AccentBrush"));
        }
        context.DrawRectangle(null, new Pen(documentBorder, 1.5), page);
    }

    private IBrush GetBrush(string resourceKey) =>
        SemanticThemeResource.GetBrush(this, resourceKey);
}
