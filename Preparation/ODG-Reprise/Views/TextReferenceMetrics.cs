// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;

namespace OpenDarkLivery.Candidate.Views;

// Local document millimetres, Y down. Positions are signed offsets from baseline.
internal sealed record TextFontReference(double Ascent, double Descent, double LineGap,
    double UnderlinePosition, double UnderlineThickness, double StrikethroughPosition, double StrikethroughThickness)
{
    public static TextFontReference Create(GlyphTypeface face, double size)
    {
        var m=face.Metrics; var scale=size/m.DesignEmHeight;
        // Preserve usable font recommendations, however thin. If absent, use the
        // other decoration's thickness, then one font design unit as last resort.
        double Thickness(double preferred,double other) => double.IsFinite(preferred) && preferred!=0 ? Math.Abs(preferred*scale) :
            double.IsFinite(other) && other!=0 ? Math.Abs(other*scale) : scale;
        return new(m.Ascent*scale,m.Descent*scale,m.LineGap*scale,
            m.UnderlinePosition*scale,Thickness(m.UnderlineThickness,m.StrikethroughThickness),
            m.StrikethroughPosition*scale,Thickness(m.StrikethroughThickness,m.UnderlineThickness));
    }
}

internal sealed record TextRunReference(double Left,double Width,TextFontReference Font);
internal sealed record TextLineReference(Rect TypographicBounds,double Baseline,double Ascent,double Descent,double LineGap,
    Rect? GlyphBounds,IReadOnlyList<TextRunReference> Runs)
{
    public double Height => TypographicBounds.Height;
    public double? SpaceAbove => GlyphBounds?.Top-TypographicBounds.Top;
    public double? SpaceBelow => TypographicBounds.Bottom-GlyphBounds?.Bottom;
}

internal sealed record TextReferenceMetrics(Rect TypographicBounds,Rect? GlyphBounds,IReadOnlyList<TextLineReference> Lines)
{
    public double? SpaceAbove => GlyphBounds?.Top-TypographicBounds.Top;
    public double? SpaceBelow => TypographicBounds.Bottom-GlyphBounds?.Bottom;

    public static TextReferenceMetrics Measure(TextLayout layout,Typeface typeface,double size,Point origin,
        Size currentFrame,Geometry? visibleGlyphs)
    {
        var defaults=TextFontReference.Create(typeface.GlyphTypeface,size);
        var lines=new List<TextLineReference>();var top=origin.Y;
        foreach(var line in layout.TextLines)
        {
            var left=origin.X+line.Start;var x=left;Rect? ink=null;
            var runs=new List<TextRunReference>();
            var ascent=defaults.Ascent;var descent=defaults.Descent;var gap=defaults.LineGap;
            foreach(var run in line.TextRuns.OfType<DrawableTextRun>())
            {
                if(run is ShapedTextRun shaped)
                {
                    var glyphs=shaped.GlyphRun;
                    var font=TextFontReference.Create(glyphs.GlyphTypeface,glyphs.FontRenderingEmSize);
                    ascent=Math.Min(ascent,font.Ascent);descent=Math.Max(descent,font.Descent);gap=Math.Max(gap,font.LineGap);
                    var bounds=glyphs.BuildGeometry().Bounds;
                    if(bounds.Width>0 && bounds.Height>0)
                    {
                        bounds=bounds.Translate(new Vector(x,top+line.Baseline-run.Baseline));
                        ink=ink?.Union(bounds) ?? bounds;
                    }
                    var width=Math.Max(0,Math.Min(run.Size.Width,left+line.Width-x));
                    if(width>0)runs.Add(new(x,width,font));
                }
                x+=run.Size.Width;
            }
            lines.Add(new(new Rect(left,top,line.WidthIncludingTrailingWhitespace,line.Height),
                top+line.Baseline,ascent,descent,gap,ink,runs));
            top+=line.Height;
        }
        var visible=visibleGlyphs?.Bounds;
        return new(new Rect(currentFrame),visible is { Width: >0,Height: >0 } ? visible : null,lines);
    }

    public IReadOnlyList<TextDecorationSegment> Decorations(TextDecorationRenderPlan plan,double outlineInflation)
    {
        var result=new List<TextDecorationSegment>();
        foreach(var line in Lines)
        {
            foreach(var run in line.Runs)
            {
                var font=run.Font;
                result.AddRange(VectorTextControl.CreateDecorationSegments(new(plan.Underline,false,plan.Strikethrough),
                    new[]{new TextDecorationLineMetrics(run.Left,run.Width,line.Baseline)},
                    font.UnderlinePosition,font.UnderlineThickness,0,0,font.StrikethroughPosition,font.StrikethroughThickness));
            }
            if(plan.Overline && line.GlyphBounds is { } ink && line.Runs.Count>0)
            {
                var thickness=line.Runs.Max(r=>r.Font.UnderlineThickness);
                // ODG: one decoration thickness of clear space above this line's
                // outlined ink. UnderlinePosition measures a distance from baseline,
                // not an ink clearance, and can be very large in decorative fonts.
                var clearance=thickness;
                // Bottom edge of overline = top of outlined ink - clearance.
                var y=ink.Top-outlineInflation-clearance-thickness/2;
                var left=Math.Min(line.TypographicBounds.Left,ink.Left-outlineInflation);
                var right=Math.Max(line.TypographicBounds.Left+line.Runs.Sum(r=>r.Width),ink.Right+outlineInflation);
                result.Add(new(new Point(left,y),new Point(right,y),thickness));
            }
        }
        return result;
    }
}
