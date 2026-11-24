// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using Avalonia.Markup.Xaml.MarkupExtensions;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private ContourPreviewSession? _contourSession;
    private bool _contourActive, _contourBusy, _contourRepair;
    private IShape? _contourSource, _contourSourcePreview, _contourResult;
    private RepairResult? _repairResult;
    private OffsetOptions? _shownOffsetOptions;
    private RepairOptions? _shownRepairOptions;
    private CancellationTokenSource? _contourCancellation;
    private int _contourGeneration;
    private void InitializeContourTools()
    {
        CanvasViewport.ObserveContourToolInputs();
        CanvasViewport.ContourToolRequested=BeginContourTool;
        CanvasViewport.ContourOptionsChanged=RefreshContourTool;
        CanvasViewport.ContourCancelRequested=CancelContourTool;
        CanvasViewport.ContourApplyRequested=ApplyContourTool;
        CanvasViewport.ContourSelectSourceRequested=()=>
        {
            var source=_contourSource; CancelContourTool();
            if (source!=null) { SelectHistoryShapes(new[]{source}); UpdateSelectionUI(); RedrawShapes(); }
        };
    }
    private void BeginContourTool(bool repair)
    {
        EndColorTool();
        if (_symmetryActive) CancelSymmetry();
        if (_viewModel==null || _selectionService.GetSelectedShapes() is not [var source] || IsFinalizedVectorComposition(source)) return;
        if (_pathNodeEditing != null) ExitPathEditing();
        CancelBooleanPreview(); CancelContourTool();
        _contourActive=true; _contourRepair=repair; _contourSource=source;
        CanvasViewport.ShowContourTool(repair,source.Name);
        try { _contourSession=new ContourPreviewSession(_viewModel.Document,source,repair); RefreshContourTool(); }
        catch (ContourToolException e) { CanvasViewport.SetContourToolStatus(e.Message,false,selectConcerned:true); RedrawShapes(); }
    }
    private async void RefreshContourTool()
    {
        var session=_contourSession; if (!_contourActive || session==null) return;
        var generation=++_contourGeneration;
        _contourCancellation?.Cancel(); _contourCancellation?.Dispose(); _contourCancellation=new();
        var token=_contourCancellation.Token; _contourBusy=true; _contourResult=null; _repairResult=null;
        CanvasViewport.SetContourToolStatus("Calcul de la prévisualisation…",false); RedrawShapes();
        try
        {
            // Coalesce rapid typing without adding an explicit preview step.
            var offset=_contourRepair?null:CanvasViewport.ReadOffsetOptions();
            var repair=_contourRepair?CanvasViewport.ReadRepairOptions():null;
            await Task.Delay(100,token);
            if (session.IsRepair)
            {
                var result=await Task.Run(()=>session.Repair(repair!,token),token);
                if (generation!=_contourGeneration || !session.IsCurrent()) return;
                _repairResult=result; _contourResult=result.CanApply?result.Shape:null;
                _contourSourcePreview=ContourGeometry.PathCopy((ITypedPathShape)session.Source); _shownRepairOptions=repair;
                CanvasViewport.SetContourToolStatus(result.Message,result.CanApply,string.Join("\n",result.Anomalies.Select(a=>$"Contour {a.Contour+1} : {a.Description}")));
            }
            else
            {
                var converter=new TextToPathConverter(_userFontLibrary);
                var result=await Task.Run(()=>session.Offset(offset!,converter.Convert,token),token);
                if (generation!=_contourGeneration || !session.IsCurrent()) return;
                _contourResult=result.Shape; _contourSourcePreview=result.SourcePreview; _shownOffsetOptions=offset;
                CanvasViewport.SetContourToolStatus(result.Message,result.CanApply);
            }
            _contourBusy=false; RedrawShapes();
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is ContourToolException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            if (generation!=_contourGeneration) return;
            _contourBusy=false;
            CanvasViewport.SetContourToolStatus(e is ContourToolException?e.Message:"La géométrie ne peut pas être prévisualisée.",false,selectConcerned:true);
            RedrawShapes();
        }
    }
    private void CancelContourTool()
    {
        ++_contourGeneration; _contourCancellation?.Cancel(); _contourCancellation?.Dispose(); _contourCancellation=null;
        _contourSession?.Cancel(); _contourSession=null; _contourActive=false; _contourBusy=false;
        _contourSource=null; _contourSourcePreview=null; _contourResult=null; _repairResult=null;
        CanvasViewport.HideContourTool(); RedrawShapes();
    }
    private void RefreshContourSources()
    {
        if (_contourSession==null || _contourSession.IsCurrent() || _viewModel==null || _contourSource==null) return;
        _contourSession.Cancel(); _contourSession=null; ++_contourGeneration; _contourCancellation?.Cancel();
        _contourResult=null; _contourSourcePreview=null; _repairResult=null;
        try { _contourSession=new ContourPreviewSession(_viewModel.Document,_contourSource,_contourRepair); RefreshContourTool(); }
        catch (ContourToolException e) { CanvasViewport.SetContourToolStatus(e.Message,false,selectConcerned:true); }
    }
    private void ApplyContourTool()
    {
        var session=_contourSession; if (_contourBusy || session==null || _contourResult==null || OperationPaletteDecisionPending) return;
        try
        {
            if (session.IsRepair && CanvasViewport.ReadRepairOptions()!=_shownRepairOptions || !session.IsRepair && CanvasViewport.ReadOffsetOptions()!=_shownOffsetOptions)
            { RefreshContourTool(); return; }
            _contourSession=null; _contourActive=false; _contourResult=null; _repairResult=null; _contourSourcePreview=null;
            CanvasViewport.HideContourTool();
            if (session.IsRepair) session.ApplyRepair(_shownRepairOptions!,SelectHistoryShapes);
            else session.ApplyOffset(_shownOffsetOptions!,SelectHistoryShapes);
            RefreshAfterHistory();
        }
        catch (ContourToolException e) { _contourActive=true; CanvasViewport.ShowContourTool(_contourRepair,session.Source.Name); CanvasViewport.SetContourToolStatus(e.Message,false); }
    }
    private void DrawContourToolPreview()
    {
        if (!_contourActive) return;
        var zoom=CanvasViewport.ViewportState.EffectivePixelsPerMillimeter;
        void Draw(IShape? shape,string resource,bool fill)
        {
            if (shape is not ITypedPathShape path) return;
            var geometry=new PathGeometry { FillRule=FillRule.NonZero };
            foreach (var contour in ContourGeometry.Contours(path))
            {
                if (!contour.Nodes.Any(n => n.CornerRadius > 0)) geometry.Figures!.Add(CreatePathFigure(contour));
                else
                {
                    var points = ContourGeometry.Flatten(contour, OffsetGeometry.CurveToleranceMm);
                    var figure = new PathFigure { StartPoint = new Avalonia.Point(points[0].X, points[0].Y), IsClosed = contour.IsClosed };
                    foreach (var point in points.Skip(1)) figure.Segments!.Add(new LineSegment { Point = new Avalonia.Point(point.X, point.Y) });
                    geometry.Figures!.Add(figure);
                }
            }
            if (fill && path.IsClosed)
            {
                var area=new Avalonia.Controls.Shapes.Path { Data=geometry,Opacity=.18,IsHitTestVisible=false };
                area.Bind(Shape.FillProperty,new DynamicResourceExtension(resource)); DrawingCanvas.Children.Add(area);
            }
            var line=new Avalonia.Controls.Shapes.Path { Data=geometry,StrokeThickness=(fill?2:4)/zoom,IsHitTestVisible=false };
            line.Bind(Shape.StrokeProperty,new DynamicResourceExtension(resource)); DrawingCanvas.Children.Add(line);
        }
        Draw(_contourSourcePreview,"GuideBrush",false); Draw(_contourResult,"AccentBrush",true);
        if (_repairResult!=null) foreach (var anomaly in _repairResult.Anomalies)
        {
            var marker=new Ellipse { Width=10/zoom,Height=10/zoom,StrokeThickness=1.5/zoom,IsHitTestVisible=false };
            marker.Bind(Shape.StrokeProperty,new DynamicResourceExtension("DangerBrush"));
            Canvas.SetLeft(marker,anomaly.Location.X-5/zoom); Canvas.SetTop(marker,anomaly.Location.Y-5/zoom); DrawingCanvas.Children.Add(marker);
        }
    }
}
