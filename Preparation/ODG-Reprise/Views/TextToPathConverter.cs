// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Views;

internal sealed class TextToPathConverter
{
    private readonly UserFontLibraryService? _library;
    public TextToPathConverter(UserFontLibraryService? library) => _library = library;

    public IReadOnlyList<IShape> Convert(ITextShape text)
    {
        // V1 deliberately does not implement curved-text outline conversion.
        // Reject it before any mutation rather than silently converting the old straight layout.
        if (text.PathBinding != null)
            throw new InvalidOperationException(Avalonia.Application.Current?.TryFindResource("TextPath.ConversionUnavailable", out var label) == true
                ? label?.ToString() : "La conversion du texte sur chemin en courbes n’est pas encore disponible.");
        using var typeface = ResolveTypeface(text);
        using var font = new SKFont(typeface, (float)TypographyUnits.PointsToMillimeters(text.FontSize));
        if (text.IsBold && typeface.FontWeight < 700) font.Embolden = true;
        if (text.IsItalic && typeface.FontSlant == SKFontStyleSlant.Upright) font.SkewX = -.25f;
        var lines = text.Content.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        var widths = lines.Select(line => font.MeasureText(line)).ToArray();
        var metrics = font.Metrics;
        var lineHeight = metrics.Descent - metrics.Ascent + metrics.Leading;
        if (lineHeight <= 0) lineHeight = (float)TypographyUnits.PointsToMillimeters(text.FontSize) * 1.2f;
        var layoutWidth = Math.Max(0, text.Width / text.ScaleX - VectorTextControl.OutlineInflation(text) * 2);
        var layoutHeight = Math.Max(lineHeight, text.Height / text.ScaleY - VectorTextControl.OutlineInflation(text) * 2);
        var contours = new List<ITypedPathShape>();
        for (var lineIndex = 0; lineIndex < lines.Length; lineIndex++)
        {
            var x = text.TextAlignment switch
            {
                TextHorizontalAlignment.Center => (layoutWidth - widths[lineIndex]) / 2,
                TextHorizontalAlignment.Right => layoutWidth - widths[lineIndex],
                _ => 0
            };
            var baseline = -metrics.Ascent + lineIndex * lineHeight;
            using var glyphs = font.GetTextPath(lines[lineIndex], new SKPoint((float)x, baseline));
            contours.AddRange(ReadContours(glyphs, point => ToWorld(text, point, layoutWidth, layoutHeight)));
        }
        if (contours.Count == 0)
            throw new InvalidOperationException("Ce texte ne contient aucun contour de glyphe convertible.");
        var glyphShape = new CompoundPathShape(contours, text.Name, text.RotationDegrees);
        CopyTextStyle(text, glyphShape);
        if (text.RotationPivotMode == RotationPivotMode.Custom)
            glyphShape.SetRotationPivot(new Point(text.RotationPivotX, text.RotationPivotY));
        var result = new List<IShape>();
        if (text.IsHighlightEnabled)
            result.AddRange(CreateLineRectangles(text, widths, lineHeight, layoutWidth, layoutHeight,
                text.HighlightColor, 0, lineHeight));
        result.Add(glyphShape);
        result.AddRange(CreateDecorations(text, typeface, widths, lineHeight, layoutWidth, layoutHeight));
        return result;
    }

    private SKTypeface ResolveTypeface(ITextShape text)
    {
        var entry = _library?.Fonts.FirstOrDefault(font => string.Equals(font.FamilyName,
            text.RenderedFontFamilyName, StringComparison.OrdinalIgnoreCase));
        var style = new SKFontStyle(text.IsBold ? 700 : 400, 5,
            text.IsItalic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright);
        var typeface = entry == null ? SKTypeface.FromFamilyName(text.RenderedFontFamilyName, style)
            : SKTypeface.FromFile(_library!.PathFor(entry));
        return typeface ?? SKTypeface.Default;
    }

    private static IReadOnlyList<ITypedPathShape> ReadContours(SKPath path, Func<SKPoint, Point> transform)
    {
        var result = new List<ITypedPathShape>();
        var nodes = new List<PathNode>(); var segments = new List<IPathSegment>();
        using var iterator = path.CreateRawIterator(); var points = new SKPoint[4];
        void Finish(bool closed)
        {
            if (nodes.Count >= 2)
            {
                if (closed && segments.Count == nodes.Count - 1)
                    segments.Add(new PathLineSegment(Guid.NewGuid(), nodes[^1].Id, nodes[0].Id));
                result.Add(new PathShape(nodes, segments, closed, new StrokeStyle()));
            }
            nodes = new(); segments = new();
        }
        while (true)
        {
            var verb = iterator.Next(points);
            if (verb == SKPathVerb.Done) { Finish(false); break; }
            if (verb == SKPathVerb.Move) { Finish(false); nodes.Add(new PathNode(transform(points[0]))); continue; }
            if (verb == SKPathVerb.Close) { Finish(true); continue; }
            if (nodes.Count == 0) continue;
            var end = transform(verb switch
            {
                SKPathVerb.Line => points[1], SKPathVerb.Quad or SKPathVerb.Conic => points[2],
                SKPathVerb.Cubic => points[3], _ => points[0]
            });
            var next = new PathNode(end, nodeType: verb is SKPathVerb.Quad or SKPathVerb.Conic or SKPathVerb.Cubic
                ? BezierNodeType.Smooth : BezierNodeType.Angle);
            if (verb == SKPathVerb.Line)
                segments.Add(new PathLineSegment(Guid.NewGuid(), nodes[^1].Id, next.Id));
            else if (verb is SKPathVerb.Quad or SKPathVerb.Conic)
            {
                var start = nodes[^1].Position; var control = transform(points[1]);
                segments.Add(new PathCubicBezierSegment(Guid.NewGuid(), nodes[^1].Id, next.Id,
                    new Point(start.X + (control.X - start.X) * 2 / 3, start.Y + (control.Y - start.Y) * 2 / 3),
                    new Point(end.X + (control.X - end.X) * 2 / 3, end.Y + (control.Y - end.Y) * 2 / 3)));
            }
            else if (verb == SKPathVerb.Cubic)
                segments.Add(new PathCubicBezierSegment(Guid.NewGuid(), nodes[^1].Id, next.Id,
                    transform(points[1]), transform(points[2])));
            nodes.Add(next);
        }
        return result;
    }

    private static Point ToWorld(ITextShape text, SKPoint point, double width, double height)
    {
        var x = (point.X - width / 2) * text.ScaleX;
        var y = (point.Y - height / 2) * text.ScaleY * (text.Reflection.FlipY ? -1 : 1);
        var radians = ReflectionGeometry.VisualRotation(text) * Math.PI / 180;
        return new Point(text.PositionX + x * Math.Cos(radians) - y * Math.Sin(radians),
            text.PositionY + x * Math.Sin(radians) + y * Math.Cos(radians));
    }

    private static void CopyTextStyle(ITextShape source, CompoundPathShape target)
    {
        target.VisualStyle.FillEnabled = source.VisualStyle.FillEnabled;
        target.VisualStyle.FillColor = source.VisualStyle.FillColor; target.VisualStyle.FillGradient = source.VisualStyle.FillGradient;
        target.VisualStyle.Opacity = source.VisualStyle.Opacity;
        target.VisualStyle.Stroke = source.VisualStyle.Stroke.Clone();
    }

    private static IEnumerable<IShape> CreateDecorations(ITextShape text, SKTypeface typeface, float[] widths,
        float lineHeight, double layoutWidth, double layoutHeight)
    {
        if (!text.IsUnderline && !text.IsOverlineEnabled && !text.IsStrikethrough) yield break;
        using var font = new SKFont(typeface, (float)TypographyUnits.PointsToMillimeters(text.FontSize));
        var metrics = font.Metrics;
        var thickness = Math.Max(.1, Math.Abs(metrics.UnderlineThickness ?? font.Size * .05f));
        if (text.IsUnderline)
            foreach (var shape in CreateLineRectangles(text, widths, lineHeight, layoutWidth, layoutHeight,
                         DecorationColor(text), -metrics.Ascent + (metrics.UnderlinePosition ?? font.Size * .08f), thickness)) yield return shape;
        if (text.IsOverlineEnabled)
            foreach (var shape in CreateLineRectangles(text, widths, lineHeight, layoutWidth, layoutHeight,
                         DecorationColor(text), 0, thickness)) yield return shape;
        if (text.IsStrikethrough)
            foreach (var shape in CreateLineRectangles(text, widths, lineHeight, layoutWidth, layoutHeight,
                         DecorationColor(text), -metrics.Ascent + (metrics.StrikeoutPosition ?? -font.Size * .3f), thickness)) yield return shape;
    }

    private static IEnumerable<IShape> CreateLineRectangles(ITextShape text, float[] widths, float lineHeight,
        double layoutWidth, double layoutHeight, VectorColor color, double offset, double thickness)
    {
        for (var line = 0; line < widths.Length; line++)
        {
            var left = text.TextAlignment switch { TextHorizontalAlignment.Center => (layoutWidth - widths[line]) / 2,
                TextHorizontalAlignment.Right => layoutWidth - widths[line], _ => 0 };
            var top = line * lineHeight + offset;
            var local = new[] { new SKPoint((float)left, (float)top), new SKPoint((float)(left + widths[line]), (float)top),
                new SKPoint((float)(left + widths[line]), (float)(top + thickness)), new SKPoint((float)left, (float)(top + thickness)) };
            var path = new PathShape(local.Select(point => ToWorld(text, point, layoutWidth, layoutHeight)), true);
            path.VisualStyle.FillEnabled = true; path.VisualStyle.FillColor = color;
            path.VisualStyle.Stroke.IsEnabled = false; path.VisualStyle.Opacity = text.VisualStyle.Opacity;
            yield return path;
        }
    }
    private static VectorColor DecorationColor(ITextShape text) => text.VisualStyle.FillEnabled || !text.VisualStyle.Stroke.IsEnabled
        ? text.VisualStyle.FillColor : text.VisualStyle.Stroke.Color;
}
