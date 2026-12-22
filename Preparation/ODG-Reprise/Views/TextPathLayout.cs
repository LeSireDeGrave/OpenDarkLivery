// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using OpenDarkLivery.Candidate.Core;
using WorldPoint = OpenDarkLivery.Candidate.Core.Point;

namespace OpenDarkLivery.Candidate.Views;

internal sealed record PlacedPathGlyph(ushort GlyphIndex, int Cluster, double Advance, Matrix Transform, Geometry Geometry);
internal sealed record PathDecoration(Geometry Geometry, double Thickness);

/// <summary>Reusable final glyph placement, shared by painting, selection and future
/// outline conversion. Shaping remains Avalonia's existing TextSpacingLayout.</summary>
internal sealed class TextPathLayout : IDisposable
{
    public IReadOnlyList<PlacedPathGlyph> Glyphs { get; }
    public Geometry GlyphGeometry { get; }
    public IReadOnlyList<PathDecoration> Decorations { get; }
    public Geometry HighlightGeometry { get; }
    public Rect VisualBounds { get; }
    public bool Overflows { get; }
    public double AdvanceMm { get; }
    public TextPathGeometry Support { get; }
    public TextPathFrame Anchor { get; }
    private readonly Func<double, double, Avalonia.Point> _map;
    private readonly TextLayout _layout;
    private readonly double _baseline;
    private readonly double _stroke;
    private readonly bool _highlight;
    private readonly bool _fill;
    private readonly int _contentLength;

    public TextPathLayout(ITextShape text, FontFamily family, TextPathGeometry support, string content)
    {
        var binding = text.PathBinding ?? throw new ArgumentException("Unlinked text.");
        Support = support;
        _contentLength = content.Length;
        _layout = TextSpacingLayout.Create(text, family, content);
        var line = _layout.TextLines[0]; _baseline = line.Baseline;
        var size = TypographyUnits.PointsToMillimeters(text.FontSize);
        var typeface = new Typeface(family, text.IsItalic ? FontStyle.Italic : FontStyle.Normal,
            text.IsBold ? FontWeight.Bold : FontWeight.Normal);
        var unplaced = TextSpacingLayout.GlyphGeometry(_layout, default);
        var metrics = TextReferenceMetrics.Measure(_layout, typeface, size, default,
            new Size(_layout.WidthIncludingTrailingWhitespace, _layout.Height), unplaced);
        var width = line.WidthIncludingTrailingWhitespace * text.ScaleX;
        AdvanceMm = Math.Abs(width);
        var anchorFraction = binding.Alignment switch { TextPathAlignment.Center => .5, TextPathAlignment.End => 1, _ => 0 };
        var direction = (support.IsClosed && support.SignedArea < 0 ? -1 : 1) * (binding.Reversed ? -1 : 1);
        var start = binding.PositionMm - direction * width * anchorFraction;
        Overflows = support.IsClosed ? width > support.Length : Math.Min(start, start + direction * width) < 0 || Math.Max(start, start + direction * width) > support.Length;
        _stroke = text.VisualStyle.Stroke.IsEnabled ? text.VisualStyle.Stroke.Width : 0;
        _highlight = text.IsHighlightEnabled;
        _fill = text.VisualStyle.FillEnabled;
        var normalSign = support.IsClosed && support.SignedArea < 0 ? 1d : -1d;
        var baselineShift = TextSpacingLayout.BaselineOffset(text);
        var reflectionAngle = text.Reflection.RotationOffset * Math.PI / 180;
        var reflectionCos = Math.Cos(reflectionAngle); var reflectionSin = Math.Sin(reflectionAngle);
        var verticalScale = text.ScaleY * (text.Reflection.FlipY ? -1 : 1);
        var ink = metrics.Lines[0].GlyphBounds ?? new Rect(0, 0, line.WidthIncludingTrailingWhitespace, line.Height);
        var yMin = (ink.Top - _baseline + baselineShift - _stroke / 2) * verticalScale * reflectionCos;
        var yMax = (ink.Bottom - _baseline + baselineShift + _stroke / 2) * verticalScale * reflectionCos;
        var inkSign = direction * normalSign;
        var exteriorMin = Math.Min(yMin * inkSign, yMax * inkSign);
        var exteriorMax = Math.Max(yMin * inkSign, yMax * inkSign);
        var sideOffset = !support.IsClosed ? 0 : binding.Side == TextPathSide.Outside
            ? Math.Max(0, -exteriorMin) : -Math.Max(0, exteriorMax);

        var frames = new Dictionary<double, TextPathFrame>();
        TextPathFrame Frame(double x)
        {
            if (frames.TryGetValue(x, out var cached)) return cached;
            var advance = x * text.ScaleX;
            // One circuit maximum. Overflow continues at the seam tangent,
            // preserving the entire string without laying down multiple laps.
            var travel = support.IsClosed ? Math.Clamp(advance, 0, support.Length) : advance;
            var frame = support.AtDistance(start + direction * travel);
            var tangent = TextPathGeometry.Mul(frame.Tangent, direction);
            var outward = TextPathGeometry.Mul(frame.Normal, normalSign);
            var position = TextPathGeometry.Add(frame.Position, TextPathGeometry.Mul(outward, sideOffset + binding.OffsetMm));
            if (support.IsClosed) position = TextPathGeometry.Add(position, TextPathGeometry.Mul(tangent, advance - travel));
            var result = new TextPathFrame(position, tangent);
            if (frames.Count < 8192) frames[x] = result;
            return result;
        }
        _map = (x, y) =>
        {
            var frame = Frame(x);
            var normal = new WorldPoint(-frame.Tangent.Y * reflectionCos - frame.Tangent.X * reflectionSin,
                frame.Tangent.X * reflectionCos - frame.Tangent.Y * reflectionSin);
            var p = TextPathGeometry.Add(frame.Position, TextPathGeometry.Mul(normal, (y + baselineShift) * verticalScale));
            return new(p.X, p.Y);
        };
        Anchor = support.AtDistance(binding.PositionMm);
        // Adjacent rotated glyphs can overlap at a closed contour's corners.
        // EvenOdd would subtract those overlaps and visibly cut the letters.
        var glyphs = new List<PlacedPathGlyph>(); var group = new GeometryGroup { FillRule = FillRule.NonZero };
        var left = 0d;
        foreach (var run in line.TextRuns.OfType<DrawableTextRun>())
        {
            if (run is ShapedTextRun shaped)
            {
                var source = shaped.GlyphRun;
                var infos = source.BiDiLevel % 2 == 0 ? source.GlyphInfos : source.GlyphInfos.Reverse();
                var x = left;
                foreach (var info in infos)
                {
                    using var glyphRun = new GlyphRun(source.GlyphTypeface, source.FontRenderingEmSize,
                        ReadOnlyMemory<char>.Empty, new[] { info }, new Avalonia.Point(0, 0));
                    var geometry = glyphRun.BuildGeometry();
                    var center = x + info.GlyphAdvance / 2;
                    var frame = Frame(center); var origin = _map(center, 0);
                    var scaleY = text.ScaleY * (text.Reflection.FlipY ? -1 : 1);
                    var angle = text.Reflection.RotationOffset * Math.PI / 180;
                    var tx = frame.Tangent.X * Math.Cos(angle) - frame.Tangent.Y * Math.Sin(angle);
                    var ty = frame.Tangent.X * Math.Sin(angle) + frame.Tangent.Y * Math.Cos(angle);
                    var matrix = Matrix.CreateTranslation(-info.GlyphAdvance / 2, 0) *
                        new Matrix(tx * text.ScaleX, ty * text.ScaleX, -ty * scaleY, tx * scaleY, origin.X, origin.Y);
                    var placed = new GeometryGroup { Transform = new MatrixTransform(matrix) };
                    placed.Children.Add(geometry); group.Children.Add(placed);
                    glyphs.Add(new(info.GlyphIndex, info.GlyphCluster, info.GlyphAdvance, matrix, placed));
                    x += info.GlyphAdvance;
                }
            }
            left += run.Size.Width;
        }
        Glyphs = glyphs; GlyphGeometry = group;
        Decorations = metrics.Decorations(VectorTextControl.DecorationRenderPlan(text), _stroke / 2)
            .Select(segment => new PathDecoration(Curve(segment.Start.X, segment.End.X,
                segment.Start.Y - _baseline), segment.Thickness * text.ScaleY)).ToArray();
        HighlightGeometry = _highlight || group.Bounds.Width <= 0 || group.Bounds.Height <= 0
            ? Ribbon(0, line.WidthIncludingTrailingWhitespace, -_baseline, line.Height - _baseline) : new GeometryGroup();
        var bounds = _stroke > 0 ? group.GetRenderBounds(new Pen(Brushes.Black, _stroke)) : group.Bounds;
        foreach (var decoration in Decorations) bounds = bounds.Union(decoration.Geometry.GetRenderBounds(new Pen(Brushes.Black, decoration.Thickness)));
        if (_highlight) bounds = bounds.Union(HighlightGeometry.Bounds);
        if (bounds.Width <= 0 || bounds.Height <= 0) bounds = HighlightGeometry.Bounds;
        VisualBounds = bounds;
    }

    public Geometry Selection(int start, int count)
    {
        var group = new GeometryGroup();
        foreach (var rect in _layout.HitTestTextRange(start, count))
            group.Children.Add(Ribbon(rect.Left, rect.Right, rect.Top - _baseline, rect.Bottom - _baseline));
        return group;
    }
    public Geometry Caret(int index)
    {
        var rect = _layout.HitTestTextPosition(index);
        return new LineGeometry(_map(rect.X, rect.Top - _baseline), _map(rect.X, rect.Bottom - _baseline));
    }
    public int HitCharacter(WorldPoint point)
    {
        var best = double.PositiveInfinity; var result = 0;
        for (var i = 0; i <= _contentLength; i++)
        {
            var caret = _layout.HitTestTextPosition(i); var p = _map(caret.X, 0);
            var distance = new WorldPoint(p.X, p.Y).DistanceTo(point);
            if (distance < best) { best = distance; result = i; }
        }
        return result;
    }
    public double DistanceToInk(WorldPoint point)
    {
        var p = new Avalonia.Point(point.X, point.Y);
        if (_fill && GlyphGeometry.FillContains(p) || _highlight && HighlightGeometry.FillContains(p)) return 0;
        bool Within(double radius) => (_fill || _stroke > 0) && GlyphGeometry.StrokeContains(new Pen(Brushes.Black, _stroke + radius * 2), p)
            || _highlight && HighlightGeometry.StrokeContains(new Pen(Brushes.Black, radius * 2), p)
            || Decorations.Any(d => d.Geometry.StrokeContains(new Pen(Brushes.Black, d.Thickness + radius * 2), p));
        if (Within(0)) return 0;
        // Only queried inside the existing screen hit tolerance; no empty AABB hit.
        var hi = 1d;
        while (hi < 1024 && !Within(hi)) hi *= 2;
        if (hi >= 1024) return double.PositiveInfinity;
        var lo = 0d;
        for (var i = 0; i < 24; i++) { var mid = (lo + hi) / 2; if (Within(mid)) hi = mid; else lo = mid; }
        return hi;
    }
    private Geometry Curve(double from, double to, double y)
    {
        var geometry = new StreamGeometry(); using var context = geometry.Open();
        context.BeginFigure(_map(from, y), false);
        foreach (var piece in Sample(from, to, y)) context.CubicBezierTo(piece.Control1, piece.Control2, piece.End);
        context.EndFigure(false); return geometry;
    }
    private Geometry Ribbon(double from, double to, double top, double bottom)
    {
        var geometry = new StreamGeometry(); using var context = geometry.Open();
        context.BeginFigure(_map(from, top), true);
        foreach (var piece in Sample(from, to, top)) context.CubicBezierTo(piece.Control1, piece.Control2, piece.End);
        context.LineTo(_map(to, bottom));
        foreach (var piece in Sample(to, from, bottom)) context.CubicBezierTo(piece.Control1, piece.Control2, piece.End);
        context.EndFigure(true); return geometry;
    }
    private readonly record struct CurvePiece(Avalonia.Point Control1, Avalonia.Point Control2, Avalonia.Point End);
    // Adaptive cubic approximation of offset curves. The fixed document tolerance
    // is independent of zoom; glyph positions continue to use the arc-length solver.
    internal const double DecorationAccuracyMm = .00001;
    private List<CurvePiece> Sample(double from, double to, double y)
    {
        var pieces = new List<CurvePiece>();
        static Avalonia.Point Mix(Avalonia.Point a, double x, Avalonia.Point b, double z) => new(a.X * x + b.X * z, a.Y * x + b.Y * z);
        void Subdivide(double a, double b, Avalonia.Point p, Avalonia.Point q, int depth)
        {
            var span = b - a;
            var u = Mix(_map(a + span / 3, y), 1, Mix(p, 8d / 27, q, 1d / 27), -1);
            var v = Mix(_map(a + span * 2 / 3, y), 1, Mix(p, 1d / 27, q, 8d / 27), -1);
            var c1 = Mix(u, 3, v, -1.5); var c2 = Mix(v, 3, u, -1.5);
            var accurate = Math.Abs(span) <= 8;
            foreach (var t in new[] { .25, .5, .75 })
            {
                var s = 1 - t;
                var fit = Mix(Mix(p, s * s * s, c1, 3 * s * s * t), 1, Mix(c2, 3 * s * t * t, q, t * t * t), 1);
                var actual = _map(a + span * t, y);
                var dx = actual.X - fit.X; var dy = actual.Y - fit.Y;
                if (dx * dx + dy * dy > DecorationAccuracyMm * DecorationAccuracyMm) { accurate = false; break; }
            }
            if (depth == 0 || accurate) { pieces.Add(new(c1, c2, q)); return; }
            var mid = (a + b) / 2; var r = _map(mid, y);
            Subdivide(a, mid, p, r, depth - 1); Subdivide(mid, b, r, q, depth - 1);
        }
        Subdivide(from, to, _map(from, y), _map(to, y), 20); return pieces;
    }
    public void Dispose() => _layout.Dispose();
}
