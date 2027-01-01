// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Views;

internal sealed class DocumentImageControl : Control
{
    private static readonly ConditionalWeakTable<ImagePixels,SKBitmap> Bitmaps = new();
    // Drop cache ownership only. An outstanding draw operation may still use the bitmap.
    internal static void TrimCache() => Bitmaps.Clear();
    internal void ReleaseBitmapCache()
    {
        if (_shape.AvailablePixels is { } pixels) Bitmaps.Remove(pixels);
    }
    private readonly ImageShape _shape;
    private readonly bool _previewResolution;
    private RasterPaintRegion? _paintRegion;
    private PathGeometry? _clipGeometry;
    private double _paintOpacity = 1;

    internal void SetPaintOpacity(double value)
    {
        if (_paintOpacity == value) return;
        _paintOpacity = value;
        InvalidateVisual();
    }
    internal static void Compose(IReadOnlyList<Control> controls)
    {
        var plan=RasterComposition.Plan(controls.Select(c=>c is DocumentImageControl image?(IShape?)image._shape:null).ToArray());
        foreach(var control in controls.OfType<DocumentImageControl>())
        {
            control._paintRegion=plan.GetValueOrDefault(control._shape);
            var data=control._paintRegion is { } region?region.PathData:control.DefaultClipData();
            control._clipGeometry=data==null?null:PathGeometry.Parse(data);
            if(control._clipGeometry!=null)control._clipGeometry.FillRule=(control._paintRegion?.EvenOdd ?? control._shape.Clip?.IsEvenOdd ?? false)?FillRule.EvenOdd:FillRule.NonZero;
            control.InvalidateVisual();
        }
    }
    private string? DefaultClipData()
    {
        if(_shape.Clip is null)return null;
        using var path=_shape.Clip.BuildPath();return path.ToSvgPathData();
    }
    internal DocumentImageControl(ImageShape shape, bool previewResolution = false)
    {
        _shape=shape;_previewResolution=previewResolution;Tag=shape;IsHitTestVisible=false;
        RenderOptions.SetBitmapInterpolationMode(this,BitmapInterpolationMode.None);
        var b=PlacementBounds();Width=b.Width;Height=b.Height;Canvas.SetLeft(this,b.MinX);Canvas.SetTop(this,b.MinY);
        var data=DefaultClipData();_clipGeometry=data==null?null:PathGeometry.Parse(data);
        if(_clipGeometry!=null)_clipGeometry.FillRule=shape.Clip!.IsEvenOdd?FillRule.EvenOdd:FillRule.NonZero;
    }
    private static SKBitmap CreateBitmap(ImagePixels pixels)
    {
        using var reservation=RasterMemoryBudget.Reserve(checked(2*RasterMemoryBudget.PixelBytes(pixels.Width,pixels.Height)+8L*1024*1024));
        var bitmap = PreviewSceneRenderer.Raster(pixels);
        const int previewLimit = 1536;
        var longEdge = Math.Max(pixels.Width, pixels.Height);
        if (pixels.Compressed == null || longEdge <= previewLimit) return bitmap;
        using (bitmap)
        {
            var width = Math.Max(1, pixels.Width * previewLimit / longEdge);
            var height = Math.Max(1, pixels.Height * previewLimit / longEdge);
            var preview = bitmap.Resize(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul),
                new SKSamplingOptions(SKFilterMode.Linear)) ?? throw new InvalidOperationException("Aperçu du calque indisponible.");
            preview.SetImmutable();
            return preview;
        }
    }
    public override void Render(DrawingContext context)
    {
        if(_shape.AvailablePixels is null)
        {
            var pen=new Pen(Brushes.DarkRed,1);
            var rect=new Rect(0,0,Width,Height);
            context.DrawRectangle(null,pen,rect);
            context.DrawLine(pen,rect.TopLeft,rect.BottomRight);
            using(context.PushClip(rect))context.DrawText(new FormattedText("Image liée indisponible — Propriétés / Retrouver…",
                System.Globalization.CultureInfo.CurrentCulture,FlowDirection.LeftToRight,Typeface.Default,12,Brushes.DarkRed),new(3,3));
            return;
        }
        if(_paintRegion?.Skip==true)return;
        var points=_shape.Points;var b=PlacementBounds();
        var matrix=new Matrix(points[1].X-points[0].X,points[1].Y-points[0].Y,
            points[3].X-points[0].X,points[3].Y-points[0].Y,points[0].X-b.MinX,points[0].Y-b.MinY);
        using(context.PushTransform(matrix))
        {
            if(_clipGeometry!=null)
            { using(context.PushGeometryClip(_clipGeometry))Draw(context); }
            else Draw(context);
        }
    }
    private void Draw(DrawingContext context)
    {
        var pixels = _shape.Pixels;
        var cached = _previewResolution || pixels.Compressed == null ? Bitmaps.GetValue(pixels, CreateBitmap) : null;
        context.Custom(new ImageDraw(pixels, cached, _shape.VisibleAdjustments, _shape.Sampling,
            _shape.ArtworkBlend ?? "norm", _paintOpacity));
    }
    private sealed class ImageDraw(ImagePixels pixels, SKBitmap? cached, ImageAdjustments adjustments,
        ImageSampling sampling, string blend, double opacity) : ICustomDrawOperation
    {
        public Rect Bounds=>new(0,0,1,1);
        public bool HitTest(Avalonia.Point p)=>false;
        public bool Equals(ICustomDrawOperation? other)=>false;
        public void Dispose() { }
        public void Render(ImmediateDrawingContext context)
        {
            var feature=context.TryGetFeature<ISkiaSharpApiLeaseFeature>()
                ?? throw new NotSupportedException("Le rendu image nécessite le backend Skia ODG.");
            using var lease=feature.Lease();
            var canvas = lease.SkCanvas;
            using var full = cached == null || NeedsSourceResolution(cached, canvas.TotalMatrix)
                ? PreviewSceneRenderer.Raster(pixels) : null;
            ImageAdjustmentRendering.Draw(canvas, full ?? cached!, new(0, 0, 1, 1), adjustments, opacity * lease.CurrentOpacity, sampling,
                ArtworkBlending.Map(blend) ?? SKBlendMode.SrcOver, ArtworkBlending.Blender(blend), pixels.Width, pixels.Height);
        }

        private bool NeedsSourceResolution(SKBitmap preview, SKMatrix matrix)
        {
            if (preview.Width == pixels.Width && preview.Height == pixels.Height) return false;
            return double.Hypot(matrix.ScaleX, matrix.SkewY) > preview.Width
                || double.Hypot(matrix.SkewX, matrix.ScaleY) > preview.Height;
        }
    }
    private ShapeBounds PlacementBounds()=>new(_shape.Points.Min(p=>p.X),_shape.Points.Min(p=>p.Y),_shape.Points.Max(p=>p.X),_shape.Points.Max(p=>p.Y));
}
