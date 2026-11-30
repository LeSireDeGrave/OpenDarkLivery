// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Views;
using WorldPoint=OpenDarkLivery.Candidate.Core.Point;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private enum ColorTool { None, Eyedropper, Gradient, StainedGlass }
    private ColorTool _colorTool;
    private GradientDragSession? _gradientDrag;
    private IPointer? _gradientPointer;
    private Cursor? _colorCursor;
    private void StartColorTool(ColorTool tool)
    {
        if(!ShellCanTransform() || _pathCreation!=null || _inlineTextEditor!=null)return;
        EndMeasurement();
        EndColorTool();_colorTool=tool;
        _colorsPanel?.SetActiveTools(tool==ColorTool.Eyedropper,tool==ColorTool.Gradient);
        CanvasViewport.InteractionSurface.Cursor=_colorCursor??=new Cursor(StandardCursorType.Cross);
        ToolTip.SetTip(CanvasViewport.InteractionSurface,tool==ColorTool.StainedGlass?"Mode Vitrail — Séparer / Colorier · Entrée termine une séparation · Échap pour quitter":tool==ColorTool.Eyedropper?"Pipette — cible : "+(_colorsPanel?.Target==PaletteTarget.Stop?"Stop actif":_colorsPanel?.Target==PaletteTarget.Stroke?"Contour":"Remplissage")+" · Échap pour quitter":"Dégradé — déplacer les poignées / stops · Échap pour quitter");
        CanvasViewport.InteractionSurface.Focus();UpdateShellContext();RedrawShapes();
        if(tool==ColorTool.StainedGlass)RefreshSmartCutAvailability();
    }
    private void EndColorTool()
    {
        _paintEyedropper = false;
        var wasGlass=_colorTool==ColorTool.StainedGlass;
        CancelGlassInteraction();
        _gradientDrag?.Cancel();_gradientDrag=null;var pointer=_gradientPointer;_gradientPointer=null;pointer?.Capture(null);
        _colorTool=ColorTool.None;CanvasViewport.InteractionSurface.Cursor=new Cursor(StandardCursorType.Arrow);ToolTip.SetTip(CanvasViewport.InteractionSurface,null);
        _colorsPanel?.SetActiveTools(false,false);
        RefreshGlass();
        if(wasGlass)RefreshSmartCutAvailability();
        if(_shellReady)MainToolBar.Refresh();
    }
    private IShape? GradientShape()=>_viewModel!=null && _selectionService.GetSelectedShapes() is [var shape] &&
        ColorEditing.CanEdit(_viewModel.Document,shape) && shape.VisualStyle.FillEnabled && shape.VisualStyle.FillGradient!=null?shape:null;
    private bool PressColorPointer(PointerPressedEventArgs e)
    {
        if(_colorTool==ColorTool.None || _viewModel==null)return false;
        if(!e.GetCurrentPoint(CanvasViewport.InteractionSurface).Properties.IsLeftButtonPressed)return false;
        var screen=e.GetPosition(CanvasViewport.InteractionSurface);var w=CanvasViewport.ViewportState.ScreenToWorld(screen);var point=new WorldPoint(w.X,w.Y);
        if(_colorTool==ColorTool.StainedGlass){e.Handled=true;return PressGlass(e);}
        if(_colorTool==ColorTool.Eyedropper)
        {
            if (_paintEyedropper)
            {
                var sample = ArtworkViewRoots().Reverse().SelectMany(root => GroupHierarchy.VisibleLeaves(root).Reverse())
                    .Where(shape => IsArtworkNodeVisible(shape) && ShapeHitTester.HitTest(shape, point, 0))
                    .Select(shape => SamplePaintColor(shape, point)).FirstOrDefault(value => value.HasValue);
                if (sample is { } paintColor)
                {
                    _paintColor!.ColorHex = paintColor.ToHex();
                    EndColorTool();
                }
                else _paintError!.Text = "Cliquez sur un pixel visible de la peinture ou de la décoration.";
                e.Handled = true;
                return true;
            }
            var source=ColorEditing.VisibleLeaves(_viewModel.Document).Reverse().FirstOrDefault(s=>ShapeHitTester.HitTest(s,point,0));
            var stroke=_colorsPanel?.Target==PaletteTarget.Stroke;
            if(source!=null && VectorColorSampler.Sample(source,point,stroke) is { } color)
            {
                if(_colorsPanel?.Target==PaletteTarget.Stop || !stroke && GlassShape()?.VisualStyle.StainedGlass!=null)_colorsPanel?.ApplyPaletteColor(color.ToHex());
                else if(ColorEditing.ApplySample(_viewModel.Document,_selectionService.GetSelectedShapes(),color,stroke))CompactColorPickerControl.RecentColors.Add(color.ToHex());
                var glass=GlassShape()?.VisualStyle.StainedGlass!=null;EndColorTool();if(glass){StartColorTool(ColorTool.StainedGlass);_glassPainting=true;} _shapeProperties?.Refresh();RefreshGlass();RedrawShapes();
            }
        }
        else if(GradientShape() is { } shape)
        {
            var paint=shape.VisualStyle.FillGradient!;
            var hit=GradientHandleMetrics.HitTest(paint,point,CanvasViewport.ViewportState.EffectivePixelsPerMillimeter);
            if(hit.HasValue) { _gradientDrag=new(shape,hit.Value);_gradientPointer=e.Pointer;e.Pointer.Capture(CanvasViewport.InteractionSurface); }
        }
        e.Handled=true;return true;
    }

    private static VectorColor? SamplePaintColor(IShape shape, WorldPoint point)
    {
        if (shape.VisualStyle.Opacity == 0) return null;
        if (shape is not ImageShape image)
            return VectorColorSampler.Sample(shape, point, false) is { A: > 0 } color ? color with { A = 255 } : null;
        if (image.AvailablePixels is not { } pixels
            || !(AffineGeometry.EffectiveTransform(image) * image.PixelPlacement).TryInverse(out var inverse)) return null;
        var uv = inverse.Apply(point);
        if (uv.X < 0 || uv.X >= 1 || uv.Y < 0 || uv.Y >= 1) return null;
        var offset = ((int)(uv.Y * pixels.Height) * pixels.Width + (int)(uv.X * pixels.Width)) * 4;
        var rgba = pixels.Rgba;
        return rgba[offset + 3] == 0 ? null : new VectorColor(rgba[offset], rgba[offset + 1], rgba[offset + 2]);
    }
    private bool MoveColorPointer(PointerEventArgs e)
    {
        if(_colorTool==ColorTool.None)return false;
        CanvasViewport.InteractionSurface.Cursor=_colorCursor;
        if(_colorTool==ColorTool.StainedGlass){e.Handled=true;return MoveGlass(e);}
        if(_gradientDrag!=null)
        {
            var world=GetWorldPointerPosition(e);
            try { _gradientDrag.Move(new(world.X,world.Y)); }
            catch(ArgumentException) { return true; } // Keep the last valid frame if the handles become degenerate.
            _shapeProperties?.Refresh();RedrawShapes();
        }
        e.Handled=true;return true;
    }
    private bool ReleaseColorPointer(PointerReleasedEventArgs e)
    {
        if(_colorTool==ColorTool.None)return false;
        if(_colorTool==ColorTool.StainedGlass){e.Handled=true;return ReleaseGlass(e);}
        if(_gradientDrag!=null && _viewModel!=null){_gradientDrag.Commit(_viewModel.Document);_gradientDrag=null;_gradientPointer=null;e.Pointer.Capture(null);_shapeProperties?.Refresh();RedrawShapes();}
        e.Handled=true;return true;
    }
    private void DrawGradientHandles()
    {
        if(_colorTool!=ColorTool.Gradient || GradientShape() is not { } shape)return;
        var paint=shape.VisualStyle.FillGradient!;var overlay=CanvasViewport.InteractionOverlayCanvas;
        Avalonia.Point Screen(WorldPoint p)=>CanvasViewport.ViewportState.WorldToScreen(new Avalonia.Point(p.X,p.Y));
        overlay.Children.Add(new Avalonia.Controls.Shapes.Line {StartPoint=Screen(paint.Origin),EndPoint=Screen(paint.End),Stroke=Brushes.Orange,StrokeThickness=2,IsHitTestVisible=false});
        void Handle(WorldPoint p,IBrush fill,double size)
        {
            var s=Screen(p);var visual=new Avalonia.Controls.Shapes.Ellipse {Width=size,Height=size,Fill=fill,Stroke=Brushes.Orange,StrokeThickness=2,IsHitTestVisible=false};
            Canvas.SetLeft(visual,s.X-size/2);Canvas.SetTop(visual,s.Y-size/2);overlay.Children.Add(visual);
        }
        foreach(var stop in paint.Stops)if(stop.Position is >0 and <1)Handle(paint.World(stop.Position),new SolidColorBrush(Color.FromArgb(stop.Color.A,stop.Color.R,stop.Color.G,stop.Color.B)),GradientHandleMetrics.StopDiameterPixels);
        Handle(paint.Origin,Brushes.White,GradientHandleMetrics.EndpointDiameterPixels);Handle(paint.End,Brushes.Black,GradientHandleMetrics.EndpointDiameterPixels);
    }
}
