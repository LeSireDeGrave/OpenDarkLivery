// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using Avalonia;
using OpenDarkLivery.Candidate.Core;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Services;

// All leaves are produced by RasterExportScene's existing vector/raster renderer.
// Only compositing of their transparent results takes place here.
internal sealed record ColorDraft(ILayer Target, LayerFill? Value, VectorColor? Tint = null);

internal sealed class LayerComposite
{
    internal sealed record Node(LayerComposition Effect, RasterExportScene? Scene, List<Node> Children, LayerFill? Fill = null, VectorColor? Tint = null, ShapeBounds? ObjectBounds=null);
    private readonly Document _document;
    // At high zoom the canvas and Studio may both need a full-size result.
    // Share one in-flight allocation per document without blocking the UI.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Document,System.Threading.SemaphoreSlim> Gates = new();
    internal System.Threading.SemaphoreSlim InteractiveGate => Gates.GetValue(_document,static _ => new(1,1));
    private readonly Node _root = new(new(), null, []);
    private readonly ShapeBounds _bounds;
    private readonly Dictionary<Guid, ImageShape> _masks;
    private readonly Dictionary<Guid, SKBitmap> _maskBitmaps = new();
    private readonly Dictionary<Guid, Node> _layers = new();
    internal void UseSilhouette(Guid id,RasterExportScene scene)=>_layers[id]=new(new(),scene,[]);
    private readonly double _nativeWidth;
    internal LayerComposite(Document document, ShapeBounds bounds, IEnumerable<(ILayer Layer, RasterExportScene Scene, LayerComposition Effect)> leaves, bool includeFills = true, ColorDraft? draft = null)
    {
        _document = document;
        _nativeWidth=document.Livery?.Width??1;
        _bounds = bounds;
        _masks = document.Layers.SelectMany(layer => layer.Shapes).OfType<ImageShape>()
            .Where(image => image.IsLocked && !image.IsVisible).ToDictionary(image => image.Id);
        var folders = new Dictionary<string, Node>(StringComparer.Ordinal);
        foreach (var (layer, scene, effect) in leaves)
        {
            var parent = _root;
            var path = layer.BrowserFolder ?? document.Livery?.Settings(layer).Group;
            if (!string.IsNullOrEmpty(path))
            {
                string key = "";
                foreach (var part in path.Split('\u001f'))
                {
                    key = key.Length == 0 ? part : key + '\u001f' + part;
                    var folderEffect = document.Livery?.FolderCompositions?.FirstOrDefault(group => group.Path == key)?.Effect;
                    if (folderEffect?.Active != true) continue;
                    if (!folders.TryGetValue(key, out var group))
                    {
                        group = new(folderEffect, null, []);
                        folders.Add(key, group);
                        parent.Children.Add(group);
                    }
                    parent = group;
                }
            }
            var preview = draft?.Target == layer ? draft : null;
            var leaf = new Node(effect, scene.GraphicNodes==null?scene:null, scene.GraphicNodes??[], includeFills ? preview?.Value ?? (layer as Layer)?.Fill : null, preview?.Tint);
            parent.Children.Add(leaf);
            _layers[layer.Id] = leaf;
        }
    }

    internal byte[] Render(int width, int height, PixelRect area) =>
        RenderCore(width,height,area,null).GetAwaiter().GetResult();

    // Export stays synchronous. Interactive snapshots yield between tiles because
    // detached Avalonia controls must still be rendered on their owning thread.
    internal async Task<byte[]> RenderCore(int width, int height, PixelRect area, Func<bool>? obsolete)
    {
        using var timing = InteractionPerformance.Measure(width >= 2048 || height >= 2048
            ? "Composite.Native" : width <= 64 && height <= 64 ? "Composite.Thumbnail" : "Composite.Preview");
        // Tile only the intermediate surfaces. Output retains its original resolution.
        var result = new byte[checked(area.Width * area.Height * 4)];
        double scale=width/_nativeWidth;
        int Margin(Node node)=>GraphicRendering.Margin(node.Effect.Graphics,scale)
            +node.Children.Where(c=>c.Effect.Graphics?.Adjustment==true).Sum(Margin)
            +node.Children.Where(c=>c.Effect.Graphics?.Adjustment!=true).Select(Margin).DefaultIfEmpty().Max();
        int margin=Margin(_root);
        if(margin>1024)throw new InvalidOperationException("Réduisez la portée cumulée des filtres avant le rendu.");
        int tileSize = obsolete == null ? 1024 : 512;
        try
        {
        for (int y=0; y<area.Height; y+=tileSize)
            for (int x=0; x<area.Width; x+=tileSize)
            {
                if (obsolete != null)
                {
                    await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                    if (obsolete()) throw new OperationCanceledException();
                }
                var tile = new PixelRect(area.X+x,area.Y+y,Math.Min(tileSize,area.Width-x),Math.Min(tileSize,area.Height-y));
                int left=Math.Max(0,tile.X-margin),top=Math.Max(0,tile.Y-margin);
                var expanded=new PixelRect(left,top,Math.Min(width,tile.Right+margin)-left,Math.Min(height,tile.Bottom+margin)-top);
                using var bitmap = RenderNode(_root, width, height, expanded);
                using var straight = new SKBitmap(new SKImageInfo(tile.Width,tile.Height,SKColorType.Rgba8888,SKAlphaType.Unpremul));
                using var pixmap = bitmap.PeekPixels();
                if (!pixmap.ReadPixels(straight.Info, straight.GetPixels(), straight.RowBytes,tile.X-left,tile.Y-top))
                    throw new InvalidOperationException("Composition RGBA indisponible.");
                var bytes = straight.GetPixelSpan();
                for(int row=0;row<tile.Height;row++)
                    bytes.Slice(row*straight.RowBytes,tile.Width*4).CopyTo(result.AsSpan(((y+row)*area.Width+x)*4,tile.Width*4));
            }
        return result;
        }
        finally
        {
            foreach(var bitmap in _maskBitmaps.Values) bitmap.Dispose();
            _maskBitmaps.Clear();
        }
    }

    private SKBitmap RenderNode(Node node,int width,int height,PixelRect tile)
    {
        var bitmap = new SKBitmap(new SKImageInfo(tile.Width,tile.Height,SKColorType.Rgba8888,SKAlphaType.Premul));
        try
        {
            using var canvas = new SKCanvas(bitmap);
            canvas.Clear(SKColors.Transparent);
            if (node.Fill is {} fill)
            {
                canvas.Save();
                canvas.Translate(-tile.X, -tile.Y);
                fill.PaintContent(canvas, width, height);
                canvas.Restore();
            }
            if (node.Scene is { HasVisuals: true })
            {
                var rgba = node.Scene.ReadTextureBytes(width,height,tile);
                using var source = new SKBitmap(new SKImageInfo(tile.Width,tile.Height,SKColorType.Rgba8888,SKAlphaType.Unpremul));
                rgba.AsSpan().CopyTo(source.GetPixelSpan());
                canvas.DrawBitmap(source,0,0);
                if (node.Tint is {} tint)
                    canvas.DrawColor(new SKColor(tint.R,tint.G,tint.B), SKBlendMode.SrcIn);
            }
            foreach (var child in node.Children)
            {
                if(child.Effect.Graphics is {Adjustment:true} adjustment)
                {
                    using var before=bitmap.Copy();
                    using var mask=RenderNode(child,width,height,tile);
                    GraphicRendering.Apply(bitmap,adjustment,tile,width,height,width/_nativeWidth);
                    GraphicRendering.Mix(bitmap,before,(int)Math.Round(child.Effect.Opacity*100),mask);
                    continue;
                }
                using var source = RenderNode(child,width,height,tile);
                using var paint = new SKPaint { Color=SKColors.White.WithAlpha((byte)Math.Round(255*child.Effect.Opacity)),
                    BlendMode=RasterPaintLayers.SkiaBlend(child.Effect.Blend) };
                if (RasterPaintLayers.Blender(child.Effect.Blend) is {} blender) paint.Blender=blender;
                canvas.DrawBitmap(source,0,0,paint);
            }

            if(node.Effect.Graphics is {Adjustment:false} graphics)
                GraphicRendering.Apply(bitmap,graphics,tile,width,height,width/_nativeWidth,
                    node.ObjectBounds is {} bounds?GraphicRendering.PixelFrame(bounds,_bounds,width,height):null);
            if(node.Effect.Graphics?.Adjustment==true)canvas.Clear(SKColors.White);
            if (!node.Effect.Disabled && node.Effect.Mask is Guid id)
            {
                if (!_masks.TryGetValue(id,out var mask) || mask.AvailablePixels is not {} pixels)
                    throw new InvalidOperationException("Le masque de composition est introuvable.");
                if (!_maskBitmaps.TryGetValue(id,out var maskBitmap))
                    _maskBitmaps.Add(id,maskBitmap=PreviewSceneRenderer.Raster(pixels));
                ApplyMask(canvas,maskBitmap,node.Effect.ResolveMask(_document),width,height,tile,node.Effect.MaskDensity??1);
            }
            if (node.Effect.ClipLayer is Guid reference)
            {
                // A missing, hidden or chained reference must never reveal the unmasked content.
                if (!_layers.TryGetValue(reference,out var basis) || basis.Effect.ClipLayer != null)
                    canvas.Clear(SKColors.Transparent);
                else
                {
                    using var silhouette=RenderNode(basis,width,height,tile);
                    using var clip=new SKPaint { BlendMode=SKBlendMode.DstIn,
                        Color=SKColors.White.WithAlpha((byte)Math.Round(255*basis.Effect.Opacity)) };
                    canvas.DrawBitmap(silhouette,0,0,clip);
                }
            }
            return bitmap;
        }
        catch { bitmap.Dispose(); throw; }
    }

    private void ApplyMask(SKCanvas canvas,SKBitmap mask,DocumentAffine transform,int width,int height,PixelRect tile,double density)
    {
        using var alpha = new SKBitmap(new SKImageInfo(tile.Width,tile.Height,SKColorType.Rgba8888,SKAlphaType.Premul));
        using(var target=new SKCanvas(alpha))
        {
            target.Clear(SKColors.Transparent);
            var sx=width/_bounds.Width; var sy=height/_bounds.Height;
            var matrix=DocumentAffine.Translation(-tile.X,-tile.Y)*DocumentAffine.Scale(sx,sy)
                *DocumentAffine.Translation(-_bounds.MinX,-_bounds.MinY)*transform
                *DocumentAffine.Translation(_bounds.MinX,_bounds.MinY)*DocumentAffine.Scale(_bounds.Width,_bounds.Height);
            target.SetMatrix(new SKMatrix((float)matrix.A,(float)matrix.C,(float)matrix.E,
                (float)matrix.B,(float)matrix.D,(float)matrix.F,0,0,1));
            target.DrawBitmap(mask,new SKRect(0,0,1,1));
            if(density<1)target.DrawColor(SKColors.White.WithAlpha((byte)Math.Round(255*(1-density))),SKBlendMode.SrcOver);
        }
        using var paint=new SKPaint{BlendMode=SKBlendMode.DstIn};
        canvas.DrawBitmap(alpha,0,0,paint);
    }
}
