// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Views;

/// <summary>One native shaping/layout configuration shared by vector rendering and input.
/// Tracking is em * font size in mm. 100% keeps Avalonia's automatic line heights;
/// otherwise use factor * tallest natural line height (including fallback fonts).</summary>
internal static class TextSpacingLayout
{
    public static bool IsDefault(ITextShape text)=>text.TrackingEm==0 && text.LineHeightFactor==1 && text.WordSpacingEm==0 && text.BaselineShiftEm==0;
    public static double LetterSpacing(ITextShape text)=>text.TrackingEm*TypographyUnits.PointsToMillimeters(text.FontSize);
    // Avalonia Y points down; positive documentary baseline shift raises the text.
    public static double BaselineOffset(ITextShape text)=>-text.BaselineShiftEm*TypographyUnits.PointsToMillimeters(text.FontSize);
    public static void ConfigureEditor(TextBox editor,ITextShape text,FontFamily family)
    {
        using var layout=Create(text,family,editor.Text ?? text.Content);
        editor.LetterSpacing=layout.LetterSpacing;editor.LineHeight=layout.LineHeight;
    }
    public static TextLayout Create(ITextShape text,FontFamily family,string content)
    {
        var face=new Typeface(family,text.IsItalic?FontStyle.Italic:FontStyle.Normal,text.IsBold?FontWeight.Bold:FontWeight.Normal);
        var size=TypographyUnits.PointsToMillimeters(text.FontSize);
        var alignment=text.TextAlignment switch { TextHorizontalAlignment.Center=>TextAlignment.Center,TextHorizontalAlignment.Right=>TextAlignment.Right,_=>TextAlignment.Left };
        TextLayout Build(double height)
        {
            if(text.WordSpacingEm==0)
                return new TextLayout(content,face,size,Brushes.Black,alignment,lineHeight:height,letterSpacing:LetterSpacing(text));
            var properties=new GenericTextRunProperties(face,size,foregroundBrush:Brushes.Black);
            return new TextLayout(new WordSpacingSource(content,properties,LetterSpacing(text),text.WordSpacingEm*size),
                new GenericTextParagraphProperties(properties,alignment,lineHeight:height,letterSpacing:LetterSpacing(text)));
        }
        var natural=Build(double.NaN);
        if(text.LineHeightFactor==1)return natural;
        var lineHeight=natural.TextLines.Max(l=>l.Height)*text.LineHeightFactor;
        natural.Dispose();
        return Build(lineHeight);
    }

    // Character indices are unchanged. Only separator advances are adjusted, so
    // TextLayout supplies the same spacing to geometry, selections and hit tests.
    private sealed class WordSpacingSource(string content,TextRunProperties properties,double tracking,double spacing) : ITextSource
    {
        public TextRun? GetTextRun(int textSourceIndex)
        {
            if(textSourceIndex>=content.Length)return null;
            if(!TextShape.IsWordSeparator(content[textSourceIndex]))
            {
                var end=textSourceIndex+1;
                while(end<content.Length && !TextShape.IsWordSeparator(content[end]))end++;
                return new TextCharacters(content.AsMemory(textSourceIndex,end-textSourceIndex),properties);
            }
            var buffer=TextShaper.Current.ShapeText(content.AsMemory(textSourceIndex,1),
                new TextShaperOptions(properties.Typeface.GlyphTypeface,properties.FontRenderingEmSize,letterSpacing:tracking));
            if(buffer.Length>0)
            {
                var glyph=buffer[0];
                // A separator can close completely, but cannot reverse the caret order.
                buffer[0]=new GlyphInfo(glyph.GlyphIndex,glyph.GlyphCluster,Math.Max(0,glyph.GlyphAdvance+spacing),glyph.GlyphOffset);
            }
            return new ShapedTextRun(buffer,properties);
        }
    }
    public static Geometry GlyphGeometry(TextLayout layout,Avalonia.Point origin)
    {
        var group=new GeometryGroup();var top=origin.Y;
        foreach(var line in layout.TextLines)
        {
            var x=origin.X+line.Start;
            foreach(var run in line.TextRuns.OfType<DrawableTextRun>())
            {
                if(run is ShapedTextRun shaped)
                {
                    var placed=new GeometryGroup { Transform=new TranslateTransform(x,top+line.Baseline-run.Baseline) };
                    placed.Children.Add(shaped.GlyphRun.BuildGeometry());group.Children.Add(placed);
                }
                x+=run.Size.Width;
            }
            top+=line.Height;
        }
        return group;
    }
    public static Geometry Highlight(TextLayout layout,Avalonia.Point origin,int start,int count)
    {
        var group=new GeometryGroup();
        foreach(var rect in layout.HitTestTextRange(start,count))
            group.Children.Add(new RectangleGeometry(rect.Translate(new Vector(origin.X,origin.Y))));
        return group;
    }
}
