// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Reflection;
using Avalonia;
using Avalonia.Media;
using Avalonia.Threading;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Views;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Services;

/// <summary>Copies the actual canvas glyph contours, never reshapes text in a second engine.
/// The small native-path bridge is confined to the project's locked Avalonia.Skia backend;
/// a different backend fails explicitly instead of substituting a font or rasterising text.</summary>
internal static class PdfTextOutlines
{
    internal sealed record Part(SKPath Path, ShapeVisualStyle Style);
    internal sealed record Result(DocumentAffine Transform,IReadOnlyList<Part> Parts);

    internal static Result Capture(ITextShape source)
    {
        if(!Dispatcher.UIThread.CheckAccess())return Dispatcher.UIThread.InvokeAsync(()=>Capture(source)).GetAwaiter().GetResult();
        var text=(ITextShape)source.Clone();
        if(text.PathBinding!=null)throw new NotSupportedException("Texte sur chemin : export PDF en contours non disponible.");
        var font=TextFontResolver.Resolve(text.FontFamilyName);
        if(!font.IsRequestedFamilyAvailable)
            throw new NotSupportedException($"Police « {text.FontFamilyName} » indisponible ; substitution vers « {font.RenderedFamilyName} » refusée pour l’export PDF.");
        // Match MainWindow's measured text frame, including its layout rounding.
        // Only this detached copy receives the renderer's metric update.
        var visual=new VectorTextControl(text,font.Family);
        visual.Measure(Size.Infinity);
        var size=visual.DesiredSize;
        visual.Width=size.Width;visual.Height=size.Height;
        visual.UpdateDocumentRenderMetrics(font.RenderedFamilyName,font.IsRequestedFamilyAvailable);
        var transform=DocumentAffine.Translation(text.PositionX,text.PositionY)*DocumentAffine.Rotation(ReflectionGeometry.VisualRotation(text))
            *new DocumentAffine(text.ScaleX,0,0,text.ScaleY*(text.Reflection.FlipY?-1:1),0,0)
            *DocumentAffine.Translation(-size.Width/2,-size.Height/2);
        var parts=new List<Part>();
        try
        {
            if(text.IsHighlightEnabled && visual.HighlightGeometry is { } highlight)
                parts.Add(new(Read(highlight),Fill(text.HighlightColor)));
            if(visual.GlyphGeometry is { } glyphs)
            {
                var style=text.VisualStyle.Clone();
                style.FillGradient=style.FillGradient?.Transform(p=>GradientBrushFactory.TextLocal(text,p));
                parts.Add(new(Read(glyphs),style));
            }
            foreach(var decoration in visual.DecorationSegments)
            {
                var path=new SKPath();path.MoveTo((float)decoration.Start.X,(float)decoration.Start.Y);
                path.LineTo((float)decoration.End.X,(float)decoration.End.Y);
                var style=Fill(text.VisualStyle.FillEnabled || !text.VisualStyle.Stroke.IsEnabled ? text.VisualStyle.FillColor : text.VisualStyle.Stroke.Color);
                style.FillEnabled=false;style.Stroke.IsEnabled=true;style.Stroke.Color=style.FillColor;style.Stroke.Width=decoration.Thickness;style.Stroke.Cap=StrokeCap.Butt;
                parts.Add(new(path,style));
            }
            // Object opacity is applied once around all glyphs, highlight and decorations.
            foreach(var part in parts)part.Style.Opacity=1;
            return new(transform,parts);
        }
        catch { foreach(var part in parts)part.Path.Dispose();throw; }
    }

    private static ShapeVisualStyle Fill(VectorColor color)=>new(){FillEnabled=true,FillColor=color,Stroke=new(){IsEnabled=false}};
    private static SKPath Read(Geometry geometry)
    {
        var platform=typeof(Geometry).GetProperty("PlatformImpl",BindingFlags.Instance|BindingFlags.NonPublic)?.GetValue(geometry);
        if(platform?.GetType().Assembly.GetName().Name!="Avalonia.Skia" ||
            platform.GetType().GetProperty("FillPath")?.GetValue(platform) is not SKPath path)
            throw new NotSupportedException("Backend de contours texte PDF incompatible avec le renderer ODG.");
        return new SKPath(path);
    }
}
