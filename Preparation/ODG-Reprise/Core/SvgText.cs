// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;
using Avalonia.Media;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate.Core;

public static partial class SvgParser
{
    private sealed record SvgTextRun(XmlElement Element, string Content, bool Positioned);

    private static IEnumerable<IShape> Text(XmlElement element, Matrix matrix)
    {
        var runs = new List<SvgTextRun>();
        string StyleKey(XmlElement e) => string.Join("|", new[] { "font-family", "font-size", "font-weight", "font-style", "fill", "fill-opacity", "stroke", "stroke-width", "stroke-opacity", "color", "text-anchor" }
            .Select(p => InheritedPaintProperty(e, p))) + "|" + TextOpacity(e).ToString("R", CultureInfo.InvariantCulture);
        void Collect(XmlElement e, bool positioned)
        {
            if (e != element && e.HasAttribute("transform"))
                throw new NotSupportedException("Transformation de tspan SVG non prise en charge.");
            if (e.HasAttribute("rotate") || e.HasAttribute("textLength") ||
                InheritedPaintProperty(e, "writing-mode") is not ("" or "horizontal-tb" or "lr-tb"))
                throw new NotSupportedException("Rotation par caractère, textLength ou écriture verticale SVG non pris en charge.");
            foreach (XmlNode child in e.ChildNodes)
            {
                if (child is XmlElement span)
                {
                    if (span.LocalName != "tspan") throw new NotSupportedException($"Texte SVG : {span.LocalName} non pris en charge.");
                    Collect(span, new[] { "x", "y", "dx", "dy" }.Any(span.HasAttribute));
                }
                else if (child is XmlCharacterData data && child is not XmlComment)
                {
                    // Ignore pretty-print indentation between spans, retain explicit separator spans.
                    if (string.IsNullOrWhiteSpace(data.Value) && e.ChildNodes.OfType<XmlElement>().Any()) continue;
                    if (PreserveTextSpace(e) && (data.Value ?? "").IndexOfAny(new[] { '\r', '\n', '\t' }) >= 0)
                        throw new NotSupportedException("SVG : tabulations ou retours à la ligne préservés non pris en charge.");
                    var content = (data.Value ?? "").Replace("\r", "").Replace("\n", InheritedPaintProperty(e, "white-space") == "normal" ? " " : "").Replace('\t', ' ');
                    if (!PreserveTextSpace(e)) content = Regex.Replace(content, " +", " ");
                    if (content.Length == 0) continue;
                    if (!positioned && runs.Count > 0 && StyleKey(runs[^1].Element) == StyleKey(e))
                        runs[^1] = runs[^1] with { Content = runs[^1].Content + content };
                    else runs.Add(new(e, content, positioned));
                    positioned = false;
                }
            }
        }
        Collect(element, true);
        if (runs.Count > 0 && !PreserveTextSpace(element))
        {
            runs[0] = runs[0] with { Content = runs[0].Content.TrimStart(' ') };
            runs[^1] = runs[^1] with { Content = runs[^1].Content.TrimEnd(' ') };
        }
        var scale = matrix.ScaleSize;
        if (scale <= 1e-12) yield break;
        var x = TextCoordinate(element, "x", 0); var y = TextCoordinate(element, "y", 0);
        if (runs.Skip(1).Any(r => !r.Positioned && InheritedPaintProperty(r.Element, "text-anchor") is "middle" or "end"))
            throw new NotSupportedException("SVG : ancrage d'un texte à styles multiples non représentable fidèlement.");
        foreach (var run in runs)
        {
            var e = run.Element;
            if (run.Positioned)
            {
                x = TextCoordinate(e, "x", x); y = TextCoordinate(e, "y", y);
                x += TextCoordinate(e, "dx", 0); y += TextCoordinate(e, "dy", 0);
            }
            var family = InheritedPaintProperty(e, "font-family").Trim().Trim('\'', '"');
            if (family.Length == 0) family = "Default";
            var size = TextFontSize(e) * scale * 72 / 25.4;
            if (size is < .1 or > 1000) throw new NotSupportedException("Taille de texte SVG hors des limites TextShape.");
            var anchor = InheritedPaintProperty(e, "text-anchor");
            var alignment = anchor switch { "middle" => TextHorizontalAlignment.Center, "end" => TextHorizontalAlignment.Right, _ => TextHorizontalAlignment.Left };
            var weight = InheritedPaintProperty(e, "font-weight");
            var text = new TextShape(default, PreserveTextSpace(e) ? run.Content : Regex.Replace(run.Content, " +", " "), family, size,
                weight is "bold" or "bolder" || TryNumber(weight, out var w) && w >= 600,
                InheritedPaintProperty(e, "font-style") is "italic" or "oblique", alignment);
            Stroke(e, text, Matrix.Scale(scale, scale));
            text.VisualStyle.Opacity = TextOpacity(e);
            var font = TextFontResolver.Resolve(family);
            using var layout = TextSpacingLayout.Create(text, font.Family, text.Content);
            var formatted = new FormattedText(text.Content, CultureInfo.CurrentCulture, Avalonia.Media.FlowDirection.LeftToRight,
                new Typeface(font.Family, text.IsItalic ? FontStyle.Italic : FontStyle.Normal, text.IsBold ? FontWeight.Bold : FontWeight.Normal),
                size * 25.4 / 72, Brushes.Black);
            var padding = VectorTextControl.OutlineInflation(text);
            // VectorTextControl is measured detached, with Avalonia's default layout rounding.
            var width = Math.Ceiling(Math.Max(formatted.WidthIncludingTrailingWhitespace + 2 * padding, size * 25.4 / 72 * .25));
            var height = Math.Ceiling(Math.Max(formatted.Height + 2 * padding, size * 25.4 / 72));
            text.UpdateRenderMetrics(width, height, font.RenderedFamilyName, font.IsRequestedFamilyAvailable);
            var advance = layout.WidthIncludingTrailingWhitespace;
            var shift = alignment switch { TextHorizontalAlignment.Center => advance / 2, TextHorizontalAlignment.Right => advance, _ => 0 };
            text.MoveTo(x * scale - shift - padding + width / 2,
                y * scale - layout.TextLines[0].Baseline - padding + height / 2);
            text.DocumentTransform = new DocumentAffine(matrix.A / scale, matrix.B / scale, matrix.C / scale, matrix.D / scale, matrix.E, matrix.F);
            yield return text;
            x += advance / scale;
        }
    }

    private static double TextCoordinate(XmlElement element, string name, double fallback)
    {
        var value = element.GetAttribute(name);
        if (value.Length == 0) return fallback;
        if (Numbers(value).Count != 1 || value.Contains('%'))
            throw new NotSupportedException($"Coordonnée SVG texte {name} : listes et pourcentages non pris en charge.");
        return TextLength(value, fallback);
    }
    private static double TextLength(string value, double fallback) => UserLength(value, fallback);
    private static double TextFontSize(XmlElement e)
    {
        var value = PaintProperty(e, "font-size");
        var inherited = e.ParentNode is XmlElement parent ? TextFontSize(parent) : 16;
        if (value.EndsWith('%') && TryNumber(value, out var percent)) return inherited * percent / 100;
        if (value.EndsWith("em", StringComparison.Ordinal) && TryNumber(value, out var em)) return inherited * em;
        return TextLength(value, inherited);
    }
    private static double TextOpacity(XmlElement e)
    {
        var opacity = 1d;
        for (XmlElement? current = e; current != null && current.LocalName is not ("g" or "svg"); current = current.ParentNode as XmlElement)
            if (TryNumber(PaintProperty(current, "opacity"), out var value)) opacity *= Math.Clamp(value, 0, 1);
        return opacity;
    }
    private static bool PreserveTextSpace(XmlElement e)
    {
        for(XmlElement? current=e;current!=null;current=current.ParentNode as XmlElement)
        {
            var space=PaintProperty(current,"white-space");if(space!="")return space=="pre";
            var xml=current.GetAttribute("space","http://www.w3.org/XML/1998/namespace");if(xml!="")return xml=="preserve";
        }
        return false;
    }
}
