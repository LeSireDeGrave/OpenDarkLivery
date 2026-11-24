// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Threading.Tasks;
using System.Threading;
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
    private BooleanPreviewSession? _booleanSession;
    private BooleanGeometryResult? _booleanResult;
    private BooleanOperation _booleanOperation;
    private bool _booleanSwapped;
    private ILayer? _booleanDestination;
    private bool _booleanConfirming;
    private int _booleanGeneration;
    private IShape[] _booleanConcerned = Array.Empty<IShape>();
    private bool _booleanActive;
    private bool _booleanBusy;
    private CancellationTokenSource? _booleanCancellation;
    private BooleanPreviewSession? _booleanEligibility;

    private bool CanBoolean(BooleanOperation operation, bool? swapped = null)
    {
        using var timing = InteractionPerformance.Measure("Commands.CanBoolean");
        if (_viewModel == null || _symmetryActive || _contourActive) return false;
        var sources = _selectionService.GetSelectedShapes();
        if (sources.Count != 2) return false;
        var deferred=UsesDeferredBooleanEligibility(sources);
        if(deferred&&(_groupDrag.IsActive||HasAffineGesture||_resizeInteraction!=null||
            _groupResizeInteraction!=null||_groupRotationInteraction!=null||_groupPivotDragInteraction!=null||
            _pathNodeEditing?.IsDragging==true||_pathSegmentEditing?.IsDragging==true))return false;
        try
        {
            var session = _booleanSession ?? _booleanEligibility;
            if (session == null || !ReferenceEquals(session.A(false), sources[0]) ||
                !ReferenceEquals(session.B(false), sources[1]) || !session.IsCurrent())
                session = _booleanEligibility = new BooleanPreviewSession(_viewModel.Document, sources);
            if (deferred)
                return DeferredBooleanCanApply(session, operation, swapped ?? (_booleanSession != null && _booleanSwapped));
            return session.Calculate(operation, swapped ?? (_booleanSession != null && _booleanSwapped),
                new TextToPathConverter(_userFontLibrary).Convert).CanApply;
        }
        catch (BooleanGeometryException) { return false; }
    }

    private void BindBooleanCommand(BooleanOperation operation, OpenDarkLivery.Candidate.ViewModels.UiCommand command)
    {
        var menu = CanvasViewport.FindControl<MenuItem>("Boolean" + operation + "Menu")!;
        var button = CanvasViewport.FindControl<Button>("Boolean" + operation + "Button")!;
        menu.Command = command; button.Command = command;
        void Refresh() => menu.IsEnabled = button.IsEnabled = command.CanExecute(null);
        command.CanExecuteChanged += (_, _) => Refresh();
        Refresh();
    }

    private void InitializeBooleans()
    {
        CanvasViewport.BooleanRequested = operation => UiCommands.TryExecute("path.boolean." + operation.ToString().ToLowerInvariant());
        CanvasViewport.BooleanSwapRequested = () => { if (_booleanSession == null || !CanBoolean(_booleanOperation, !_booleanSwapped)) return; _booleanSwapped = !_booleanSwapped; UpdateBooleanPreview(); };
        CanvasViewport.BooleanCancelRequested = CancelBooleanPreview;
        CanvasViewport.BooleanDestinationRequested = layer => { _booleanDestination = layer; UpdateBooleanPreview(); };
        CanvasViewport.BooleanApplyRequested = ApplyBooleanPreview;
        CanvasViewport.BooleanSelectConcernedRequested = () =>
        {
            var objects = _booleanConcerned; CancelBooleanPreview(); SelectHistoryShapes(objects); UpdateSelectionUI(); RedrawShapes();
        };
    }

    private void BeginBooleanPreview(BooleanOperation operation)
    {
        if (!CanBoolean(operation)) return;
        EndColorTool();
        if (_symmetryActive) CancelSymmetry();
        if (_viewModel == null) return;
        if (_contourActive) CancelContourTool();
        _booleanActive = true;
        _booleanOperation = operation;
        try
        {
            if (_booleanSession == null)
            {
                EndInlineTextEditing();
                _booleanSession = _booleanEligibility ?? new BooleanPreviewSession(_viewModel.Document, _selectionService.GetSelectedShapes());
                _booleanSwapped = false;
                _booleanDestination = null;
            }
            UpdateBooleanPreview();
        }
        catch (BooleanGeometryException e) { ShowBooleanDiagnostic(e); }
    }

    private async void UpdateBooleanPreview()
    {
        var session = _booleanSession;
        if (session == null) return;
        var generation = ++_booleanGeneration;
        _booleanCancellation?.Cancel(); _booleanCancellation?.Dispose();
        _booleanCancellation = new CancellationTokenSource();
        var cancellationToken = _booleanCancellation.Token;
        var operation = _booleanOperation; var swapped = _booleanSwapped;
        CanvasViewport.FindControl<Button>("BooleanSwap")!.IsEnabled = CanBoolean(operation, !swapped);
        foreach (var op in Enum.GetValues<BooleanOperation>())
            if (UiCommands.FindCommand("path.boolean." + op.ToString().ToLowerInvariant()) is OpenDarkLivery.Candidate.ViewModels.UiCommand command)
                command.RaiseCanExecuteChanged();
        _booleanBusy = true; _booleanResult = null;
        UpdateBooleanDestinationPanel(session, swapped);
        CanvasViewport.SetBooleanPreview(BooleanSourceLabel(session, swapped, true), BooleanSourceLabel(session, swapped, false),
            BooleanGeometry.Name(operation) + " — Calcul de la prévisualisation…", false);
        RedrawShapes();
        try
        {
            var converter = new TextToPathConverter(_userFontLibrary);
            var result = await Task.Run(() => session.Calculate(operation, swapped, converter.Convert, cancellationToken), cancellationToken);
            if (generation != _booleanGeneration || !ReferenceEquals(session, _booleanSession)) return;
            if (!session.IsCurrent()) { CancelBooleanPreview(); return; }
            _booleanResult = result; _booleanBusy = false;
            UpdateBooleanDestinationPanel(session, swapped);
            CanvasViewport.SetBooleanPreview(BooleanSourceLabel(session, swapped, true), BooleanSourceLabel(session, swapped, false),
                BooleanGeometry.Name(operation) + " — " + result.Message, result.CanApply && session.Destinations.Contains(_booleanDestination ?? session.LayerA(swapped)));
            RedrawShapes();
        }
        catch (OperationCanceledException) { }
        catch (BooleanGeometryException e) { if (generation == _booleanGeneration) ShowBooleanDiagnostic(e); }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or NotSupportedException)
        { if (generation == _booleanGeneration) ShowBooleanDiagnostic(new BooleanGeometryException("La géométrie ne peut pas être prévisualisée.")); }
    }

    private void ShowBooleanDiagnostic(BooleanGeometryException exception)
    {
        _booleanBusy = false; _booleanResult = null; _booleanConcerned = exception.Objects.ToArray();
        CanvasViewport.SetBooleanPreview("", "", exception.Message, false, _booleanConcerned.Length > 0);
        RedrawShapes();
    }

    private static string BooleanSourceLabel(BooleanPreviewSession session, bool swapped, bool a) =>
        $"{(a ? "A" : "B")} : {(a ? session.A(swapped) : session.B(swapped)).Name} — calque {(a ? session.LayerA(swapped) : session.LayerB(swapped)).Name}";
    private void UpdateBooleanDestinationPanel(BooleanPreviewSession session, bool swapped)
    {
        var destination = _booleanDestination ?? session.LayerA(swapped);
        var layers = session.Destinations;
        CanvasViewport.SetBooleanDestinations(layers, destination, layers.Contains(destination)
            ? session.DestinationWarning(swapped, destination) : "Choisissez un calque destination visible et déverrouillé.");
    }

    private void RefreshBooleanPreviewSources()
    {
        if (_booleanSession == null || _viewModel == null) return;
        if (_booleanSession.IsCurrent())
        {
            UpdateBooleanDestinationPanel(_booleanSession, _booleanSwapped);
            CanvasViewport.FindControl<Button>("BooleanApply")!.IsEnabled = !_booleanBusy && _booleanResult?.CanApply == true &&
                _booleanSession.Destinations.Contains(_booleanDestination ?? _booleanSession.LayerA(_booleanSwapped));
            return;
        }
        var sources = new[] { _booleanSession.A(false), _booleanSession.B(false) };
        ++_booleanGeneration; _booleanCancellation?.Cancel();
        _booleanSession.Cancel(); _booleanSession = null;
        try
        {
            _booleanSession = new BooleanPreviewSession(_viewModel.Document, sources);
            UpdateBooleanPreview();
        }
        catch (BooleanGeometryException e) { ShowBooleanDiagnostic(e); }
    }

    private void CancelBooleanPreview()
    {
        _booleanCancellation?.Cancel(); _booleanCancellation?.Dispose(); _booleanCancellation = null;
        ++_booleanGeneration; _booleanSession?.Cancel(); _booleanSession = null; _booleanResult = null;
        _booleanActive = false; _booleanBusy = false; _booleanConcerned = Array.Empty<IShape>();
        CanvasViewport.HideBooleanPreview(); RedrawShapes();
    }

    private async void ApplyBooleanPreview()
    {
        if (_booleanConfirming || _booleanBusy || _booleanSession == null || _booleanResult?.CanApply != true || OperationPaletteDecisionPending) return;
        var session = _booleanSession;
        var operation = _booleanOperation; var swapped = _booleanSwapped; var generation = _booleanGeneration;
        var destination = _booleanDestination ?? session.LayerA(swapped);
        var diagnostic = session.LayerDiagnostic(swapped, destination);
        _booleanConfirming = true;
        try
        {
            await Services.BooleanLayerConfirmation.ApplyAsync(diagnostic,
                d => ConfirmAsync(LayerMergeDiagnostic.ConfirmationTitle, d.ConfirmationMessage, "Appliquer quand même", 280), () =>
                {
                    // Never apply a different preview or production assignment than the one confirmed.
                    if (!ReferenceEquals(session, _booleanSession) || generation != _booleanGeneration || !session.IsCurrent() ||
                        diagnostic != session.LayerDiagnostic(swapped, destination)) return;
                    _booleanSession = null; _booleanResult = null; _booleanActive = false; ++_booleanGeneration;
                    CanvasViewport.HideBooleanPreview();
                    session.Apply(operation, swapped, SelectHistoryShapes, destination); RefreshAfterHistory();
                });
        }
        catch (BooleanGeometryException e) { _booleanActive = true; ShowBooleanDiagnostic(e); }
        finally { _booleanConfirming = false; }
    }

    private void DrawBooleanPreview()
    {
        if (_booleanResult is not { } result) return;
        var zoom = CanvasViewport.ViewportState.EffectivePixelsPerMillimeter;
        void Add(IShape? shape, string resource, double opacity, double width, bool fill, bool dashed = false)
        {
            if (shape is not ITypedPathShape path) return;
            var geometry = new PathGeometry { FillRule = FillRule.NonZero };
            foreach (var contour in path is CompoundPathShape compound ? compound.Contours : new[] { path })
                geometry.Figures!.Add(CreatePathFigure(contour));
            var visual = new Avalonia.Controls.Shapes.Path
            {
                Data = geometry, StrokeThickness = width / zoom, Opacity = opacity, IsHitTestVisible = false
            };
            visual.Bind(Shape.StrokeProperty, new DynamicResourceExtension(resource));
            if (fill) visual.Bind(Shape.FillProperty, new DynamicResourceExtension(resource));
            if (dashed) visual.StrokeDashArray = new Avalonia.Collections.AvaloniaList<double> { 4, 3 };
            DrawingCanvas.Children.Add(visual);
        }
        Add(result.A, "GuideBrush", .13, 1, true);
        Add(result.B, "DangerBrush", .13, 1, true);
        Add(result.PreviewShape ?? result.Shape, "AccentBrush", .28, 1, true);
        if (_booleanOperation == BooleanOperation.Difference) Add(result.Affected, "DangerBrush", .35, 1, true);
        Add(result.PreviewShape ?? result.Shape, "AccentBrush", .95, 3, false);
        Add(result.A, "GuideBrush", .9, 1.3, false, true);
        Add(result.B, "DangerBrush", .9, 1.3, false, true);
        Label(result.A, "A", "GuideBrush", 0);
        Label(result.B, "B", "DangerBrush", 18 / zoom);
        void Label(IShape? shape, string label, string brush, double offset)
        {
            if (shape == null) return;
            var bounds = shape.GetWorldBounds();
            var text = new TextBlock { Text = label, FontSize = 14 / zoom, FontWeight = FontWeight.Bold, IsHitTestVisible = false };
            text.Bind(TextBlock.ForegroundProperty, new DynamicResourceExtension(brush));
            Canvas.SetLeft(text, bounds.MinX); Canvas.SetTop(text, bounds.MinY - 20 / zoom - offset);
            DrawingCanvas.Children.Add(text);
        }
    }
}
