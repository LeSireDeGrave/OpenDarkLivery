// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Services;
using OpenDarkLivery.Candidate.Views;
using WorldPoint = OpenDarkLivery.Candidate.Core.Point;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private bool _symmetryActive, _symmetryChangingType;
    private SymmetryPreviewSession? _symmetrySession;
    private DocumentSelectionSnapshot? _symmetryPreviousSelection;
    private ITypedPathShape? _symmetryResult;
    private CancellationTokenSource? _symmetryCancellation;
    private int _symmetryGeneration;
    private WorldPoint? _symmetryFirst, _symmetryLastPointer;
    private Guid? _symmetryDragNode, _symmetrySelectedNode;
    private (Guid Segment, int Control)? _symmetryDragControl;
    private SymmetryAxisDrag? _symmetryAxisDrag;
    private SymmetryPreviewSource? _symmetryAxisSource;
    private SymmetryPreviewFrame? _symmetryFrame;
    private IPointer? _symmetryPointer;
    private Cursor? _symmetryVerticalCursor,_symmetryHorizontalCursor;
    private bool _symmetryUpdatingAxis;
    private SymmetryValidationHints _symmetryHints=SymmetryValidationHints.Empty;
    private T SymmetryControl<T>(string name) where T : Control => CanvasViewport.FindControl<T>(name)!;
    private ReflectionAxis ReadSymmetryAxis()
    {
        var input = SymmetryControl<NumericUpDown>("SymmetryPosition");
        if (!decimal.TryParse(input.Text, out var number) || number != input.Value || number < input.Minimum || number > input.Maximum)
            throw new ContourToolException("Saisissez une position d’axe valide en millimètres.");
        return SymmetryControl<ComboBox>("SymmetryAxis").SelectedIndex == 0 ? ReflectionAxis.Vertical((double)number) : ReflectionAxis.Horizontal((double)number);
    }
    private void InitializeSymmetry()
    {
        SymmetryControl<ComboBox>("SymmetryAxis").SelectionChanged += (_, _) => RefreshSymmetry();
        SymmetryControl<NumericUpDown>("SymmetryPosition").PropertyChanged += (_, e) =>
        { if (!_symmetryUpdatingAxis && (e.Property == NumericUpDown.ValueProperty || e.Property == NumericUpDown.TextProperty)) RefreshSymmetry(); };
        CanvasViewport.InteractionSurface.PointerCaptureLost+=(_,_)=> { _symmetryAxisDrag=null;_symmetryAxisSource=null;_symmetryDragNode=null;_symmetryDragControl=null;_symmetryPointer=null; };
        SymmetryControl<ComboBox>("SymmetryNodeType").SelectionChanged += (_, _) =>
        {
            if (_symmetryChangingType || _symmetrySelectedNode == null || _symmetrySession?.Half == null) return;
            _symmetrySession.Half.SetNodeType(new[] { _symmetrySelectedNode.Value }, (BezierNodeType)SymmetryControl<ComboBox>("SymmetryNodeType").SelectedIndex);
            RefreshSymmetry();
        };
        SymmetryControl<Button>("SymmetryApply").Command = UiCommands.CompleteSymmetry;
        SymmetryControl<Button>("SymmetryCancel").Command = UiCommands.CancelSymmetry;
        Closed += (_, _) => { _symmetrySession?.Cancel(); _symmetryCancellation?.Cancel(); };
    }
    private void ApplyMirror(MirrorDirection direction)
    {
        if (_viewModel == null || _symmetryActive || _contourActive || _booleanActive) return;
        EndInlineTextEditing();
        try { MirrorService.Apply(_viewModel.Document, _selectionService.GetSelectedShapes(), direction, SelectHistoryShapes); RefreshAfterHistory(); }
        catch (ContourToolException e) { _ = ShowMessage("Miroir", e.Message); }
    }
    private void BeginSymmetry(bool existing)
    {
        EndColorTool();
        if (_viewModel == null) return;
        var source = existing ? (_selectionService.GetSelectedShapes() is [var selected] ? selected as ITypedPathShape : null) : null;
        if (existing && source == null) { _ = ShowMessage("Symétrie assistée", "Sélectionnez un seul chemin pour l’utiliser comme moitié."); return; }
        EndInlineTextEditing();
        if (_pathNodeEditing != null) ExitPathEditing();
        CancelPathCreation();
        CancelBooleanPreview(); CancelContourTool(); CancelSymmetry();
        try
        {
            _symmetrySession = new SymmetryPreviewSession(_viewModel.Document, source, _groupEditPath.LastOrDefault());
            _symmetryPreviousSelection = new DocumentSelectionSnapshot(_selectionService.GetSelectedShapes());
            _symmetryActive = true;
            SymmetryControl<Border>("SymmetryBar").IsVisible = true;
            SymmetryControl<TextBlock>("SymmetryTitle").Bind(TextBlock.TextProperty,
                new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension(existing ? "Symmetry.Replace" : "Window.Symmetry"));
            CanvasViewport.InteractionSurface.Focus(); RefreshSymmetry();
        }
        catch (ContourToolException e) { _ = ShowMessage("Symétrie assistée", e.Message); }
    }
    private void CancelSymmetry()
    {
        var previousSelection = _symmetryActive ? _symmetryPreviousSelection : null;
        _symmetryPreviousSelection = null;
        ++_symmetryGeneration; _symmetryCancellation?.Cancel(); _symmetryCancellation?.Dispose(); _symmetryCancellation = null;
        _symmetrySession?.Cancel(); _symmetrySession = null; _symmetryActive = false;
        _symmetryResult = null;
        _symmetryFrame = null; _symmetryAxisSource = null;
        _symmetryAxisDrag=null;_symmetryPointer?.Capture(null);_symmetryPointer=null;
        _symmetryHints=SymmetryValidationHints.Empty;CanvasViewport.InteractionSurface.Cursor=null;
        _symmetryFirst = null; _symmetryLastPointer = null; _symmetryDragNode = null; _symmetrySelectedNode = null; _symmetryDragControl = null;
        SymmetryControl<Border>("SymmetryBar").IsVisible = false;
        if (previousSelection != null && _viewModel != null)
        {
            previousSelection.Restore(_viewModel.Document, _selectionService);
            _selectedShapes = _selectionService.GetSelectedShapes().ToList();
            UpdateSelectionUI();
        }
        RedrawShapes();
    }
    private async void RefreshSymmetry()
    {
        if (!_symmetryActive || _symmetrySession == null) return;
        var generation = ++_symmetryGeneration; var session = _symmetrySession;
        _symmetryCancellation?.Cancel(); _symmetryCancellation?.Dispose(); _symmetryCancellation = new();
        var token = _symmetryCancellation.Token;
        var apply = SymmetryControl<Button>("SymmetryApply"); apply.IsEnabled = false;
        _symmetryResult = null;
        _symmetryFrame = null;
        _symmetryHints=SymmetryValidationHints.Empty;
        try
        {
            var axis = ReadSymmetryAxis();
            if (session.Half == null) throw new ContourToolException("Cliquez pour dessiner au moins deux points.");
            var state = ShapeStateCapture.Capture(session.Half);
            _symmetryFrame = (_symmetryAxisSource ?? new SymmetryPreviewSource(session.Half)).At(axis);
            var half = _symmetryFrame.Source;
            _symmetryHints=SymmetryValidationHints.Analyze(half,axis);
            SetSymmetryStatus(_symmetryHints.Reason??"Calcul de la fermeture…",_symmetryHints.Reason!=null); RedrawShapes();
            var result = await Task.Run(() => SymmetryGeometry.Calculate(half, axis, token), token);
            if (generation != _symmetryGeneration || !_symmetryActive) return;
            session.AcceptPreview(result, axis, state);
            _symmetryResult = (ITypedPathShape)result.Shape;
            _symmetryHints=SymmetryValidationHints.Empty;
            SetSymmetryStatus(WindowUx.Text("Symmetry.Ready"),false); apply.IsEnabled = true;
        }
        catch (OperationCanceledException) { return; }
        catch (Exception e) when (e is ContourToolException or ArgumentException or InvalidOperationException)
        {
            if (generation != _symmetryGeneration) return;
            if(_symmetryHints.Reason==null && session.Half!=null)_symmetryHints=SymmetryValidationHints.HighlightClosureFailure(session.Half,e.Message);
            SetSymmetryStatus(_symmetryHints.Explain(e.Message),true);
        }
        RedrawShapes();
    }
    private void SetSymmetryStatus(string message,bool invalid)
    {
        var status=SymmetryControl<TextBlock>("SymmetryStatus");status.Text=message;
        status.Bind(TextBlock.ForegroundProperty,new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension(invalid?"WarningBrush":"SecondaryTextBrush"));
        ToolTip.SetTip(SymmetryControl<Button>("SymmetryApply"),message);
    }
    private void ApplySymmetry()
    {
        if (!_symmetryActive || _symmetrySession == null || OperationPaletteDecisionPending || !SymmetryControl<Button>("SymmetryApply").IsEnabled) return;
        try
        {
            var session = _symmetrySession; var axis = ReadSymmetryAxis();
            // Remove transient UI before selection/document notifications in the transaction.
            _symmetryActive = false;
            session.Apply(axis, SelectHistoryShapes); CancelSymmetry(); RefreshAfterHistory();
        }
        catch (ContourToolException e) { _symmetryActive = true; SymmetryControl<TextBlock>("SymmetryStatus").Text = e.Message; }
    }
    private void PressSymmetryPointer(PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(CanvasViewport.InteractionSurface).Properties.IsLeftButtonPressed || _symmetrySession == null) return;
        e.Handled = true; var screenPoint = GetWorldPointerPosition(e); var p = new WorldPoint(screenPoint.X, screenPoint.Y); var half = _symmetrySession.Half;
        _symmetryPointer=e.Pointer;
        var tolerance = 7 / CanvasViewport.ViewportState.EffectivePixelsPerMillimeter;
        if (half != null)
        {
            foreach (var c in half.Segments.OfType<PathCubicBezierSegment>())
                for (var i = 1; i <= 2; i++)
                    if (p.DistanceTo(i == 1 ? c.Control1 : c.Control2) <= tolerance)
                    { _symmetryDragControl = (c.Id, i); e.Pointer.Capture(CanvasViewport.InteractionSurface); return; }
            var node = half.Nodes.FirstOrDefault(n => n.Position.DistanceTo(p) <= tolerance);
            if (node != null)
            {
                _symmetrySelectedNode = _symmetryDragNode = node.Id; _symmetryLastPointer = p;
                _symmetryChangingType = true; SymmetryControl<ComboBox>("SymmetryNodeType").SelectedIndex = (int)node.NodeType; _symmetryChangingType = false;
                e.Pointer.Capture(CanvasViewport.InteractionSurface); return;
            }
        }
        try
        {
            var axis=ReadSymmetryAxis();
            if(SymmetryAxisDrag.HitTest(axis,p,CanvasViewport.ViewportState.EffectivePixelsPerMillimeter))
            { _symmetryAxisDrag=new(axis,p);_symmetryAxisSource=half==null?null:new SymmetryPreviewSource(half);e.Pointer.Capture(CanvasViewport.InteractionSurface);return; }
        }
        catch(ContourToolException) { }
        AppendSymmetryPoint(p);
    }
    private void AppendSymmetryPoint(WorldPoint p)
    {
        if(_symmetrySession==null)return;
        var half=_symmetrySession.Half;
        if (_symmetrySession.Source != null) return; // Editing an existing half never appends accidentally.
        if (half == null)
        {
            if (_symmetryFirst == null) { _symmetryFirst = p; RedrawShapes(); return; }
            if (_symmetryFirst.Value.DistanceTo(p) <= SymmetryGeometry.AxisToleranceMm) return;
            _symmetrySession.Half = half = new PathShape(new[] { _symmetryFirst.Value, p });
        }
        else { if (half.Nodes[^1].Position.DistanceTo(p) <= SymmetryGeometry.AxisToleranceMm) return; half.AppendNode(p); }
        if (SymmetryControl<ComboBox>("SymmetrySegment").SelectedIndex == 1)
        {
            var a = half.Nodes[^2].Position; var b = half.Nodes[^1].Position;
            half.SetSegmentCubicBezier(half.Segments[^1].Id, new(a.X + (b.X-a.X)/3, a.Y + (b.Y-a.Y)/3), new(a.X + 2*(b.X-a.X)/3, a.Y + 2*(b.Y-a.Y)/3));
        }
        _symmetrySelectedNode = half.Nodes[^1].Id;
        half.SetNodeType(new[] { _symmetrySelectedNode.Value }, (BezierNodeType)SymmetryControl<ComboBox>("SymmetryNodeType").SelectedIndex);
        RefreshSymmetry();
    }
    private void MoveSymmetryPointer(PointerEventArgs e)
    {
        var screenPoint = GetWorldPointerPosition(e); var p = new WorldPoint(screenPoint.X, screenPoint.Y);
        if(_symmetryAxisDrag is {} drag)
        {
            var position=drag.Move(p,CanvasViewport.ViewportState.EffectivePixelsPerMillimeter);
            if(drag.HasMoved)
            {
                var input=SymmetryControl<NumericUpDown>("SymmetryPosition");
                _symmetryUpdatingAxis=true;
                try { var value=Math.Round(Math.Clamp((decimal)position,input.Minimum,input.Maximum),6);input.SetCurrentValue(NumericUpDown.ValueProperty,value);input.Text=value.ToString(System.Globalization.CultureInfo.CurrentCulture); }
                finally { _symmetryUpdatingAxis=false; }
                RefreshSymmetry();
            }
            e.Handled=true;return;
        }
        var half = _symmetrySession?.Half;
        if(_symmetryDragControl==null && _symmetryDragNode==null)
        {
            try
            {
                var axis=ReadSymmetryAxis();
                CanvasViewport.InteractionSurface.Cursor=SymmetryAxisDrag.HitTest(axis,p,CanvasViewport.ViewportState.EffectivePixelsPerMillimeter)
                    ?axis.Direction.X==0?(_symmetryVerticalCursor??=new Cursor(StandardCursorType.SizeWestEast)):(_symmetryHorizontalCursor??=new Cursor(StandardCursorType.SizeNorthSouth)):null;
            }
            catch(ContourToolException) { CanvasViewport.InteractionSurface.Cursor=null; }
        }
        if(half==null)return;
        if (_symmetryDragControl is { } control) half.SetBezierControl(control.Segment, control.Control, p);
        else if (_symmetryDragNode is { } node && _symmetryLastPointer is { } last)
        { half.MoveNodes(new[] { node }, p.X-last.X, p.Y-last.Y); _symmetryLastPointer = p; }
        else return;
        e.Handled = true; RefreshSymmetry();
    }
    private void ReleaseSymmetryPointer(PointerReleasedEventArgs e)
    {
        var drag=_symmetryAxisDrag;_symmetryAxisDrag=null;_symmetryAxisSource=null;_symmetryDragNode=null;_symmetryDragControl=null;
        e.Pointer.Capture(null);_symmetryPointer=null;e.Handled=true;
        // A click on the axis still places a point; only a drag moves the axis.
        if(drag is { HasMoved:false })AppendSymmetryPoint(drag.ClickPoint);
    }
    private void DrawSymmetryPreview()
    {
        if (!_symmetryActive) return;
        var zoom = CanvasViewport.ViewportState.EffectivePixelsPerMillimeter;
        var axisBrush = SemanticThemeResource.GetBrush(this,"SecondaryTextBrush");
        var sourceBrush = SemanticThemeResource.GetBrush(this,"GuideBrush");
        var mirrorBrush = SemanticThemeResource.GetBrush(this,"AccentBrush");
        var problemBrush = SemanticThemeResource.GetBrush(this,"ErrorBrush");
        void Line(WorldPoint a, WorldPoint b, IBrush brush, bool dashed = false)
        {
            DrawingCanvas.Children.Add(new Avalonia.Controls.Shapes.Line { StartPoint = new(a.X,a.Y), EndPoint = new(b.X,b.Y), Stroke = brush, StrokeThickness = 1/zoom, StrokeDashArray = dashed ? new Avalonia.Collections.AvaloniaList<double> { 5, 4 } : null, IsHitTestVisible = false });
        }
        void Dot(WorldPoint p, IBrush brush)
        {
            var dot = new Avalonia.Controls.Shapes.Ellipse { Width=7/zoom, Height=7/zoom, Fill=brush, IsHitTestVisible=false };
            Canvas.SetLeft(dot,p.X-3.5/zoom); Canvas.SetTop(dot,p.Y-3.5/zoom); DrawingCanvas.Children.Add(dot);
        }
        void Draw(ITypedPathShape path, IBrush brush)
        {
            var geometry = new PathGeometry { FillRule = FillRule.NonZero };
            foreach (var contour in ContourGeometry.Contours(path))
            {
                if (!contour.Nodes.Any(n => n.CornerRadius > 0)) geometry.Figures!.Add(CreatePathFigure(contour));
                else
                {
                    var points = ContourGeometry.Flatten(contour, OffsetGeometry.CurveToleranceMm);
                    var figure = new PathFigure { StartPoint = new(points[0].X,points[0].Y), IsClosed = contour.IsClosed };
                    foreach (var point in points.Skip(1)) figure.Segments!.Add(new LineSegment { Point = new(point.X,point.Y) });
                    geometry.Figures!.Add(figure);
                }
            }
            DrawingCanvas.Children.Add(new Avalonia.Controls.Shapes.Path { Data=geometry, Stroke=brush, StrokeThickness=1.5/zoom, IsHitTestVisible=false });
        }
        try
        {
            var axis = ReadSymmetryAxis();
            var a = CanvasViewport.ViewportState.ScreenToWorld(new Avalonia.Point(0,0));
            var b = CanvasViewport.ViewportState.ScreenToWorld(new Avalonia.Point(CanvasViewport.Bounds.Width,CanvasViewport.Bounds.Height));
            if (axis.Direction.X == 0) Line(new(axis.Origin.X,a.Y),new(axis.Origin.X,b.Y),axisBrush,true);
            else Line(new(a.X,axis.Origin.Y),new(b.X,axis.Origin.Y),axisBrush,true);
            if (_symmetryFrame is { } frame)
            {
                var half = frame.Source;
                if (_symmetryResult != null) Draw(_symmetryResult,axisBrush);
                Draw(half,sourceBrush);
                if (frame.Mirror != null) Draw(frame.Mirror,mirrorBrush);
                foreach (var c in half.Segments.OfType<PathCubicBezierSegment>())
                {
                    Line(half.Nodes.First(n => n.Id==c.StartNodeId).Position,c.Control1,axisBrush);
                    Line(half.Nodes.First(n => n.Id==c.EndNodeId).Position,c.Control2,axisBrush);
                    Dot(c.Control1,axisBrush); Dot(c.Control2,axisBrush);
                }
                foreach (var node in half.Nodes) Dot(node.Position,sourceBrush);
                foreach(var segment in half.Segments.Where(s=>_symmetryHints.Segments.Contains(s.Id)))
                {
                    var start=half.Nodes.First(n=>n.Id==segment.StartNodeId).Position;var end=half.Nodes.First(n=>n.Id==segment.EndNodeId).Position;
                    var figure=new PathFigure { StartPoint=new(start.X,start.Y),IsClosed=false };
                    figure.Segments!.Add(segment is PathCubicBezierSegment c?new BezierSegment { Point1=new(c.Control1.X,c.Control1.Y),Point2=new(c.Control2.X,c.Control2.Y),Point3=new(end.X,end.Y) }:new LineSegment { Point=new(end.X,end.Y) });
                    var geometry=new PathGeometry();geometry.Figures!.Add(figure);
                    DrawingCanvas.Children.Add(new Avalonia.Controls.Shapes.Path { Data=geometry,Stroke=problemBrush,StrokeThickness=3/zoom,Opacity=.7,IsHitTestVisible=false });
                }
                foreach(var node in half.Nodes.Where(n=>_symmetryHints.Nodes.Contains(n.Id)))Dot(node.Position,problemBrush);
            }
            else if (_symmetryFirst is { } first) { Dot(first,sourceBrush); Dot(axis.Reflect(first),mirrorBrush); }
        }
        catch (ContourToolException) { }
    }
}
