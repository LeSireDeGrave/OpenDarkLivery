// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Avalonia;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record ShowroomQuality(bool Automatic = true, double RenderPercent = 100, bool NativeTextures = false)
{
    internal PixelSize Frame(Size panel, double density, bool moving, double lastFrameMilliseconds, long budget,
        long meshBytes, out bool memoryLimited)
    {
        var target = density * (Automatic ? 1.2 : RenderPercent / 100);
        if (Automatic && moving && lastFrameMilliseconds > 0)
            target *= Math.Min(1, Math.Sqrt(48 / lastFrameMilliseconds));
        var preferred = new Size(panel.Width * target, panel.Height * target);
        return Fit(preferred, Math.Max(0, budget - meshBytes), 28, out memoryLimited);
    }

    internal PixelSize Texture(int width, int height, Size panel, double density, long budget, out bool memoryLimited)
    {
        var fraction = NativeTextures ? 1 : Math.Min(1,
            Math.Max(panel.Width, panel.Height) * density * (Automatic ? 1.2 : RenderPercent / 100) / Math.Max(width, height));
        return Fit(new(width * fraction, height * fraction), budget, 28, out memoryLimited);
    }

    internal static long PhotoCost(int width, int height, bool jpeg)
    {
        // libjpeg-turbo rejects dimensions beyond JPEG_MAX_DIMENSION (65500).
        if (jpeg && (width > 65500 || height > 65500))
            throw new InvalidOperationException("Le codec JPEG accepte au plus 65 500 pixels par côté. Choisissez PNG ou modifiez les dimensions.");
        var bytes = RasterMemoryBudget.PixelBytes(width, height);
        if (bytes > Array.MaxLength || width > int.MaxValue / 4)
            throw new InvalidOperationException("Ces dimensions dépassent la capacité du tampon RGBA contigu du moteur. Modifiez la résolution.");
        return checked(bytes * 6 + RasterMemoryBudget.WorkspaceBytes);
    }

    private static PixelSize Fit(Size preferred, long budget, int bytesPerPixel, out bool reduced)
    {
        var pixelBudget = Math.Min(Array.MaxLength / 4d, budget / (double)bytesPerPixel);
        if (pixelBudget < 4)
            throw new InvalidOperationException("Mémoire disponible insuffisante pour l’aperçu. Libérez de la mémoire avant de relancer le rendu.");
        var pixels = preferred.Width * preferred.Height;
        var scale = Math.Min(1, Math.Sqrt(pixelBudget / Math.Max(1, pixels)));
        reduced = scale < 1;
        return new(Math.Max(1, (int)Math.Min(int.MaxValue / 4, Math.Floor(preferred.Width * scale))),
            Math.Max(1, (int)Math.Min(int.MaxValue / 4, Math.Floor(preferred.Height * scale))));
    }
}
