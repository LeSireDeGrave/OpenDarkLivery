// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

public enum DocumentBackgroundMode { Auto, Light, Dark }

/// <summary>One-pass paint contrast estimate, used only at explicit document lifecycle boundaries.
/// Each enabled paint contributes equally, weighted by opacity; no geometry or pixel analysis.</summary>
public static class DocumentBackgroundContrast
{
    public static DocumentBackgroundMode Choose(IDocument document)
    {
        double light = 0, dark = 0;
        void Add(VectorColor color, double opacity, double weight = 1)
        {
            var alpha = color.A / 255d * opacity;
            if (alpha <= 0) return;
            static double Linear(double c) => c <= .04045 ? c / 12.92 : Math.Pow((c + .055) / 1.055, 2.4);
            double Contrast(double background)
            {
                var luminance = .2126 * Linear(color.R / 255d * alpha + background * (1 - alpha))
                    + .7152 * Linear(color.G / 255d * alpha + background * (1 - alpha))
                    + .0722 * Linear(color.B / 255d * alpha + background * (1 - alpha));
                var b = Linear(background);
                return (Math.Max(luminance, b) + .05) / (Math.Min(luminance, b) + .05);
            }
            light += Math.Log(Contrast(224 / 255d)) * weight;
            dark += Math.Log(Contrast(48 / 255d)) * weight;
        }
        void Visit(IShape shape)
        {
            if (!shape.IsVisible) return;
            if (shape is LinkedCloneShape clone) { Visit(clone.Materialize()); return; }
            if (shape is IGroupShape group)
            {
                foreach (var child in group.Children) Visit(child);
                return;
            }
            var style = shape.VisualStyle;
            if (style.Stroke.IsEnabled) Add(style.Stroke.Color, style.Opacity);
            if (!style.FillEnabled) return;
            if (style.StainedGlass is { } glass)
                foreach (var region in glass.Regions) Add(region.Color, style.Opacity, 1d / glass.Regions.Count);
            else if (style.FillGradient is { } gradient)
                foreach (var stop in gradient.Stops) Add(stop.Color, style.Opacity, 1d / gradient.Stops.Count);
            else Add(style.FillColor, style.Opacity);
        }
        foreach (var layer in document.Layers)
            if (layer.IsVisible) foreach (var shape in layer.Shapes) Visit(shape);
        return light >= dark ? DocumentBackgroundMode.Light : DocumentBackgroundMode.Dark;
    }
}
