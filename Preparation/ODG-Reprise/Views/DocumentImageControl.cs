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
    private readonly ImageShape _shape;
    private RasterPaintRegion? _paintRegion;
    private PathGeometry? _clipGeometry;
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
    internal DocumentImageControl(ImageShape shape)
    {
        _shape=shape;Tag=shape;IsHitTestVisible=false;
        RenderOptions.SetBitmapInterpolationMode(this,BitmapInterpolationMode.None);
        var b=PlacementBounds();Width=b.Width;Height=b.Height;Canvas.SetLeft(this,b.MinX);Canvas.SetTop(this,b.MinY);
        var data=DefaultClipData();_clipGeometry=data==null?null:PathGeometry.Parse(data);
        if(_clipGeometry!=null)_clipGeometry.FillRule=shape.Clip!.IsEvenOdd?FillRule.EvenOdd:FillRule.NonZero;
    }
    private static SKBitmap CreateBitmap(ImagePixels pixels)
    {
        using var reservation=RasterMemoryBudget.Reserve(checked(2*RasterMemoryBudget.PixelBytes(pixels.Width,pixels.Height)+8L*1024*1024));
        return PreviewSceneRenderer.Raster(pixels);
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
    private void Draw(DrawingContext context)=>context.Custom(new ImageDraw(Bitmaps.GetValue(_shape.Pixels,CreateBitmap),_shape.VisibleAdjustments,_shape.Sampling));
    private sealed class ImageDraw(SKBitmap bitmap,ImageAdjustments adjustments,ImageSampling sampling) : ICustomDrawOperation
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
            ImageAdjustmentRendering.Draw(lease.SkCanvas,bitmap,new(0,0,1,1),adjustments,lease.CurrentOpacity,sampling);
        }
    }
    private ShapeBounds PlacementBounds()=>new(_shape.Points.Min(p=>p.X),_shape.Points.Min(p=>p.Y),_shape.Points.Max(p=>p.X),_shape.Points.Max(p=>p.Y));
}
