// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace OpenDarkLivery.Candidate.Core;

internal sealed record BitmapConversionOptions
{
    internal double Dpi { get; init; } = 300;
    internal RasterExportBackground Background { get; init; }
    internal VectorColor BackgroundColor { get; init; } = VectorColor.Parse("#FFFFFF");

    internal RasterExportSize Measure(ShapeBounds bounds)
    {
        if (!double.IsFinite(Dpi) || Dpi <= 0 || !Enum.IsDefined(Background) ||
            Background == RasterExportBackground.Color && BackgroundColor.A != 255 ||
            !double.IsFinite(bounds.Width) || !double.IsFinite(bounds.Height) || bounds.Width <= 0 || bounds.Height <= 0)
            throw new ArgumentException("Résolution, dimensions ou fond invalides.");
        var w = Math.Max(1, Math.Round(bounds.Width * Dpi / 25.4, MidpointRounding.AwayFromZero));
        var h = Math.Max(1, Math.Round(bounds.Height * Dpi / 25.4, MidpointRounding.AwayFromZero));
        if (!double.IsFinite(w) || !double.IsFinite(h) || w > int.MaxValue || h > int.MaxValue)
            throw new ArgumentException("Dimensions non représentables par le moteur raster.");
        RasterMemoryBudget.EnsureAsset((int)w, (int)h);
        // Render target, PNG/codec buffers, immutable RGBA, first canvas render and
        // persistence overlap. No quality cap: admission uses current system headroom.
        var peak = checked(16 * RasterMemoryBudget.PixelBytes((int)w, (int)h) + RasterMemoryBudget.WorkspaceBytes);
        return new(bounds.Width, bounds.Height, (int)w, (int)h, Dpi, peak);
    }

    internal RasterExportOptions RasterOptions => new() { Dpi = Dpi, Background = Background, BackgroundColor = BackgroundColor };
}
