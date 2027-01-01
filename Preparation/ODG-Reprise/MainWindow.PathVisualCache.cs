// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Media;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private System.Runtime.CompilerServices.ConditionalWeakTable<PathShape, RenderGeometryEntry>? _pathRenderGeometry;
    private sealed class RenderGeometryEntry { internal long Version = -1; internal PathGeometry? Geometry; }
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<CompoundPathShape, CompoundRenderEntry> _compoundRenderGeometry = new();
    private sealed class CompoundRenderEntry
    {
        internal PathGeometry Geometry = new();
        internal long[] Versions = Array.Empty<long>();
        internal long Revision = -1;
    }
    private void SeedCompoundRenderGeometry(CompoundPathShape path,PathGeometry geometry)
    {
        if(_compoundRenderGeometry.TryGetValue(path,out var current)&&ReferenceEquals(current.Geometry,geometry))return;
        _compoundRenderGeometry.Remove(path);
        _compoundRenderGeometry.Add(path,new CompoundRenderEntry{Geometry=geometry,Revision=path.GeometryRevision,
            Versions=path.Contours.Select(contour=>PathGeometryCache.For((PathShape)contour).GeometryVersion).ToArray()});
    }
    private PathGeometry CreateCompoundRenderGeometry(CompoundPathShape path)
    {
        using var timing=InteractionPerformance.Measure("Compound.RenderGeometry.Build");
        var geometry=new PathGeometry{FillRule=path.FillRule==PathFillRule.EvenOdd?FillRule.EvenOdd:FillRule.NonZero};
        foreach(var contour in path.Contours)geometry.Figures!.Add(CreatePathFigure(contour));
        InteractionPerformance.Count("Compound.RenderGeometry.Nodes",path.Nodes.Count);
        InteractionPerformance.Count("Compound.RenderGeometry.ContoursRebuilt",path.Contours.Count);
        if(ReferenceEquals(_pathNodeEditing?.Path,path))SeedCompoundRenderGeometry(path,geometry);
        return geometry;
    }
    private PathGeometry GetCompoundRenderGeometry(CompoundPathShape path)
    {
        using var timing=InteractionPerformance.Measure("Compound.RenderGeometry.Build");
        var entry=_compoundRenderGeometry.GetOrCreateValue(path);
        entry.Geometry.FillRule=path.FillRule==PathFillRule.EvenOdd?FillRule.EvenOdd:FillRule.NonZero;
        if(entry.Revision==path.GeometryRevision)return entry.Geometry;
        if(entry.Versions.Length!=path.Contours.Count)
        {
            entry.Geometry.Figures!.Clear();
            entry.Versions=Enumerable.Repeat(-1L,path.Contours.Count).ToArray();
        }
        for(var i=0;i<path.Contours.Count;i++)
        {
            var contour=(PathShape)path.Contours[i];var version=PathGeometryCache.For(contour).GeometryVersion;
            if(entry.Versions[i]==version)continue;
            if(i<entry.Geometry.Figures!.Count && TryUpdatePathFigure(entry.Geometry.Figures[i],contour,arcs:false))
                InteractionPerformance.Count("Compound.RenderGeometry.ContoursUpdated");
            else
            {
                var figure=CreatePathFigure(contour);
                if(i<entry.Geometry.Figures.Count)entry.Geometry.Figures[i]=figure;
                else entry.Geometry.Figures.Add(figure);
                InteractionPerformance.Count("Compound.RenderGeometry.ContoursRebuilt");
            }
            entry.Versions[i]=version;
            InteractionPerformance.Count("Compound.RenderGeometry.Nodes",contour.Nodes.Count);
        }
        entry.Revision=path.GeometryRevision;
        return entry.Geometry;
    }
    private PathGeometry GetPathRenderGeometry(ITypedPathShape typedPath)
    {
        var entry = typedPath is PathShape path ? (_pathRenderGeometry ??= new()).GetOrCreateValue(path) : null;
        var version = typedPath is PathShape p ? PathGeometryCache.For(p).GeometryVersion : -1;
        if (entry?.Geometry is { } saved && entry.Version == version) return saved;
        if(entry?.Geometry is {Figures.Count:1} retained && ReferenceEquals(_pathNodeEditing?.Path,typedPath) &&
            (_pathNodeEditing.IsDragging || _pathSegmentEditing?.IsDragging==true) && TryUpdatePathFigure(retained.Figures[0],typedPath,arcs:true))
        {entry.Version=version;InteractionPerformance.Count("Path.RenderGeometry.Updated");return retained;}
        using var timing = InteractionPerformance.Measure("Path.RenderGeometry.Build");
        var corners = typedPath.RoundedGeometry.Corners;
        var figure = new PathFigure
        {
            StartPoint = new Avalonia.Point(corners[0].TangentOut.X, corners[0].TangentOut.Y),
            IsClosed = typedPath.IsClosed
        };
        var edgeCount = typedPath.IsClosed ? corners.Count : corners.Count - 1;
        for (var edge = 0; edge < edgeCount; edge++)
        {
            var next = (edge + 1) % corners.Count; var corner = corners[next];
            if (typedPath.Segments[edge] is PathCubicBezierSegment cubic)
                figure.Segments!.Add(new BezierSegment
                {
                    Point1 = new Avalonia.Point(cubic.Control1.X, cubic.Control1.Y),
                    Point2 = new Avalonia.Point(cubic.Control2.X, cubic.Control2.Y),
                    Point3 = new Avalonia.Point(corner.TangentIn.X, corner.TangentIn.Y)
                });
            else
                figure.Segments!.Add(new LineSegment { Point = new Avalonia.Point(corner.TangentIn.X, corner.TangentIn.Y) });
            if (corner.Radius > GeometryConstants.Tolerance)
                figure.Segments.Add(new ArcSegment { Point = new Avalonia.Point(corner.TangentOut.X, corner.TangentOut.Y),
                    Size = new Avalonia.Size(corner.Radius, corner.Radius), IsLargeArc = Math.Abs(corner.SweepAngle) > Math.PI,
                    SweepDirection = corner.SweepAngle >= 0 ? SweepDirection.Clockwise : SweepDirection.CounterClockwise });
        }
        var pathGeometry = new PathGeometry();
        pathGeometry.Figures!.Add(figure);
        if (entry != null) { entry.Version = version; entry.Geometry = pathGeometry; }
        return pathGeometry;
    }

    // Preserve the ordinary Avalonia path primitives. Only changed property
    // values notify the renderer; topology/type changes use the original builder.
    private static bool TryUpdatePathFigure(PathFigure figure,ITypedPathShape path,bool arcs)
    {
        var corners=path.RoundedGeometry.Corners;
        var edges=path.IsClosed?corners.Count:corners.Count-1;
        var count=edges;
        if(arcs)for(var edge=0;edge<edges;edge++)if(corners[(edge+1)%corners.Count].Radius>GeometryConstants.Tolerance)count++;
        if(figure.Segments?.Count!=count)return false;
        var start=new Avalonia.Point(corners[0].TangentOut.X,corners[0].TangentOut.Y);
        if(figure.StartPoint!=start)figure.StartPoint=start;
        if(figure.IsClosed!=path.IsClosed)figure.IsClosed=path.IsClosed;
        var at=0;
        for(var edge=0;edge<edges;edge++)
        {
            var corner=corners[(edge+1)%corners.Count];var end=new Avalonia.Point(corner.TangentIn.X,corner.TangentIn.Y);
            var visual=figure.Segments![at++];
            if(path.Segments[edge] is PathCubicBezierSegment cubic)
            {
                if(visual is not BezierSegment curve)return false;
                var a=new Avalonia.Point(cubic.Control1.X,cubic.Control1.Y);var b=new Avalonia.Point(cubic.Control2.X,cubic.Control2.Y);
                if(curve.Point1!=a)curve.Point1=a;if(curve.Point2!=b)curve.Point2=b;if(curve.Point3!=end)curve.Point3=end;
            }
            else
            {
                if(visual is not LineSegment line)return false;
                if(line.Point!=end)line.Point=end;
            }
            if(arcs&&corner.Radius>GeometryConstants.Tolerance)
            {
                if(figure.Segments[at++] is not ArcSegment arc)return false;
                var point=new Avalonia.Point(corner.TangentOut.X,corner.TangentOut.Y);var size=new Avalonia.Size(corner.Radius,corner.Radius);
                var large=Math.Abs(corner.SweepAngle)>Math.PI;var direction=corner.SweepAngle>=0?SweepDirection.Clockwise:SweepDirection.CounterClockwise;
                if(arc.Point!=point)arc.Point=point;if(arc.Size!=size)arc.Size=size;
                if(arc.IsLargeArc!=large)arc.IsLargeArc=large;if(arc.SweepDirection!=direction)arc.SweepDirection=direction;
            }
        }
        return true;
    }

    private sealed record PathVisual(long Version, ShapeVisualStyle Style, DocumentAffine Matrix, Control Control, ContextMenu? Menu,
        PathFillRule FillRule=PathFillRule.Legacy,bool Closed=false);
    private readonly Dictionary<ITypedPathShape, PathVisual> _pathVisuals = new();

    private static bool SameContours(CompoundPathShape compound,PathVisual saved)
    {
        return saved.FillRule==compound.FillRule && saved.Version==compound.GeometryRevision;
    }

    private sealed record CloneVisual(GroupShape Projection, DocumentAffine Matrix, Control Control,
        (string Name, ResolvedTextFont Font)[] Fonts);
    private readonly Dictionary<LinkedCloneShape, CloneVisual> _cloneVisuals = new();

    private Control? CloneGroupControl(LinkedCloneShape clone, GroupShape group, VectorTextControl.LayoutPass pass)
    {
        // A source edit replaces the projection. A local or ancestor transform
        // can instead move that same instance, so compare its placement as well.
        if (_cloneVisuals.TryGetValue(clone, out var saved) && ReferenceEquals(saved.Projection, group)
            && saved.Matrix == group.DocumentTransform && saved.Control.Parent == DrawingCanvas
            && saved.Fonts.All(pair => pair.Font == pass.Resolve(pair.Name)))
            return saved.Control;

        var control = CreateShapeControl(clone);
        _cloneVisuals.Remove(clone);
        if (control != null && group.Children.All(child => !child.VisualStyle.Shadow.Enabled &&
            child.VisualStyle.StainedGlass == null && child is
                (ImageShape { Link: null } or TextShape { PathBinding: null } or RectangleShape or TriangleShape)))
        {
            var fonts = group.Children.OfType<TextShape>().Select(text => text.FontFamilyName)
                .Distinct().Select(name => (name, pass.Resolve(name))).ToArray();
            _cloneVisuals.Add(clone, new(group, group.DocumentTransform, control, fonts));
        }
        return control;
    }

    private Control? RetainedShapeControl(IShape shape)
    {
        if (shape is LinkedCloneShape clone && _drawingTextPass is { } pass && clone.Materialize() is GroupShape group)
            return CloneGroupControl(clone, group, pass);
        if (shape is not (PathShape or CompoundPathShape) || shape.VisualStyle.StainedGlass != null)
            return CreateShapeControl(shape, null, shape is IGroupShape ? IsArtworkNodeVisible : null);
        var path=(ITypedPathShape)shape;
        var version = path is PathShape simple?PathGeometryCache.For(simple).GeometryVersion:((CompoundPathShape)path).GeometryRevision;
        var matrix = AffineGeometry.EffectiveTransform(shape);
        if(path is CompoundPathShape compoundSeed && ReferenceEquals(_pathNodeEditing?.Path,path) &&
            _pathVisuals.TryGetValue(path,out var previous) && SameContours(compoundSeed,previous) &&
            previous.Control is Avalonia.Controls.Shapes.Path {Data:PathGeometry geometrySeed})
            SeedCompoundRenderGeometry(compoundSeed,geometrySeed);
        if (_pathVisuals.TryGetValue(path,out var retained) && retained.Matrix==matrix && retained.Closed==path.IsClosed &&
            ReferenceEquals(_pathNodeEditing?.Path,path) && (_pathNodeEditing.IsDragging || _pathSegmentEditing?.IsDragging==true) &&
            (retained.Version!=version || shape is CompoundPathShape changed && retained.FillRule!=changed.FillRule) &&
            !shape.VisualStyle.Shadow.Enabled && shape.VisualStyle.Pattern==null && shape.VisualStyle.FillGradient==null &&
            retained.Control is Avalonia.Controls.Shapes.Path painted && ShapeStateCapture.StyleEquals(retained.Style,shape.VisualStyle))
        {
            var geometry=path is CompoundPathShape compoundGeometry?GetCompoundRenderGeometry(compoundGeometry):GetPathRenderGeometry(path);
            painted.Data=geometry;
            var visual=retained with {Version=version,FillRule=shape is CompoundPathShape fill?fill.FillRule:PathFillRule.Legacy};
            _pathVisuals[path]=visual;SetPathContextMenu(visual);
            InteractionPerformance.Count("Drawing.PathVisual.Reused");
            return painted;
        }
        if (_pathVisuals.TryGetValue(path, out var saved) && saved.Version == version &&
            (shape is not CompoundPathShape compound||SameContours(compound,saved)) &&
            ShapeStateCapture.StyleEquals(saved.Style, shape.VisualStyle))
        {
            InteractionPerformance.Count("Drawing.PathVisual.Reused");
            SetPathContextMenu(saved);
            if (saved.Matrix == matrix) return saved.Control;
            if (!shape.VisualStyle.Shadow.Enabled)
            {
                // Path coordinates remain native. A rigid document move only updates placement.
                saved.Control.RenderTransformOrigin = new Avalonia.RelativePoint(0, 0, Avalonia.RelativeUnit.Absolute);
                saved.Control.RenderTransform = new MatrixTransform(new Avalonia.Matrix(matrix.A,matrix.B,matrix.C,matrix.D,matrix.E,matrix.F));
                _pathVisuals[path] = saved with { Matrix = matrix };
                return saved.Control;
            }
        }
        var control = CreateShapeControl(shape);
        if (control != null)
        {
            var source = control is OpenDarkLivery.Candidate.Views.ShadowPresenter shadow ? shadow.Child! : control;
            var visual = new PathVisual(version, shape.VisualStyle.Clone(), matrix, control, source.ContextMenu,
                shape is CompoundPathShape fill?fill.FillRule:PathFillRule.Legacy,path.IsClosed);
            _pathVisuals[path] = visual; SetPathContextMenu(visual);
        }
        return control;
    }

    private void SetPathContextMenu(PathVisual visual)
    {
        var source = visual.Control is OpenDarkLivery.Candidate.Views.ShadowPresenter shadow ? shadow.Child! : visual.Control;
        source.ContextMenu = _pathNodeEditing == null ? visual.Menu : null;
    }

    private bool _showingCanvasComposite;
    private bool _independentCanvas;
    private RasterExportScene? _refinementScene;
    private (Document Doc,long Revision,LiveryProject? Project,Control Visual)? _compositionPreview;
    private int _previewLongEdge;
    private int CanvasPixelDemand(ShapeBounds page)
    {
        var physical = Math.Max(page.Width,page.Height) * CanvasViewport.ViewportState.EffectivePixelsPerMillimeter * RenderScaling;
        return Math.Max(640,(int)Math.Ceiling(physical * 1.25));
    }

    private async void RefineComposition(Document doc, RasterExportScene scene, Control preview, int w, int h)
    {
        int requestedEdge=_previewLongEdge;
        bool Obsolete() => _compositionPreview is not {} current || current.Visual != preview ||
            requestedEdge!=_previewLongEdge ||
            current.Revision != doc.VisualRevision || current.Project != doc.Livery ||
            doc != _viewModel?.Document || !DrawingCanvas.Children.Contains(preview);
        try
        {
            if (_fillDraft != null)
            {
                await System.Threading.Tasks.Task.Delay(160);
                if (Obsolete()) return;
            }
            var bytes = await scene.InteractivePixels(w,h,Obsolete);
            if (Obsolete()) return;
            var pixels = ImagePixels.TakeRgba(w,h,bytes,96,96,ImageDpiOrigin.Fallback,ImageDpiOrigin.Fallback,ImageOrientation.Normal);
            var page = doc.PageBounds;
            var image = new ImageShape(pixels,new Core.Point(page.CenterX,page.CenterY));
            image.Resize(page.Width,page.Height);
            if (CreateShapeControl(image) is not {} visual || Obsolete()) return;
            visual.IsHitTestVisible = false;
            _compositionPreview = (doc,doc.VisualRevision,doc.Livery,visual);
            DrawingCanvas.Children[DrawingCanvas.Children.IndexOf(preview)] = visual;
            if(doc.Livery is {} project && requestedEdge>=Math.Max(project.Width,project.Height))_refinementScene=null;
        }
        catch (OperationCanceledException) when (Obsolete()) { }
        catch (Exception error) { System.Diagnostics.Trace.TraceWarning("Aperçu natif : {0}",error); }
    }

    private void SynchronizeDrawingVisuals(Control? selectionRect)
    {
        using var performance=InteractionPerformance.Measure("Drawing.Synchronize");
        var desired = new List<Control>();
        var paths = new HashSet<ITypedPathShape>();
        if (_viewModel?.Document is Document { LayeredSource: not null } document)
        {
            var page = document.PageBounds;
            var clip = new Avalonia.Rect(page.MinX, page.MinY, page.Width, page.Height);
            if (DrawingCanvas.Clip is not RectangleGeometry geometry || geometry.Rect != clip)
                DrawingCanvas.Clip = new RectangleGeometry(clip);
        }
        else DrawingCanvas.Clip = null;
        var project = (_viewModel?.Document as Document)?.Livery;
        var hasFill = _viewModel?.Document.Layers.Any(layer => layer is Layer { Fill: not null }) == true;
        var showFills = hasFill;
#if ODL_STUDIO_PRODUCT
        if (_studio007 is { Car.Islands: not null } pane && pane.Doc == _viewModel?.Document
            && pane.Settings.Mode is 3 or 5) showFills = false;
#endif
        _showingCanvasComposite = false;
        bool independent=project!=null && _viewModel?.Document is Document retained &&
            (showFills || LayerComposition.RequiresComposition(project)) &&
            _workshopDisplay==WorkshopDisplay.Composition && _artworkView==ArtworkView.Creation &&
            CanDrawIndependentLayers(retained,project);
        _independentCanvas=independent;
        if (_viewModel?.Document is Document composed
            && !independent && (showFills || _fillDraft?.Tint != null || LayerComposition.RequiresComposition(project)) && _workshopDisplay == WorkshopDisplay.Composition
            && _artworkView == ArtworkView.Creation)
        {
            bool reusable = _inlineEditedText == null && showFills == hasFill && _rasterGesture==null && _layerOpacityPreview==null
                && !_groupDrag.IsActive && _gradientDrag == null;
            if(reusable && _compositionPreview is {} cached && cached.Doc==composed
                && cached.Revision==composed.VisualRevision && cached.Project==project)
                desired.Add(cached.Visual);
            else
            {
                var roots = ArtworkViewRoots().Where(root => root.IsVisible && IsArtworkNodeVisible(root))
                    .ToLookup(root => DocumentHierarchyLocator.Find(composed,root)?.Layer);
                // The composite measures detached copies. Publish the same glyph layout
                // on the selectable originals before computing the pointer index.
                foreach (var text in roots.SelectMany(layer => layer).SelectMany(GroupHierarchy.RenderLeaves).OfType<ITextShape>())
                {
                    if (!IsArtworkNodeInteractive(text) || ReferenceEquals(text, _inlineEditedText)) continue;
                    var font = _drawingTextPass!.Resolve(text.FontFamilyName);
                    var visualText = new VectorTextControl(text, font.Family);
                    _drawingTextPass.Measure(visualText);
                    visualText.UpdateDocumentRenderMetrics(font.RenderedFamilyName, font.IsRequestedFamilyAvailable);
                }
                var scene = RasterExportScene.Capture(composed,RasterExportScope.Document,[],null,shape=>CreateShapeControl(shape),
                    includeLayer: layer=>roots.Contains(layer) || showFills && layer is Layer { Fill: not null, IsVisible: true }
                        && project?.IsStudioChannel(layer.Id) != true, rootShapes: layer=>roots[layer],
                    respectLayerVisibility:false, includeShape:(layer,shape)=>!ReferenceEquals(shape,_inlineEditedText) && IsArtworkNodeVisible(shape),
                    firstLayer:project?.Paint?.Layer, rasterDraft:_rasterGesture?.RasterDraft,
                    fillDraft:_fillDraft, effectOverride:(layer,effect)=>_layerOpacityPreview is {} preview && preview.Layer==layer
                        ? effect with {Opacity=preview.Opacity}:effect);
                var page = composed.PageBounds;
                var w = project?.Width ?? Math.Max(1, (int)Math.Round(page.Width * 96 / 25.4));
                var h = project?.Height ?? Math.Max(1, (int)Math.Round(page.Height * 96 / 25.4));
                var scale = Math.Min(1, 640d / Math.Max(w,h));
                var pw = Math.Max(1,(int)Math.Round(w*scale));
                var ph = Math.Max(1,(int)Math.Round(h*scale));
                var pixels = scene.ReadTexturePixels(pw,ph,new Avalonia.PixelRect(0,0,pw,ph));
                var image = new ImageShape(pixels,new Core.Point(page.CenterX,page.CenterY));
                image.Resize(page.Width,page.Height);
                if (CreateShapeControl(image) is {} visual)
                {
                    visual.IsHitTestVisible=false;
                    desired.Add(visual);
                    _compositionPreview=reusable?(composed,composed.VisualRevision,project,visual):null;
                    _refinementScene=reusable?scene:null;
                    if (reusable)
                    {
                        // The viewport only needs the pixels it can display. Zooming
                        // in requests more detail up to the native atlas dimensions.
                        _previewLongEdge = Math.Min(Math.Max(w,h),CanvasPixelDemand(page));
                        var target = (double)_previewLongEdge / Math.Max(w,h);
                        if (target > scale)
                            RefineComposition(composed,scene,visual,Math.Max(1,(int)Math.Round(w*target)),
                                Math.Max(1,(int)Math.Round(h*target)));
                    }
                }
            }
            _showingCanvasComposite = desired.Count != 0;
            // Only the live editor owns the caret, word selection and pointer coordinates.
            if (_inlineEditedText is {} edited && CreateShapeControl(edited) is {} editingVisual)
                desired.Add(editingVisual);
        }
        else if (project != null && _viewModel?.Document is Document artwork
            && (independent || _rasterGesture != null || _layerOpacityPreview != null
                || project.LayerSettings?.Any(settings => settings.Opacity != 1 || settings.Raster != null) == true))
        {
            var rootsByLayer = ArtworkViewRoots().ToLookup(root => DocumentHierarchyLocator.Find(artwork, root)?.Layer);
            var layers = artwork.Layers.OrderBy(layer => layer.Id != project.Paint?.Layer)
                .Where(layer => rootsByLayer.Contains(layer) || _rasterGesture?.Layer == layer ||
                    independent && showFills && layer is Layer {Fill:not null,IsVisible:true} && project.IsStudioChannel(layer.Id)!=true);
            foreach (var layer in layers)
            {
                if(independent && showFills && layer is Layer {Fill:{} fill})
                {
                    var page=artwork.PageBounds;
                    var color=VectorColor.Parse(fill.Stops.OrderBy(stop=>stop.Offset).First().Color);
                    var background=new Border{Width=page.Width,Height=page.Height,IsHitTestVisible=false,
                        Background=new SolidColorBrush(Avalonia.Media.Color.FromArgb(color.A,color.R,color.G,color.B))};
                    Canvas.SetLeft(background,page.MinX);Canvas.SetTop(background,page.MinY);desired.Add(background);
                }
                var roots = rootsByLayer[layer];
                if (_rasterGesture is { } gesture && gesture.Layer == layer)
                {
                    desired.Add(gesture.Visual);
                    continue;
                }
                var settings = project.Settings(layer);
                if (_layerOpacityPreview is { } layerPreview && layerPreview.Layer == layer)
                    settings = settings with { Opacity = layerPreview.Opacity };
                if (settings.Raster != null)
                {
                    desired.Add(new RasterPaintLayerControl(artwork, layer, settings, roots.Where(IsArtworkNodeVisible)));
                    continue;
                }
                var opacity = settings.Opacity;
                if (opacity == 1)
                {
                    foreach (var root in roots)
                    {
                        if(independent && IsArtworkNodeVisible(root) && root.IsVisible && project.ObjectGraphics?.TryGetValue(root.Id,out var stack)==true)
                            desired.Add(PerspectiveVisual(artwork,root,stack.Items[0]));
                        else Add(root,desired,true);
                    }
                    continue;
                }
                var visuals = new List<Control>();
                foreach (var root in roots) Add(root, visuals, false);
                if (visuals.Count == 0) continue;
                var canvas = new Canvas { Opacity = opacity, UseLayoutRounding = false };
                RenderOptions.SetRequiresFullOpacityHandling(canvas, true);
                foreach (var visual in visuals) canvas.Children.Add(visual);
                OpenDarkLivery.Candidate.Views.DocumentImageControl.Compose(visuals);
                desired.Add(canvas);
            }
            if (_rasterGesture is { IsNew: true } draft) desired.Add(draft.Visual);
        }
        else foreach (var root in ArtworkViewRoots()) Add(root, desired, true);
        if (independent)
        {
            _compositionPreview=null;
            var page=_viewModel!.Document.PageBounds;
            var clip=new Avalonia.Rect(page.MinX,page.MinY,page.Width,page.Height);
            if(DrawingCanvas.Clip is not RectangleGeometry geometry || geometry.Rect!=clip)
                DrawingCanvas.Clip=new RectangleGeometry(clip);
            _showingCanvasComposite=true;
        }
        else if (!showFills && !LayerComposition.RequiresComposition(project)) _compositionPreview=null;
        if(_compositionPreview==null)_refinementScene=null;
        AddCreationReference(desired);
        void Add(IShape shape, List<Control> target, bool retain)
        {
            if (!shape.IsVisible || !IsArtworkNodeVisible(shape) || _symmetryActive && shape == _symmetrySession?.Source) return;
            if (shape is IGroupShape group && shape is not DynamicArrayShape && group.VisualStyle.Opacity == 1)
            {
                foreach (var child in group.Children) Add(child, target, retain);
                return;
            }
            if (retain && shape is ITypedPathShape path) paths.Add(path);
            if ((retain ? RetainedShapeControl(shape) : CreateShapeControl(shape, null, shape is IGroupShape ? IsArtworkNodeVisible : null))
                is { } control)
            {
                ApplyPreviewVisualState(control, shape);
                target.Add(control);
            }
        }
        OpenDarkLivery.Candidate.Views.DocumentImageControl.Compose(desired);
        foreach (var path in _pathVisuals.Keys.Where(path => !paths.Contains(path)).ToArray()) _pathVisuals.Remove(path);
        var keep = desired.ToHashSet();
        foreach (var pair in _cloneVisuals.ToArray())
            if (!keep.Contains(pair.Value.Control)) _cloneVisuals.Remove(pair.Key);
        foreach (var control in DrawingCanvas.Children.ToArray())
            if (!keep.Contains(control) && control != selectionRect && control != _inlineTextEditor &&
                control != _creationPreview && !_pathInteractionVisuals.Owns(control))
                DrawingCanvas.Children.Remove(control);
        for (var i = 0; i < desired.Count; i++)
        {
            var control = desired[i];
            if (i < DrawingCanvas.Children.Count && DrawingCanvas.Children[i] == control) continue;
            DrawingCanvas.Children.Remove(control);
            DrawingCanvas.Children.Insert(i, control);
        }
    }
}
