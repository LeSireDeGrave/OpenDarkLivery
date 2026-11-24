// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenDarkLivery.Candidate.Core;
using SkiaSharp;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Writer;

namespace OpenDarkLivery.Candidate.Services;

/// <summary>Detached vector scene using common ODG paths, paints and documentary matrices.</summary>
internal sealed class PdfExportScene : IDisposable
{
    private readonly IShape[] _roots;
    private readonly Dictionary<IShape,SKPath> _paths=new();
    private readonly Dictionary<IShape,PdfTextOutlines.Result> _texts=new();
    private readonly Dictionary<ImagePixels,SKBitmap> _rasters=new();
    internal ShapeBounds Bounds { get; private set; }
    private PdfExportScene(Document document) { Bounds=document.PageBounds;_roots=document.Layers.SelectMany(l=>l.Shapes).ToArray(); }

    internal static PdfExportScene Capture(IDocument document,PdfExportOptions options)
    {
        var scene=new PdfExportScene(options.Snapshot(document));
        try { scene.Prepare(options.Scope);return scene; }
        catch { scene.Dispose();throw; }
    }

    private static void Check(IShape shape)
    {
        shape.VisualStyle.Validate();
        if(shape.VisualStyle.Shadow.Enabled || shape.VisualStyle.StainedGlass!=null)
            throw Unsupported(shape,"ombre ou Vitrail non représentable sans rasterisation");
        var stroke=shape.VisualStyle.Stroke;
        if(stroke.StartMarker!=StrokeMarker.None || stroke.EndMarker!=StrokeMarker.None)
            throw Unsupported(shape,"marqueurs de contour non pris en charge");
    }
    private static NotSupportedException Unsupported(IShape shape,string reason)=>new($"PDF : objet « {shape.Name} » ({shape.Type}) — {reason}. Aucun fichier remplacé.");

    private void Prepare(PdfExportScope scope)
    {
        ShapeBounds? bounds=null;var count=0;var points=0;
        void Include(SKPath path,ShapeVisualStyle style,DocumentAffine transform)
        {
            using var ink=new SKPath();
            if(style.FillEnabled)ink.AddPath(path);
            if(style.Stroke.IsEnabled)
            { using var pen=PreviewSceneRenderer.Pen(style.Stroke,style.Stroke.Width);using var outline=new SKPath();pen.GetFillPath(path,outline);ink.AddPath(outline); }
            if(ink.IsEmpty)return;
            ink.Transform(PreviewSceneRenderer.Matrix(transform));var b=ink.TightBounds;
            bounds=bounds is { } old ? new(Math.Min(old.MinX,b.Left),Math.Min(old.MinY,b.Top),Math.Max(old.MaxX,b.Right),Math.Max(old.MaxY,b.Bottom)) : new(b.Left,b.Top,b.Right,b.Bottom);
        }
        void Visit(IShape shape,int depth)
        {
            if(depth>64 || ++count>20_000 || (points+=shape.Points.Count)>250_000)throw Unsupported(shape,"dessin trop complexe pour l’export PDF");
            Check(shape);
            if(shape is IGroupShape group) { foreach(var child in group.Children)Visit(child,depth+1);return; }
            var transform=AffineGeometry.EffectiveTransform(shape);
            if(shape is ITextShape text)
            {
                PdfTextOutlines.Result outlines;
                try { outlines=PdfTextOutlines.Capture(text); }
                catch(NotSupportedException ex) { throw Unsupported(shape,ex.Message); }
                _texts.Add(shape,outlines);
                foreach(var part in outlines.Parts)Include(part.Path,part.Style,transform*outlines.Transform);
                return;
            }
            if(shape is ImageShape)
            {
                var b=shape.GetWorldBounds();
                bounds=bounds is { } old ? new(Math.Min(old.MinX,b.MinX),Math.Min(old.MinY,b.MinY),Math.Max(old.MaxX,b.MaxX),Math.Max(old.MaxY,b.MaxY)) : b;
                return;
            }
            var typed=shape as ITypedPathShape ?? (ShapeToPathConverter.CanConvert(shape)?ShapeToPathConverter.Convert(shape):throw Unsupported(shape,"type non représentable"));
            var path=new SKPath { FillType=typed is CompoundPathShape { FillRule:PathFillRule.EvenOdd } ? SKPathFillType.EvenOdd : SKPathFillType.Winding };
            _paths.Add(shape,path);
            foreach(var contour in typed is CompoundPathShape compound?compound.Contours:new[]{typed})
            { using var center=PathStrokeGeometry.Centerline(contour);path.AddPath(center); }
            Include(path,shape.VisualStyle,transform);
        }
        foreach(var root in _roots)Visit(root,0);
        if(scope!=PdfExportScope.Document)Bounds=bounds ?? throw new ArgumentException("Cette zone ne contient aucun objet visible à exporter.");
        if(!double.IsFinite(Bounds.Width) || !double.IsFinite(Bounds.Height) || Bounds.Width<=0 || Bounds.Height<=0 || Math.Max(Bounds.Width,Bounds.Height)>100_000)
            throw new ArgumentException("Dimensions de page PDF invalides ou excessives.");
    }

    internal byte[] Encode()
    {
        var width=Bounds.Width*PdfExporter.PointsPerMillimeter;var height=Bounds.Height*PdfExporter.PointsPerMillimeter;
        using var stream=new MemoryStream();
        using(var writer=SKDocument.CreatePdf(stream) ?? throw new NotSupportedException("Backend PDF Skia indisponible."))
        {
            // SkPDF rounds MediaBox to whole points. Offset the top-left
            // before drawing, then rebuild only the page box using PdfPig doubles.
            var canvas=writer.BeginPage((float)width,(float)height);
            canvas.Translate(0,(float)(Math.Floor((float)height+.5)-height));
            canvas.Scale((float)PdfExporter.PointsPerMillimeter);
            canvas.Translate((float)-Bounds.MinX,(float)-Bounds.MinY);
            canvas.ClipRect(new((float)Bounds.MinX,(float)Bounds.MinY,(float)Bounds.MaxX,(float)Bounds.MaxY));
            var rasterPlan=RasterComposition.Plan(_roots.SelectMany(GroupHierarchy.RenderLeaves).ToArray());
            foreach(var root in _roots)Draw(canvas,root,rasterPlan);
            writer.EndPage();writer.Close();
        }
        using var raw=PdfDocument.Open(stream.ToArray());
        var builder=new PdfDocumentBuilder();builder.AddPage(width,height).CopyFrom(raw.GetPage(1));
        return builder.Build();
    }

    private void Draw(SKCanvas canvas,IShape shape,IReadOnlyDictionary<IShape,RasterPaintRegion> rasterPlan)
    {
        var region=rasterPlan.GetValueOrDefault(shape);
        if(region?.Skip==true)return;
        using var opacity=new SKPaint { Color=SKColors.White.WithAlpha((byte)Math.Round(shape.VisualStyle.Opacity*255)) };
        if(shape.VisualStyle.Opacity<1)canvas.SaveLayer(opacity);else canvas.Save();
        try
        {
            if(shape is IGroupShape group) { foreach(var child in group.Children)Draw(canvas,child,rasterPlan);return; }
            var matrix=PreviewSceneRenderer.Matrix(AffineGeometry.EffectiveTransform(shape));canvas.Concat(in matrix);
            if(_texts.TryGetValue(shape,out var text))
            {
                var local=PreviewSceneRenderer.Matrix(text.Transform);canvas.Concat(in local);
                foreach(var part in text.Parts)Paint(canvas,part.Path,part.Style);
                return;
            }
            if(shape is ImageShape image)
            {
                var p=image.Points;var local=PreviewSceneRenderer.Matrix(new(p[1].X-p[0].X,p[1].Y-p[0].Y,p[3].X-p[0].X,p[3].Y-p[0].Y,p[0].X,p[0].Y));
                canvas.Concat(in local);canvas.ClipRect(new(0,0,1,1));
                RasterPieceDrawing.Clip(canvas,image,region);
                if(!_rasters.TryGetValue(image.Pixels,out var bitmap)){bitmap=PreviewSceneRenderer.Raster(image.Pixels);_rasters.Add(image.Pixels,bitmap);}
                ImageAdjustmentRendering.Draw(canvas,bitmap,new SKRect(0,0,1,1),image.Adjustments,sampling:image.Sampling);return;
            }
            Paint(canvas,_paths[shape],shape.VisualStyle);
        }
        finally { canvas.Restore(); }
    }
    private static void Paint(SKCanvas canvas,SKPath path,ShapeVisualStyle style)
    {
        if(style.FillEnabled)
        {
            using var fill=new SKPaint { Color=PreviewSceneRenderer.Color(style.FillColor),Style=SKPaintStyle.Fill,IsAntialias=true };
            using var shader=PreviewSceneRenderer.Shader(style.FillGradient);fill.Shader=shader;
            if(shader!=null)fill.Color=SKColors.White; // Stop alpha belongs to the shader, never the unrelated solid fill.
            canvas.DrawPath(path,fill);
        }
        if(style.Stroke.IsEnabled)
        { using var pen=PreviewSceneRenderer.Pen(style.Stroke,style.Stroke.Width);canvas.DrawPath(path,pen); }
    }
    internal void Write(string path)
    {
        var bytes=Encode();var destination=Path.GetFullPath(path);
        var temporary=Path.Combine(Path.GetDirectoryName(destination)!,".odg-pdf-"+Guid.NewGuid()+".tmp");
        try
        {
            using(var output=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None)) { output.Write(bytes);output.Flush(true); }
            PdfExporter.Validate(File.ReadAllBytes(temporary),Bounds);
            File.Move(temporary,destination,overwrite:true);
        }
        finally { if(File.Exists(temporary))File.Delete(temporary); }
    }
    public void Dispose()
    {
        foreach(var path in _paths.Values)path.Dispose();
        foreach(var text in _texts.Values)foreach(var part in text.Parts)part.Path.Dispose();
        foreach(var raster in _rasters.Values)raster.Dispose();
    }
}
