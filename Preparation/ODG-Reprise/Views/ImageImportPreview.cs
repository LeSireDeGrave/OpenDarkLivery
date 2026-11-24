// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.ViewModels;
using OpenDarkLivery.Candidate.Services;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Views;

/// <summary>Bounded display cache; zoom only changes a drawing matrix, never decodes a source.</summary>
internal sealed class ImageImportPreview : Control,IDisposable
{
    private readonly ImagePropertiesDraft _draft;
    private ImagePixels? _source;
    private SKBitmap? _bitmap;
    private ImageShape? _shape;
    private Avalonia.Point _pan,_last;
    private bool _dragging;
    private bool _focusImage;
    internal double Zoom { get; private set; }=1;
    internal int CacheBuilds { get; private set; }
    internal PixelSize CachedSize=>_bitmap is {} b?new(b.Width,b.Height):default;
    internal string? Diagnostic { get; private set; }
    internal ImageImportPreview(ImagePropertiesDraft draft)
    {
        _draft=draft;Name="ImageImportPreview";ClipToBounds=true;
        PointerWheelChanged+=(_,e)=>{SetZoom(Zoom*(e.Delta.Y>0?1.25:.8));e.Handled=true;};
        PointerPressed+=(_,e)=>{_dragging=true;_last=e.GetPosition(this);e.Pointer.Capture(this);};
        PointerMoved+=(_,e)=>{if(!_dragging)return;var at=e.GetPosition(this);_pan+=at-_last;_last=at;InvalidateVisual();};
        PointerReleased+=(_,e)=>{_dragging=false;e.Pointer.Capture(null);};
        PointerCaptureLost+=(_,_)=>_dragging=false;
    }
    internal void SetZoom(double value){Zoom=Math.Clamp(value,.25,16);InvalidateVisual();}
    internal void Fit(){_focusImage=false;Zoom=1;_pan=default;InvalidateVisual();}
    internal void FocusImage(){_focusImage=true;Zoom=1;_pan=default;InvalidateVisual();}
    internal void Update()
    {
        _shape=_draft.Error is null?_draft.PreviewShape():null;
        var source=_draft.Image.AvailablePixels;
        if(!ReferenceEquals(source,_source)||source!=null&&_bitmap is null)
        {
            _bitmap?.Dispose();_bitmap=null;_source=source;Diagnostic=null;
            if(source!=null)
            {
                try
                {
                    var k=Math.Min(1,1024d/Math.Max(source.Width,source.Height));
                    var w=Math.Max(1,(int)Math.Round(source.Width*k));var h=Math.Max(1,(int)Math.Round(source.Height*k));
                    using var budget=RasterMemoryBudget.Reserve(2L*w*h*4+RasterMemoryBudget.WorkspaceBytes);
                    var bitmap=new SKBitmap(w,h,SKColorType.Rgba8888,SKAlphaType.Unpremul);
                    try
                    {
                        var row=new byte[w*4];var rgba=source.Rgba;
                        for(var y=0;y<h;y++)
                        {
                            var sy=Math.Min(source.Height-1,(int)((y+.5)*source.Height/h));
                            for(var x=0;x<w;x++)
                            {
                                var sx=Math.Min(source.Width-1,(int)((x+.5)*source.Width/w));
                                rgba.Slice((sy*source.Width+sx)*4,4).CopyTo(row.AsSpan(x*4,4));
                            }
                            Marshal.Copy(row,0,bitmap.GetPixels()+y*bitmap.RowBytes,row.Length);
                        }
                        _bitmap=bitmap;CacheBuilds++;
                    }
                    catch {bitmap.Dispose();throw;}
                }
                catch(Exception e) when(e is InvalidOperationException or OutOfMemoryException or RasterImportException)
                {Diagnostic="Aperçu indisponible : "+e.Message;}
            }
        }
        InvalidateVisual();
    }
    public override void Render(DrawingContext context)
    {
        base.Render(context);context.FillRectangle(Brushes.DimGray,new Rect(Bounds.Size));
        if(_shape is null)return;
        var b=_shape.GetWorldBounds();var p=_draft.Page??b;
        var minX=_focusImage?b.MinX:Math.Min(p.MinX,b.MinX);var minY=_focusImage?b.MinY:Math.Min(p.MinY,b.MinY);
        var maxX=_focusImage?b.MaxX:Math.Max(p.MaxX,b.MaxX);var maxY=_focusImage?b.MaxY:Math.Max(p.MaxY,b.MaxY);
        var scale=Math.Max(.000001,Math.Min(Math.Max(1,Bounds.Width-32)/Math.Max(.001,maxX-minX),Math.Max(1,Bounds.Height-32)/Math.Max(.001,maxY-minY)))*Zoom;
        var transform=new Matrix(scale,0,0,scale,Bounds.Width/2-(minX+maxX)/2*scale+_pan.X,Bounds.Height/2-(minY+maxY)/2*scale+_pan.Y);
        using(context.PushClip(new Rect(Bounds.Size)))
        using(context.PushTransform(transform))
        {
            context.DrawRectangle(Brushes.White,new Pen(Brushes.Gray,1/scale),new Rect(p.MinX,p.MinY,p.Width,p.Height));
            var m=AffineGeometry.EffectiveTransform(_shape)*_shape.PixelPlacement;
            using(context.PushTransform(new Matrix(m.A,m.B,m.C,m.D,m.E,m.F)))
            {
                Avalonia.Media.Geometry? clip=null;
                if(_shape.Clip is {} c){using var path=c.BuildPath();var geometry=PathGeometry.Parse(path.ToSvgPathData());geometry.FillRule=c.IsEvenOdd?FillRule.EvenOdd:FillRule.NonZero;clip=geometry;}
                using IDisposable? clipped=clip is null?null:context.PushGeometryClip(clip);
                // Fixed count, bounded independently of source pixels and zoom.
                for(var y=0;y<16;y++)for(var x=0;x<16;x++)
                    context.FillRectangle((x+y)%2==0?Brushes.White:Brushes.LightGray,new Rect(x/16d,y/16d,1/16d,1/16d));
                if(_bitmap!=null)context.Custom(new RasterDraw(_bitmap,_shape.Adjustments,_draft.Sampling,_shape.VisualStyle.Opacity));
                else {context.DrawLine(new Pen(Brushes.DarkRed,.005),new(0,0),new(1,1));context.DrawLine(new Pen(Brushes.DarkRed,.005),new(0,1),new(1,0));}
            }
            context.DrawRectangle(null,new Pen(Brushes.DodgerBlue,1/scale),new Rect(b.MinX,b.MinY,b.Width,b.Height));
        }
    }
    private sealed class RasterDraw(SKBitmap bitmap,ImageAdjustments adjustments,ImageSampling sampling,double opacity):ICustomDrawOperation
    {
        public Rect Bounds=>new(0,0,1,1);
        public bool HitTest(Avalonia.Point p)=>false;
        public bool Equals(ICustomDrawOperation? other)=>false;
        public void Dispose(){}
        public void Render(ImmediateDrawingContext context)
        {
            var feature=context.TryGetFeature<ISkiaSharpApiLeaseFeature>();if(feature is null)return;
            using var lease=feature.Lease();
            ImageAdjustmentRendering.Draw(lease.SkCanvas,bitmap,new(0,0,1,1),adjustments,opacity*lease.CurrentOpacity,sampling);
        }
    }
    public void Dispose(){_bitmap?.Dispose();_bitmap=null;_source=null;}
}
