// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

/// <summary>Display-only policy, in preview DIP. Never written back to the document.</summary>
internal readonly record struct PreviewFraming(double Scale, double X, double Y)
{
    internal const double MarginDip = 8;
    internal const double MinimumStrokeDip = 1;
    internal static PreviewFraming Fit(ShapeBounds ink, int width, int height, double pixelsPerDip)
    {
        var margin = Math.Min(MarginDip * pixelsPerDip, Math.Min(width,height) / 4d);
        var scale = Math.Min((width-2*margin)/Math.Max(ink.Width,1e-9), (height-2*margin)/Math.Max(ink.Height,1e-9));
        return new(scale, width/2d-scale*ink.CenterX, height/2d-scale*ink.CenterY);
    }
    internal double Stroke(double documentWidth, double affineScale, double pixelsPerDip) =>
        Math.Max(documentWidth, MinimumStrokeDip*pixelsPerDip/Math.Max(Scale*affineScale,1e-12));
}
