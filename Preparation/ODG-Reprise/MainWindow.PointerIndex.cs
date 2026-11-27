// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private ShapeBoundsIndex _pointerLeaves = new(Array.Empty<ShapeBoundsIndex.Entry>());
    private ShapeBoundsIndex _pointerRoots = new(Array.Empty<ShapeBoundsIndex.Entry>());
    private readonly Dictionary<IShape, Control> _pointerVisuals = new();
    private ShapeBoundsIndex _pathReferenceLeaves = new(Array.Empty<ShapeBoundsIndex.Entry>());
    private ShapeBoundsIndex _pathReferenceRoots = new(Array.Empty<ShapeBoundsIndex.Entry>());
    private bool _pointerIndexDeferred;

    // Published with the drawing, including hierarchy/visibility/history changes.
    // Selection and viewport pan/zoom do not invalidate document-space entries.
    private void PublishPointerIndex(bool force = false)
    {
        // Captured transform gestures use their frozen snap references. No hit
        // query needs a new document index on each frame; publish the final state
        // on release/cancel, or immediately if a query explicitly needs it.
        if(!force&&(_groupDrag.IsActive||HasAffineGesture||_resizeInteraction!=null||
            _groupResizeInteraction!=null||_groupRotationInteraction!=null||_groupPivotDragInteraction!=null))
        {_pointerIndexDeferred=true;InteractionPerformance.Count("Drawing.PointerIndex.Deferred");return;}
        _pointerIndexDeferred=false;
        using var performance=InteractionPerformance.Measure("Drawing.PublishPointerIndex");
        _pointerVisuals.Clear();
        foreach (var control in DrawingCanvas.Children.SelectMany(c => c.GetVisualDescendants().OfType<Control>().Prepend(c)))
            if (control.Tag is IShape shape) _pointerVisuals.TryAdd(shape, control);
        var leaves = new List<ShapeBoundsIndex.Entry>();
        var roots = new List<ShapeBoundsIndex.Entry>();
        foreach (var root in CurrentLevelShapes().Where(s => s.IsVisible))
        {
            ShapeBounds? rootBounds = null;
            foreach (var leaf in GroupHierarchy.RenderLeaves(root))
            {
                if (!IsArtworkNodeInteractive(leaf)) continue;
                var bounds = leaf.GetWorldBounds();
                rootBounds = rootBounds is { } previous ? ShapeBoundsIndex.Union(previous, bounds) : bounds;
                // Conservative painted extent, also for native shapes whose bounds omit stroke.
                var stroke = leaf.VisualStyle.Stroke;
                var margin = stroke.IsEnabled ? stroke.Width * AffineGeometry.EffectiveTransform(leaf).MaxScale / 2 : 0;
                leaves.Add(new(leaf, root, ShapeBoundsIndex.Expand(bounds, margin), leaves.Count));
            }
            if (rootBounds is { } extent) roots.Add(new(root, root, extent, roots.Count));
        }
        _pointerLeaves = new(leaves);
        _pointerRoots = new(roots);
        _pathReferenceLeaves = new(leaves.Select(entry => entry with { Bounds = PathReferenceBounds(entry.Shape,entry.Bounds) }));
        _pathReferenceRoots = _pointerRoots;
        if (_groupEditPath.Count > 0 && _viewModel != null)
        {
            // Group editing narrows pointer selection, but precision references still
            // include other visible document objects, as before.
            var documentLeaves = new List<ShapeBoundsIndex.Entry>();
            var documentRoots = new List<ShapeBoundsIndex.Entry>();
            foreach (var root in _viewModel.GetTopLevelShapes().Where(s => s.IsVisible && IsArtworkNodeInteractive(s)))
            {
                documentRoots.Add(new(root,root,root.GetWorldBounds(),documentRoots.Count));
                foreach (var leaf in GroupHierarchy.VisibleLeaves(root).Where(IsArtworkNodeInteractive))
                    documentLeaves.Add(new(leaf,root,PathReferenceBounds(leaf,leaf.GetWorldBounds()),documentLeaves.Count));
            }
            _pathReferenceLeaves = new(documentLeaves);
            _pathReferenceRoots = new(documentRoots);
        }
    }

    private static ShapeBounds PathReferenceBounds(IShape shape, ShapeBounds painted)
    {
        if (shape is not PathShape path) return painted;
        // Rounded corners may move the painted bounds inward from a canonical node.
        // Reuse bounds accumulated with the geometry snapshot; never scan vertices
        // while querying references or publishing an unchanged drawing.
        var bounds = PathGeometryCache.For(path).NodeBounds;
        var matrix = AffineGeometry.EffectiveTransform(path);
        foreach (var native in new[] { new Point(bounds.MinX,bounds.MinY),new Point(bounds.MaxX,bounds.MinY),
            new Point(bounds.MaxX,bounds.MaxY),new Point(bounds.MinX,bounds.MaxY) })
        {
            var point = matrix.Apply(native);
            painted = ShapeBoundsIndex.Union(painted,new(point.X,point.Y,point.X,point.Y));
        }
        return painted;
    }

    private bool HitPointerCandidate(IShape shape, Point world, double tolerance)
    {
        using var timing = InteractionPerformance.Measure("Pointer.PreciseHitTest");
        if (shape is ITypedPathShape && _pointerVisuals.TryGetValue(shape, out var control))
        {
            if (control is ShadowPresenter shadow) control = shadow.Child!;
            if (control is Avalonia.Controls.Shapes.Path { Data: { } geometry })
            {
                var matrix = AffineGeometry.EffectiveTransform(shape);
                if (!matrix.TryInverse(out var inverse)) return false;
                var native = inverse.Apply(world);
                var point = new Avalonia.Point(native.X, native.Y);
                var style = shape.VisualStyle;
                if (style.FillEnabled && ((ITypedPathShape)shape).IsClosed && geometry.FillContains(point)) return true;
                return PathStrokeGeometry.Hit((ITypedPathShape)shape, native, tolerance * inverse.MaxScale);
            }
        }
        return ShapeHitTester.HitTest(shape, world, tolerance);
    }
}
