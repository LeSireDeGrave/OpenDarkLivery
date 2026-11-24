// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Xml;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate.Core;

public sealed partial class SvgExporter
{
    private static void WriteText(XmlWriter writer,ITextShape text)
    {
        if(text.Content.Contains('\t') || text.PathBinding!=null || text.Content.Contains('\n') || text.Content.Contains('\r') ||
            text.TrackingEm!=0 || text.WordSpacingEm!=0 || text.BaselineShiftEm!=0 ||
            text.IsUnderline || text.IsOverlineEnabled || text.IsStrikethrough || text.IsHighlightEnabled)
            throw new NotSupportedException("SVG : texte multiligne, sur chemin, espacé ou décoré non pris en charge ; aucune conversion automatique en courbes.");
        var font=TextFontResolver.Resolve(text.FontFamilyName);
        using var layout=TextSpacingLayout.Create(text,font.Family,text.Content);
        var padding=VectorTextControl.OutlineInflation(text);
        var width=text.Width/text.ScaleX;var height=text.Height/text.ScaleY;
        var anchor=text.TextAlignment switch { TextHorizontalAlignment.Center=>layout.WidthIncludingTrailingWhitespace/2,TextHorizontalAlignment.Right=>layout.WidthIncludingTrailingWhitespace,_=>0 };
        writer.WriteStartElement("text");Identity(writer,text);
        writer.WriteAttributeString("xml","space",null,"preserve");
        writer.WriteAttributeString("white-space","pre");
        writer.WriteAttributeString("font-family",text.FontFamilyName=="Default"?font.RenderedFamilyName:text.FontFamilyName);
        Coord(writer,"font-size",text.FontSize*25.4/72);
        writer.WriteAttributeString("font-weight",text.IsBold?"bold":"normal");
        writer.WriteAttributeString("font-style",text.IsItalic?"italic":"normal");
        writer.WriteAttributeString("text-anchor",text.TextAlignment switch {TextHorizontalAlignment.Center=>"middle",TextHorizontalAlignment.Right=>"end",_=>"start"});
        Coord(writer,"x",padding+anchor);Coord(writer,"y",padding+layout.TextLines[0].Baseline);
        writer.WriteAttributeString("transform",$"translate({F(text.PositionX)} {F(text.PositionY)}) rotate({F(ReflectionGeometry.VisualRotation(text))}) scale({F(text.ScaleX)} {F(text.ScaleY)}) translate({F(-width/2)} {F(-height/2)})");
        Style(writer,text,true);writer.WriteString(text.Content);writer.WriteEndElement();
    }
}
