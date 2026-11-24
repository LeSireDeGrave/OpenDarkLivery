// SPDX-License-Identifier: GPL-3.0-or-later
using System.Linq;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    // Below this size the ordinary retained-control path is cheaper (small
    // document reference); complex paths still use the existing geometry policy.
    private const int CommonTranslationSelectionSize=64;
    private Avalonia.Controls.Shapes.Rectangle? _denseDragFrame;
    private TranslateTransform? _denseDragOffset;
    private TranslateTransform? _denseDragCompensation;
    private TransformGroup? _denseDragCanvasTranslation;
    private ITransform? _denseDragCanvasTransform;
    private ITransform?[] _denseDragOriginalTransforms=System.Array.Empty<ITransform?>();
    private Control[] _denseDragVisuals=System.Array.Empty<Control>();
    private ShapeSnapService.TranslationSources? _denseDragSources;
    private ShapeBounds _denseDragInitialBounds;
    internal bool DenseDragActive=>(_denseDragFrame!=null||_denseDragOffset!=null)&&_groupDrag.IsActive;
    private bool CanFinishDenseTranslation=>_denseDragOffset!=null&&
        !_booleanActive&&!_contourActive&&!_symmetryActive&&_pathNodeEditing==null&&_inlineTextEditor==null;
    private void BeginDenseDrag()
    {
        using var performance=InteractionPerformance.Measure("DenseDrag.Begin");
        if(!_groupDrag.IsActive)return;
        var independentSelection=_groupDrag.DragShapes.Count>1&&!_groupDrag.DragShapes.Any(s=>s is IGroupShape);
        var complex=VectorizationComplexity.NeedsFluidDrag(_groupDrag.DragShapes);
        if(!(independentSelection&&_groupDrag.DragShapes.Count>=CommonTranslationSelectionSize)&&!complex)return;
        var retain=CanRetainTranslationVisuals(allowImages:independentSelection);
        if(!retain&&!complex)return;
        _denseDragInitialBounds=_groupDrag.CurrentBounds;
        _denseDragSources=new(ShapeSnapAnchorProvider.GetAnchors(_groupDrag.DragShapes),_denseDragInitialBounds);
        var roots=_groupDrag.DragShapes.ToHashSet();
        bool Selected(IShape shape)
        {for(IShape? current=shape;current!=null;current=AffineGeometry.Parent(current))if(roots.Contains(current))return true;return false;}
        var retained=DrawingCanvas.Children.Where(c=>c.Tag is IShape shape&&Selected(shape)).ToArray();
        if(retained.Length>0&&retain)
        {
            _denseDragOffset=new TranslateTransform();
            var moving=retained.ToHashSet();var stationary=DrawingCanvas.Children.Where(c=>!moving.Contains(c)).ToArray();
            // Reuse the existing affine canvas and retained control transforms.
            // Transform the smaller side: selected controls, or the canvas with
            // inverse offsets on stationary controls. No reparenting or Z change.
            var offset=_denseDragOffset;
            if(stationary.Length<retained.Length)
            {
                _denseDragCanvasTransform=DrawingCanvas.RenderTransform;
                _denseDragCanvasTranslation=new TransformGroup();
                _denseDragCanvasTranslation.Children.Add(_denseDragOffset);
                _denseDragCanvasTranslation.Children.Add(new MatrixTransform(_denseDragCanvasTransform?.Value??Avalonia.Matrix.Identity));
                DrawingCanvas.RenderTransform=_denseDragCanvasTranslation;
                _denseDragCompensation=new TranslateTransform();offset=_denseDragCompensation;
                _denseDragVisuals=stationary;
            }
            else _denseDragVisuals=retained;
            _denseDragOriginalTransforms=_denseDragVisuals.Select(c=>AddTranslationVisualOffset(c,offset)).ToArray();
            if(independentSelection)_groupDrag.DeferTranslation();
            CanvasViewport.SetTransformationSelection(System.Array.Empty<IShape>(),null);
            UpdateDenseDrag();
            return;
        }
        _denseDragVisuals=DrawingCanvas.Children.SelectMany(c=>c.GetVisualDescendants().OfType<Control>().Prepend(c))
            .Where(c=>c.IsVisible&&c.Tag is IShape shape&&Selected(shape)).ToArray();
        var top=_denseDragVisuals.FirstOrDefault(c=>DrawingCanvas.Children.Contains(c));
        var index=top==null?DrawingCanvas.Children.Count:DrawingCanvas.Children.IndexOf(top);
        foreach(var visual in _denseDragVisuals)visual.IsVisible=false;
        _denseDragFrame=new(){Name="DenseDragFrame",IsHitTestVisible=false,Stroke=Brushes.DodgerBlue,
            Fill=new SolidColorBrush(Color.FromArgb(20,30,144,255)),StrokeThickness=1/CanvasViewport.ViewportState.EffectivePixelsPerMillimeter};
        DrawingCanvas.Children.Insert(index,_denseDragFrame);
        CanvasViewport.SetTransformationSelection(System.Array.Empty<IShape>(),null);
        UpdateDenseDrag();
    }
    private void UpdateDenseDrag()
    {
        if(_denseDragFrame==null&&_denseDragOffset==null)return;
        using var timing=InteractionPerformance.Measure("DenseDrag.Frame");
        var b=_groupDrag.CurrentBounds;
        if(_denseDragOffset!=null)
        {
            _denseDragOffset.X=b.MinX-_denseDragInitialBounds.MinX;
            _denseDragOffset.Y=b.MinY-_denseDragInitialBounds.MinY;
            if(_denseDragCompensation!=null)
            {
                _denseDragCompensation.X=-_denseDragOffset.X;
                _denseDragCompensation.Y=-_denseDragOffset.Y;
            }
            InteractionPerformance.Count("DenseDrag.RetainedFrames");
            InteractionPerformance.Count("DenseDrag.OffsetControls",_denseDragVisuals.Length);
        }
        if(_denseDragFrame!=null)
        {
            Canvas.SetLeft(_denseDragFrame,b.MinX);Canvas.SetTop(_denseDragFrame,b.MinY);
            _denseDragFrame.Width=b.Width;_denseDragFrame.Height=b.Height;
        }
        // Bounds follow the controller's common delta. Independent retained
        // objects publish their exact matrices once at the gesture boundary.
        CanvasViewport.SetContextualInteraction(new(OpenDarkLivery.Candidate.Viewport.ContextualInteractionKind.GroupMove,b));
        InteractionPerformance.Count("DenseDrag.Frames");
    }
    private void EndDenseDrag(bool redraw=true)
    {
        using var performance=InteractionPerformance.Measure("DenseDrag.End");
        if(_denseDragFrame==null&&_denseDragOffset==null)return;
        ClearDenseDragVisuals();
        if(redraw)RedrawShapes();
    }
    private void ClearDenseDragVisuals()
    {
        ClearDragGuideReferences();
        if(_denseDragOffset!=null)
        {
            for(var i=0;i<_denseDragVisuals.Length;i++)_denseDragVisuals[i].RenderTransform=_denseDragOriginalTransforms[i];
            if(_denseDragCanvasTranslation!=null&&ReferenceEquals(DrawingCanvas.RenderTransform,_denseDragCanvasTranslation))
                DrawingCanvas.RenderTransform=_denseDragCanvasTransform;
            _denseDragOriginalTransforms=System.Array.Empty<ITransform?>();
            _denseDragCanvasTransform=null;
            _denseDragCanvasTranslation=null;
            _denseDragCompensation=null;
            _denseDragOffset=null;
        }
        else foreach(var visual in _denseDragVisuals)visual.IsVisible=true;
        _denseDragVisuals=System.Array.Empty<Control>();
        _denseDragSources=null;
        if(_denseDragFrame!=null)DrawingCanvas.Children.Remove(_denseDragFrame);
        _denseDragFrame=null;
    }
    private void RefreshDenseDragViewportTransform()
    {
        if(_denseDragCanvasTranslation==null||ReferenceEquals(DrawingCanvas.RenderTransform,_denseDragCanvasTranslation))return;
        // Zoom/pan publishes a new canonical viewport matrix during capture.
        // Keep it as the base instead of restoring a stale pre-gesture zoom.
        _denseDragCanvasTransform=DrawingCanvas.RenderTransform;
        _denseDragCanvasTranslation.Children[1]=new MatrixTransform(_denseDragCanvasTransform?.Value??Avalonia.Matrix.Identity);
        DrawingCanvas.RenderTransform=_denseDragCanvasTranslation;
    }
}
