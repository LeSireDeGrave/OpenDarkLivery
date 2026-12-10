// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Threading;
using System.Threading.Tasks;
using OpenDarkLivery.Candidate.Core;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Services;

internal static class StudioBoardRenderer
{
    internal static readonly string[] Views = ["Avant", "Arrière", "Gauche", "Droite", "Dessus", "Trois-quarts"];

    internal static async Task<byte[]> Capture(StudioBoard board, StudioShot shot, bool gltf, int width, int height,
        byte[]? logo, Func<StudioShot, int, int, CancellationToken, Task<byte[]>> capture,
        Action<long, long> progress, CancellationToken token)
    {
        if (!board.IsValid) throw new InvalidOperationException("Disposition de planche invalide.");
        var photoCost = ShowroomQuality.PhotoCost(width, height, false);
        using var memory = RasterMemoryBudget.Reserve(photoCost, width, height);
        var rows = (6 + board.Columns - 1) / board.Columns;
        var gutter = Math.Max(1, (int)Math.Round(Math.Min(width, height) * .014));
        var head = (int)Math.Round(height * .18);
        var tail = (int)Math.Round(height * .075);
        var cellWidth = (width - (board.Columns + 1) * gutter) / board.Columns;
        var cellHeight = (height - head - tail - (rows + 1) * gutter) / rows;
        var label = Math.Max(1, (int)(cellHeight * .11));
        if (cellWidth < 2 || cellHeight - label < 2)
            throw new InvalidOperationException("La résolution choisie ne laisse pas assez de pixels pour la disposition.");
        using var page = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque));
        using var canvas = new SKCanvas(page);
        using var ink = new SKPaint { Color = SKColor.Parse("#EDEEEF"), IsAntialias = true };
        using var accent = new SKPaint { Color = SKColor.Parse("#DA4D40"), IsAntialias = true };
        using var tile = new SKPaint { Color = SKColor.Parse("#23272E") };
        using var typeface = SKTypeface.FromFamilyName("sans-serif", SKFontStyle.Bold);
        canvas.Clear(SKColor.Parse("#15171B"));
        canvas.DrawRect(0, 0, width, Math.Max(1, gutter / 3), accent);
        Text(board.Team, gutter, head * .43f, head * .32f, width * .73f, ink);
        Text(board.Vehicle, gutter, head * .77f, head * .23f, width * .66f, ink);
        Text(board.Number, width * .77f, head * .84f, head * .42f, width * .20f, accent);
        Text(board.Caption, gutter, height - tail * .29f, tail * .39f, width - gutter * 2, ink);
        if (logo != null)
        {
            using var brand = SKBitmap.Decode(logo) ?? throw new InvalidOperationException("Logo illisible.");
            var limit = Math.Min(width * .21f, head * .44f * brand.Width / brand.Height);
            canvas.DrawBitmap(brand, SKRect.Create(width - gutter - limit, gutter, limit, limit * brand.Height / brand.Width));
        }
        var front = gltf ? 180 : 0;
        var angles = new[] { (front, 0d), (front + 180, 0d), (90, 0d), (-90, 0d), (front, -90d), (front + 38, -18d) };
        for (var i = 0; i < board.Order.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var camera = board.Order[i];
            var (yaw, pitch) = angles[camera];
            var view = shot with { Azimuth = yaw, Elevation = pitch, Roll = 0, PanX = 0, PanY = 0, TrackX = 0, TrackY = 0 };
            var bytes = await capture(view, cellWidth, cellHeight - label, token);
            using var picture = SKBitmap.Decode(bytes) ?? throw new InvalidOperationException("Une vue de la planche est illisible.");
            var x = gutter + (i % board.Columns) * (cellWidth + gutter);
            var y = head + gutter + (i / board.Columns) * (cellHeight + gutter);
            canvas.DrawBitmap(picture, x, y);
            canvas.DrawRect(x, y + cellHeight - label, cellWidth, label, tile);
            Text(Views[camera], x + gutter * .45f, y + cellHeight - label * .24f, label * .6f, cellWidth - gutter, ink);
            progress(i + 1, 6);
        }
        canvas.Flush();
        return StudioMediaRenderer.Encode(page, false);

        void Text(string value, float x, float y, float size, float available, SKPaint paint)
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            using var font = new SKFont(typeface, size);
            var measure = font.MeasureText(value);
            if (measure > available) font.Size *= available / measure;
            canvas.DrawText(value, x, y, SKTextAlign.Left, font, paint);
        }
    }
}
