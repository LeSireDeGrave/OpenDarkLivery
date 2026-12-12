// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Services;

// The selector prints a white "ID:" beside each car. Only read digits following
// that mark. Painted numbers, the heading and server IDs are not slot evidence.
internal static class Ams2SelectorReader
{
    internal sealed record Tile(SKRectI Bounds, SKRectI Label, int? Id, bool Uncertain);
    private sealed record Mark(int X, int Y, int Height, int Right, int? Id, bool Uncertain);

    internal static Tile[] Detect(SKBitmap image)
    {
        var w = image.Width;
        var h = image.Height;
        if (image.ColorType is not (SKColorType.Bgra8888 or SKColorType.Rgba8888))
        {
            using var converted = image.Copy(SKColorType.Bgra8888);
            return converted == null ? [] : Detect(converted);
        }
        var light = new byte[checked(w * h)];
        using var pixmap = image.PeekPixels();
        for (var y = 0; y < h; y++)
        {
            var line = pixmap.GetPixelSpan<SKColor>().Slice(y * image.RowBytes / 4, w);
            for (var x = 0; x < w; x++)
            {
                var c = line[x];
                light[y * w + x] = Math.Min(c.Green, Math.Min(c.Red, c.Blue));
            }
        }
        var marks = new List<Mark>();
        var spans = new int[w];
        for (var y = 0; y < h && marks.Count < 48; y++)
        for (var x = 0; x < w && marks.Count < 48; x++)
        {
            if (light[y * w + x] >= 165) { spans[x]++; continue; }
            var size = spans[x];
            spans[x] = 0;
            if (size is < 8 or > 96 || x + size * 2 >= w || x < size * 8) continue;
            var top = y - size;
            if (light[top * w + x - 1] >= 165 || light[(y - 1) * w + x - 1] >= 165) continue;
            if (ReadMark(x, top, size) is { } mark &&
                !marks.Any(m => Math.Abs(m.X - x) < size && Math.Abs(m.Y - top) < size))
                marks.Add(mark);
        }

        // Current four-column layout has bottom labels. The earlier three-column
        // selector has top labels. Infer spacing from aligned marks when possible.
        if (marks.Count == 0) return [];
        var first = marks[0];
        return marks.OrderBy(m => Math.Round((m.Y - first.Y) / (double)first.Height))
            .ThenBy(m => m.X).Select(Crop).ToArray();

        Tile Crop(Mark m)
        {
            var s = m.Height;
            var pitch = marks.Where(n => Math.Abs(n.Y - m.Y) < s / 2)
                .Select(n => Math.Abs(n.X - m.X)).Where(dx => dx > 16 * s && dx < 37 * s).DefaultIfEmpty().Min();
            var bottom = pitch != 0 ? pitch > 25 * s : Activity(-5) > Activity(4);
            var width = pitch != 0 ? pitch : (bottom ? 32 : 20) * s;
            var right = Math.Min(w, m.Right + (bottom ? width / 24 : width / 80));
            var top = bottom ? m.Y + s - width * 34 / 100 : m.Y - width / 55;
            var bounds = new SKRectI(Math.Max(0, right - width * 97 / 100), Math.Max(0, top),
                right, Math.Min(h, top + width * (bottom ? 37 : 34) / 100));
            var label = new SKRectI(m.X - s / 5, Math.Max(0, m.Y - s / 5),
                Math.Min(w, m.Right + s / 5), Math.Min(h, m.Y + s + s / 5));
            return new(bounds, label, m.Id, m.Uncertain || m.Id < 10 || bounds.Width < .8 * width || bounds.Height < .29 * width);

            int Activity(int offset)
            {
                var score = 0;
                for (var py = m.Y + (offset - 2) * s; py < m.Y + (offset + 2) * s; py += 2)
                for (var px = Math.Max(2, m.X - 15 * s); px < m.X - 3 * s; px += 2)
                    if (py >= 0 && py < h && Math.Abs(light[py * w + px] - light[py * w + px - 2]) > 25) score++;
                return score;
            }
        }

        Mark? ReadMark(int x, int top, int size)
        {
            var end = Math.Min(w, x + 10 * size);
            int Ink(int px, int threshold = 165)
            {
                var count = 0;
                for (var y = top; y < top + size; y++)
                    if (light[y * w + px] >= threshold) count++;
                return count;
            }
            int Skip(int px, bool white)
            {
                while (px < end && (Ink(px) > 0) == white) px++;
                return px;
            }
            var bar = Skip(x, true);
            if (bar - x < size * .12 || bar - x > size * .4 || Ink(bar - 1) < size * .8) return null;
            var d = Skip(bar, false);
            if (d - bar > size * .35 || d >= end || Ink(d) < size * .65) return null;
            var afterD = Skip(d, true);
            if (afterD - d < size * .6 || afterD - d > size * 1.1) return null;
            var middle = (d + afterD) / 2;
            if (light[(top + size / 2) * w + middle] >= 165 || Ink(middle) < size * .25) return null;
            var colon = Skip(afterD, false);
            var tail = Skip(colon, true);
            if (colon - afterD > size * .3 || tail - colon < size * .14 || tail - colon > size * .5) return null;
            var center = (colon + tail) / 2;
            if (light[(top + size / 3) * w + center] < 165 ||
                light[(top + size * 5 / 6) * w + center] < 165 ||
                Ink(center) >= size * .95) return null;

            var start = Skip(tail, false);
            if (start - tail > size * .65 || start == end) return new(x, top, size, tail + size * 2, null, true);
            var right = start;
            long value = 0;
            bool unsure = false;
            while (true)
            {
                var next = Skip(right, false);
                if (next == end || next - right > size * .32) break;
                right = Skip(next, true);
                var count = Math.Max(1, (int)Math.Round((right - next) / (size * .69)));
                var left = next;
                for (var i = 1; i <= count; i++)
                {
                    var cut = next + (right - next) * i / count;
                    if (i < count)
                    {
                        var best = cut;
                        for (var p = cut - size / 8; p <= cut + size / 8; p++)
                            if (Ink(p, 215) < Ink(best, 215)) best = p;
                        cut = best;
                    }
                    var glyph = Match(light, w, left, top, cut - left, size);
                    if (glyph.Digit < 0 || value > (int.MaxValue - glyph.Digit) / 10)
                        return new(x, top, size, Math.Max(right, start + size), null, true);
                    value = value * 10 + glyph.Digit;
                    unsure |= glyph.Uncertain;
                    left = cut;
                }
            }
            return new(x, top, size, right, (int)value, unsure || right == end);
        }
    }

    // Small normalised glyphs, sampled as coverage rather than exact pixels.
    private static readonly string[] Digits =
    [
        "01110/11011/11011/11011/11011/11011/01110",
        "01110/11110/00110/00110/00110/00110/11111",
        "11110/11011/00011/00011/00110/01100/11111",
        "11110/10011/00011/01110/00011/00011/11110",
        "00110/01110/01110/11010/11111/00010/00010",
        "01111/01100/01110/01111/00011/00111/11110",
        "01111/11000/11000/11110/11011/11011/01110",
        "11111/00011/00011/00110/00110/01100/01100",
        "01110/11011/11011/01110/11011/11011/01110",
        "01110/11011/11011/01111/00011/00011/11110",
        "11111/11000/11100/11111/00011/11111/11110",
        "01111/11111/00011/00111/01110/11111/11111",
        "11110/11111/00111/01111/00011/11111/11110",
        "00111/01111/01111/11111/11111/00111/00111",
        "01111/11100/11100/11111/11011/11111/01111"
    ];

    private static (int Digit, bool Uncertain) Match(byte[] light, int stride, int x, int y, int width, int height)
    {
        if (width < .27 * height || width > .98 * height) return (-1, true);
        Span<double> coverage = stackalloc double[35];
        for (var row = 0; row < 7; row++)
        for (var col = 0; col < 5; col++)
        {
            var total = 0;
            for (var j = 0; j < 4; j++)
            for (var i = 0; i < 4; i++)
            {
                var px = x + (col * 8 + 2 * i + 1) * width / 40;
                var py = y + (row * 8 + 2 * j + 1) * height / 56;
                total += Math.Clamp(light[py * stride + px] - 100, 0, 140);
            }
            coverage[row * 5 + col] = total / (16.0 * 140);
        }
        ReadOnlySpan<int> labels = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 5, 2, 3, 4, 6];
        var digit = -1;
        double best = 1, second = 1;
        for (var n = 0; n < Digits.Length; n++)
        {
            double cost = 0;
            for (var k = 0; k < coverage.Length; k++)
            {
                var delta = coverage[k] - (Digits[n][k + k / 5] - '0');
                cost += delta * delta;
            }
            cost /= coverage.Length;
            if (cost < best)
            {
                if (labels[n] != digit) second = best;
                best = cost;
                digit = labels[n];
            }
            else if (labels[n] != digit && cost < second) second = cost;
        }
        return (best > .28 ? -1 : digit, best > .14 || second - best < .03 || height < 12);
    }
}
