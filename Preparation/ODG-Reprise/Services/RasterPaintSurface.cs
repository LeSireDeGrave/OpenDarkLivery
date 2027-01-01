// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenDarkLivery.Candidate.Core;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Services;

internal enum RasterTool { None, Brush, Spray, Smudge, Eraser, Bucket, Gradient, Rectangle, Ellipse, Lasso, Polygon, Wand, Color, Island, UvAssist }
internal enum RasterPaintScope { Free, Uv, Selection }
internal enum RasterBlend { Normal, Multiply, Screen, Overlay, Darken, Lighten, SoftLight, HardLight, Add, Subtract, Difference, Exclusion, Hue, Saturation, Color, Luminosity }
internal enum PixelSelectionOperation { Replace, Add, Subtract, Intersect }

internal readonly record struct RasterBrush(double Diameter, double Hardness, double Opacity, double Flow,
    double Spacing, double Scatter, int Density, bool Pressure);

internal readonly record struct PaintTile(int X, int Y)
{
    internal const int Size = 256;
    internal static PaintTile At(int x, int y) => new(x / Size * Size, y / Size * Size);
}

internal sealed record RasterDraft(ILayer Layer, LiveryLayerSettings Settings, bool IsNew,
    IReadOnlyDictionary<PaintTile, ImagePixels> Pixels);

internal static class RasterPaintLayers
{
    internal const string MaskName = "Masque du calque raster";

    internal static Dictionary<PaintTile, ImageShape> Read(Document document, IEnumerable<IShape> roots, int width, int height)
    {
        var tiles = new Dictionary<PaintTile, ImageShape>();
        var page = document.PageBounds;
        foreach (var shape in roots)
        {
            if (shape is not ImageShape { IsLocked: true, Link: null, Clip: null, AvailablePixels: { } pixels } tile
                || tile.SourceName == MaskName) continue;
            var bounds = tile.GetWorldBounds();
            var left = (bounds.MinX - page.MinX) / page.Width * width;
            var top = (bounds.MinY - page.MinY) / page.Height * height;
            var x = (int)Math.Round(left);
            var y = (int)Math.Round(top);
            if (x < 0 || y < 0 || x >= width || y >= height || x % PaintTile.Size != 0 || y % PaintTile.Size != 0
                || Math.Abs(left - x) > .001 || Math.Abs(top - y) > .001
                || Math.Abs(bounds.Width / page.Width * width - pixels.Width) > .001
                || Math.Abs(bounds.Height / page.Height * height - pixels.Height) > .001
                || pixels.Width != Math.Min(PaintTile.Size, width - x) || pixels.Height != Math.Min(PaintTile.Size, height - y)) continue;
            tiles.TryAdd(new(x, y), tile);
        }
        return tiles;
    }

    internal static ImageShape MakeTile(Document document, int width, int height, PaintTile tile, ImagePixels pixels, Guid? id)
    {
        var page = document.PageBounds;
        var scaleX = page.Width / width;
        var scaleY = page.Height / height;
        var shape = new ImageShape(pixels, new(page.MinX + (tile.X + pixels.Width * .5) * scaleX,
            page.MinY + (tile.Y + pixels.Height * .5) * scaleY), id, "Tuile de peinture") { IsLocked = true };
        shape.Resize(pixels.Width * scaleX, pixels.Height * scaleY);
        shape.SetSampling(ImageSampling.Pixelated);
        return shape;
    }

    internal static ImageShape? Mask(ILayer layer) => layer.Shapes.OfType<ImageShape>()
        .FirstOrDefault(image => image.SourceName == MaskName && image.IsLocked && !image.IsVisible && image.Link == null);

    private static readonly Lazy<SKBlender> SubtractBlender = new(() =>
    {
        const string shader = """
            half4 main(half4 s, half4 d) {
                half3 cs = s.a > 0 ? s.rgb / s.a : half3(0);
                half3 cd = d.a > 0 ? d.rgb / d.a : half3(0);
                half3 blended = max(cd - cs, half3(0));
                return half4(s.rgb * (1-d.a) + d.rgb * (1-s.a) + blended * s.a * d.a,
                    s.a + d.a - s.a*d.a);
            }
            """;
        using var effect = SKRuntimeEffect.CreateBlender(shader, out var error)
            ?? throw new InvalidOperationException("Fusion Soustraction indisponible : " + error);
        return effect.ToBlender() ?? throw new InvalidOperationException("Fusion Soustraction indisponible.");
    });
    internal static SKBlender? Blender(RasterBlend blend) => blend == RasterBlend.Subtract ? SubtractBlender.Value : null;

    internal static SKBlendMode SkiaBlend(RasterBlend blend) => blend switch
    {
        RasterBlend.Multiply => SKBlendMode.Multiply,
        RasterBlend.Screen => SKBlendMode.Screen,
        RasterBlend.Overlay => SKBlendMode.Overlay,
        RasterBlend.Darken => SKBlendMode.Darken,
        RasterBlend.Lighten => SKBlendMode.Lighten,
        RasterBlend.SoftLight => SKBlendMode.SoftLight,
        RasterBlend.HardLight => SKBlendMode.HardLight,
        RasterBlend.Add => SKBlendMode.Plus,
        RasterBlend.Difference => SKBlendMode.Difference,
        RasterBlend.Exclusion => SKBlendMode.Exclusion,
        RasterBlend.Hue => SKBlendMode.Hue,
        RasterBlend.Saturation => SKBlendMode.Saturation,
        RasterBlend.Color => SKBlendMode.Color,
        RasterBlend.Luminosity => SKBlendMode.Luminosity,
        _ => SKBlendMode.SrcOver
    };
}

internal readonly record struct RasterSymmetry(GuideOrientation Axis, double Position, SymmetrySourceSide SourceSide)
{
    private bool IsHorizontal => Axis == GuideOrientation.Horizontal;
    internal bool IsSource(double x, double y)
    {
        var coordinate = IsHorizontal ? y : x;
        return SourceSide == SymmetrySourceSide.Negative ? coordinate <= Position : coordinate >= Position;
    }

    internal SKPoint Reflect(SKPoint point) => IsHorizontal
        ? new(point.X, (float)(2 * Position - point.Y))
        : new((float)(2 * Position - point.X), point.Y);

    internal (int X, int Y) ReflectPixel(int x, int y) => IsHorizontal
        ? (x, (int)Math.Floor(2 * Position - y - .5))
        : ((int)Math.Floor(2 * Position - x - .5), y);
}

internal sealed class RasterPaintStroke(int width, int height, IReadOnlyDictionary<PaintTile, ImageShape> source,
    byte[]? coverage, RasterTool tool, RasterBrush brush, VectorColor color,
    Func<SKPoint, double, IEnumerable<(int X, int Y, SKPoint Screen)>>? project = null,
    Func<SKPoint, (int X, int Y)?>? projectCenter = null, RasterSymmetry? symmetry = null)
{
    private readonly Dictionary<PaintTile, byte[]> _original = new();
    internal Func<int,int,VectorColor>? StampSource { get; set; }
    internal bool PreserveAlpha { get; set; }
    private readonly Dictionary<PaintTile, byte[]> _changed = new();
    private readonly HashSet<PaintTile> _dirty = new();
    private readonly Random _random = new();
    private SKPoint? _last, _lastDab;
    private double _remaining, _lastPressure = 1;
    private (double R, double G, double B, double A)? _smudge;

    internal IEnumerable<PaintTile> Changed => _changed.Keys;

    internal (int Width, int Height) Size(PaintTile tile) =>
        (Math.Min(PaintTile.Size, width - tile.X), Math.Min(PaintTile.Size, height - tile.Y));

    internal IEnumerable<KeyValuePair<PaintTile, ImagePixels>> Preview()
    {
        foreach (var key in _dirty)
        {
            var (w, h) = Size(key);
            yield return new(key, ImagePixels.TakeRgba(w, h, (byte[])_changed[key].Clone(), 96, 96,
                ImageDpiOrigin.Fallback, ImageDpiOrigin.Fallback, ImageOrientation.Normal));
        }
        _dirty.Clear();
    }

    internal ImagePixels? Finish(PaintTile key)
    {
        var data = _changed[key];
        if (_original.TryGetValue(key, out var before) && data.AsSpan().SequenceEqual(before))
            return source[key].Pixels;
        var (w, h) = Size(key);
        for (var i = 3; i < data.Length; i += 4)
            if (data[i] != 0) return ImagePixels.CompressRgba(w, h, data);
        return null;
    }

    internal bool Allows(int x, int y) => (uint)x < width && (uint)y < height && (coverage == null || coverage[y * width + x] != 0);

    internal VectorColor Sample(int x, int y)
    {
        if ((uint)x >= width || (uint)y >= height) return default;
        var tile = PaintTile.At(x, y);
        var data = _changed.GetValueOrDefault(tile) ?? Original(tile);
        if (data == null) return default;
        var offset = ((y - tile.Y) * Size(tile).Width + x - tile.X) * 4;
        return new(data[offset], data[offset + 1], data[offset + 2], data[offset + 3]);
    }

    internal void Move(SKPoint point, double pressure)
    {
        pressure = brush.Pressure ? Math.Clamp(pressure, .03, 1) : 1;
        if (_last is not { } previous)
        {
            Stamp(point, pressure);
            _last = point;
            _lastPressure = pressure;
            _remaining = Interval(pressure);
            return;
        }
        var dx = point.X - previous.X;
        var dy = point.Y - previous.Y;
        var length = double.Hypot(dx, dy);
        if (length == 0) return;
        for (; _remaining <= length;)
        {
            var fraction = _remaining / length;
            var applied = _lastPressure + (pressure - _lastPressure) * fraction;
            Stamp(new((float)(previous.X + dx * fraction), (float)(previous.Y + dy * fraction)), applied);
            _remaining += Interval(applied);
        }
        _remaining -= length;
        _last = point;
        _lastPressure = pressure;
    }

    internal void FinishPath(SKPoint point, double pressure)
    {
        Move(point, pressure);
        if (_lastDab is { } last && double.Hypot(point.X - last.X, point.Y - last.Y) >= Math.Max(.5, Interval(_lastPressure) / 2))
            Stamp(point, _lastPressure);
    }

    internal void Air() { if (_last is { } point) Stamp(point, _lastPressure); }

    internal void Bucket(int x, int y, int tolerance, Func<int, int, bool>? surface = null)
    {
        if (!Allows(x, y) || symmetry?.IsSource(x + .5, y + .5) == false) return;
        var target = Sample(x, y);
        var area = PixelSelection.Flood(width, height, x, y,
            (px, py) => Allows(px, py) && symmetry?.IsSource(px + .5, py + .5) != false &&
                surface?.Invoke(px, py) != false && PixelSelection.Similar(Sample(px, py), target, tolerance));
        ApplyArea(area, (_, _) => color, brush.Opacity);
    }

    internal void Gradient(SKPoint start, SKPoint end, VectorColor other)
    {
        var dx = end.X - start.X;
        var dy = end.Y - start.Y;
        var lengthSquared = dx * dx + dy * dy;
        if (lengthSquared < 1) return;
        var area = coverage == null ? PixelSelection.All(width, height) : new PixelSelection(width, height, coverage);
        ApplyArea(area, (x, y) => GradientInk(start, end, new(x + .5f, y + .5f), other), brush.Opacity);
    }

    internal void ProjectedGradient(SKPoint start, SKPoint end, VectorColor other,
        IEnumerable<(int X, int Y, SKPoint Screen)> pixels)
    {
        if (SKPoint.Distance(start, end) < 1) return;
        foreach (var (x, y, screen) in pixels)
            if (Allows(x, y)) Paint(x, y, GradientInk(start, end, screen, other), brush.Opacity);
    }

    internal void ResetProjectedPreview()
    {
        foreach (var (key, bytes) in _changed)
        {
            if (Original(key) is { } original) original.CopyTo(bytes, 0);
            else Array.Clear(bytes);
            _dirty.Add(key);
        }
    }

    private VectorColor GradientInk(SKPoint start, SKPoint end, SKPoint sample, VectorColor other)
    {
        var dx = end.X - start.X;
        var dy = end.Y - start.Y;
        var t = Math.Clamp(((sample.X - start.X) * dx + (sample.Y - start.Y) * dy) / (dx * dx + dy * dy), 0, 1);
        byte Interpolate(byte a, byte b) => (byte)Math.Round(a + (b - a) * t);
        return new(Interpolate(color.R, other.R), Interpolate(color.G, other.G), Interpolate(color.B, other.B), Interpolate(color.A, other.A));
    }

    private void ApplyArea(PixelSelection area, Func<int, int, VectorColor> ink, double amount)
    {
        foreach (var (x, y) in area.CoveredPixels())
            PaintWithSymmetry(x, y, ink(x, y), amount);
    }

    private double Interval(double pressure) => Math.Max(.75, brush.Diameter * Math.Sqrt(pressure) * brush.Spacing);

    private void Stamp(SKPoint point, double pressure)
    {
        _lastDab = point;
        var radius = Math.Max(.5, brush.Diameter * .5 * Math.Sqrt(pressure));
        var amount = brush.Opacity * brush.Flow * pressure;
        if (tool == RasterTool.Spray)
        {
            var particleRadius = Math.Clamp(radius * .045, .7, 12);
            for (var i = 0; i < brush.Density; i++)
            {
                var angle = _random.NextDouble() * Math.Tau;
                var distance = Math.Sqrt(_random.NextDouble()) * radius * brush.Scatter * (1 - particleRadius / (radius + particleRadius));
                Dab(new((float)(point.X + Math.Cos(angle) * distance), (float)(point.Y + Math.Sin(angle) * distance)),
                    Math.Min(radius, particleRadius), amount, color);
            }
            return;
        }
        if (tool == RasterTool.Smudge)
        {
            var at = projectCenter == null ? ((int)Math.Floor(point.X), (int)Math.Floor(point.Y)) : projectCenter(point);
            if (at is not { } center) return;
            var sampled = Sample(center.Item1, center.Item2);
            var carry = _smudge ?? (sampled.R, sampled.G, sampled.B, sampled.A);
            if (carry.A > 1)
                Dab(point, radius, amount, new((byte)carry.R, (byte)carry.G, (byte)carry.B, (byte)carry.A));
            var pickup = .20 + brush.Flow * .25;
            _smudge = (carry.R + (sampled.R - carry.R) * pickup, carry.G + (sampled.G - carry.G) * pickup,
                carry.B + (sampled.B - carry.B) * pickup, carry.A + (sampled.A - carry.A) * pickup);
            return;
        }
        Dab(point, radius, amount, color);
    }

    private void Dab(SKPoint center, double radius, double amount, VectorColor ink)
    {
        var hard = Math.Max(0, radius * brush.Hardness - .5);
        var outer = radius + .5;
        if (project != null)
        {
            foreach (var (x, y, screen) in project(center, outer))
                Apply(x, y, screen.X, screen.Y);
            return;
        }
        var left = Math.Max(0, (int)Math.Floor(center.X - radius - .5));
        var top = Math.Max(0, (int)Math.Floor(center.Y - radius - .5));
        var right = Math.Min(width - 1, (int)Math.Ceiling(center.X + radius + .5));
        var bottom = Math.Min(height - 1, (int)Math.Ceiling(center.Y + radius + .5));
        for (var y = top; y <= bottom; y++)
        for (var x = left; x <= right; x++)
            Apply(x, y, x + .5, y + .5);

        void Apply(int x, int y, double screenX, double screenY)
        {
            if (!Allows(x, y)) return;
            var dx = screenX - center.X;
            var dy = screenY - center.Y;
            var distanceSquared = dx * dx + dy * dy;
            if (distanceSquared >= outer * outer) return;
            var falloff = distanceSquared <= hard * hard ? 1 : (outer - Math.Sqrt(distanceSquared)) / (outer - hard);
            // Modified port of the cubic brush mask from ArmorPaint paint/sources/render/make_paint.c
            // (zlib, f6b4bbe6fe6526a24308961884adb684a33f868f). Keep ODL's texel antialias margin.
            if (project != null) falloff *= falloff * (3 - 2 * falloff);
            PaintWithSymmetry(x, y, StampSource?.Invoke(x,y)??ink, amount * falloff);
        }
    }

    private byte[]? Original(PaintTile key)
    {
        if (_original.TryGetValue(key, out var cache)) return cache;
        if (!source.TryGetValue(key, out var original)) return null;
        return _original[key] = original.Pixels.CopyRgba();
    }

    private void PaintWithSymmetry(int x, int y, VectorColor ink, double amount)
    {
        if (symmetry is { } axis)
        {
            if (!axis.IsSource(x + .5, y + .5)) return;
            var (mirrorX, mirrorY) = axis.ReflectPixel(x, y);
            if ((mirrorX != x || mirrorY != y) && !axis.IsSource(mirrorX + .5, mirrorY + .5) && Allows(mirrorX, mirrorY))
                Paint(mirrorX, mirrorY, ink, amount);
        }
        Paint(x, y, ink, amount);
    }

    private void Paint(int x, int y, VectorColor ink, double amount)
    {
        var alpha = Math.Clamp(amount, 0, 1) * (coverage == null ? 1 : coverage[y * width + x] / 255d);
        if (tool != RasterTool.Eraser) alpha *= ink.A / 255d;
        if (alpha < .5 / 255) return;
        var key = PaintTile.At(x, y);
        var (w, h) = Size(key);
        var offset = ((y - key.Y) * w + x - key.X) * 4;
        if (!_changed.TryGetValue(key, out var data))
        {
            var original = Original(key);
            if (tool == RasterTool.Eraser && original == null) return;
            data = _changed[key] = original == null ? new byte[w * h * 4] : (byte[])original.Clone();
        }
        var old = data[offset + 3] / 255d;
        var retained = old * (1 - alpha);
        var output = tool == RasterTool.Eraser ? retained : alpha + retained;
        byte Byte(double value) => (byte)Math.Clamp(Math.Round(value), 0, 255);
        if (output < .5 / 255) data.AsSpan(offset, 4).Clear();
        else
        {
            if (tool != RasterTool.Eraser)
            {
                data[offset] = Byte((ink.R * alpha + data[offset] * retained) / output);
                data[offset + 1] = Byte((ink.G * alpha + data[offset + 1] * retained) / output);
                data[offset + 2] = Byte((ink.B * alpha + data[offset + 2] * retained) / output);
            }
            if(!PreserveAlpha)data[offset + 3] = Byte(output * 255);
        }
        _dirty.Add(key);
    }
}
