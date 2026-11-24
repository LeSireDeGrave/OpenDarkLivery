// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Threading;
using OpenDarkLivery.Candidate.Core;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Services;

internal static class VectorizationPreview
{
    // Shared framing for the display bitmap and its provisional working grid.
    internal static (ShapeBounds Box,double Scale) Frame(ImageShape source,DocumentAffine effective,int width,int height)
    {
        if(width<32||height<32||width>2048||height>2048)throw new ArgumentOutOfRangeException(nameof(width));
        var corners=new[]{new Point(0,0),new Point(1,0),new Point(1,1),new Point(0,1)}.Select(effective.Apply).ToArray();
        var box=source.Clip?.Bounds(effective)??new ShapeBounds(corners.Min(p=>p.X),corners.Min(p=>p.Y),corners.Max(p=>p.X),corners.Max(p=>p.Y));
        return (box,Math.Min((width-16)/Math.Max(1e-9,box.Width),(height-16)/Math.Max(1e-9,box.Height)));
    }
    // Identical camera for source and result; preview resolution never changes analyzed pixels.
    internal static byte[] Render(ImageShape source,IShape? result,bool original,DocumentAffine parentPlacement,CancellationToken token,VectorizationGeometry? geometry=null,int width=384,int height=224)
        =>RenderCore(source,result,original,parentPlacement,token,geometry,width,height,true);
    internal static byte[] RenderDraft(ImageShape source,DocumentAffine parentPlacement,CancellationToken token,VectorizationGeometry geometry,int width,int height)
        =>RenderCore(source,null,false,parentPlacement,token,geometry,width,height,false);
    private static byte[] RenderCore(ImageShape source,IShape? result,bool original,DocumentAffine parentPlacement,CancellationToken token,VectorizationGeometry? geometry,int width,int height,bool antialias)
    {
        if(width<32||height<32||width>2048||height>2048)throw new ArgumentOutOfRangeException(nameof(width));
        using var memory=RasterMemoryBudget.Reserve(checked(3*RasterMemoryBudget.PixelBytes(source.Pixels.Width,source.Pixels.Height)+RasterMemoryBudget.WorkspaceBytes+3*RasterMemoryBudget.PixelBytes(width,height)));
        using var bitmap=new SKBitmap(width,height,SKColorType.Rgba8888,SKAlphaType.Premul);
        using var canvas=new SKCanvas(bitmap);
        // Display-only neutral transparency grid: black/white paths must stay
        // readable independently of the palette theme. Documentary alpha is intact.
        canvas.Clear(new SKColor(248,248,248));
        using(var background=new SKPaint{Color=new SKColor(224,224,224)})
            for(var y=0;y<height;y+=12)for(var x=0;x<width;x+=12)
                if((x/12+y/12)%2==0)canvas.DrawRect(x,y,12,12,background);
        var effective=parentPlacement*source.DocumentTransform*source.PixelPlacement;
        var (box,scale)=Frame(source,effective,width,height);
        canvas.Translate((float)(width/2d-box.CenterX*scale),(float)(height/2d-box.CenterY*scale));canvas.Scale((float)scale);
        token.ThrowIfCancellationRequested();
        if(original)
        {
            canvas.Save();canvas.Concat(PreviewSceneRenderer.Matrix(effective));
            using var raster=PreviewSceneRenderer.Raster(source.Pixels);RasterPieceDrawing.Clip(canvas,source,null);
            ImageAdjustmentRendering.Draw(canvas,raster,new(0,0,1,1),source.Adjustments,source.VisualStyle.Opacity);canvas.Restore();
        }
        else if(geometry!=null)
        {
            canvas.Concat(PreviewSceneRenderer.Matrix(parentPlacement));
            foreach(var region in geometry.Regions)
            {
                token.ThrowIfCancellationRequested();
                using var path=new SKPath{FillType=region.Contours.Length>1?SKPathFillType.EvenOdd:SKPathFillType.Winding};
                foreach(var contour in region.Contours)
                {
                    var first=contour.Points[0];path.MoveTo((float)first.X,(float)first.Y);
                    for(var i=0;i<contour.Segments.Length;i++)
                    {
                        if((i&1023)==0)token.ThrowIfCancellationRequested();
                        var segment=contour.Segments[i];var next=contour.Points[segment.End];
                        if(segment is {Cubic:true} c)
                            path.CubicTo((float)c.Control1.X,(float)c.Control1.Y,(float)c.Control2.X,(float)c.Control2.Y,(float)next.X,(float)next.Y);
                        else path.LineTo((float)next.X,(float)next.Y);
                    }
                    path.Close();
                }
                using var paint=new SKPaint{Color=PreviewSceneRenderer.Color(region.Color),IsAntialias=antialias,Style=SKPaintStyle.Fill};
                canvas.DrawPath(path,paint);
            }
        }
        else if(result!=null)
        {
            canvas.Concat(PreviewSceneRenderer.Matrix(parentPlacement));
            foreach(var shape in GroupHierarchy.RenderLeaves(result))
            {
                token.ThrowIfCancellationRequested();var typed=(ITypedPathShape)shape;
                using var path=new SKPath{FillType=typed is CompoundPathShape?SKPathFillType.EvenOdd:SKPathFillType.Winding};
                foreach(var contour in ContourGeometry.Contours(typed)){using var part=PathStrokeGeometry.Centerline(contour);path.AddPath(part);}
                using var paint=new SKPaint{Color=PreviewSceneRenderer.Color(shape.VisualStyle.FillColor),IsAntialias=true,Style=SKPaintStyle.Fill};
                canvas.DrawPath(path,paint);
            }
        }
        token.ThrowIfCancellationRequested();
        // The browser's PreviewImage envelope is capped at 1024 pixels. This
        // inspection surface has its own checked 2048-pixel bound above.
        using var image=SKImage.FromBitmap(bitmap);using var encoded=image.Encode(SKEncodedImageFormat.Png,90);
        token.ThrowIfCancellationRequested();return encoded.ToArray();
    }
}
