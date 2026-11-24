// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Viewport;
using OpenDarkLivery.Candidate.Views;
using WPoint=OpenDarkLivery.Candidate.Core.Point;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private void RefreshGlassPathPreview()
    {
        if(_pathNodeEditing?.Path is not {VisualStyle.StainedGlass: not null} path)return;
        try{StainedGlassEditing.RefreshOutline(path);_glassDiagnostic=null;}
        catch(Exception exception) when(exception is InvalidOperationException or ArgumentException or BooleanGeometryException)
        {
            // Restore the whole interaction on an unrepresentable partition; never
            // display a new contour with a fill calculated on stale geometry.
            RestoreAndCancelInteractionHistory();
            _pathNodeEditing.EndDrag();_pathSegmentEditing?.EndControlDrag();
            _glassDiagnostic=exception.Message;
        }
        RefreshGlass();
    }
    private bool _glassPainting;
    private bool _glassDrawingArmed;
    private string _glassKind="Droite";
    private readonly StainedGlassPaintInteraction _glassPaint=new();
    private Guid? _glassBoundary;
    private WPoint? _glassGuide;
    private PathCreationInteraction? _glassCreation;
    private ITypedPathShape? _glassDraft;
    private PathNodeEditingInteraction? _glassNodes;
    private PathSegmentEditingInteraction? _glassHandles;
    private IPointer? _glassPointer;
    private StainedGlassFill? _glassBeforeDrag;
    private string? _glassDiagnostic;
    private StainedGlassFill? _glassShownFill;
    private IShape? _glassContextShape;
    private IShape? GlassShape()=>_viewModel!=null&&_selectionService.GetSelectedShapes() is [var s]&&ColorEditing.CanEdit(_viewModel.Document,s)?s:null;
    private bool CanUseGlassTools(bool geometry = false) => GlassShape() is { } shape &&
        !IsFinalizedVectorComposition(shape) &&
        (!shape.IsFlattened || shape.VisualStyle.StainedGlass != null) &&
        (!geometry || CanEditShape(shape, ShapeEditingLocks.Geometry)) && StainedGlassEditing.CanActivate(shape);
    private StainedGlassPanelControl? GlassPanel=>_stainedGlassPanel;
    private void OpenStainedGlassPanel(){DockShell.ShowPanel("vitrail");GlassPanel?.Focus();RefreshGlass();}
    private void InitializeStainedGlass()
    {
        if(GlassPanel is not { } panel)return;
        panel.ActivateRequested+=ActivateStainedGlass;
        panel.DeactivateRequested+=()=>{EndColorTool();if(_shapeProperties!=null)_shapeProperties.FillEnabled=false;RefreshGlass();RedrawShapes();};
        panel.ModeRequested+=SetGlassMode;
        panel.FinalizeRequested+=FinalizeStainedGlass;
        panel.EditRequested+=()=>SetGlassMode(false);
        panel.BoundaryKindRequested+=SetGlassKind;
        panel.ColorsRequested+=()=>{_colorsPanel!.SetTarget(PaletteTarget.Fill);DockShell.ShowPanel("colors");};
        panel.ExpectedChanged+=n=>{if(GlassShape() is { VisualStyle.StainedGlass: { } g } s && n!=g.ExpectedRegions)ApplyGlass(s,g.WithExpected(n),"Zones prévues — Vitrail");};
        _colorsPanel!.RegionColorChanged+=SetGlassColor;
        panel.FinishRequested+=FinishGlassBoundary;
        panel.DeleteRequested+=DeleteGlassBoundary;
        panel.DeleteNodeRequested+=DeleteGlassNode;
        panel.RepairRequested+=()=>BeginContourTool(true);
        panel.ConvertRequested+=async()=>await ConvertSelectionToPathAsync();
        _colorsPanel!.PaletteColorInterceptor=color=>
        {
            if(_colorsPanel.Target!=PaletteTarget.Fill||GlassShape()?.VisualStyle.StainedGlass==null)return false;
            SetGlassColor(color);return true;
        };
        CanvasViewport.PaintOverlayRequested+=DrawStainedGlassOverlay;
        CanvasViewport.InteractionSurface.PointerExited+=(_,_)=>ClearGlassPrecision();
    }
    private static bool ShouldFinalizeGlassPath(IShape? shape) => shape != null && shape is not VectorMasterShape &&
        ShapeToPathConverter.CanConvert(shape) && (shape is IRegularPolygonShape or { Type: ShapeType.Polygon } ||
            shape.VisualStyle.StainedGlass?.Boundaries.Any(b=>!b.IsClosed && b.Nodes.Count>2 && b.Segments.All(s=>s.Kind==PathSegmentKind.Line)) == true);
    private bool CanFinalizeGlassPolygon() => GlassShape() is { VisualStyle: { FillEnabled: true, StainedGlass: not null } } shape &&
        _colorTool == ColorTool.StainedGlass && (!ShouldFinalizeGlassPath(shape) || CanEditShape(shape, ShapeEditingLocks.All));
    private void FinalizeStainedGlass()
    {
        if (!CanFinalizeGlassPolygon()) return;
        if(_glassCreation?.Points.Count>=2)
        {
            FinishGlassBoundary();
            if(_glassCreation!=null)return; // Keep an invalid draft available for correction.
        }
        EndColorTool();_glassPainting=false;_glassDrawingArmed=false;
        if (_viewModel != null && ShouldFinalizeGlassPath(GlassShape()))
        {
            var document = _viewModel.Document;
            var converted = ShapeConversionService.ConvertSelection(document,
                _selectionService.GetSelectedShapes().ToArray(), _ => throw new NotSupportedException());
            if (converted.Mutated)
            {
                document.History.Record(new ShapeConversionHistoryCommand(document, converted.Mutations!, SelectHistoryShapes));
                SelectHistoryShapes(converted.Shapes); document.NotifyModified();
                _objectBrowser?.RefreshTree(); _shapeProperties?.Refresh(); UpdateSelectionUI();
            }
        }
        RefreshGlass();RedrawShapes();
    }
    private void SetGlassMode(bool painting)
    {
        if (!CanUseGlassTools(!painting)) return;
        ActivateStainedGlass();if(GlassShape()?.VisualStyle.StainedGlass==null)return;
        CancelGlassInteraction();_glassPainting=painting;_glassDrawingArmed=!painting&&GlassShape()!.VisualStyle.StainedGlass!.Boundaries.Count==0;
        if(painting)_colorsPanel?.SetTarget(PaletteTarget.Fill);
        RefreshGlass();RedrawShapes();
    }
    private void SetGlassKind(string kind){if(!CanUseGlassTools(true))return;SetGlassMode(false);_glassKind=kind;_glassDrawingArmed=true;RefreshGlass();RedrawShapes();}
    private void SetGlassColor(VectorColor color)
    {
        _glassPaint.Color=color;_glassPaint.HoveredRegionId=null;
        RefreshGlass();RedrawShapes();
    }
    private void ActivateStainedGlass()
    {
        var shape=GlassShape();if(shape==null)return;
        try
        {
            StainedGlassEditing.Validate(shape);
            if(shape.VisualStyle.StainedGlass==null)ApplyGlass(shape,StainedGlassEditing.Create(shape),"Activer le Mode Vitrail");
            else if(!shape.VisualStyle.FillEnabled)ApplyGlass(shape,shape.VisualStyle.StainedGlass,"Activer le Mode Vitrail");
            if(_pathNodeEditing!=null)ExitPathEditing();
            if(_colorTool!=ColorTool.StainedGlass)StartColorTool(ColorTool.StainedGlass);
            _glassDiagnostic=null;RefreshGlass();RedrawShapes();
        }
        catch(Exception e) when(e is InvalidOperationException or ArgumentException or BooleanGeometryException)
        {_glassDiagnostic=e.Message;GlassPanel?.Refresh(null,false,e.Message,shape is ITextShape);}
    }
    private void RefreshGlass()
    {
        var shape=GlassShape();
        if (_colorTool == ColorTool.StainedGlass && shape?.VisualStyle.StainedGlass == null)
        { EndColorTool(); return; }
        if(!ReferenceEquals(shape,_glassContextShape))
        {CancelGlassInteraction();_glassDiagnostic=null;_glassContextShape=shape;}
        if(_glassPointer==null&&!ReferenceEquals(shape?.VisualStyle.StainedGlass,_glassShownFill))
        {_glassDraft=null;_glassNodes=null;_glassHandles=null;_glassPaint.HoveredRegionId=null;_glassShownFill=shape?.VisualStyle.StainedGlass;}
        var selected=_selectionService.GetSelectedShapes();
        GlassPanel?.RefreshSelection(selected.Count==1?selected[0]:null,_glassPainting,_glassDiagnostic,shape!=null,_glassKind,_colorTool==ColorTool.StainedGlass);
        GlassPanel?.SetCommandEligibility(CanUseGlassTools(),CanUseGlassTools(true),CanFinalizeGlassPolygon());
        ShapePropertiesView?.RefreshStainedGlassSummary(selected.Count==1?selected[0]:null);
        RefreshGlassCommands();
        _colorsPanel?.SetStainedGlassContext(shape?.VisualStyle.FillEnabled==true?shape.VisualStyle.StainedGlass:null,_glassPainting&&_colorTool==ColorTool.StainedGlass,_glassPaint.Color);
        UpdateShellContext();
    }
    private void RefreshGlassCommands()=>GlassPanel?.SetEditingContext(_glassCreation?.Points.Count>=2,
        _glassBoundary!=null,_glassNodes?.SelectedNodeIds.Count>0);
    private void ApplyGlass(IShape shape,StainedGlassFill fill,string label)
    {
        if(_viewModel==null)return;
        StainedGlassEditing.Apply(_viewModel.Document,shape,fill,label);_glassDiagnostic=null;
        _shapeProperties?.Refresh();RefreshGlass();RedrawShapes();
    }
    private void CancelGlassInteraction()
    {
        ClearGlassPrecision();
        _glassCreation=null;_glassDraft=null;_glassNodes=null;_glassHandles=null;_glassBeforeDrag=null;
        _glassPaint.HoveredRegionId=null;_glassGuide=null;_glassBoundary=null;
        var pointer=_glassPointer;_glassPointer=null;pointer?.Capture(null);
    }
    private WPoint GlassPoint(PointerEventArgs e,bool guide=true)
    {
        var w=GetWorldPointerPosition(e);var p=new WPoint(w.X,w.Y);
        return guide?ResolveGlassPoint(p).Position:p;
    }
    // The stored fill follows native geometry; pointer tools and overlays use world mm.
    private static StainedGlassFill GlassWorldFill(IShape shape)
    {
        var fill=shape.VisualStyle.StainedGlass!;
        var transform=AffineGeometry.EffectiveTransform(shape);
        return transform.IsIdentity?fill:fill.Transform(transform.Apply);
    }
    private static StainedGlassPath GlassNativeBoundary(IShape shape,StainedGlassPath boundary)
    {
        var transform=AffineGeometry.EffectiveTransform(shape);
        return transform.IsIdentity?boundary:boundary.Transform(transform.Inverse().Apply);
    }
    private bool PressGlass(PointerPressedEventArgs e)
    {
        if(GlassShape() is not {VisualStyle.StainedGlass:{ } fill} shape)return true;
        fill=GlassWorldFill(shape);
        var point=GlassPoint(e,false);
        if(_glassPainting)
        {
            if(_viewModel!=null&&_glassPaint.Press(_viewModel.Document,shape,AffineGeometry.ToNative(shape,point)))
            {_shapeProperties?.Refresh();RefreshGlass();RedrawShapes();}
            return true;
        }
        var radius=EditingInteractionMetrics.ScreenHitTolerancePx/CanvasViewport.ViewportState.EffectivePixelsPerMillimeter;
        if(_glassCreation==null&&!_glassDrawingArmed)
        {
            // All edits operate on a detached standard Path. Commit replaces the immutable fill once.
            foreach(var boundary in fill.Boundaries)
            {
                var path=boundary.ToPath();
                foreach(var segment in path.Segments.OfType<PathCubicBezierSegment>())foreach(var kind in new[]{BezierControlKind.Control1,BezierControlKind.Control2})
                {
                    var control=kind==BezierControlKind.Control1?segment.Control1:segment.Control2;
                    if(_glassBoundary!=boundary.Id||control.DistanceTo(point)>radius)continue;
                    _glassBoundary=boundary.Id;_glassDraft=path;_glassBeforeDrag=shape.VisualStyle.StainedGlass;
                    _glassHandles=new(path,_editingPreferences.LineAngularConstraint);_glassHandles.Select(segment.Id);_glassHandles.BeginControlDrag(kind,point);
                    _glassPointer=e.Pointer;e.Pointer.Capture(CanvasViewport.InteractionSurface);return true;
                }
                var node=path.Nodes.OrderBy(n=>n.Position.DistanceTo(point)).First();
                if(node.Position.DistanceTo(point)<=radius)
                {
                    _glassBoundary=boundary.Id;_glassDraft=path;_glassBeforeDrag=shape.VisualStyle.StainedGlass;
                    _glassNodes=new(path,_editingPreferences.LineAngularConstraint);_glassNodes.Select(node.Id,false);_glassNodes.BeginDrag(point);
                    _glassPointer=e.Pointer;e.Pointer.Capture(CanvasViewport.InteractionSurface);RedrawShapes();return true;
                }
                if(ShapeHitTester.HitTest(path,point,radius))
                {
                    _glassBoundary=boundary.Id;_glassDraft=path;_glassNodes=null;
                    if(e.ClickCount==2)
                    {
                        var closest=path.Segments.Select(s=>
                        {
                            var a=path.Nodes.First(n=>n.Id==s.StartNodeId).Position;var b=path.Nodes.First(n=>n.Id==s.EndNodeId).Position;
                            var t=s is PathCubicBezierSegment c?CubicBezierGeometry.FindClosestParameter(a,c.Control1,c.Control2,b,point):Math.Clamp(((point.X-a.X)*(b.X-a.X)+(point.Y-a.Y)*(b.Y-a.Y))/Math.Pow(a.DistanceTo(b),2),0,1);
                            var p=s is PathCubicBezierSegment cubic?CubicBezierGeometry.Evaluate(a,cubic.Control1,cubic.Control2,b,t):new WPoint(a.X+(b.X-a.X)*t,a.Y+(b.Y-a.Y)*t);
                            return (Segment:s,T:t,Distance:p.DistanceTo(point));
                        }).MinBy(x=>x.Distance);
                        if(closest.T>1e-6&&closest.T<1-1e-6){path.InsertNode(closest.Segment.Id,closest.T);CommitGlassDraft();}
                    }
                    RedrawShapes();return true;
                }
            }
        }
        _glassCreation??=new(_editingPreferences.LineAngularConstraint);
        point=ResolveGlassPoint(point).Position;
        if(fill.HitTest(point)==null&&_glassGuide==null)return true;
        _glassDrawingArmed=false;
        var actual=_glassCreation.BeginGesture(point,e.KeyModifiers.HasFlag(KeyModifiers.Shift),_isSnapEnabled&&_glassGuide.HasValue);
        ShowGlassPrecision(actual,_glassCreation.Points.Count>0?TransformationFeedback.Direction(_glassCreation.Points[^1],actual,false):null);
        _glassPointer=e.Pointer;e.Pointer.Capture(CanvasViewport.InteractionSurface);return true;
    }
    private bool MoveGlass(PointerEventArgs e)
    {
        if(GlassShape() is not {VisualStyle.StainedGlass:not null} shape)return true;
        var fill=GlassWorldFill(shape);
        var point=GlassPoint(e,false);
        if(_glassPainting)
        {
            if(_glassPaint.Move(fill,point))CanvasViewport.RefreshPaintOverlay();return true;
        }
        if(_glassHandles?.IsDragging==true)
        {
            _glassHandles.ApplyControlDrag(point,e.KeyModifiers.HasFlag(KeyModifiers.Shift));
            ClearGlassPrecision();RedrawShapes();CanvasViewport.SetTransformationFeedback(_glassHandles.AngleFeedback);return true;
        }
        else if(_glassNodes?.IsDragging==true)
        {
            _glassNodes.ApplyDrag(point,e.KeyModifiers.HasFlag(KeyModifiers.Shift),null,null,0,resolvePosition:ResolveGlassPoint);
            point=_glassDraft!.Nodes.Single(n=>n.Id==_glassNodes.PrimaryDragNodeId).Position;
        }
        else
        {
            if(_glassCreation?.IsGestureActive!=true)point=ResolveGlassPoint(point).Position;
            point=_glassCreation?.UpdatePreview(point,e.KeyModifiers.HasFlag(KeyModifiers.Shift),_isSnapEnabled&&_glassGuide.HasValue)??point;
        }
        var direction=_glassNodes?.AngleFeedback ?? (_glassCreation?.Points.Count>0
            ? TransformationFeedback.Direction(_glassCreation.Points[^1],point,false):null);
        RedrawShapes();ShowGlassPrecision(point,direction);return true;
    }
    private bool ReleaseGlass(PointerReleasedEventArgs e)
    {
        if(_glassNodes?.IsDragging==true || _glassHandles?.IsDragging==true)
        {_glassNodes?.EndDrag();_glassHandles?.EndControlDrag();CommitGlassDraft();_glassBeforeDrag=null;}
        else if(_glassCreation?.IsGestureActive==true)
        {
            _glassCreation.CommitGesture(_glassKind=="Bézier"?3/CanvasViewport.ViewportState.EffectivePixelsPerMillimeter:double.MaxValue);
            if(_glassKind=="Droite"&&_glassCreation.Points.Count==2)FinishGlassBoundary();
        }
        _glassPointer=null;e.Pointer.Capture(null);ClearGlassPrecision();RedrawShapes();return true;
    }
    private void FinishGlassBoundary()
    {
        if(GlassShape() is not {VisualStyle.StainedGlass:{ } fill} shape||_glassCreation?.Build(false) is not { } path)return;
        try
        {
            var boundary=GlassNativeBoundary(shape,StainedGlassPath.FromPath(path));
            var next=StainedGlassGeometry.Calculate(shape,fill.Boundaries.Append(boundary),fill);
            ApplyGlass(shape,next,"Ajouter une séparation — Vitrail");_glassCreation=null;_glassBoundary=boundary.Id;_glassDraft=null;
        }
        catch(Exception e) when(e is InvalidOperationException or ArgumentException or BooleanGeometryException){_glassDiagnostic=e.Message;RefreshGlass();}
        RedrawShapes();
    }
    private void CommitGlassDraft()
    {
        if(GlassShape() is not {VisualStyle.StainedGlass:{ } fill} shape||_glassDraft==null||_glassBoundary==null)return;
        if(_glassBeforeDrag!=null&&!ReferenceEquals(_glassBeforeDrag,fill)){CancelGlassInteraction();RefreshGlass();return;}
        try
        {
            var boundary=GlassNativeBoundary(shape,StainedGlassPath.FromPath(_glassDraft,_glassBoundary));
            var old=fill.Boundaries.FirstOrDefault(b=>b.Id==boundary.Id);
            if(old!=null&&old.Nodes.SequenceEqual(boundary.Nodes)&&old.Segments.SequenceEqual(boundary.Segments))return;
            var next=StainedGlassGeometry.Calculate(shape,fill.Boundaries.Select(b=>b.Id==boundary.Id?boundary:b),fill);
            ApplyGlass(shape,next,"Modifier une séparation — Vitrail");
        }
        catch(Exception e) when(e is InvalidOperationException or ArgumentException or BooleanGeometryException)
        {_glassDraft=null;_glassNodes=null;_glassHandles=null;_glassDiagnostic=e.Message;RefreshGlass();RedrawShapes();}
    }
    private void DeleteGlassBoundary()
    {
        if(GlassShape() is not {VisualStyle.StainedGlass:{ } fill} shape||_glassBoundary==null)return;
        try{var next=StainedGlassGeometry.Calculate(shape,fill.Boundaries.Where(b=>b.Id!=_glassBoundary),fill);CancelGlassInteraction();ApplyGlass(shape,next,"Supprimer une séparation — Vitrail");}
        catch(Exception e) when(e is InvalidOperationException or ArgumentException or BooleanGeometryException){_glassDiagnostic=e.Message;RefreshGlass();}
    }
    private void DeleteGlassNode()
    {
        if(_glassNodes==null)return;
        var result=_glassNodes.DeleteSelectedWithResult();
        if(result.Removed)CommitGlassDraft();else{_glassDiagnostic="Ce nœud ne peut pas être supprimé sans altérer la séparation. Vous pouvez supprimer la séparation entière.";RefreshGlass();}
    }
    private bool GlassKey(KeyEventArgs e)
    {
        if(_colorTool!=ColorTool.StainedGlass||e.Source is TextBox)return false;
        if(e.Key==Key.Enter){FinishGlassBoundary();e.Handled=true;return true;}
        if(e.Key==Key.Delete){if(_glassNodes?.SelectedNodeIds.Count>0)DeleteGlassNode();else DeleteGlassBoundary();e.Handled=true;return true;}
        return false;
    }
    private static PathGeometry GlassGeometry(System.Collections.Generic.IEnumerable<StainedGlassPath> contours)
    {
        var geometry=new PathGeometry{FillRule=FillRule.NonZero};
        foreach(var contour in contours)geometry.Figures!.Add(CreatePathFigure(contour.ToPath()));return geometry;
    }
    private Control CreateGlassControl(IShape shape,StainedGlassFill fill)
    {
        var canvas=new Canvas{Opacity=ShapeVisualOpacity(shape,_selectionPreview.Contains(shape)),Tag=shape,IsHitTestVisible=false};
        RenderOptions.SetRequiresFullOpacityHandling(canvas,true);
        foreach(var region in fill.Regions)canvas.Children.Add(new Avalonia.Controls.Shapes.Path{Data=GlassGeometry(region.Contours),Fill=GlassBrush(region.Color)});
        canvas.Children.Add(new Avalonia.Controls.Shapes.Path{Data=GlassGeometry(fill.Outline),Stroke=ShapeStrokeBrush(shape),StrokeThickness=shape.VisualStyle.Stroke.Width});
        return canvas;
    }
    private static IBrush GlassBrush(VectorColor c)=>new SolidColorBrush(Color.FromArgb(c.A,c.R,c.G,c.B));
    private Control CreateComposedMasterControl(VectorMasterShape master)
    {
        var canvas = new Canvas { Opacity = ShapeVisualOpacity(master, _selectionPreview.Contains(master)), Tag = master, IsHitTestVisible = false };
        RenderOptions.SetRequiresFullOpacityHandling(canvas,true);
        foreach (var region in master.Appearance)
        {
            var projected = VectorMasterShape.CopyPath(region);
            projected.VisualStyle.FillEnabled &= master.VisualStyle.FillEnabled;
            if (CreateShapeControl(projected) is { } visual) canvas.Children.Add(visual);
        }
        canvas.Children.Add(new Avalonia.Controls.Shapes.Path
        {
            Data = GlassGeometry(ContourGeometry.Contours(master.Geometry).Select(p => StainedGlassPath.FromPath(p))),
            Stroke = ShapeStrokeBrush(master), StrokeThickness = master.VisualStyle.Stroke.Width
        });
        return canvas;
    }
    private void DrawStainedGlassOverlay()
    {
        RefreshGlassCommands();
        if(_colorTool!=ColorTool.StainedGlass||GlassShape() is not {VisualStyle.FillEnabled:true,VisualStyle.StainedGlass:{ } fill})return;
        fill=GlassWorldFill(GlassShape()!);
        var canvas=CanvasViewport.InteractionOverlayCanvas;var scale=CanvasViewport.ViewportState.EffectivePixelsPerMillimeter;
        var origin=CanvasViewport.ViewportState.WorldToScreen(default);
        void Path(System.Collections.Generic.IEnumerable<StainedGlassPath> contours,IBrush? brush,IBrush? stroke,double width)
        {
            var geometry=GlassGeometry(contours);geometry.Transform=new MatrixTransform(new Matrix(scale,0,0,scale,origin.X,origin.Y));
            canvas.Children.Add(new Avalonia.Controls.Shapes.Path{Data=geometry,Fill=brush,Stroke=stroke,StrokeThickness=width,IsHitTestVisible=false});
        }
        void Dot(WPoint p,IBrush brush,double size=8)
        {
            var s=CanvasViewport.ViewportState.WorldToScreen(new Avalonia.Point(p.X,p.Y));
            var dot=new Avalonia.Controls.Shapes.Ellipse{Width=size,Height=size,Fill=brush,Stroke=Brushes.Orange,StrokeThickness=2,IsHitTestVisible=false};
            Canvas.SetLeft(dot,s.X-size/2);Canvas.SetTop(dot,s.Y-size/2);canvas.Children.Add(dot);
        }
        var invalid=fill.NonClosingBoundaryIds;
        if(_glassPainting)
        {
            foreach(var boundary in StainedGlassEditingOverlay.VisibleBoundaries(fill,true,true))
            {
                Path(new[]{boundary},null,new SolidColorBrush(Colors.White,.6),3);
                Path(new[]{boundary},null,invalid.Contains(boundary.Id)?Brushes.Red:new SolidColorBrush(Colors.Black,.55),1);
            }
            if(fill.Regions.FirstOrDefault(r=>r.Id==fill.ActiveRegionId) is { } active)Path(active.Contours,null,Brushes.Orange,2);
            if(fill.Regions.FirstOrDefault(r=>r.Id==_glassPaint.HoveredRegionId) is { } hovered)Path(hovered.Contours,GlassBrush(_glassPaint.Color with{A=100}),Brushes.Orange,1);
            return;
        }
        foreach(var boundary in StainedGlassEditingOverlay.VisibleBoundaries(fill,true,false))
        {
            var shown=boundary.Id==_glassBoundary&&_glassDraft!=null?StainedGlassPath.FromPath(_glassDraft,boundary.Id):boundary;
            Path(new[]{shown},null,Brushes.Black,4);
            Path(new[]{shown},null,invalid.Contains(boundary.Id)?Brushes.Red:boundary.Id==_glassBoundary?Brushes.Orange:Brushes.White,2);
            foreach(var n in shown.Nodes)Dot(n.Position,Brushes.White);
            if(boundary.Id==_glassBoundary)foreach(var s in shown.Segments.Where(s=>s.Kind==PathSegmentKind.CubicBezier))
            {
                foreach(var pair in new[]{(shown.Nodes.First(n=>n.Id==s.Start).Position,s.Control1),(shown.Nodes.First(n=>n.Id==s.End).Position,s.Control2)})
                {
                    var a=CanvasViewport.ViewportState.WorldToScreen(new(pair.Item1.X,pair.Item1.Y));var b=CanvasViewport.ViewportState.WorldToScreen(new(pair.Item2.X,pair.Item2.Y));
                    canvas.Children.Add(new Avalonia.Controls.Shapes.Line{StartPoint=a,EndPoint=b,Stroke=Brushes.DodgerBlue,StrokeThickness=1,IsHitTestVisible=false});
                }
                Dot(s.Control1,Brushes.DodgerBlue,7);Dot(s.Control2,Brushes.DodgerBlue,7);
            }
        }
        foreach(var endpoint in fill.OpenEndpoints)Dot(endpoint,Brushes.Red,10);
        if(_glassCreation!=null)
        {
            if(_glassCreation.Build(false) is { } draft)Path(new[]{StainedGlassPath.FromPath(draft)},null,Brushes.Orange,2);
            var preview=_glassCreation.PreviewSegmentPoints();
            if(preview.Count<2&&_glassCreation.Points.Count>0&&_glassCreation.PreviewPoint is { } p)preview=new[]{_glassCreation.Points[^1],p};
            if(preview.Count>=2)Path(new[]{StainedGlassPath.FromPath(new PathShape(preview,false))},null,Brushes.Orange,1);
            foreach(var nodePoint in _glassCreation.Points)Dot(nodePoint,Brushes.White);
        }
    }
}
