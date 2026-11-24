// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Viewport;
using WorldPoint = OpenDarkLivery.Candidate.Core.Point;
using Point = Avalonia.Point;

namespace OpenDarkLivery.Candidate.Views;

/// <summary>Screen-space feedback only. All sizes below are screen pixels, independent of world zoom.</summary>
public static class MeasurementOverlay
{
    public const double EndpointDiameter = 8;
    public const double LineThickness = 2;
    public static void Draw(Canvas overlay, MeasurementSession session, ViewportState viewport, Size available, CultureInfo culture,
        bool showAngles = true, bool showAlignment = true)
    {
        if (!session.IsActive) return;
        var ink = SemanticThemeResource.GetBrush(overlay, "GuideBrush");
        var background = SemanticThemeResource.GetBrush(overlay, "PanelBackground");
        var text = SemanticThemeResource.GetBrush(overlay, "PrimaryTextBrush");
        Point Screen(WorldPoint p) => viewport.WorldToScreen(new(p.X, p.Y));
        void Label(string value, Point at, double opacity = 1)
        {
            var box = new Border { Padding = new Thickness(5, 3), CornerRadius = new CornerRadius(3), Background = background,
                BorderBrush = ink, BorderThickness = new Thickness(1), IsHitTestVisible = false, Opacity = opacity,
                Child = new TextBlock { Text = value, Foreground = text, FontSize = 12 } };
            box.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(box, Math.Clamp(at.X, 4, Math.Max(4, available.Width - box.DesiredSize.Width - 4)));
            Canvas.SetTop(box, Math.Clamp(at.Y, 4, Math.Max(4, available.Height - box.DesiredSize.Height - 4)));
            overlay.Children.Add(box);
        }
        void Endpoint(PointSnap point, string number, double opacity)
        {
            var p = Screen(point.Position);
            var dot = new Ellipse { Width = EndpointDiameter, Height = EndpointDiameter, Fill = background, Stroke = ink,
                StrokeThickness = LineThickness, IsHitTestVisible = false, Opacity = opacity };
            Canvas.SetLeft(dot, p.X - EndpointDiameter / 2); Canvas.SetTop(dot, p.Y - EndpointDiameter / 2); overlay.Children.Add(dot);
            Label(number + " · " + point.Label, new(p.X + 10, p.Y + 10), opacity);
        }
        void Measure(PointMeasurement value, double opacity)
        {
            var a = Screen(value.Start.Position); var b = Screen(value.End.Position);
            overlay.Children.Add(new Line { StartPoint = a, EndPoint = b, Stroke = background, StrokeThickness = 5, IsHitTestVisible = false, Opacity = opacity });
            overlay.Children.Add(new Line { StartPoint = a, EndPoint = b, Stroke = ink, StrokeThickness = LineThickness, IsHitTestVisible = false, Opacity = opacity });
            Endpoint(value.Start, "1", opacity); Endpoint(value.End, "2", opacity);
            Label(value.Compact(culture), new((a.X + b.X) / 2 + 8, (a.Y + b.Y) / 2 - 30), opacity);
        }
        if (session.LastCompleted is { } last) Measure(last, session.Start.HasValue ? .55 : 1);
        if (session.Preview is { } preview)
        {
            if (showAlignment && session.Axis != MeasurementAxis.Free)
            {
                var p = Screen(preview.Start.Position); var horizontal = session.Axis == MeasurementAxis.Horizontal;
                overlay.Children.Add(new Line { StartPoint = horizontal ? new(0, p.Y) : new(p.X, 0),
                    EndPoint = horizontal ? new(available.Width, p.Y) : new(p.X, available.Height), Stroke = ink,
                    StrokeThickness = 1, StrokeDashArray = new Avalonia.Collections.AvaloniaList<double> { 4, 4 }, Opacity = .7, IsHitTestVisible = false });
            }
            Measure(preview, 1);
        }
        else if (session.Hover is { } hover && (session.LastCompleted is not { } previous ||
            hover.Position.DistanceTo(previous.End.Position) * viewport.EffectivePixelsPerMillimeter > EndpointDiameter)) Endpoint(hover, "1", 1);
        var reading = session.Preview ?? session.LastCompleted;
        var axis = session.Axis switch { MeasurementAxis.Horizontal => "Horizontale exacte", MeasurementAxis.Vertical => "Verticale exacte", _ => "Libre" };
        if (session.Start == null && reading is { } completed) axis = completed.DeltaY == 0 ? "Horizontale exacte" : completed.DeltaX == 0 ? "Verticale exacte" : "Libre";
        var readingText = reading?.Details(culture) ?? "Cliquer le point 1";
        if (!showAngles) readingText = string.Join("\n", readingText.Split('\n').Where(line => !line.StartsWith("Angle :", StringComparison.Ordinal)));
        var details = "MESURE · temporaire\n" + readingText + "\n" + axis +
            "\n" + (session.Start.HasValue ? "Cliquer le point 2" : reading.HasValue ? "Clic : nouvelle mesure" : "Accrocher un sommet ou un contour") + " · Shift : H/V\nÉchap : quitter et effacer";
        Label(details, new(12, 34));
    }
}
