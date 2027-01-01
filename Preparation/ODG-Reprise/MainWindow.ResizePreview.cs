// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Viewport;
using OpenDarkLivery.Candidate.ViewModels;
using OpenDarkLivery.Candidate.Views;
using WorldPoint = OpenDarkLivery.Candidate.Core.Point;

namespace OpenDarkLivery.Candidate;
public partial class MainWindow
{
    private RetainedAffinePreview? _resizePreview;
    private TransformationOverlayLayout? _resizePreviewInitialLayout;
    private DocumentAffine _resizePreviewScreenToWorld;
    private DocumentAffine _resizePreviewDelta = DocumentAffine.Identity;
    private DocumentAffine _resizePreviewSingleWorld;
    private ShapeBounds _resizePreviewInitialBounds;
    private ShapeBounds _resizePreviewBounds;
    private WorldPoint? _resizePreviewPointer;
    private WorldPoint? _resizePreviewFixedPivot;

    private void BeginResizePreview()
    {
        using var timing = InteractionPerformance.Measure("ResizePreview.Prepare");
        var single = _resizeInteraction as ShapeResizeInteraction;
        var shapes = _groupResizeInteraction?.Shapes ?? (single == null ? Array.Empty<IShape>() : new[] { single.Shape });
        if (shapes.Count == 0 || single?.PreservePosition == true || _viewModel == null) return;
        using var hierarchy = new DocumentHierarchyReadScope();
        bool Supported(IShape shape)
        {
            if (shape.VisualStyle.StainedGlass != null || shape.VisualStyle.Shadow.Enabled) return false;
            if (GroupResizeInteraction.NativePath(shape) is { } path) return path.Nodes.All(n => n.CornerRadius == 0);
            // These native corners scale affinely. Rounded/isotropic parametric
            // geometry keeps its established exact, live interaction.
            return _groupResizeInteraction != null && shape is Core.RectangleShape { CornerRadius: 0, RotationDegrees: 0 } &&
                AffineGeometry.EffectiveTransform(shape).IsIdentity && shape.Reflection.IsIdentity;
        }
        if (!shapes.All(Supported) || shapes.Any(s => LinkedCloneService.HasClones(_viewModel.Document, s)) ||
            _viewModel.GetAllShapes().OfType<TextShape>().Any(t => t.PathBinding != null)) return;
        var selected = shapes.ToHashSet();
        var controls = DrawingCanvas.Children.Where(c => c.Tag is IShape shape && selected.Contains(shape)).ToArray();
        // Opacity/effect containers and dependent renderers retain their existing
        // path. A partial set of painted leaves must never be frozen silently.
        if (controls.Length != shapes.Count || controls.Any(c => c is ProjectedCanvas || c.Tag is IShape s && s.VisualStyle.Stroke.IsEnabled && c is not Avalonia.Controls.Shapes.Path)) return;
        _resizePreviewInitialLayout = CanvasViewport.CurrentTransformationLayout();
        var viewport = CanvasViewport.ViewportState;
        var origin = viewport.ScreenToWorld(new Avalonia.Point(0, 0));
        var x = viewport.ScreenToWorld(new Avalonia.Point(1, 0)); var y = viewport.ScreenToWorld(new Avalonia.Point(0, 1));
        _resizePreviewScreenToWorld = new(x.X - origin.X, x.Y - origin.Y, y.X - origin.X, y.Y - origin.Y, origin.X, origin.Y);
        _resizePreviewInitialBounds = _groupResizeInteraction?.InitialBounds ?? single!.Shape.GetWorldBounds();
        _resizePreviewSingleWorld = single == null ? DocumentAffine.Identity : AffineGeometry.EffectiveTransform(single.Shape);
        _resizePreviewFixedPivot = _groupResizeInteraction != null ? _groupTransformationState.RotationPivot :
            single?.Shape.RotationPivotMode == RotationPivotMode.Custom
                ? _resizePreviewSingleWorld.Apply(new(single.Shape.RotationPivotX, single.Shape.RotationPivotY)) : null;
        _resizePreviewBounds = _resizePreviewInitialBounds;
        _resizePreviewPointer = null; _resizePreviewDelta = DocumentAffine.Identity;
        _resizePreview = new RetainedAffinePreview(DrawingCanvas, controls);
    }

    private bool MoveResizePreview(WorldPoint pointer)
    {
        if (_resizePreview == null) return false;
        using var timing = InteractionPerformance.Measure("ResizePreview.PointerMoved");
        _resizePreviewPointer = pointer; _lastTransformationPointerWorld = pointer;
        if (_groupResizeInteraction is { } group)
        {
            _resizePreviewDelta = group.Preview(pointer);
            _resizePreviewBounds = group.CurrentBounds;
        }
        else if (_resizeInteraction is ShapeResizeInteraction single)
        {
            var native = _resizePreviewSingleWorld.Inverse().Apply(pointer);
            _resizePreviewDelta = _resizePreviewSingleWorld * single.PreviewPath(native) * _resizePreviewSingleWorld.Inverse();
            _resizePreviewBounds = AffineGeometry.TransformBounds(_resizePreviewInitialBounds, _resizePreviewDelta);
        }
        _activeTransformationChanged = !_resizePreviewDelta.IsIdentity;
        _resizePreview.Update(_resizePreviewDelta);
        RefreshResizePreviewOverlay();
        return true;
    }

    private void RefreshResizePreviewOverlay()
    {
        if (_resizePreview == null || _resizePreviewInitialLayout == null) return;
        using var overlay = CanvasViewport.DeferTransformationOverlay();
        var layout = TransformationOverlayLayoutCalculator.ProjectLayout(_resizePreviewInitialLayout, screen =>
        {
            var world = _resizePreviewDelta.Apply(_resizePreviewScreenToWorld.Apply(new(screen.X, screen.Y)));
            return CanvasViewport.ViewportState.WorldToScreen(new Avalonia.Point(world.X, world.Y));
        });
        // Collective pivots are temporary world-space state, and a single
        // custom pivot is preserved by the native resize controller.
        var fixedPivot = _groupResizeInteraction != null ? TransformationHandleKind.GroupRotationPivot :
            _resizeInteraction is ShapeResizeInteraction { Shape.RotationPivotMode: RotationPivotMode.Custom }
                ? TransformationHandleKind.RotationPivot : TransformationHandleKind.None;
        if (fixedPivot != TransformationHandleKind.None && _resizePreviewFixedPivot is { } fixedWorld)
        {
            var initial = _resizePreviewInitialLayout.Handles.FirstOrDefault(h => h.Kind == fixedPivot);
            if (initial.Kind == fixedPivot)
            {
                var center = CanvasViewport.ViewportState.WorldToScreen(new Avalonia.Point(fixedWorld.X, fixedWorld.Y));
                var half = TransformationOverlayLayout.HandleSizeScreenPx / 2;
                layout = layout with { Handles = layout.Handles.Select(h => h.Kind == fixedPivot
                    ? new TransformationHandleLayout(h.Kind, center, new Avalonia.Rect(center.X-half, center.Y-half, half*2, half*2)) : h).ToArray() };
            }
        }
        CanvasViewport.SetResizePreviewLayout(layout);
        if (_resizePreviewPointer is { } pointer)
            CanvasViewport.SetTransformationFeedback(TransformationFeedback.Resize(pointer, _resizePreviewBounds.Width, _resizePreviewBounds.Height));
        CanvasViewport.SetContextualInteraction(new(ContextualInteractionKind.GroupResize, _resizePreviewBounds));
    }

    private void CommitResizePreview()
    {
        if (_resizePreview == null) return;
        using var timing = InteractionPerformance.Measure("ResizePreview.Finalize");
        var pointer = _resizePreviewPointer;
        ClearResizePreview();
        if (pointer == null || !_activeTransformationChanged) return;
        try
        {
            if (_groupResizeInteraction is { } group) { group.Apply(pointer.Value); _activeTransformationChanged = group.HasChanged; }
            else if (_resizeInteraction is ShapeResizeInteraction single)
            {
                single.Apply(AffineGeometry.ToNative(single.Shape, pointer.Value));
                _activeTransformationChanged = single.HasChanged;
            }
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException)
        {
            RestoreAndCancelInteractionHistory(); _activeTransformationChanged = false;
            _shapeProperties?.ReportAffineError(error.Message);
        }
    }

    private bool FinishResizePreview(IPointer? pointer)
    {
        if (_resizePreview == null) return false;
        // Reuse the 006B publication transaction: geometry/history notifications
        // converge on one final browser/properties/render/index refresh.
        using var update = BeginPropertyUpdate(PropertyUpdateKind.Geometry);
        using var browser = _objectBrowser?.DeferRefresh();
        CommitResizePreview();
        var changed = _activeTransformationChanged;
        EndResizeInteraction();
        if (changed) { _viewModel?.Document.NotifyModified(); CommitInteractionHistory(); }
        else CancelInteractionHistory();
        pointer?.Capture(null);
        if (!changed) RedrawShapes();
        return true;
    }

    private void ClearResizePreview()
    {
        if (_resizePreview == null) return;
        _resizePreview?.Dispose(); _resizePreview = null;
        _resizePreviewInitialLayout = null; _resizePreviewPointer = null;
        _resizePreviewDelta = DocumentAffine.Identity;
        CanvasViewport.SetResizePreviewLayout(null);
    }
}
