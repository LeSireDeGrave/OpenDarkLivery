// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Avalonia.Media;
using OpenDarkLivery.Candidate.Views;
using SkiaSharp;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.TrueType;
using UglyToad.PdfPig.Fonts.TrueType.Parser;
using UglyToad.PdfPig.PdfFonts;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Exact installed Helvetica faces only; never a metric-compatible substitute.</summary>
internal sealed class PdfHelveticaOutlines : IDisposable
{
    private sealed record Face(TrueTypeFont Metrics, SKTypeface Typeface, SKFont Font);
    private readonly Dictionary<string, Face?> _faces = new(StringComparer.Ordinal);

    public void Dispose()
    {
        foreach (var face in _faces.Values)
            if (face != null) { face.Font.Dispose(); face.Typeface.Dispose(); }
    }

    internal bool TryGetPath(IFont pdfFont, int code, string unicode, out IReadOnlyList<PdfSubpath> contours)
    {
        contours = Array.Empty<PdfSubpath>();
        // PdfPig's internal Base14 font has AFM metrics but no font program. Do not
        // hide failures of embedded programs that happen to use the same name.
        var name = pdfFont.Name?.Data ?? string.Empty;
        if (!TryGetStandard14Style(pdfFont, out var weight, out var style)) return false;
        if (!_faces.TryGetValue(name, out var face))
            _faces[name] = face = Resolve(name, weight, style);
        if (face == null || !Rune.TryGetRuneAt(unicode, 0, out var rune) || rune.Utf16SequenceLength != unicode.Length)
            return false;
        var units = face.Metrics.GetUnitsPerEm();
        // Keep PDF advances and matrices. Reject a differently proportioned face;
        // allow only rounding between AFM thousandths and the font's design units.
        if (units <= 0 || !face.Metrics.TryGetAdvanceWidth(rune.Value, out var advance) ||
            Math.Abs(advance / units - pdfFont.GetBoundingBox(code).Width) > .001 + 1d / units) return false;
        var glyphs = face.Font.GetGlyphs(unicode);
        if (glyphs.Length != 1 || glyphs[0] == 0) return false;
        // Use ODG's existing outline engine on the verified program. Font size is
        // the native em and hinting/synthetic styling are disabled.
        using var path = face.Font.GetGlyphPath(glyphs[0]);
        if (path == null) return string.IsNullOrWhiteSpace(unicode);
        var result = new List<PdfSubpath>();
        PdfSubpath? contour = null;
        using var iterator = path.CreateRawIterator();
        var points = new SKPoint[4];
        PdfPoint P(SKPoint p) => new(p.X / units, -p.Y / units);
        SKPathVerb verb;
        while ((verb = iterator.Next(points)) != SKPathVerb.Done)
        {
            if (verb == SKPathVerb.Move)
            {
                contour = new PdfSubpath(); result.Add(contour);
                var p = P(points[0]); contour.MoveTo(p.X, p.Y); continue;
            }
            if (contour == null) return false;
            switch (verb)
            {
                case SKPathVerb.Line: var end = P(points[1]); contour.LineTo(end.X, end.Y); break;
                case SKPathVerb.Quad:
                    var a = P(points[0]); var q = P(points[1]); var b = P(points[2]);
                    contour.BezierCurveTo(a.X + (q.X-a.X)*2/3, a.Y + (q.Y-a.Y)*2/3,
                        b.X + (q.X-b.X)*2/3, b.Y + (q.Y-b.Y)*2/3, b.X, b.Y); break;
                case SKPathVerb.Cubic:
                    var c1 = P(points[1]); var c2 = P(points[2]); var c3 = P(points[3]);
                    contour.BezierCurveTo(c1.X, c1.Y, c2.X, c2.Y, c3.X, c3.Y); break;
                case SKPathVerb.Close: contour.CloseSubpath(); break;
                default: return false;
            }
        }
        contours = result;
        return contours.Count > 0 || string.IsNullOrWhiteSpace(unicode);
    }

    internal static bool TryGetStandard14Style(IFont font, out FontWeight weight, out FontStyle style)
    {
        weight = default;
        style = default;
        return font.GetType().FullName == "UglyToad.PdfPig.PdfFonts.Simple.Type1Standard14Font" &&
            TryGetStyle(font.Name?.Data ?? string.Empty, out weight, out style);
    }

    internal static bool TryGetStyle(string name, out FontWeight weight, out FontStyle style)
    {
        weight = name is "Helvetica-Bold" or "Helvetica-BoldOblique" ? FontWeight.Bold : FontWeight.Normal;
        style = name is "Helvetica-Oblique" or "Helvetica-BoldOblique" ? FontStyle.Oblique : FontStyle.Normal;
        return name is "Helvetica" or "Helvetica-Bold" or "Helvetica-Oblique" or "Helvetica-BoldOblique";
    }

    private static Face? Resolve(string postscriptName, FontWeight weight, FontStyle style)
    {
        try
        {
            var resolved = TextFontResolver.Resolve("Helvetica");
            if (!resolved.IsRequestedFamilyAvailable ||
                !string.Equals(resolved.RenderedFamilyName, "Helvetica", StringComparison.OrdinalIgnoreCase) ||
                !FontManager.Current.TryGetGlyphTypeface(new Typeface(resolved.Family, style, weight), out var glyph) ||
                glyph.FontSimulations != FontSimulations.None || glyph.PlatformTypeface.FontSimulations != FontSimulations.None ||
                glyph.Weight != weight || glyph.Stretch != Avalonia.Media.FontStretch.Normal ||
                (style == FontStyle.Normal ? glyph.Style != FontStyle.Normal : glyph.Style == FontStyle.Normal) ||
                !glyph.PlatformTypeface.TryGetStream(out var stream)) return null;
            using (stream)
            using (var bytes = new MemoryStream())
            {
                stream.CopyTo(bytes);
                var font = TrueTypeFontParser.Parse(new TrueTypeDataBytes(bytes.ToArray()));
                // Verify the program, not the name requested from a fallback-capable API.
                if (font.TableRegister.NameTable?.GetPostscriptName() != postscriptName || font.GetUnitsPerEm() <= 0) return null;
                bytes.Position = 0;
                var typeface = SKTypeface.FromStream(bytes);
                if (typeface == null) return null;
                return new(font, typeface, new SKFont(typeface, font.GetUnitsPerEm())
                    { Hinting = SKFontHinting.None, Subpixel = true, LinearMetrics = true });
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or IOException or NotSupportedException
            or UglyToad.PdfPig.Fonts.InvalidFontFormatException)
        {
            return null; // The existing explicit PDF diagnostic remains authoritative.
        }
    }
}
