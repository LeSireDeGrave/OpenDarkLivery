// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Views;

internal sealed class RasterPaintLayerControl : Control
{
    private static readonly ConditionalWeakTable<ImagePixels, SKBitmap> Bitmaps = new();
    internal static void TrimCache() => Bitmaps.Clear();
    internal void ReleaseBitmapCache()
    {
        foreach (var pixels in _pixels.Values) Bitmaps.Remove(pixels);
        if (_mask != null) Bitmaps.Remove(_mask);
    }
    private readonly Dictionary<PaintTile, ImagePixels> _pixels;
    private readonly LiveryRasterLayer _raster;
    private readonly ImagePixels? _mask;
    private readonly double _opacity;

    internal RasterPaintLayerControl(Document document, ILayer layer, LiveryLayerSettings settings, IEnumerable<IShape> roots)
    {
        _raster = settings.Raster!;
        _mask = settings.MaskDisabled ? null : RasterPaintLayers.Mask(layer)?.AvailablePixels;
        _opacity = settings.Opacity;
        _pixels = RasterPaintLayers.Read(document, roots, _raster.Width, _raster.Height)
            .Where(entry => entry.Value.IsVisible).ToDictionary(entry => entry.Key, entry => entry.Value.Pixels);
        var page = document.PageBounds;
        Width = page.Width;
        Height = page.Height;
        Canvas.SetLeft(this, page.MinX);
        Canvas.SetTop(this, page.MinY);
        IsHitTestVisible = false;
        UseLayoutRounding = false;
    }

    internal void UpdateTiles(IEnumerable<KeyValuePair<PaintTile, ImagePixels>> changed)
    {
        var updated = false;
        foreach (var (tile, pixels) in changed)
        {
            _pixels[tile] = pixels;
            updated = true;
        }
        if (updated) InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        if (_pixels.Count == 0 || _opacity == 0) return;
        context.Custom(new DrawLayer(new(0, 0, Width, Height), _raster, _pixels.ToArray(), _mask, _opacity));
    }

    private sealed class DrawLayer(Rect bounds, LiveryRasterLayer raster, KeyValuePair<PaintTile, ImagePixels>[] pixels,
        ImagePixels? mask, double opacity) : ICustomDrawOperation
    {
        public Rect Bounds => bounds;
        public bool HitTest(Avalonia.Point p) => false;
        public bool Equals(ICustomDrawOperation? other) => false;
        public void Dispose() { }

        public void Render(ImmediateDrawingContext context)
        {
            var feature = context.TryGetFeature<ISkiaSharpApiLeaseFeature>();
            if (feature == null) return;
            using var lease = feature.Lease();
            var canvas = lease.SkCanvas;
            var save = canvas.SaveCount;
            canvas.Save();
            try
            {
                canvas.Scale((float)(bounds.Width / raster.Width), (float)(bounds.Height / raster.Height));
                var extent = new SKRect(0, 0, raster.Width, raster.Height);
                canvas.ClipRect(extent);
                var clip = canvas.LocalClipBounds;
                var alpha = (byte)Math.Clamp(Math.Round(opacity * lease.CurrentOpacity * 255), 0, 255);
                if (alpha == 0) return;
                if (mask != null || alpha != 255 || raster.Blend != RasterBlend.Normal)
                {
                    using var layer = new SKPaint { Color = SKColors.White.WithAlpha(alpha), BlendMode = RasterPaintLayers.SkiaBlend(raster.Blend) };
                    if (RasterPaintLayers.Blender(raster.Blend) is {} blender) layer.Blender = blender;
                    canvas.SaveLayer(extent, layer);
                }
                foreach (var (tile, image) in pixels)
                {
                    if (tile.X >= clip.Right || tile.Y >= clip.Bottom
                        || tile.X + image.Width <= clip.Left || tile.Y + image.Height <= clip.Top) continue;
                    canvas.DrawBitmap(Bitmaps.GetValue(image, PreviewSceneRenderer.Raster), tile.X, tile.Y);
                }
                if (mask != null)
                {
                    using var paint = new SKPaint { BlendMode = SKBlendMode.DstIn };
                    canvas.DrawBitmap(Bitmaps.GetValue(mask, PreviewSceneRenderer.Raster), extent, paint);
                }
            }
            finally { canvas.RestoreToCount(save); }
        }
    }
}
