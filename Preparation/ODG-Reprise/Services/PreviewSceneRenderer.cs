// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using OpenDarkLivery.Candidate.Core;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Services;

/// <summary>UI-independent thumbnail adapter for detached ODG scenes. Geometry and affine
/// rules come from the common ODG model, never from a format-specific renderer.</summary>
internal static class PreviewSceneRenderer
{
    internal static PreviewImage Render(IDocument document, int width, int height, CancellationToken token, double pixelsPerDip = 1)
    {
        var paths = new Dictionary<IShape, SKPath>();
        var texts = new Dictionary<IShape, PreviewTextVisual>();
        var rasters=new Dictionary<ImagePixels,SKBitmap>();
        try
        {
        IShape Expand(IShape shape)
        {
            if (shape is DynamicArrayShape array) return array.Materialize();
            if (shape is IGroupShape group && GroupHierarchy.Nodes(group).Any(s => s is DynamicArrayShape))
                return new GroupShape(group.Children.Select(child => GroupHierarchy.Nodes(child).Any(s => s is DynamicArrayShape) ? Expand(child) : child.Clone()), name: group.Name)
                    { DocumentTransform = group.DocumentTransform, IsVisible = group.IsVisible };
            return shape;
        }
        var roots = document.Layers.Where(l => l.IsVisible).SelectMany(l => l.Shapes).Where(s => s.IsVisible).Select(Expand).ToArray();
        ShapeBounds? bounds = null; var count = 0; var points = 0;
        void Measure(IShape shape, int depth)
        {
            token.ThrowIfCancellationRequested();
            if (!shape.IsVisible || shape.VisualStyle.Opacity == 0) return;
            if (depth > 64 || ++count > 20_000 || (points += shape.Points.Count) > 250_000)
                throw new NotSupportedException("Dessin trop complexe pour cet aperçu.");
            if (shape is IGroupShape group) { foreach (var child in group.Children) Measure(child, depth + 1); return; }
            ShapeBounds b;
            if (shape is ITextShape text)
            {
                var visual = PreviewTextVisual.Capture(text, token);
                texts.Add(shape, visual); b = visual.Bounds;
            }
            else if(shape is ImageShape) b = shape.GetWorldBounds();
            else
            {
                var style = shape.VisualStyle;
                var fill = style.FillEnabled && (style.FillGradient is { } gradient ? gradient.Stops.Any(s=>s.Color.A>0) : style.FillColor.A>0);
                var stroke = style.Stroke.IsEnabled && style.Stroke.Color.A>0;
                if(!fill && !stroke)return;
                var path = shape as ITypedPathShape ?? (ShapeToPathConverter.CanConvert(shape)
                    ? ShapeToPathConverter.Convert(shape) : throw new NotSupportedException("Aperçu de ce type d’objet indisponible."));
                var geometry = new SKPath { FillType = path is CompoundPathShape { FillRule: PathFillRule.EvenOdd }
                    ? SKPathFillType.EvenOdd : SKPathFillType.Winding };
                paths.Add(shape,geometry);
                foreach(var contour in path is CompoundPathShape compound ? compound.Contours : new[] { path })
                { if(contour.Nodes.Count<2)continue;using var center=PathStrokeGeometry.Centerline(contour);geometry.AddPath(center); }
                using var ink = new SKPath();
                if(fill)ink.AddPath(geometry);
                if(stroke)
                {
                    using var pen=Pen(style.Stroke,style.Stroke.Width);
                    using var outline=new SKPath();pen.GetFillPath(geometry,outline);ink.AddPath(outline);
                }
                if(ink.IsEmpty)return;
                ink.Transform(Matrix(AffineGeometry.EffectiveTransform(shape)));
                var tight=ink.TightBounds;
                b=new(tight.Left,tight.Top,tight.Right,tight.Bottom);
            }
            bounds = bounds is { } previous ? new(Math.Min(b.MinX, previous.MinX), Math.Min(b.MinY, previous.MinY),
                Math.Max(b.MaxX, previous.MaxX), Math.Max(b.MaxY, previous.MaxY)) : b;
        }
        using (InteractionPerformance.Measure("Preview.Geometry"))
            foreach (var root in roots) Measure(root, 0);
        if (bounds is not { } box) throw new NotSupportedException("Aucune géométrie visible à prévisualiser.");
        using var bitmap = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        var frame = PreviewFraming.Fit(box,width,height,pixelsPerDip);
        // The display-only stroke can extend beyond documentary ink (caps/miter tips).
        // Refit cached paths, never re-import/rebuild the geometry or mutate documentary bounds.
        for(var pass=0;pass<12;pass++)
        {
            var displayBounds=box;
            foreach(var item in paths)
            {
                token.ThrowIfCancellationRequested();var stroke=item.Key.VisualStyle.Stroke;
                if(!stroke.IsEnabled || stroke.Color.A==0 || item.Value.IsEmpty)continue;
                var transform=AffineGeometry.EffectiveTransform(item.Key);
                var strokeWidth=frame.Stroke(stroke.Width,transform.MaxScale,pixelsPerDip);
                if(strokeWidth<=stroke.Width)continue;
                using var pen=Pen(stroke,strokeWidth);using var outline=new SKPath();pen.GetFillPath(item.Value,outline);
                outline.Transform(Matrix(transform));var r=outline.TightBounds;
                displayBounds=new(Math.Min(displayBounds.MinX,r.Left),Math.Min(displayBounds.MinY,r.Top),
                    Math.Max(displayBounds.MaxX,r.Right),Math.Max(displayBounds.MaxY,r.Bottom));
            }
            var next=PreviewFraming.Fit(displayBounds,width,height,pixelsPerDip);
            var stable=Math.Abs(next.Scale-frame.Scale)<=frame.Scale*1e-6;frame=next;
            if(stable)break;
            if(pass==11)throw new NotSupportedException("Contour trop aigu pour cet aperçu à largeur minimale.");
        }
        canvas.Translate((float)frame.X,(float)frame.Y);canvas.Scale((float)frame.Scale);
        var rasterPlan=RasterComposition.Plan(roots.SelectMany(GroupHierarchy.RenderLeaves).ToArray());
        void Draw(IShape shape)
        {
            token.ThrowIfCancellationRequested();
            if (!shape.IsVisible || shape.VisualStyle.Opacity == 0) return;
            var region=rasterPlan.GetValueOrDefault(shape);
            if(region?.Skip==true)return;
            var style = shape.VisualStyle;
            if (style.Shadow.Enabled || style.StainedGlass != null)
                throw new NotSupportedException("Aperçu de cet effet indisponible.");
            using var opacity = new SKPaint { Color = SKColors.White.WithAlpha((byte)Math.Round(style.Opacity * 255)) };
            if (style.Opacity < 1) canvas.SaveLayer(opacity); else canvas.Save();
            try
            {
                if (shape is IGroupShape group) { foreach (var child in group.Children) Draw(child); return; }
                var matrix = Matrix(AffineGeometry.EffectiveTransform(shape)); canvas.Concat(in matrix);
                if (texts.TryGetValue(shape, out var text))
                {
                    var local = Matrix(text.LocalTransform); canvas.Concat(in local);
                    using var pixels = text.Render(frame.Scale * (AffineGeometry.EffectiveTransform(shape) * text.LocalTransform).MaxScale, token);
                    canvas.DrawBitmap(pixels, text.LocalRectangle); return;
                }
                if (shape is ImageShape image)
                {
                    var p = image.Points;
                    var imageMatrix = Matrix(new(p[1].X-p[0].X, p[1].Y-p[0].Y, p[3].X-p[0].X, p[3].Y-p[0].Y, p[0].X, p[0].Y));
                    canvas.Concat(in imageMatrix);
                    RasterPieceDrawing.Clip(canvas,image,region);
                    if(!rasters.TryGetValue(image.Pixels,out var pixels)){pixels=Raster(image.Pixels);rasters.Add(image.Pixels,pixels);}
                    ImageAdjustmentRendering.Draw(canvas,pixels,new SKRect(0,0,1,1),image.Adjustments,sampling:image.Sampling); return;
                }
                if(!paths.TryGetValue(shape,out var geometry))return;
                if (style.FillEnabled)
                {
                    using var fill = new SKPaint { IsAntialias = true, Color = Color(style.FillColor), Style = SKPaintStyle.Fill };
                    using var shader = style.Pattern is {} pattern?PatternShader(pattern,style.FillColor):Shader(style.FillGradient);
                    if(style.Pattern!=null)fill.Color=SKColors.White;
                    fill.Shader = shader;
                    canvas.DrawPath(geometry, fill);
                }
                if (style.Stroke.IsEnabled)
                {
                    var stroke = style.Stroke;
                    if (stroke.StartMarker != StrokeMarker.None || stroke.EndMarker != StrokeMarker.None)
                        throw new NotSupportedException("Aperçu des marqueurs indisponible.");
                    using var pen = Pen(stroke,frame.Stroke(stroke.Width,AffineGeometry.EffectiveTransform(shape).MaxScale,pixelsPerDip));
                    canvas.DrawPath(geometry, pen);
                }
            }
            finally { canvas.Restore(); }
        }
        using (InteractionPerformance.Measure("Preview.Draw"))
            foreach (var root in roots) Draw(root);
        token.ThrowIfCancellationRequested(); return Encode(bitmap);
        }
        finally { foreach(var path in paths.Values)path.Dispose();foreach(var raster in rasters.Values)raster.Dispose(); }
    }
    internal static SKPaint Pen(StrokeStyle stroke,double width)
    {
        var pen=new SKPaint { IsAntialias=true,Style=SKPaintStyle.Stroke,Color=Color(stroke.Color),StrokeWidth=(float)width,
            StrokeCap=(SKStrokeCap)(int)stroke.Cap,StrokeJoin=(SKStrokeJoin)(int)stroke.LineJoin,StrokeMiter=(float)stroke.MiterLimit };
        var dashes=stroke.EffectiveDashPattern.Select(v=>(float)v).ToArray();
        if(dashes.Length%2!=0)dashes=dashes.Concat(dashes).ToArray();
        if(dashes.Length>0){using var effect=SKPathEffect.CreateDash(dashes,(float)stroke.DashOffset);pen.PathEffect=effect;}
        return pen;
    }
    internal static SKColor Color(VectorColor color) => new(color.R, color.G, color.B, color.A);
    private static SKShader PatternShader(PatternRecipe recipe,VectorColor foreground)
    {
        using var recorder=new SKPictureRecorder();
        var rect=new SKRect(0,0,100,100);
        var canvas=recorder.BeginRecording(rect);
        canvas.Clear(Color(VectorColor.Parse(recipe.Background)));
        using var path=SKPath.ParseSvgPathData(recipe.PathData());
        path.FillType=SKPathFillType.EvenOdd;
        using var paint=new SKPaint{Color=Color(foreground),IsAntialias=true};
        canvas.DrawPath(path,paint);
        using var picture=recorder.EndRecording();
        var transform=Matrix(DocumentAffine.Rotation(recipe.Angle)*DocumentAffine.Translation(recipe.X,recipe.Y)*DocumentAffine.Scale(recipe.Size/100,recipe.Height/100));
        return SKShader.CreatePicture(picture,SKShaderTileMode.Repeat,SKShaderTileMode.Repeat,transform,rect);
    }
    internal static SKMatrix Matrix(DocumentAffine m) => new((float)m.A, (float)m.C, (float)m.E,
        (float)m.B, (float)m.D, (float)m.F, 0, 0, 1);
    internal static SKShader? Shader(GradientFill? gradient)
    {
        if (gradient == null) return null;
        var matrix = Matrix(new(gradient.End.X-gradient.Origin.X, gradient.End.Y-gradient.Origin.Y,
            gradient.Cross.X-gradient.Origin.X, gradient.Cross.Y-gradient.Origin.Y, gradient.Origin.X, gradient.Origin.Y));
        var colors = gradient.Stops.Select(s => Color(s.Color)).ToArray(); var positions = gradient.Stops.Select(s => (float)s.Position).ToArray();
        return gradient.Kind == FillKind.LinearGradient
            ? SKShader.CreateLinearGradient(new(0, 0), new(1, 0), colors, positions, SKShaderTileMode.Clamp, matrix)
            : SKShader.CreateRadialGradient(new(0, 0), 1, colors, positions, SKShaderTileMode.Clamp, matrix);
    }
    internal static SKBitmap Raster(ImagePixels pixels)
    {
        var bitmap = new SKBitmap(pixels.Width, pixels.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        var bytes = pixels.CopyRgba(); System.Runtime.InteropServices.Marshal.Copy(bytes, 0, bitmap.GetPixels(), bytes.Length);
        bitmap.SetImmutable();
        return bitmap;
    }
    internal static PreviewImage Encode(SKBitmap bitmap)
    {
        using var timing = InteractionPerformance.Measure("Preview.Encode");
        using var image = SKImage.FromBitmap(bitmap); using var png = image.Encode(SKEncodedImageFormat.Png, 90);
        return new(png.ToArray(), bitmap.Width, bitmap.Height);
    }
}
