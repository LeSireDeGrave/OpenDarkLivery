// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace OpenDarkLivery.Candidate.Core;

public enum RasterExportFormat { Png, Jpeg, WebP }
public enum RasterExportScope { Document, Selection, Layer }
public enum RasterExportBackground { Transparent, White, Color }

public sealed record RasterExportOptions
{
    internal bool TextureSurface { get; init; }
    public RasterExportFormat Format { get; init; }
    public double Dpi { get; init; } = 300;
    public RasterExportBackground Background { get; init; }
    public VectorColor BackgroundColor { get; init; } = VectorColor.Parse("#FFFFFF");
    // Shared by the JPEG and lossy WebP encoders. PNG remains lossless.
    public const int DefaultQuality = 90;
    public int Quality { get; init; } = DefaultQuality;
    public string Extension => Format switch { RasterExportFormat.Png => ".png", RasterExportFormat.Jpeg => ".jpg", _ => ".webp" };

    public RasterExportSize Measure(double widthMm, double heightMm)
    {
        if (!Enum.IsDefined(Format) || !Enum.IsDefined(Background) || !double.IsFinite(Dpi) || Dpi < 1 || Dpi > 2400 || Quality is < 1 or > 100)
            throw new ArgumentException("Choisissez un DPI entre 1 et 2400 et une qualité entre 1 et 100.");
        if (Format == RasterExportFormat.Jpeg && Background == RasterExportBackground.Transparent)
            throw new ArgumentException("JPEG exige un fond opaque : choisissez Blanc ou Couleur.");
        if (Background == RasterExportBackground.Color && BackgroundColor.A != 255)
            throw new ArgumentException("Le fond Couleur doit être opaque ; utilisez Transparent pour conserver l'alpha.");
        if (!double.IsFinite(widthMm) || !double.IsFinite(heightMm) || widthMm <= 0 || heightMm <= 0)
            throw new ArgumentException("La zone à exporter doit avoir des dimensions finies et positives.");
        // Pixel grids are integral: nearest pixel, half away from zero, with a one-pixel minimum.
        var w = Math.Max(1, Math.Round(widthMm / 25.4 * Dpi, MidpointRounding.AwayFromZero));
        var h = Math.Max(1, Math.Round(heightMm / 25.4 * Dpi, MidpointRounding.AwayFromZero));
        var memory = w * h * 32; // Conservative peak: render target, codec pixels and overlapping encoded buffers.
        if (TextureSurface && Format==RasterExportFormat.Png)
        {
            if (w*h > Array.MaxLength/4) throw new ArgumentException("La texture dépasse la capacité du tampon RGBA.");
            try { RasterMemoryBudget.Ensure((long)memory,(int)w,(int)h); }
            catch (RasterImportException ex) { throw new ArgumentException(ex.Message,ex); }
            return new(widthMm,heightMm,(int)w,(int)h,Dpi,(long)memory);
        }
        if (w > 16384 || h > 16384 || w * h > 16_000_000 || memory > 512 * 1024 * 1024)
            throw new ArgumentException($"Export trop volumineux ({w:0} × {h:0} px, environ {memory / 1048576:0} Mio). Réduisez le DPI ou la zone : limite 16 millions de pixels, 512 Mio estimés et 16384 px par côté.");
        return new(widthMm, heightMm, (int)w, (int)h, Dpi, (long)memory);
    }
}

public sealed record RasterExportSize(double WidthMm, double HeightMm, int Width, int Height, double Dpi, long EstimatedBytes);
