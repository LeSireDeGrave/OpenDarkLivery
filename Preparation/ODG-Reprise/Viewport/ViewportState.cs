using System;
using Avalonia;

namespace OpenDarkLivery.Candidate.Viewport;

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
    internal Rect DisplayPage { get; set; }
    internal bool UsePageDisplayOrigin { get; set; }
    internal Point DisplayOrigin => UsePageDisplayOrigin
        ? WorldToScreenBounds(DisplayPage.TopLeft,DisplayPage.BottomRight).TopLeft : ScreenOrigin;
    internal Point DisplayCoordinates(Point world)
    {
        if(!UsePageDisplayOrigin)return world;
        var delta=WorldToScreen(world)-DisplayOrigin;
        return new Point(delta.X/EffectivePixelsPerMillimeter,delta.Y/EffectivePixelsPerMillimeter);
    }
    internal int QuarterTurns { get; private set; }
    internal readonly record struct Camera(Point Origin, double Zoom, double ReferenceZoom, int QuarterTurns);
    internal Camera CaptureCamera() => new(ScreenOrigin, Zoom, ReferenceZoom, QuarterTurns);
    internal void RestoreCamera(Camera camera) =>
        (ScreenOrigin, Zoom, ReferenceZoom, QuarterTurns) = (camera.Origin, camera.Zoom, camera.ReferenceZoom, camera.QuarterTurns);
    internal bool SwapsAxes => QuarterTurns % 2 != 0;
    internal Matrix Transform
    {
        get
        {
            var x = WorldToView(new(EffectivePixelsPerMillimeter, 0));
            var y = WorldToView(new(0, EffectivePixelsPerMillimeter));
            return new Matrix(x.X, x.Y, y.X, y.Y, ScreenOrigin.X, ScreenOrigin.Y);
        }
    }

    internal void SetQuarterTurns(int turns, Point screenAnchor)
    {
        var anchor = ScreenToWorld(screenAnchor);
        QuarterTurns = (turns % 4 + 4) % 4;
        AnchorAt(anchor, screenAnchor);
    }

    internal Point WorldToView(Point world) => Rotate(world, QuarterTurns);
    private Point ViewToWorld(Point view) => Rotate(view, (4 - QuarterTurns) % 4);
    private static Point Rotate(Point point, int turns) => turns switch
    {
        1 => new(-point.Y, point.X),
        2 => new(-point.X, -point.Y),
        3 => new(point.Y, -point.X),
        _ => point
    };

    internal Rect WorldToScreenBounds(Point first, Point last) => BoundsOf(WorldToScreen(first), WorldToScreen(last));
    internal Rect ScreenToWorldBounds(Point first, Point last) => BoundsOf(ScreenToWorld(first), ScreenToWorld(last));
    private static Rect BoundsOf(Point a, Point b) =>
        new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y));

    public Point WorldToScreen(Point worldMillimeters)
    {
        ValidatePoint(worldMillimeters, nameof(worldMillimeters));
        var view = WorldToView(worldMillimeters);
        return ValidateResult(new Point(
            ScreenOrigin.X + view.X * EffectivePixelsPerMillimeter,
            ScreenOrigin.Y + view.Y * EffectivePixelsPerMillimeter));
    }

    public Point ScreenToWorld(Point screenPixels)
    {
        ValidatePoint(screenPixels, nameof(screenPixels));
        return ValidateResult(ViewToWorld(new Point(
            (screenPixels.X - ScreenOrigin.X) / EffectivePixelsPerMillimeter,
            (screenPixels.Y - ScreenOrigin.Y) / EffectivePixelsPerMillimeter)));
    }

    public Point ScreenDeltaToWorld(Point screenDelta)
    {
        ValidatePoint(screenDelta, nameof(screenDelta));
        return ValidateResult(ViewToWorld(new Point(
            screenDelta.X / EffectivePixelsPerMillimeter,
            screenDelta.Y / EffectivePixelsPerMillimeter)));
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

        Zoom = newZoom;
        AnchorAt(worldAnchor, screenAnchor);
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
        var zoomX = availableWidth / ((SwapsAxes ? worldHeightMm : worldWidthMm) * PixelsPerMillimeter);
        var zoomY = availableHeight / ((SwapsAxes ? worldWidthMm : worldHeightMm) * PixelsPerMillimeter);
        Zoom = Math.Clamp(Math.Min(zoomX, zoomY), MinZoom, MaxFitZoom);
        AnchorAt(new(worldWidthMm / 2, worldHeightMm / 2), new(viewportSize.Width / 2, viewportSize.Height / 2));
    }

    internal void AnchorAt(Point worldAnchor, Point screenAnchor)
    {
        var view = WorldToView(worldAnchor);
        var origin = new Point(screenAnchor.X - view.X * EffectivePixelsPerMillimeter,
            screenAnchor.Y - view.Y * EffectivePixelsPerMillimeter);
        ValidatePoint(origin, nameof(screenAnchor));
        ScreenOrigin = origin;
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
