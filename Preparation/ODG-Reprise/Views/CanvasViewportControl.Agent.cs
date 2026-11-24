// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Views;

public partial class CanvasViewportControl
{
    internal AgentDiagnostic? AgentHighlight { get; private set; }
    internal void SetAgentHighlight(AgentDiagnostic? diagnostic) { AgentHighlight = diagnostic; RedrawTransformationOverlay(); }
    private void DrawAgentHighlight()
    {
        if (AgentHighlight is not {} d) return;
        if (d.Evidence.Length is 2 or 4)
        {
            Avalonia.Point Screen(Core.Point at) => ViewportState.WorldToScreen(new Avalonia.Point(at.X, at.Y));
            var geometry = new StreamGeometry();
            using (var draw = geometry.Open())
            {
                draw.BeginFigure(Screen(d.Evidence[0]), false);
                if (d.Evidence.Length == 4) draw.CubicBezierTo(Screen(d.Evidence[1]), Screen(d.Evidence[2]), Screen(d.Evidence[3]));
                else draw.LineTo(Screen(d.Evidence[1]));
                draw.EndFigure(false);
            }
            InteractionOverlayCanvas.Children.Add(new Avalonia.Controls.Shapes.Path { Name = "AgentDiagnosticSegment", Data = geometry, Stroke = GetSemanticBrush("AccentBrush"), StrokeThickness = 5, IsHitTestVisible = false });
        }
        var p = ViewportState.WorldToScreen(new Avalonia.Point(d.Position.X, d.Position.Y));
        var dot = new Ellipse { Name = "AgentDiagnosticMarker", Width = 14, Height = 14, Stroke = GetSemanticBrush("AccentBrush"), StrokeThickness = 3, IsHitTestVisible = false };
        Canvas.SetLeft(dot, p.X - 7); Canvas.SetTop(dot, p.Y - 7); InteractionOverlayCanvas.Children.Add(dot);
        var b = d.Bounds; var a = ViewportState.WorldToScreen(new Avalonia.Point(b.MinX, b.MinY)); var z = ViewportState.WorldToScreen(new Avalonia.Point(b.MaxX, b.MaxY));
        var frame = new Rectangle { Name = "AgentDiagnosticFrame", Width = Math.Max(4, z.X - a.X + 6), Height = Math.Max(4, z.Y - a.Y + 6),
            Stroke = GetSemanticBrush("AccentBrush"), StrokeThickness = 2, StrokeDashArray = new Avalonia.Collections.AvaloniaList<double> { 3, 3 }, IsHitTestVisible = false };
        Canvas.SetLeft(frame, a.X - 3); Canvas.SetTop(frame, a.Y - 3); InteractionOverlayCanvas.Children.Add(frame);
    }
    internal void NavigateToAgentDiagnostic()
    {
        if (AgentHighlight is not {} d) return;
        var p = ViewportState.WorldToScreen(new Avalonia.Point(d.Position.X, d.Position.Y));
        ViewportState.PanBy(new Avalonia.Point(InteractionSurface.Bounds.Width / 2 - p.X, InteractionSurface.Bounds.Height / 2 - p.Y));
        ApplyViewportTransform(); ZoomChanged?.Invoke(this, EventArgs.Empty); RedrawTransformationOverlay();
    }
}
