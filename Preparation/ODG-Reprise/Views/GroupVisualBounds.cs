// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Views;

/// <summary>Visible group extent in document mm, using the existing leaf renderers.
/// Separate from documentary bounds, transform anchors and geometric hit testing.</summary>
internal static class GroupVisualBounds
{
    internal static ShapeBounds? Measure(IGroupShape group, Func<IShape, Control?> createVisual)
        => Measure(new IShape[] { group }, createVisual);

    internal static ShapeBounds? Measure(IEnumerable<IShape> roots, Func<IShape, Control?> createVisual, bool useExistingLayout = false)
    {
        using var performance = OpenDarkLivery.Candidate.Core.InteractionPerformance.Measure("GroupVisualBounds.Measure");
        Rect? bounds = null;
        foreach (var leaf in roots.SelectMany(root => GroupHierarchy.RenderLeaves(root)))
        {
            if (leaf.VisualStyle.Opacity <= 0 || createVisual(leaf) is not { } visual) continue;
            var ink = MeasureVisual(visual, useExistingLayout);
            if (ink is { } extent) bounds = bounds?.Union(extent) ?? extent;
        }
        return bounds is { } result ? new ShapeBounds(result.Left, result.Top, result.Right, result.Bottom) : null;
    }

    internal static Rect? MeasureVisual(Control visual, bool useExistingLayout = false)
    {
        if (!useExistingLayout || !visual.IsMeasureValid || !visual.IsArrangeValid)
        {
            visual.Measure(Size.Infinity);
            // A document control already belongs to its Canvas. Measuring its ink
            // must not reset the Canvas position to (0,0), especially after Undo.
            var layoutLeft = useExistingLayout && visual.Parent is Canvas && double.IsFinite(Canvas.GetLeft(visual)) ? Canvas.GetLeft(visual) : 0;
            var layoutTop = useExistingLayout && visual.Parent is Canvas && double.IsFinite(Canvas.GetTop(visual)) ? Canvas.GetTop(visual) : 0;
            visual.Arrange(new Rect(new Avalonia.Point(layoutLeft, layoutTop), visual.DesiredSize));
        }
        if (visual is ShadowPresenter shadow) return shadow.VisualBounds;

        Rect? local = null;
        if (visual is RepeatedSourceControl) local = new Rect(visual.Bounds.Size);
        else if (visual is VectorTextControl text) local = text.VisualBounds;
        else if(visual is DocumentImageControl && visual.Tag is ImageShape image && (image.Clip!=null || !AffineGeometry.EffectiveTransform(image).IsIdentity))
        {
            var b=image.GetWorldBounds();return new Rect(b.MinX,b.MinY,b.Width,b.Height);
        }
        else if (visual is DocumentImageControl) local = new Rect(visual.Bounds.Size);
        else if (visual is Avalonia.Controls.Shapes.Shape { RenderedGeometry: { } geometry } shape)
            local = shape.Stroke == null ? shape.Fill == null ? null : geometry.Bounds
                : geometry.GetRenderBounds(new Pen(shape.Stroke, shape.StrokeThickness,
                    lineCap: shape.StrokeLineCap, lineJoin: shape.StrokeJoin, miterLimit: shape.StrokeMiterLimit));
        else if (visual is Panel panel)
            foreach (var child in panel.Children)
                if (MeasureVisual(child, useExistingLayout) is { } childBounds) local = local?.Union(childBounds) ?? childBounds;

        if (local == null) return null;
        var origin = visual.RenderTransformOrigin.ToPixels(visual.Bounds.Size);
        var transform = Matrix.CreateTranslation(-origin.X, -origin.Y) *
            (visual.RenderTransform?.Value ?? Matrix.Identity) * Matrix.CreateTranslation(origin.X, origin.Y);
        var left = double.IsFinite(Canvas.GetLeft(visual)) ? Canvas.GetLeft(visual) : 0;
        var top = double.IsFinite(Canvas.GetTop(visual)) ? Canvas.GetTop(visual) : 0;
        return local.Value.TransformToAABB(transform).Translate(new Vector(left, top));
    }
}
