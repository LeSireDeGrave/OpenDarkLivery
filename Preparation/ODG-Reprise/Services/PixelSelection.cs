// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using SkiaSharp;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal sealed class PixelSelection(int width, int height, byte[] coverage)
{
    internal byte[] Coverage { get; } = coverage;
    internal int Width => width;
    internal int Height => height;
    internal bool IsEmpty => Coverage.AsSpan().IndexOfAnyExcept((byte)0) < 0;

    internal static PixelSelection All(int width, int height)
    {
        var pixels = new byte[checked(width * height)];
        Array.Fill(pixels, byte.MaxValue);
        return new(width, height, pixels);
    }

    internal static PixelSelection Shape(int width, int height, RasterTool tool, IReadOnlyList<SKPoint> points)
    {
        using var path = new SKPath { FillType = SKPathFillType.EvenOdd };
        if (tool is RasterTool.Rectangle or RasterTool.Ellipse && points.Count >= 2)
        {
            var a = points[0];
            var b = points[^1];
            var rect = new SKRect(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));
            if (tool == RasterTool.Rectangle) path.AddRect(rect);
            else path.AddOval(rect);
        }
        else if (points.Count >= 3)
        {
            path.MoveTo(points[0]);
            for (var i = 1; i < points.Count; i++) path.LineTo(points[i]);
            path.Close();
        }
        var result = Render(width, height, (canvas, paint) => canvas.DrawPath(path, paint), antialias: true);
        return new(width, height, result);
    }

    internal static byte[] Render(int width, int height, Action<SKCanvas, SKPaint> draw, bool antialias)
    {
        using var bitmap = new SKBitmap(width, height, SKColorType.Alpha8, SKAlphaType.Premul);
        bitmap.Erase(SKColors.Transparent);
        using var canvas = new SKCanvas(bitmap);
        using var paint = new SKPaint { Color = SKColors.White, IsAntialias = antialias };
        draw(canvas, paint);
        canvas.Flush();
        var result = new byte[checked(width * height)];
        var bytes = bitmap.GetPixelSpan();
        for (var y = 0; y < height; y++)
            bytes.Slice(y * bitmap.RowBytes, width).CopyTo(result.AsSpan(y * width));
        return result;
    }

    internal static bool Similar(VectorColor a, VectorColor b, int tolerance)
    {
        if (a.A == 0 || b.A == 0) return Math.Abs(a.A - b.A) <= tolerance;
        return Math.Abs(a.A - b.A) <= tolerance && Math.Abs(a.R - b.R) <= tolerance
            && Math.Abs(a.G - b.G) <= tolerance && Math.Abs(a.B - b.B) <= tolerance;
    }

    internal static PixelSelection Flood(int width, int height, int x, int y, Func<int, int, bool> matches)
    {
        var result = new byte[checked(width * height)];
        if ((uint)x >= width || (uint)y >= height || !matches(x, y)) return new(width, height, result);
        var frontier = new Queue<(int Left, int Right, int Y)>();
        Enqueue(x, y);
        while (frontier.TryDequeue(out var row))
        {
            Visit(row.Y - 1, row.Left, row.Right);
            Visit(row.Y + 1, row.Left, row.Right);
        }
        return new(width, height, result);

        bool Available(int col, int row) => result[row * width + col] == 0 && matches(col, row);
        int Enqueue(int col, int row)
        {
            var left = col;
            var right = col;
            while (left > 0 && Available(left - 1, row)) left--;
            while (right + 1 < width && Available(right + 1, row)) right++;
            result.AsSpan(row * width + left, right - left + 1).Fill(255);
            frontier.Enqueue((left, right, row));
            return right;
        }
        void Visit(int row, int left, int right)
        {
            if ((uint)row >= height) return;
            for (var col = left; col <= right; col++)
                if (Available(col, row)) col = Enqueue(col, row);
        }
    }

    internal PixelSelection Combine(PixelSelection next, PixelSelectionOperation operation)
    {
        if (operation == PixelSelectionOperation.Replace) return next;
        var result = new byte[Coverage.Length];
        for (var i = 0; i < result.Length; i++)
            result[i] = operation switch
            {
                PixelSelectionOperation.Add => Math.Max(Coverage[i], next.Coverage[i]),
                PixelSelectionOperation.Subtract => (byte)(Coverage[i] * (255 - next.Coverage[i]) / 255),
                _ => Math.Min(Coverage[i], next.Coverage[i])
            };
        return new(width, height, result);
    }

    internal PixelSelection Invert()
    {
        var result = new byte[Coverage.Length];
        for (var i = 0; i < result.Length; i++) result[i] = (byte)(255 - Coverage[i]);
        return new(width, height, result);
    }

    internal PixelSelection Smooth(int radius)
    {
        var result = Filter(radius, SelectionFilter.Feather);
        for (int i = 0; i < result.Coverage.Length; i++)
            result.Coverage[i] = (byte)Math.Clamp((result.Coverage[i] - 128) * 4 + 128, 0, 255);
        return result;
    }

    internal PixelSelection Filter(int radius, SelectionFilter filter)
    {
        radius = Math.Clamp(radius, 1, 64);
        var horizontal = new byte[Coverage.Length];
        var result = new byte[Coverage.Length];
        Pass(Coverage, horizontal, width, height, 1, width);
        Pass(horizontal, result, height, width, width, 1);
        return new(width, height, result);

        void Pass(byte[] source, byte[] target, int length, int count, int step, int rowStep)
        {
            var deque = new int[length + radius * 2 + 1];
            for (var row = 0; row < count; row++)
            {
                var offset = row * rowStep;
                byte At(int index) => (uint)index < length ? source[offset + index * step] : (byte)0;
                var head = 0;
                var tail = 0;
                var sum = 0;
                for (var col = -radius; col < length + radius; col++)
                {
                    var value = At(col);
                    if (filter == SelectionFilter.Feather)
                    {
                        sum += value - At(col - 2 * radius - 1);
                        if (col >= radius) target[offset + (col - radius) * step] = (byte)(sum / (2 * radius + 1));
                        continue;
                    }
                    while (head < tail && deque[head] < col - 2 * radius) head++;
                    while (head < tail && (filter == SelectionFilter.Grow ? At(deque[tail - 1]) <= value : At(deque[tail - 1]) >= value)) tail--;
                    deque[tail++] = col;
                    if (col >= radius) target[offset + (col - radius) * step] = At(deque[head]);
                }
            }
        }
    }

    internal IEnumerable<(int X, int Y)> CoveredPixels()
    {
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
            if (Coverage[y * width + x] != 0) yield return (x, y);
    }
}

internal enum SelectionFilter { Grow, Shrink, Feather }
