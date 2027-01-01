// SPDX-License-Identifier: GPL-3.0-or-later
// Adapted from ODG/ODV LayerArtwork and ArtworkComposite, GLOBAL-LAYERS-HARMONIZATION-001B.
using System;
using System.IO;
using System.Linq;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Core;

internal enum ArtworkKind { Solid, Linear, Radial }
internal record PaintStop(double Offset, string Color);
internal sealed record LayerFill(ArtworkKind Kind, PaintStop[] Stops, double Angle = 0)
{
    internal static LayerFill Solid(string color) => new(ArtworkKind.Solid, [new(0, color), new(1, color)]);

    internal void Validate()
    {
        if (!Enum.IsDefined(Kind) || !double.IsFinite(Angle) || Stops is not { Length: >= 2 and <= 256 }
            || Stops.Any(stop => stop == null || !double.IsFinite(stop.Offset) || stop.Offset is < 0 or > 1
                || string.IsNullOrEmpty(stop.Color) || !VectorColor.TryParse(stop.Color, out _)))
            throw new InvalidDataException("Fond de calque invalide.");
    }

    private static SKColor Color(string hex)
    {
        var c = VectorColor.Parse(hex);
        return new(c.R, c.G, c.B, c.A);
    }

    internal void PaintContent(SKCanvas canvas, int width, int height)
    {
        if (Stops is { Length: >= 2 } stops)
        {
            var ordered = stops.OrderBy(stop => stop.Offset).ToArray();
            var colors = ordered.Select(stop => Color(stop.Color)).ToArray();
            var offsets = ordered.Select(stop => (float)stop.Offset).ToArray();
            float angle = (float)((Angle % 360) * Math.PI / 180);
            var center = new SKPoint(width / 2f, height / 2f);
            var axis = new SKPoint(center.X * MathF.Cos(angle), center.Y * MathF.Sin(angle));
            using var brush = new SKPaint { Color = colors[0] };
            using var shader = Kind switch
            {
                ArtworkKind.Radial => SKShader.CreateRadialGradient(center, Math.Max(width,height)/2f, colors, offsets, SKShaderTileMode.Clamp),
                ArtworkKind.Linear => SKShader.CreateLinearGradient(center - axis, center + axis, colors, offsets, SKShaderTileMode.Clamp),
                _ => null
            };
            if (shader != null) brush.Shader = shader;
            canvas.DrawPaint(brush);
        }
    }
}
