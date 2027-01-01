// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 LeSireDeGrave (Pinel S.)
// Extracted/adapted for OpenDarkLivery, 2026-11-19. See Docs/ODL-PROVENANCE.json.
using System;
using Avalonia;

namespace OpenDarkLivery.App.Viewport;

/// <summary>
/// Conversion entre le monde métier en millimètres et l'écran en pixels.
/// L'échelle initiale de 1 px/mm préserve exactement le rendu historique.
/// </summary>
public sealed class ViewportState
{
    public const double DefaultPixelsPerMillimeter = 1.0;
    public const double MinZoom = 0.05;
    // Maximum user zoom relative to the fitted 100% view: 25,600%.
    public const double MaxZoom = 256.0;
    // Keep automatic framing unchanged; it establishes the presentation reference.
    public const double MaxFitZoom = 32.0;

    public ViewportState(
        double pixelsPerMillimeter = DefaultPixelsPerMillimeter,
        Point? screenOrigin = null)
    {
        if (!double.IsFinite(pixelsPerMillimeter) || pixelsPerMillimeter <= 0)
            throw new ArgumentOutOfRangeException(nameof(pixelsPerMillimeter));

        var origin = screenOrigin ?? default;
        ValidatePoint(origin, nameof(screenOrigin));
        PixelsPerMillimeter = pixelsPerMillimeter;
        ScreenOrigin = origin;
        Zoom = 1.0;
        ReferenceZoom = Zoom;
    }

    public double PixelsPerMillimeter { get; }
    public double Zoom { get; private set; }
    public double ReferenceZoom { get; private set; }
    public double MaximumZoom => ReferenceZoom * MaxZoom;
    public int ZoomPercentage => (int)Math.Round(
        Zoom / ReferenceZoom * 100,
        MidpointRounding.AwayFromZero);
    public double EffectivePixelsPerMillimeter => PixelsPerMillimeter * Zoom;
    public Point ScreenOrigin { get; private set; }

    public Point WorldToScreen(Point worldMillimeters)
    {
        ValidatePoint(worldMillimeters, nameof(worldMillimeters));
        return ValidateResult(new Point(
            ScreenOrigin.X + worldMillimeters.X * EffectivePixelsPerMillimeter,
            ScreenOrigin.Y + worldMillimeters.Y * EffectivePixelsPerMillimeter));
    }

    public Point ScreenToWorld(Point screenPixels)
    {
        ValidatePoint(screenPixels, nameof(screenPixels));
        return ValidateResult(new Point(
            (screenPixels.X - ScreenOrigin.X) / EffectivePixelsPerMillimeter,
            (screenPixels.Y - ScreenOrigin.Y) / EffectivePixelsPerMillimeter));
    }

    public Point ScreenDeltaToWorld(Point screenDelta)
    {
        ValidatePoint(screenDelta, nameof(screenDelta));
        return ValidateResult(new Point(
            screenDelta.X / EffectivePixelsPerMillimeter,
            screenDelta.Y / EffectivePixelsPerMillimeter));
    }

    /// <summary>
    /// Déplace la vue d'un delta écran sans modifier les coordonnées monde.
    /// </summary>
    public void PanBy(Point screenDelta)
    {
        ValidatePoint(screenDelta, nameof(screenDelta));
        var newOrigin = new Point(
            ScreenOrigin.X + screenDelta.X,
            ScreenOrigin.Y + screenDelta.Y);
        ValidatePoint(newOrigin, nameof(screenDelta));
        ScreenOrigin = newOrigin;
    }

    /// <summary>
    /// Modifie le zoom en gardant invariant le point monde situé sous l'ancre écran.
    /// </summary>
    public void ZoomAt(Point screenAnchor, double zoomFactor)
    {
        ValidatePoint(screenAnchor, nameof(screenAnchor));
        if (!double.IsFinite(zoomFactor) || zoomFactor <= 0)
            throw new ArgumentOutOfRangeException(nameof(zoomFactor));

        var worldAnchor = ScreenToWorld(screenAnchor);
        var newZoom = Math.Clamp(Zoom * zoomFactor, MinZoom, MaximumZoom);
        if (newZoom == Zoom)
            return;

        var newScale = PixelsPerMillimeter * newZoom;
        var newOrigin = new Point(
            screenAnchor.X - worldAnchor.X * newScale,
            screenAnchor.Y - worldAnchor.Y * newScale);
        ValidatePoint(newOrigin, nameof(screenAnchor));

        Zoom = newZoom;
        ScreenOrigin = newOrigin;
    }

    /// <summary>
    /// Fits world bounds starting at (0, 0) inside the viewport while keeping
    /// a screen-space margin. Only the camera zoom and origin are changed.
    /// </summary>
    public void FitWorldSize(
        double worldWidthMm,
        double worldHeightMm,
        Size viewportSize,
        double screenMargin)
    {
        if (!double.IsFinite(worldWidthMm) || worldWidthMm <= 0)
            throw new ArgumentOutOfRangeException(nameof(worldWidthMm));
        if (!double.IsFinite(worldHeightMm) || worldHeightMm <= 0)
            throw new ArgumentOutOfRangeException(nameof(worldHeightMm));
        if (!double.IsFinite(viewportSize.Width) || !double.IsFinite(viewportSize.Height) ||
            viewportSize.Width <= 0 || viewportSize.Height <= 0)
            throw new ArgumentOutOfRangeException(nameof(viewportSize));
        if (!double.IsFinite(screenMargin) || screenMargin < 0)
            throw new ArgumentOutOfRangeException(nameof(screenMargin));

        var availableWidth = Math.Max(0, viewportSize.Width - 2 * screenMargin);
        var availableHeight = Math.Max(0, viewportSize.Height - 2 * screenMargin);
        var zoomX = availableWidth / (worldWidthMm * PixelsPerMillimeter);
        var zoomY = availableHeight / (worldHeightMm * PixelsPerMillimeter);
        Zoom = Math.Clamp(Math.Min(zoomX, zoomY), MinZoom, MaxFitZoom);

        var fittedWidth = worldWidthMm * EffectivePixelsPerMillimeter;
        var fittedHeight = worldHeightMm * EffectivePixelsPerMillimeter;
        ScreenOrigin = new Point(
            (viewportSize.Width - fittedWidth) / 2,
            (viewportSize.Height - fittedHeight) / 2);
        ValidatePoint(ScreenOrigin, nameof(viewportSize));
    }

    /// <summary>
    /// Makes the current internal zoom the 100% presentation baseline without
    /// changing the camera matrix or any world/screen conversion.
    /// </summary>
    public void SetCurrentZoomAsReference() => ReferenceZoom = Zoom;

    private static void ValidatePoint(Point point, string parameterName)
    {
        if (!double.IsFinite(point.X) || !double.IsFinite(point.Y))
            throw new ArgumentOutOfRangeException(parameterName, "Les coordonnées doivent être finies.");
    }

    private static Point ValidateResult(Point point)
    {
        ValidatePoint(point, "result");
        return point;
    }
}
