// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Xml;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Core;

public sealed partial class SvgExporter
{
    private static void WriteImage(XmlWriter writer, ImageShape image,RasterPaintRegion? region=null)
    {
        if(region?.Skip==true)return;
        var clipData=region?.PathData;
        if(region==null && image.Clip!=null){using var path=image.Clip.BuildPath();clipData=path.ToSvgPathData();}
        var clipId="image-clip-"+image.Id.ToString("N");
        if(clipData!=null)
        {
            writer.WriteStartElement("defs");writer.WriteStartElement("clipPath");
            writer.WriteAttributeString("id",clipId);writer.WriteAttributeString("clipPathUnits","objectBoundingBox");
            writer.WriteStartElement("path");writer.WriteAttributeString("d",clipData);
            writer.WriteAttributeString("clip-rule",(region?.EvenOdd ?? image.Clip?.IsEvenOdd ?? false)?"evenodd":"nonzero");
            writer.WriteEndElement();writer.WriteEndElement();writer.WriteEndElement();
        }
        var pixels=image.Pixels;
        using var bitmap=image.Adjustments==ImageAdjustments.Neutral
            ? OpenDarkLivery.Candidate.Services.PreviewSceneRenderer.Raster(pixels)
            : OpenDarkLivery.Candidate.Services.ImageAdjustmentRendering.Materialize(pixels,image.Adjustments);
        using var encoded=bitmap.Encode(SKEncodedImageFormat.Png,100);
        if (((long)encoded.Size+2)/3*4+22 > Persistence.ProjectPersistenceLimits.MaxFileSizeBytes)
            throw new NotSupportedException("PNG embarqué trop volumineux pour le SVG ODG.");
        var a=image.Points[0];var b=image.Points[1];var d=image.Points[3];
        writer.WriteStartElement("image");Identity(writer,image);
        writer.WriteAttributeString("image-rendering",image.Sampling==ImageSampling.Pixelated?"pixelated":image.Sampling==ImageSampling.Smooth?"smooth":"auto");
        if(clipData!=null)writer.WriteAttributeString("clip-path",$"url(#{clipId})");
        Coord(writer,"width",image.Width);Coord(writer,"height",image.Height);
        writer.WriteAttributeString("preserveAspectRatio","none");
        writer.WriteAttributeString("transform",$"matrix({F((b.X-a.X)/image.Width)} {F((b.Y-a.Y)/image.Width)} {F((d.X-a.X)/image.Height)} {F((d.Y-a.Y)/image.Height)} {F(a.X)} {F(a.Y)})");
        writer.WriteAttributeString("href","http://www.w3.org/1999/xlink","data:image/png;base64,"+Convert.ToBase64String(encoded.ToArray()));
        Coord(writer,"opacity",image.VisualStyle.Opacity);
        if(!image.IsVisible)writer.WriteAttributeString("display","none");
        writer.WriteEndElement();
    }
    private static void WritePolyline(XmlWriter writer,IShape shape)
    {
        writer.WriteStartElement("polyline");Identity(writer,shape);
        writer.WriteAttributeString("points",string.Join(" ",System.Linq.Enumerable.Select(shape.Points,P)));
        Style(writer,shape,false);writer.WriteEndElement();
    }
}

public static partial class SvgParser
{
    internal static void ValidateImageBudget(XmlElement root)
    {
        long total=0;
        foreach(XmlNode node in root.GetElementsByTagName("*"))
        {
            if(node is not XmlElement element || element.LocalName!="image")continue;
            var href=element.GetAttribute("href");
            if(href=="")href=element.GetAttribute("href","http://www.w3.org/1999/xlink");
            using var data=SKData.CreateCopy(EmbeddedImageBytes(href));
            using var codec=SKCodec.Create(data)??throw new InvalidDataException("Image SVG embarquée invalide.");
            ValidateEmbeddedCodec(codec, href);
            total=checked(total+(long)codec.Info.Width*codec.Info.Height*4);
            if(total>ImagePixels.LegacyPixelBytes)throw ImportDiagnostics.WithKind(new InvalidDataException("Total des pixels SVG hors limites documentaires."), ImportDiagnosticKind.Limit);
        }
    }
    private static ImageShape ReadImage(XmlElement e,Matrix matrix)
    {
        var href=e.GetAttribute("href");if(href=="")href=e.GetAttribute("href","http://www.w3.org/1999/xlink");
        var bytes=EmbeddedImageBytes(href);
        using var data=SKData.CreateCopy(bytes);using var codec=SKCodec.Create(data)??throw new InvalidDataException("PNG SVG invalide.");
        ValidateEmbeddedCodec(codec, href);
        var w=codec.Info.Width;var h=codec.Info.Height;var count=checked((long)w*h*4);
        if(w<=0||h<=0||count>ImagePixels.LegacyPixelBytes)throw ImportDiagnostics.WithKind(new InvalidDataException("Image SVG hors limites."), w <= 0 || h <= 0 ? ImportDiagnosticKind.Invalid : ImportDiagnosticKind.Limit);
        var rgba=new byte[(int)count];
        if(codec.GetPixels(new SKImageInfo(w,h,SKColorType.Rgba8888,SKAlphaType.Unpremul),rgba)!=SKCodecResult.Success)throw new InvalidDataException("PNG SVG incomplet.");
        var width=Attr(e,"width");var height=Attr(e,"height");
        if(width<=0||height<=0)throw new InvalidDataException("Dimensions image SVG invalides.");
        var x=Attr(e,"x");var y=Attr(e,"y");
        var alignment=AspectAlignment(e.GetAttribute("preserveAspectRatio"));
        if(!alignment.None)
        {
            var fit=Math.Min(width/w,height/h);var renderedWidth=w*fit;var renderedHeight=h*fit;
            x+=(width-renderedWidth)*alignment.X;y+=(height-renderedHeight)*alignment.Y;
            width=renderedWidth;height=renderedHeight;
        }
        var image=new ImageShape(ImagePixels.FromRgba(w,h,rgba),new(0,0));image.Resize(width,height);
        image.MoveTo(x+width/2,y+height/2);
        image.DocumentTransform=new(matrix.A,matrix.B,matrix.C,matrix.D,matrix.E,matrix.F);
        if(TryNumber(PaintProperty(e,"opacity"),out var opacity))image.VisualStyle.Opacity=opacity;
        image.IsVisible=InheritedPaintProperty(e,"display")!="none";return image;
    }

    private static byte[] EmbeddedImageBytes(string href)
    {
        var prefix=href.StartsWith("data:image/png;base64,",StringComparison.OrdinalIgnoreCase)?"data:image/png;base64,":
            href.StartsWith("data:image/jpeg;base64,",StringComparison.OrdinalIgnoreCase)?"data:image/jpeg;base64,":null;
        if(prefix==null)throw new NotSupportedException("Image SVG : PNG/JPEG embarqué uniquement ; aucune ressource externe n'est ouverte.");
        if(href.Length>Persistence.ProjectPersistenceLimits.MaxFileSizeBytes)throw ImportDiagnostics.WithKind(new InvalidDataException("Image SVG trop volumineuse."), ImportDiagnosticKind.Limit);
        return Convert.FromBase64String(href[prefix.Length..]);
    }
    private static void ValidateEmbeddedCodec(SKCodec codec,string href)
    {
        var expected=href.StartsWith("data:image/png;",StringComparison.OrdinalIgnoreCase)?SKEncodedImageFormat.Png:SKEncodedImageFormat.Jpeg;
        if(codec.EncodedFormat!=expected || codec.FrameCount>1 || codec.EncodedOrigin!=SKEncodedOrigin.TopLeft)
            throw new NotSupportedException("Image SVG : codec, animation ou orientation embarquée non pris en charge.");
    }

    private static bool IsWorldMillimeters(XmlElement root)
    {
        if(root.GetAttribute("data-odg-world-mm")!="1")return false;
        var box=Numbers(root.GetAttribute("viewBox"));
        return box.Count==4 && box[2]>0 && box[3]>0 &&
            root.GetAttribute("width").EndsWith("mm",StringComparison.Ordinal) && root.GetAttribute("height").EndsWith("mm",StringComparison.Ordinal) &&
            Math.Abs(LengthMm(root.GetAttribute("width"),0)-box[2])<1e-9 && Math.Abs(LengthMm(root.GetAttribute("height"),0)-box[3])<1e-9;
    }
    internal static ShapeBounds ReadPageBounds(XmlElement root)
    {
        var box=Numbers(root.GetAttribute("viewBox"));
        var width=LengthMm(root.GetAttribute("width"),box.Count==4?box[2]*25.4/96:Document.DefaultWidthMm);
        var height=LengthMm(root.GetAttribute("height"),box.Count==4?box[3]*25.4/96:Document.DefaultHeightMm);
        var x=IsWorldMillimeters(root)?box[0]:0;var y=IsWorldMillimeters(root)?box[1]:0;
        return new(x,y,x+width,y+height);
    }
}
