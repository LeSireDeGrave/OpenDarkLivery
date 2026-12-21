// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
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
    private bool CanSampleColor()=>_viewModel!=null && !IsFinalArtworkPreview && !HasWorkOperation &&
        !_symmetryActive && !_booleanActive && !_contourActive && _pathCreation==null && _inlineTextEditor==null;

    internal VectorColor? SampleComposite(WorldPoint point,int radius=0,bool activeOnly=false)
    {
        if(_viewModel?.Document is not Document doc)return null;
        var page=doc.PageBounds;
        if(page.Width<=0 || page.Height<=0)return null;
        var width=doc.Livery?.Width??Math.Max(1,(int)Math.Round(page.Width*96/25.4));
        var height=doc.Livery?.Height??Math.Max(1,(int)Math.Round(page.Height*96/25.4));
        var x=(int)Math.Floor((point.X-page.MinX)*width/page.Width);
        var y=(int)Math.Floor((point.Y-page.MinY)*height/page.Height);
        if(x<0||y<0||x>=width||y>=height)return null;
        radius=Math.Clamp(radius,0,5);
        var left=Math.Max(0,x-radius);
        var top=Math.Max(0,y-radius);
        var area=new Avalonia.PixelRect(left,top,Math.Min(width,x+radius+1)-left,Math.Min(height,y+radius+1)-top);
        var pixel=doc.Livery is { } project
            ? CaptureLiveryPaint(doc,project,null,width,height,preserveAlpha:true,applyUvPadding:false,
                previewLayer:activeOnly ? doc.ActiveLayerId : null,
                matchWorkingVisibility:true,previewArea:area)
            : RasterExportScene.Capture(doc,activeOnly?RasterExportScope.Layer:RasterExportScope.Document,[],doc.ActiveLayerId,
                CreateShapeControl,frameBounds:page,includeLayer:layer=>layer.IsVisible,respectLayerVisibility:false)
                .ReadTexturePixels(width,height,area).CopyRgba();
        if(pixel.Length==4)return new VectorColor(pixel[0],pixel[1],pixel[2],pixel[3]);
        // Weight straight RGB by coverage so transparent neighbours do not darken an edge.
        int r=0,g=0,b=0,a=0;
        for(int i=0;i<pixel.Length;i+=4)
        {
            int alpha=pixel[i+3];
            r+=pixel[i]*alpha;g+=pixel[i+1]*alpha;b+=pixel[i+2]*alpha;a+=alpha;
        }
        int count=pixel.Length/4;
        return a==0 ? new VectorColor(0,0,0,0)
            : new VectorColor((byte)((r+a/2)/a),(byte)((g+a/2)/a),(byte)((b+a/2)/a),(byte)((a+count/2)/count));
    }
    private void StartColorTool(ColorTool tool)
    {
        if(tool==ColorTool.Eyedropper)
        {
            if(!CanSampleColor())return;
            StopRasterTool();
        }
        else if(!ShellCanTransform() || _pathCreation!=null || _inlineTextEditor!=null)return;
        EndMeasurement();
        EndColorTool();_colorTool=tool;
        if(tool==ColorTool.Eyedropper)ShowSamplePanel();
        _colorsPanel?.SetActiveTools(tool==ColorTool.Eyedropper,tool==ColorTool.Gradient);
        CanvasViewport.InteractionSurface.Cursor=_colorCursor??=new Cursor(StandardCursorType.Cross);
        ToolTip.SetTip(CanvasViewport.InteractionSurface,tool==ColorTool.StainedGlass?"Mode Vitrail — Séparer / Colorier · Entrée termine une séparation · Échap pour quitter":tool==ColorTool.Eyedropper?"Pipette — cible : "+(_colorsPanel?.Target==PaletteTarget.Stop?"Stop actif":_colorsPanel?.Target==PaletteTarget.Stroke?"Contour":"Remplissage")+" · Échap pour quitter":"Dégradé — déplacer les poignées / stops · Échap pour quitter");
        CanvasViewport.InteractionSurface.Focus();UpdateShellContext();RedrawShapes();
        if(tool==ColorTool.StainedGlass)RefreshSmartCutAvailability();
    }
    private void EndColorTool()
    {
        if(_colorTool==ColorTool.Eyedropper)HideSamplePanel();
        _sampleFill?.TrySetResult(null);
        _sampleFill = null;
        _paintEyedropper = false;
        _imageAlphaEyedropper = false;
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
    private void KeepSample(VectorColor sampled)
    {
        _previousInk=_rasterInk;
        _rasterInk=sampled;
        CompactColorPickerControl.RecentColors.Add(sampled.ToHex());
        _colorsPanel?.SetInk(sampled.ToHex());
    }
    private bool PressColorPointer(PointerPressedEventArgs e)
    {
        if(_colorTool==ColorTool.None || _viewModel==null)return false;
        if(!e.GetCurrentPoint(CanvasViewport.InteractionSurface).Properties.IsLeftButtonPressed)return false;
        var screen=e.GetPosition(CanvasViewport.InteractionSurface);var w=CanvasViewport.ViewportState.ScreenToWorld(screen);var point=new WorldPoint(w.X,w.Y);
        if(_colorTool==ColorTool.StainedGlass){e.Handled=true;return PressGlass(e);}
        if(_colorTool==ColorTool.Eyedropper)
        {
            if(SampleComposite(point,_sampleRadius,_sampleLayer) is not { } sampled){e.Handled=true;return true;}
            if (_sampleFill is {} sample)
            {
                _sampleFill = null;
                EndColorTool();
                sample.TrySetResult(sampled);
                e.Handled = true;
                return true;
            }
            KeepSample(sampled);
            if (_imageAlphaEyedropper)
            {
                EndColorTool();
                _imagePaletteViewModel?.SetColorAlpha?.Invoke(sampled.ToHex());
                e.Handled = true;
                return true;
            }
            if (_paintEyedropper)
            {
                _paintColor!.ColorHex = sampled.ToHex();
                EndColorTool();
                e.Handled = true;
                return true;
            }
            EndColorTool();
            DockShell.ShowPanel("colors");
            _colorsPanel?.Reveal(0,true);
        }
        else if(GradientShape() is { } shape)
        {
            var paint=shape.VisualStyle.FillGradient!;
            var hit=GradientHandleMetrics.HitTest(paint,point,CanvasViewport.ViewportState.EffectivePixelsPerMillimeter);
            if(hit.HasValue) { _gradientDrag=new(shape,hit.Value);_gradientPointer=e.Pointer;e.Pointer.Capture(CanvasViewport.InteractionSurface); }
        }
        e.Handled=true;return true;
    }

    private bool MoveColorPointer(PointerEventArgs e)
    {
        if(_colorTool==ColorTool.None)return false;
        CanvasViewport.InteractionSurface.Cursor=_colorCursor;
        if(_colorTool==ColorTool.Eyedropper)
        {
            var world=GetWorldPointerPosition(e);
            QueueSample(new(world.X,world.Y));
        }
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
