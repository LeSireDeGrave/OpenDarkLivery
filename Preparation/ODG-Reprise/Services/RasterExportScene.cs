// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Buffers.Binary;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.Platform;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Views;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Services;

/// <summary>Detached document controls from the canvas factory, never a second renderer.</summary>
internal sealed class RasterExportScene
{
    private readonly Canvas _world;
    private readonly LayerComposite? _composition;
    internal List<LayerComposite.Node>? GraphicNodes {get;private set;}
    private RasterExportScene(LayerComposite composition, ShapeBounds bounds, int count) : this(new Canvas(), bounds, count)
        => _composition = composition;
    internal ShapeBounds Bounds { get; }
    internal int ObjectCount { get; }
    internal bool HasVisuals => _world.Children.Count != 0 || _composition != null;
    private RasterExportScene(Canvas world, ShapeBounds bounds, int count) { _world = world; Bounds = bounds; ObjectCount = count; }

    internal static RasterExportScene Capture(IDocument document, RasterExportScope scope, IReadOnlyCollection<IShape> selection,
        Guid? layerId, Func<IShape, Control?> createVisual, bool localSelectionOpacity = false,
        IReadOnlyDictionary<IShape, ImageShape?>? substitutions = null, bool keepOriginals = false, ShapeBounds? frameBounds = null,
        Func<ILayer, bool>? includeLayer = null, bool respectLayerVisibility = true,
        Func<ILayer, IEnumerable<IShape>>? rootShapes = null, Func<ILayer, IShape, bool>? includeShape = null,
        Guid? firstLayer = null, Func<IShape, DocumentAffine?>? previewTransform = null, RasterDraft? rasterDraft = null,
        VariantProjection? variant = null, bool neutralLayerEffects = false,
        Func<ILayer,LayerComposition,LayerComposition>? effectOverride = null, ColorDraft? fillDraft = null,
        VariantComposition? appearance=null,HashSet<Guid>? separateGroups=null)
    {
        Dispatcher.UIThread.VerifyAccess();
        if (!Enum.IsDefined(scope)) throw new ArgumentException("Zone d'export invalide.");
        if (scope == RasterExportScope.Layer && !document.Layers.Any(l => l.Id == layerId)) throw new ArgumentException("Choisissez un calque.");
        if (!neutralLayerEffects && document is Document composed &&
            (fillDraft != null || appearance!=null || LayerComposition.RequiresComposition(composed.Livery) ||
             scope != RasterExportScope.Selection && composed.Layers.Any(layer => layer is Layer { Fill: not null })))
        {
            var frame = frameBounds ?? document.PageBounds;
            var ordered = firstLayer.HasValue ? document.Layers.OrderBy(layer => layer.Id != firstLayer.Value)
                : document.Layers.AsEnumerable();
            if(rasterDraft is {IsNew:true} && !document.Layers.Contains(rasterDraft.Layer))
                ordered=ordered.Append(rasterDraft.Layer);
            var leavesForComposition = ordered.Where(layer =>
                (rasterDraft?.Layer==layer || ((!respectLayerVisibility || layer.IsVisibleForExport)
                && (includeLayer == null || includeLayer(layer))))
                && (scope != RasterExportScope.Layer || layer.Id == layerId)).Select(layer =>
            {
                var setting = rasterDraft?.Layer==layer?rasterDraft.Settings:composed.Livery?.Settings(layer) ?? new LiveryLayerSettings(layer.Id);
                var effect = rasterDraft?.Layer==layer
                    ? (setting.Composition??new()) with {Opacity=setting.Opacity,Blend=setting.Raster?.Blend??RasterBlend.Normal}
                    : composed.Livery == null ? new LayerComposition() : LayerComposition.ForLayer(composed.Livery, layer);
                if (setting.Raster != null && effect.Mask == null)
                    effect = effect with { Mask=RasterPaintLayers.Mask(layer)?.Id, Disabled=setting.MaskDisabled };
                if(effectOverride!=null) effect=effectOverride(layer,effect);
                RasterExportScene Part(Func<ILayer,IEnumerable<IShape>>? roots,HashSet<Guid>? separate=null)=>Capture(document, scope, selection, layerId, createVisual, localSelectionOpacity,
                    substitutions, keepOriginals, frame, candidate => candidate == layer, false,
                    roots, includeShape, null, previewTransform, rasterDraft?.Layer == layer ? rasterDraft : null,
                    variant, neutralLayerEffects: true,separateGroups:separate);
                RasterExportScene scene;
                if(setting.Raster==null&&(appearance==null?composed.Livery?.ObjectGraphics:appearance.Objects) is {Count:>0} operations&&
                    layer.Shapes.SelectMany(GroupHierarchy.Nodes).Any(s=>operations.ContainsKey(s.Id)||s is LinkedCloneShape clone&&operations.ContainsKey(clone.SourceId)))
                {
                    int count=0;
                    var separate=new HashSet<Guid>();
                    List<LayerComposite.Node> Split(IEnumerable<IShape> roots)
                    {
                        var parts=new List<LayerComposite.Node>();
                        var run=new List<IShape>();
                        void Flush(GraphicStack? graphics)
                        {
                            if(run.Count==0)return;
                            var piece=Part(_=>run,separate);
                            if(piece.HasVisuals){parts.Add(new(new(Graphics:graphics),piece,[],ObjectBounds:graphics==null?null:run[0].GetWorldBounds()));count+=piece.ObjectCount;}
                            run.Clear();
                        }
                        foreach(var root in roots)
                        {
                            var graphics=operations.GetValueOrDefault(root.Id)??
                                (root is LinkedCloneShape linked?operations.GetValueOrDefault(linked.SourceId):null);
                            if(root is IGroupShape group && root is not DynamicArrayShape &&
                                group.Children.SelectMany(GroupHierarchy.Nodes).Any(n=>operations.ContainsKey(n.Id)||
                                    n is LinkedCloneShape c&&operations.ContainsKey(c.SourceId)))
                            {
                                if(!(variant?.Visible(root)??root.IsVisible)||includeShape?.Invoke(layer,root)==false)continue;
                                Flush(null);
                                separate.Add(root.Id);
                                var children=Split(group.Children);
                                separate.Remove(root.Id);
                                var opacity=localSelectionOpacity&&!selection.Contains(root)?1:variant?.For(root)?.Opacity/100??variant?.Pose(root)?.Style.Opacity??root.VisualStyle.Opacity;
                                if(children.Count>0)parts.Add(new(new(Graphics:graphics,Opacity:opacity),null,children,ObjectBounds:root.GetWorldBounds()));
                                continue;
                            }
                            if(graphics!=null)Flush(null);
                            run.Add(root);
                            if(graphics!=null)Flush(graphics);
                        }
                        Flush(null);
                        return parts;
                    }
                    var nodes=Split(rootShapes?.Invoke(layer)??layer.Shapes);
                    scene=new RasterExportScene(new Canvas(),frame,count){GraphicNodes=nodes};
                }
                else scene=Part(rootShapes);
                return (layer, scene, effect);
            }).ToArray();
            var composition=new LayerComposite(composed,frame,leavesForComposition,scope != RasterExportScope.Selection,fillDraft);
            foreach(var reference in leavesForComposition.Select(l=>l.effect.ClipLayer).OfType<Guid>().Distinct())
            {
                var basis=document.Layers.FirstOrDefault(l=>l.Id==reference);
                if(basis==null||composed.Livery is not {} p||!ArtworkLayerRoles.IsCreationLayer(composed,basis)||
                    p.Settings(basis).Composition?.ClipLayer!=null)continue;
                if(scope==RasterExportScope.Document&&leavesForComposition.Any(l=>l.layer==basis))continue;
                if(scope!=RasterExportScope.Document&&basis.IsVisible)
                {
                    var silhouette=Capture(document,RasterExportScope.Document,[],null,createVisual,
                        frameBounds:frame,includeLayer:l=>l==basis,respectLayerVisibility:false,variant:variant,
                        appearance:appearance,effectOverride:effectOverride);
                    composition.UseSilhouette(reference,silhouette);
                }
            }
            return new(composition,frame,
                leavesForComposition.Sum(item => item.scene.ObjectCount + (scope != RasterExportScope.Selection && item.layer is Layer { Fill: not null } ? 1 : 0)));
        }
        var selected = selection.SelectMany(GroupHierarchy.RenderLeaves).ToHashSet();
        // Preview substitutions affect detached controls only. Unselected nodes stay
        // in their original containers/order; the canvas factory remains the renderer.
        IEnumerable<(IShape Shape, IShape Context)> Visit(ILayer layer, IShape node, bool original = false)
        {
            if (!(variant?.Visible(node) ?? node.IsVisible) || includeShape?.Invoke(layer, node) == false) yield break;
            if (!original && substitutions != null && substitutions.TryGetValue(node, out var image))
            {
                if (keepOriginals) foreach (var item in Visit(layer, node, true)) yield return item;
                if (image != null) yield return (image, node);
                yield break;
            }
            if (node is IGroupShape group && node is not DynamicArrayShape)
            { foreach (var child in group.Children) foreach (var item in Visit(layer, child)) yield return item; }
            else yield return (node, node);
        }
        var layers = (firstLayer.HasValue ? document.Layers.OrderBy(layer => layer.Id != firstLayer.Value)
            : document.Layers.AsEnumerable()).ToArray();
        var leaves = layers.Where(l => (!respectLayerVisibility || l.IsVisibleForExport) && (includeLayer == null || includeLayer(l))
                && (scope != RasterExportScope.Layer || l.Id == layerId))
            .SelectMany(layer => (rootShapes?.Invoke(layer) ?? layer.Shapes).SelectMany(shape => Visit(layer, shape))
                .Select(item => (Layer: layer, item.Shape, item.Context)))
            .Where(p => scope != RasterExportScope.Selection || selected.Contains(p.Context)).ToArray();
        var world = new Canvas { UseLayoutRounding = false, ClipToBounds = false };
        var groups = new Dictionary<IGroupShape, Canvas>();
        var layerCanvases = new Dictionary<Guid, Canvas>();
        var livery = (document as Document)?.Livery;
        var rasterSettings = livery?.LayerSettings?.Where(settings => settings.Raster != null)
            .ToDictionary(settings => settings.Layer);
        var rasterLayers = new HashSet<Guid>();
        ShapeBounds? bounds = null;
        var draftLayerOrder = rasterDraft == null ? -1 : Array.IndexOf(layers, rasterDraft.Layer);
        var draftPainted = false;
        using var reads = new PathGeometryCache.ReadScope();
        using var hierarchyReads = new DocumentHierarchyReadScope();
        foreach (var (layer, source, context) in leaves)
        {
            if (!draftPainted && rasterDraft != null && draftLayerOrder >= 0
                && (layer == rasterDraft.Layer || Array.IndexOf(layers, layer) > draftLayerOrder)) AddDraft();
            if (layer == rasterDraft?.Layer) continue;
            if (rasterSettings?.TryGetValue(layer.Id, out var settings) == true && document is Document artwork)
            {
                if (rasterLayers.Add(layer.Id))
                {
                    world.Children.Add(new RasterPaintLayerControl(artwork, layer, neutralLayerEffects
                        ? settings with { Opacity=1, MaskDisabled=true, Raster=settings.Raster! with { Blend=RasterBlend.Normal } } : settings,
                        leaves.Where(item => item.Layer == layer).Select(item => item.Shape)));
                    var page = document.PageBounds;
                    bounds = bounds is { } oldBounds
                        ? new(Math.Min(oldBounds.MinX, page.MinX), Math.Min(oldBounds.MinY, page.MinY),
                            Math.Max(oldBounds.MaxX, page.MaxX), Math.Max(oldBounds.MaxY, page.MaxY)) : page;
                }
                continue;
            }
            var projected = source is LinkedCloneShape linked ? linked.Materialize() : source;
            if(projected is ImageShape {AvailablePixels:null})throw new InvalidOperationException("Image liée indisponible. Retrouvez le fichier dans les propriétés avant l'export.");
            // Text layout may update render metrics; only detached copies are allowed to receive those updates.
            var copy = projected.Clone();
            var transform = AffineGeometry.EffectiveTransform(projected);
            if (variant != null)
            {
                copy.IsVisible = true;
                variant.Style(source,copy);
                transform = variant.Transform(source) * transform;
            }
            if (previewTransform?.Invoke(source) is { } delta) transform = delta * transform;
            PlaceDetachedShape(copy, transform);
            var visual = createVisual(copy) ?? throw new NotSupportedException($"L'objet « {source.Name} » n'a pas de rendu en pixels pris en charge.");
            visual.UseLayoutRounding = false;
            var ink = GroupVisualBounds.Measure(new[] { copy }, _ => visual);
            // GroupVisualBounds deliberately only measures affine image controls in the current canvas contract.
            if (ink == null && copy is ImageShape && copy.VisualStyle.Opacity > 0) ink = copy.GetWorldBounds();
            if (ink is { } b) bounds = bounds is { } old
                ? new(Math.Min(old.MinX, b.MinX), Math.Min(old.MinY, b.MinY), Math.Max(old.MaxX, b.MaxX), Math.Max(old.MaxY, b.MaxY)) : b;
            // Preserve group isolation/opacity as in CreateShapeControl, including
            // overlapping translucent children. Geometry already carries world affine.
            var parent = world;
            var layerOpacity = neutralLayerEffects ? 1 : livery?.LayerOpacity(layer) ?? 1;
            if (layerOpacity != 1)
            {
                if (!layerCanvases.TryGetValue(layer.Id, out var canvas))
                {
                    canvas = new Canvas { UseLayoutRounding = false, ClipToBounds = false, Opacity = layerOpacity };
                    RenderOptions.SetRequiresFullOpacityHandling(canvas, true);
                    layerCanvases.Add(layer.Id, canvas);
                    world.Children.Add(canvas);
                }
                parent = canvas;
            }
            var ancestors = DocumentHierarchyLocator.Find(document, context)?.Ancestors ?? Array.Empty<IGroupShape>();
            foreach (var group in localSelectionOpacity ? ancestors.SkipWhile(g => !selection.Contains(g)) : ancestors)
            {
                if(separateGroups?.Contains(group.Id)==true)continue;
                // Match the live canvas for imported groups with no group opacity.
                var opacity = variant?.For(group)?.Opacity / 100 ?? variant?.Pose(group)?.Style.Opacity ?? group.VisualStyle.Opacity;
                if (document is Document { LayeredSource: not null } && opacity == 1) continue;
                if (!groups.TryGetValue(group, out var container))
                {
                    container = new Canvas { UseLayoutRounding = false, ClipToBounds = false, Opacity = opacity };
                    RenderOptions.SetRequiresFullOpacityHandling(container, true);
                    groups.Add(group, container); parent.Children.Add(container);
                }
                parent = container;
            }
            parent.Children.Add(visual);
        }
        if (!draftPainted && rasterDraft != null) AddDraft();

        void AddDraft()
        {
            var draft = rasterDraft!;
            var control = new RasterPaintLayerControl((Document)document, draft.Layer, neutralLayerEffects
                ? draft.Settings with { Opacity=1, MaskDisabled=true, Raster=draft.Settings.Raster! with { Blend=RasterBlend.Normal } }
                : draft.Settings, draft.Layer.Shapes);
            control.UpdateTiles(draft.Pixels);
            world.Children.Add(control);
            draftPainted = true;
        }
        foreach (var group in groups.Values.Reverse()) DocumentImageControl.Compose(group.Children.ToArray());
        foreach (var layer in layerCanvases.Values) DocumentImageControl.Compose(layer.Children.ToArray());
        DocumentImageControl.Compose(world.Children.ToArray());
        var area = frameBounds ?? (scope == RasterExportScope.Document ? document.PageBounds : bounds ?? throw new ArgumentException("Cette zone ne contient aucun objet visible à exporter."));
        return new(world, area, leaves.Length);
    }

    // The local origin determines the phase of a tiled brush. Keep the same
    // layout box for the projected canvas and the detached export controls.
    internal static void PlaceDetachedShape(IShape copy, DocumentAffine transform)
    {
        if (copy is not (ITextShape or ImageShape or IGroupShape))
        {
            copy.DocumentTransform = DocumentAffine.Identity;
            var native = AffineGeometry.NativeBounds(copy);
            var margin = Math.Max(1, copy.VisualStyle.Stroke.Width);
            var dx = margin - native.MinX;
            var dy = margin - native.MinY;
            copy.MoveTo(copy.PositionX + dx, copy.PositionY + dy);
            transform *= DocumentAffine.Translation(-dx, -dy);
        }
        copy.DocumentTransform = transform;
    }

    /// <summary>Small faithful fallback using the same detached canvas as raster export.</summary>
    internal byte[] Thumbnail(int width, int height)
    {
        Dispatcher.UIThread.VerifyAccess();
        if (width is < 1 or > 1024 || height is < 1 or > 1024) throw new ArgumentOutOfRangeException(nameof(width));
        if (_composition != null)
            return LiveryTextures.EncodePng(width,height,ReadTextureBytes(width,height,new PixelRect(0,0,width,height)));
        var frame = PreviewFraming.Fit(Bounds, width, height, 1);
        var canvas = new Canvas { Width = width, Height = height, UseLayoutRounding = false, ClipToBounds = true, Background = Brushes.Transparent };
        _world.RenderTransformOrigin = new RelativePoint(0, 0, RelativeUnit.Absolute);
        _world.RenderTransform = new MatrixTransform(new Matrix(frame.Scale, 0, 0, frame.Scale, frame.X, frame.Y));
        canvas.Children.Add(_world);
        try
        {
            canvas.Measure(Size.Infinity); canvas.Arrange(new Rect(0, 0, width, height));
            using var bitmap = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
            bitmap.Render(canvas); using var png = new MemoryStream(); bitmap.Save(png, PngBitmapEncoderOptions.Default); return png.ToArray();
        }
        finally { canvas.Children.Clear(); }
    }

    internal RasterExportSize Measure(RasterExportOptions options) => options.Measure(Bounds.MaxX - Bounds.MinX, Bounds.MaxY - Bounds.MinY);

    internal byte[] Encode(RasterExportOptions options)
    {
        Dispatcher.UIThread.VerifyAccess();
        var size = Measure(options); // All allocation limits are checked before creating a bitmap.
        return EncodeCore(options, size);
    }

    internal byte[] EncodeTexture(int width, int height)
    {
        Dispatcher.UIThread.VerifyAccess();
        if (width < 1 || height < 1 || (long)width * height > Array.MaxLength / 4
            || Bounds.Width <= 0 || Bounds.Height <= 0)
            throw new ArgumentException("Dimensions de texture invalides.");
        var bytes = (long)width * height * 4;
        using var reservation = RasterMemoryBudget.Reserve(bytes * 3, width, height);
        return EncodeCore(new RasterExportOptions(), new RasterExportSize(Bounds.Width, Bounds.Height, width, height, 96, bytes), density: false);
    }

    internal ImagePixels ReadTexturePixels(int width, int height, PixelRect area)
        => ImagePixels.TakeRgba(area.Width,area.Height,ReadTextureBytes(width,height,area),96,96,
            ImageDpiOrigin.Fallback,ImageDpiOrigin.Fallback,ImageOrientation.Normal);

    internal async System.Threading.Tasks.Task<byte[]> InteractivePixels(int width,int height,Func<bool> obsolete)
    {
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        if (obsolete()) throw new OperationCanceledException();
        var area = new PixelRect(0,0,width,height);
        if (_composition == null)
        {
            if (_world.Children.Count != 0) return ReadTextureBytes(width,height,area);
            RasterMemoryBudget.Ensure(RasterMemoryBudget.PixelBytes(width,height),width,height);
            return new byte[checked(width*height*4)];
        }
        var gate = _composition.InteractiveGate;
        await gate.WaitAsync();
        try
        {
            if (obsolete()) throw new OperationCanceledException();
            using var budget = RasterMemoryBudget.Reserve((long)width*height*12,width,height);
            return await _composition.RenderCore(width,height,area,obsolete);
        }
        finally { gate.Release(); }
    }

    internal byte[] ReadTextureBytes(int width, int height, PixelRect area)
    {
        Dispatcher.UIThread.VerifyAccess();
        if (area.Width <= 0 || area.Height <= 0 || area.X < 0 || area.Y < 0
            || area.Right > width || area.Bottom > height || Bounds.Width <= 0 || Bounds.Height <= 0
            || RasterMemoryBudget.PixelBytes(area.Width, area.Height) > Array.MaxLength)
            throw new ArgumentOutOfRangeException(nameof(area));
        using var budget = RasterMemoryBudget.Reserve((long)area.Width * area.Height * 12, area.Width, area.Height);
        if (_composition != null) return _composition.Render(width,height,area);
        var sx = width / Bounds.Width;
        var sy = height / Bounds.Height;
        _world.RenderTransformOrigin = new RelativePoint(0, 0, RelativeUnit.Absolute);
        _world.RenderTransform = new MatrixTransform(new Matrix(sx, 0, 0, sy,
            -Bounds.MinX * sx - area.X, -Bounds.MinY * sy - area.Y));
        var canvas = new Canvas { Width = area.Width, Height = area.Height, UseLayoutRounding = false,
            ClipToBounds = true, Background = Brushes.Transparent, Children = { _world } };
        try
        {
            canvas.Measure(Size.Infinity);
            canvas.Arrange(new Rect(0, 0, area.Width, area.Height));
            var size = new PixelSize(area.Width, area.Height);
            var dpi = new Vector(96, 96);
            using var render = new RenderTargetBitmap(size, dpi);
            render.Render(canvas);
            using var buffer = new WriteableBitmap(size, dpi, PixelFormat.Rgba8888, AlphaFormat.Unpremul);
            using var pixels = buffer.Lock();
            render.CopyPixels(pixels);
            var rgba = new byte[area.Width * area.Height * 4];
            for (var y = 0; y < area.Height; y++)
                Marshal.Copy(pixels.Address + y * pixels.RowBytes, rgba, y * area.Width * 4, area.Width * 4);
            return rgba;
        }
        finally { canvas.Children.Clear(); }
    }

    // Documentary conversion shares precisely the export renderer, with documentary
    // storage/system admission instead of the export dialog's historical fixed caps.
    internal byte[] EncodeDocumentImage(BitmapConversionOptions options)
    {
        Dispatcher.UIThread.VerifyAccess();
        var size = options.Measure(Bounds);
        RasterMemoryBudget.Ensure(size.EstimatedBytes, size.Width, size.Height);
        return EncodeCore(options.RasterOptions, size, density: false);
    }

    private byte[] EncodeCore(RasterExportOptions options, RasterExportSize size, bool density = true)
    {
        if (_composition != null)
        {
            var rgba = ReadTextureBytes(size.Width,size.Height,new PixelRect(0,0,size.Width,size.Height));
            using var source = new SKBitmap(new SKImageInfo(size.Width,size.Height,SKColorType.Rgba8888,SKAlphaType.Unpremul));
            rgba.AsSpan().CopyTo(source.GetPixelSpan());
            var composedColor = options.Background == RasterExportBackground.White ? VectorColor.Parse("#FFFFFF") : options.BackgroundColor;
            using var output = new SKBitmap(new SKImageInfo(size.Width,size.Height,SKColorType.Rgba8888,SKAlphaType.Premul));
            using (var draw = new SKCanvas(output))
            {
                draw.Clear(options.Background==RasterExportBackground.Transparent ? SKColors.Transparent : new SKColor(composedColor.R,composedColor.G,composedColor.B));
                draw.DrawBitmap(source,0,0);
            }
            using var image=SKImage.FromBitmap(output);
            using var encoded=image.Encode(options.Format==RasterExportFormat.Png ? SKEncodedImageFormat.Png :
                options.Format==RasterExportFormat.Jpeg ? SKEncodedImageFormat.Jpeg : SKEncodedImageFormat.Webp,options.Quality)
                ?? throw new IOException("Encodage de composition impossible.");
            var bytes=encoded.ToArray();
            return !density ? bytes : options.Format==RasterExportFormat.Png ? WithPngDpi(bytes,options.Dpi)
                : options.Format==RasterExportFormat.Jpeg ? WithJpegDpi(bytes,options.Dpi) : bytes;
        }
        var scale = options.Dpi / 25.4;
        var color = options.Background == RasterExportBackground.White ? VectorColor.Parse("#FFFFFF") : options.BackgroundColor;
        var canvas = new Canvas { Width = size.Width, Height = size.Height, UseLayoutRounding = false, ClipToBounds = true,
            Background = options.Background == RasterExportBackground.Transparent ? Brushes.Transparent
                : new SolidColorBrush(Color.FromArgb(255, color.R, color.G, color.B)) };
        _world.RenderTransformOrigin = new RelativePoint(0, 0, RelativeUnit.Absolute);
        var scaleX = density ? scale : size.Width / Bounds.Width;
        var scaleY = density ? scale : size.Height / Bounds.Height;
        _world.RenderTransform = new MatrixTransform(new Matrix(scaleX, 0, 0, scaleY, -Bounds.MinX * scaleX, -Bounds.MinY * scaleY));
        canvas.Children.Add(_world);
        try
        {
            canvas.Measure(Size.Infinity); canvas.Arrange(new Rect(0, 0, size.Width, size.Height));
            using var bitmap = new RenderTargetBitmap(new PixelSize(size.Width, size.Height), new Vector(96, 96));
            bitmap.Render(canvas);
            using var png = new MemoryStream(); bitmap.Save(png, PngBitmapEncoderOptions.Default);
            if (options.Format == RasterExportFormat.Png && options.Background == RasterExportBackground.Transparent)
                return density ? WithPngDpi(png.ToArray(), options.Dpi) : png.ToArray();
            png.Position = 0;
            using var decoded = SKBitmap.Decode(png) ?? throw new IOException("Impossible de préparer les pixels pour l'encodage.");
            if (options.Format == RasterExportFormat.Png)
            {
                // An opaque background is encoded as RGB, without resampling the rendered pixels.
                using var opaque = new SKBitmap(new SKImageInfo(size.Width, size.Height, SKColorType.Rgba8888, SKAlphaType.Opaque));
                using (var pixels = decoded.PeekPixels())
                    if (!pixels.ReadPixels(opaque.Info, opaque.GetPixels(), opaque.RowBytes)) throw new IOException("Conversion RGB impossible.");
                using var rgb = SKImage.FromBitmap(opaque);
                using var encoded = rgb.Encode(SKEncodedImageFormat.Png, 100) ?? throw new IOException("Encodage PNG impossible.");
                return density ? WithPngDpi(encoded.ToArray(), options.Dpi) : encoded.ToArray();
            }
            using var image = SKImage.FromBitmap(decoded);
            using var data = image.Encode(options.Format == RasterExportFormat.Jpeg ? SKEncodedImageFormat.Jpeg : SKEncodedImageFormat.Webp, options.Quality)
                ?? throw new NotSupportedException("Le codec demandé n'est pas disponible.");
            return options.Format == RasterExportFormat.Jpeg ? WithJpegDpi(data.ToArray(), options.Dpi) : data.ToArray();
        }
        finally { canvas.Children.Clear(); }
    }

    internal void Write(string path, RasterExportOptions options,bool replace=true)=>WriteEncoded(path,Encode(options),replace);

    internal System.Threading.Tasks.Task WriteAsync(string path,RasterExportOptions options,bool replace)
    {
        var bytes = Encode(options);
        return WriteEncodedAsync(path,bytes,replace);
    }

    internal static System.Threading.Tasks.Task WriteEncodedAsync(string path,byte[] bytes,bool replace)=>
        System.Threading.Tasks.Task.Run(()=>WriteEncoded(path,bytes,replace));

    private static void WriteEncoded(string path,byte[] bytes,bool replace)
    {
        var destination = Path.GetFullPath(path);
        var temporary = Path.Combine(Path.GetDirectoryName(destination)!, ".odg-raster-" + Guid.NewGuid() + ".tmp");
        try
        {
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { output.Write(bytes); output.Flush(true); }
            File.Move(temporary, destination, overwrite: replace);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    // Skia's JPEG options expose no density setting. Add only bounded metadata
    // to its encoded result; pixel encoding and quality remain the existing codec.
    private static byte[] WithJpegDpi(byte[] jpeg, double dpi)
    {
        // EXIF rational resolution preserves fractional DPI (JFIF uses integers).
        var tiff = new byte[66]; "II"u8.CopyTo(tiff);
        BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(2), 42);
        BinaryPrimitives.WriteUInt32LittleEndian(tiff.AsSpan(4), 8);
        BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(8), 3);
        void Entry(int offset, ushort tag, ushort type, uint value)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(offset), tag);
            BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(offset+2), type);
            BinaryPrimitives.WriteUInt32LittleEndian(tiff.AsSpan(offset+4), 1);
            BinaryPrimitives.WriteUInt32LittleEndian(tiff.AsSpan(offset+8), value);
        }
        Entry(10, 0x11a, 5, 50); Entry(22, 0x11b, 5, 58); Entry(34, 0x128, 3, 2);
        var numerator = checked((uint)Math.Round(dpi * 1_000_000));
        foreach (var offset in new[] { 50, 58 })
        {
            BinaryPrimitives.WriteUInt32LittleEndian(tiff.AsSpan(offset), numerator);
            BinaryPrimitives.WriteUInt32LittleEndian(tiff.AsSpan(offset+4), 1_000_000);
        }
        // Keep the codec's existing JFIF density consistent for integer-DPI readers.
        for (var offset = 2; offset+4 <= jpeg.Length && jpeg[offset] == 255;)
        {
            var marker = jpeg[offset+1]; if (marker is 0xda or 0xd9) break;
            var length = BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(offset+2));
            if (length < 2 || length > jpeg.Length-offset-2) throw new IOException("Métadonnées JPEG encodées invalides.");
            var payload = jpeg.AsSpan(offset+4, length-2);
            if (marker == 0xe0 && payload.Length >= 12 && payload.StartsWith("JFIF\0"u8))
            {
                payload[7] = 1; var density = checked((ushort)Math.Round(dpi));
                BinaryPrimitives.WriteUInt16BigEndian(payload[8..], density);
                BinaryPrimitives.WriteUInt16BigEndian(payload[10..], density);
            }
            offset += length+2;
        }
        using var output = new MemoryStream(jpeg.Length+76);
        output.Write(jpeg.AsSpan(0,2)); output.Write(new byte[]{255,225,0,74});
        output.Write("Exif\0\0"u8); output.Write(tiff); output.Write(jpeg.AsSpan(2));
        return output.ToArray();
    }

    // PNG pHYs is already understood by RasterMetadata. Insert it immediately after IHDR.
    private static byte[] WithPngDpi(byte[] png, double dpi)
    {
        using var result = new MemoryStream(); result.Write(png.AsSpan(0, 33));
        Span<byte> chunk = stackalloc byte[21];
        BinaryPrimitives.WriteUInt32BigEndian(chunk, 9); "pHYs"u8.CopyTo(chunk[4..]);
        var ppm = checked((uint)Math.Round(dpi / .0254));
        BinaryPrimitives.WriteUInt32BigEndian(chunk[8..], ppm); BinaryPrimitives.WriteUInt32BigEndian(chunk[12..], ppm); chunk[16] = 1;
        uint crc = uint.MaxValue;
        foreach (var value in chunk.Slice(4, 13)) { crc ^= value; for (var bit = 0; bit < 8; bit++) crc = (crc >> 1) ^ ((crc & 1) != 0 ? 0xedb88320u : 0); }
        BinaryPrimitives.WriteUInt32BigEndian(chunk[17..], ~crc); result.Write(chunk);
        // Drop any encoder-provided pHYs instead of publishing duplicate density chunks.
        for (var offset = 33; offset < png.Length;)
        {
            var length = checked((int)BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(offset)) + 12);
            if (!png.AsSpan(offset + 4, 4).SequenceEqual("pHYs"u8)) result.Write(png.AsSpan(offset, length));
            offset += length;
        }
        return result.ToArray();
    }
}
