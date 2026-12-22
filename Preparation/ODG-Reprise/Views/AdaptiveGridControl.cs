using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using OpenDarkLivery.Candidate.Viewport;

namespace OpenDarkLivery.Candidate.Views;

/// <summary>
/// Rend toute la grille dans un unique DrawingContext sans créer de contrôles par ligne.
/// </summary>
public sealed class AdaptiveGridControl : Control
{
    public ViewportState? ViewportState { get; set; }
    internal bool NeutralSurface { get; set; }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (ViewportState == null || Bounds.Width <= 0 || Bounds.Height <= 0)
            return;

        var surface = new Rect(Bounds.Size);
        context.DrawRectangle(GetSemanticBrush("CanvasSurroundBackground"), null, surface);
        var racingMargins = SemanticThemeResource.GetBrush(this, "CanvasRacingMarginsBrush", fallbackBrush: Brushes.Transparent);
        if (!NeutralSurface && racingMargins != Brushes.Transparent)
            context.DrawRectangle(racingMargins, null, surface);
        DrawLines(context, Bounds.Size, ViewportState,
            SemanticThemeResource.GetBrush(this, "CanvasGridMajorBrush", "SeparatorBrush"),
            SemanticThemeResource.GetBrush(this, "CanvasGridMinorBrush", "SeparatorBrush"),
            SemanticThemeResource.GetBrush(this, "CanvasOriginBrush", "AccentBrush"));
    }

    internal static void DrawLines(DrawingContext context, Size size, ViewportState viewport,
        IBrush majorBrush, IBrush minorBrush, IBrush originBrush)
    {
        var origin=viewport.DisplayOrigin;
        var verticalLines = GridScaleCalculator.Calculate(size.Width, viewport.EffectivePixelsPerMillimeter, origin.X);
        var horizontalLines = GridScaleCalculator.Calculate(size.Height, viewport.EffectivePixelsPerMillimeter, origin.Y);
        var majorPen = new Pen(majorBrush, 1);
        var minorPen = new Pen(minorBrush, 0.5);
        var originPen = new Pen(originBrush, 1.5);

        foreach (var line in verticalLines.Lines)
        {
            var pen = line.WorldValue == 0 ? originPen : line.IsMajor ? majorPen : minorPen;
            context.DrawLine(pen,
                new Point(line.ScreenPosition, 0),
                new Point(line.ScreenPosition, size.Height));
        }

        foreach (var line in horizontalLines.Lines)
        {
            var pen = line.WorldValue == 0 ? originPen : line.IsMajor ? majorPen : minorPen;
            context.DrawLine(pen,
                new Point(0, line.ScreenPosition),
                new Point(size.Width, line.ScreenPosition));
        }
    }

    private IBrush GetSemanticBrush(string resourceKey) =>
        SemanticThemeResource.GetBrush(this, resourceKey);
}
