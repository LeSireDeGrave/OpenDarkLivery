// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using Avalonia.Input;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Viewport;
using WPoint = OpenDarkLivery.Candidate.Core.Point;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private bool _advancedTransformMode;
    private bool _pendingTransformToggle;
    private IShape? _lastTransformBodyClick;
    private Guid[] _advancedSelection = Array.Empty<Guid>();
    private AffineHandleInteraction? _affineHandle;
    private bool _affinePivotDragging;
    private WPoint? _affineCollectivePivotBefore;
    private IShape[] _affineSnapShapes = Array.Empty<IShape>();
    private SmartGuideLine[] _affineReferenceLines = Array.Empty<SmartGuideLine>();
    private PointSnap _affineSnap;
    private bool HasAffineGesture => _affineHandle != null || _affinePivotDragging;

    private WPoint AffineSelectionPivot() => AffineShear.Pivot(LinkedTransformRoots(_selectionService.GetSelectedShapes()), _groupTransformationState.RotationPivot);
    private void RefreshAdvancedSelection(System.Collections.Generic.IReadOnlyList<IShape> selected)
    {
        var ids = selected.Select(s => s.Id).OrderBy(id => id).ToArray();
        if (!_advancedSelection.SequenceEqual(ids)) { _advancedTransformMode = false; _pendingTransformToggle = false; _lastTransformBodyClick = null; _advancedSelection = ids; }
        CanvasViewport.SetAdvancedTransformSelection(_advancedTransformMode, selected,
            selected.Count == 0 ? default : AffineSelectionPivot());
    }
    private void CompleteTransformModeClick()
    {
        var changed = _pendingTransformToggle;
        if (changed) _advancedTransformMode = !_advancedTransformMode;
        _lastTransformBodyClick = _pendingDragShape;
        _pendingTransformToggle = false;
        if (changed) RefreshTransformationSelection();
    }
    private bool TryBeginAffineHandle(PointerPressedEventArgs e, TransformationHandleKind handle, WPoint pointer)
    {
        if (!_advancedTransformMode || handle == TransformationHandleKind.None) return false;
        var original = _selectionService.GetSelectedShapes();
        var selected = LinkedTransformRoots(original);
        var pivotHandle = handle is TransformationHandleKind.RotationPivot or TransformationHandleKind.GroupRotationPivot;
        var operation = pivotHandle ? ShapeEditingLocks.Pivot : AffineHandleInteraction.IsRotationHandle(handle)
            ? ShapeEditingLocks.Rotation | ShapeEditingLocks.Position : ShapeEditingLocks.Geometry | ShapeEditingLocks.Dimensions | ShapeEditingLocks.Position;
        if (!CanTransformLinked(original, operation, explain: true)) { e.Handled = true; return true; }
        var pivot = AffineSelectionPivot();
        var layout = CanvasViewport.CurrentTransformationLayout();
        var screen = layout.Handles.Single(h => h.Kind == handle).Center;
        var world = CanvasViewport.ViewportState.ScreenToWorld(screen);
        try
        {
            if (pivotHandle) { _affinePivotDragging = true; _affineCollectivePivotBefore = _groupTransformationState.RotationPivot; }
            else _affineHandle = new(selected, handle, pointer, new(world.X, world.Y), pivot);
        }
        catch (ArgumentException error) { _shapeProperties?.ReportAffineError(error.Message); e.Handled = true; return true; }
        var excluded = selected.SelectMany(s => s is IGroupShape g ? GroupHierarchy.Leaves(g).Append(s) : new[] { s }).ToHashSet();
        _affineSnapShapes = _viewModel!.Document.Layers.Where(l => l.IsVisible).SelectMany(l => l.Shapes)
            .SelectMany(s => s is IGroupShape g ? GroupHierarchy.VisibleLeaves(g) : new[] { s }).Where(s => !excluded.Contains(s)).ToArray();
        _affineReferenceLines = SmartGuideService.BoundsAlignmentLines(ShapeMoveSmartGuides.ReferenceBounds(_viewModel.Document, selected))
            .Concat(SmartGuideService.BoundsAlignmentLines(_affineSnapShapes.SelectMany(ShapeSnapAnchorProvider.GetAnchors)
                .Select(a => new ShapeBounds(a.Position.X, a.Position.Y, a.Position.X, a.Position.Y)))).Distinct().ToArray();
        BeginInteractionHistory(pivotHandle ? "Déplacer le pivot" : _affineHandle!.IsShear ? "Incliner" : "Pivoter", selected);
        BeginGroupTransformationCapture(e, handle);
        _lastTransformationPointerWorld = pointer;
        return true;
    }

    private PointSnap ResolveAffinePoint(WPoint candidate)
    {
        if (!_isSnapEnabled || _viewModel == null) return _affineSnap = new(candidate);
        var viewport = CanvasViewport.ViewportState;
        var scale = viewport.EffectivePixelsPerMillimeter;
        var zeroHit = _affineHandle?.ZeroPoint is { } zero ? _shapeSnapService.FindClosestAnchor(candidate,
            new[] { new SnapAnchor(zero, SnapAnchorKind.Vertex, Guid.Empty) }, ShapeSnapService.PointTolerancePixels / scale) : null;
        var guides = CanvasViewport.AreGuidesVisible ? _viewModel.Document.Guides : Enumerable.Empty<WorkspaceGuide>();
        bool Compatible(WPoint p) => _affineHandle?.IsShear != true ||
            Math.Abs(_affineHandle.Horizontal ? p.Y - candidate.Y : p.X - candidate.X) < 1e-7;
        GuideOrientation? axis = _affineHandle?.IsShear == true ? _affineHandle.Horizontal ? GuideOrientation.Horizontal : GuideOrientation.Vertical : null;
        var result = _shapeSnapService.FindPoint(candidate, _affineSnapShapes, guides, scale, compatible: Compatible, movementAxis: axis);
        if (result.Kind == PointSnapKind.None && _areSmartGuidesEnabled)
        {
            var smart = _smartGuideService.CalculatePointSnap(candidate, _affineReferenceLines,
                PathNodeSmartGuides.ToleranceScreenPixels / scale, guides);
            var position = new WPoint(candidate.X + (_affineHandle?.IsShear == true && !_affineHandle.Horizontal ? 0 : smart.SuggestedCorrectionX ?? 0),
                candidate.Y + (_affineHandle?.IsShear == true && _affineHandle.Horizontal ? 0 : smart.SuggestedCorrectionY ?? 0));
            if (position.DistanceTo(candidate) > 0) result = new(position, PointSnapKind.Guide);
        }
        if (zeroHit is { } zeroTarget && (result.Kind == PointSnapKind.None || zeroTarget.Distance <= candidate.DistanceTo(result.Position)))
            return _affineSnap = new(zeroTarget.Position, PointSnapKind.Vertex);
        if (result.Kind == PointSnapKind.None)
        {
            var grid = GridScaleCalculator.Calculate(CanvasViewport.InteractionSurface.Bounds.Width, scale, viewport.ScreenOrigin.X);
            result = _shapeSnapService.FindPoint(candidate, Array.Empty<IShape>(), Array.Empty<WorkspaceGuide>(), scale,
                gridStepMm: grid.ShowsMinorLines ? grid.MinorStep : grid.MajorStep, compatible: Compatible, movementAxis: axis);
        }
        return _affineSnap = result;
    }
    private void MoveAffineHandle(WPoint pointer, bool shift)
    {
        _lastTransformationPointerWorld = pointer;
        WPoint actual;
        try
        {
            if (_affinePivotDragging)
            {
                actual = ResolveAffinePoint(pointer).Position;
                var selected = _selectionService.GetSelectedShapes();
                if (selected.Count == 1)
                {
                    var native = AffineGeometry.ToNative(selected[0], actual);
                    if (selected[0] is GroupShape group) group.AffinePivot = native;
                    else selected[0].SetRotationPivot(native);
                }
                else _groupTransformationState.MovePivot(actual);
                _activeTransformationChanged = true;
                CanvasViewport.SetTransformationFeedback(TransformationFeedback.ControlPoint(actual));
            }
            else
            {
                _affineHandle!.Apply(pointer, shift, _editingPreferences.LineAngularConstraint, ResolveAffinePoint);
                actual = _affineHandle.Actual;
                _activeTransformationChanged = _affineHandle.HasChanged;
                var feedback = _affineHandle.IsShear
                    ? new TransformationFeedback(TransformationFeedbackKind.Shear, actual, _affineHandle.AppliedDegrees, _affineHandle.Horizontal ? 0 : 1)
                    : TransformationFeedback.Angle(_affineHandle.Pivot, actual, _affineHandle.AppliedDegrees, _affineHandle.IsSnapped);
                var contact = _affineHandle.IsZeroSnapped ? "Inclinaison 0°" :
                    _affineSnap.Position.DistanceTo(actual) < 1e-7 ? _affineSnap.Label : "Libre";
                CanvasViewport.SetTransformationFeedback(feedback with { Detail =
                    $"X : {actual.X:0.000} mm · Y : {actual.Y:0.000} mm\n{_affineHandle.HandlePoint.DistanceTo(actual):0.000} mm · {contact}" });
            }
        }
        catch (ArgumentException error) { _shapeProperties?.ReportAffineError(error.Message); return; }
        var snapped = _affineSnap.Kind != PointSnapKind.None && _affineSnap.Position.DistanceTo(actual) < 1e-7;
        CanvasViewport.SetSnapFeedback(snapped ? new ShapeSnapResult(
            new SnapAxisResult(0, actual.X, SnapTargetType.ObjectAnchor) { ReferenceAnchor = _affineSnap.ReferenceAnchor },
            new SnapAxisResult(0, actual.Y, SnapTargetType.ObjectAnchor) { ReferenceAnchor = _affineSnap.ReferenceAnchor }) : null);
        var references = _affineHandle is { IsZeroSnapped: true } zeroHandle
            ? _affineReferenceLines.Append(new SmartGuideLine(zeroHandle.Horizontal ? SmartGuideAxis.Vertical : SmartGuideAxis.Horizontal,
                zeroHandle.Horizontal ? actual.X : actual.Y, SmartGuideKind.Alignment)).ToArray() : _affineReferenceLines;
        var smartFeedback = _smartGuideService.CalculatePointSnap(actual, references,
            PathNodeSmartGuides.ToleranceScreenPixels / CanvasViewport.ViewportState.EffectivePixelsPerMillimeter);
        CanvasViewport.SetSmartGuideFeedback(_isSnapEnabled && _areSmartGuidesEnabled
            ? smartFeedback with { Lines = smartFeedback.Lines.Where(l => l.DistanceTo(actual) < 1e-7).ToArray() } : null);
        _shapeProperties?.RefreshInteractiveTransform();
        RedrawShapes();
    }
    private void EndAffineHandle()
    {
        _affineHandle = null; _affinePivotDragging = false; _affineCollectivePivotBefore = null;
        _affineSnapShapes = Array.Empty<IShape>(); _affineReferenceLines = Array.Empty<SmartGuideLine>(); _affineSnap = default;
        CanvasViewport.SetSnapFeedback(null); CanvasViewport.SetSmartGuideFeedback(null);
    }
}
