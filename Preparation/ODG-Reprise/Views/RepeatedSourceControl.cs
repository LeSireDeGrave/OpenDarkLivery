// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace OpenDarkLivery.Candidate.Views;

/// <summary>Replay a single prepared source under shared affine placements.
/// No per-occurrence geometry, controls, bitmap or viewport virtualization.</summary>
internal sealed class RepeatedSourceControl : Decorator
{
    private readonly Panel _owner = new();
    private readonly long _count;
    private readonly Func<long, Matrix> _placement;
    private readonly Size _extent;
    private readonly Vector _origin;
    private readonly bool _sourceEditing;
    private readonly List<(Control Control, double Opacity)> _sources = new();
    private readonly Dictionary<Control, (Control Control, double Opacity)> _firstCell = new();

    internal RepeatedSourceControl(int columns, int rows, Vector columnDelta, Vector rowDelta, Size extent,
        Vector origin = default, bool sourceEditing = false)
        : this((long)columns*rows,i => Matrix.CreateTranslation((columnDelta*(i%columns)+rowDelta*(i/columns)).X,
            (columnDelta*(i%columns)+rowDelta*(i/columns)).Y),extent,origin,sourceEditing) { }

    internal RepeatedSourceControl(long count, Func<long, Matrix> placement, Size extent, Vector origin = default, bool sourceEditing = false)
    {
        _count = count; _placement = placement; _extent = extent;
        _origin = origin; _sourceEditing = sourceEditing;
        IsHitTestVisible = false;
        Child = _owner;
    }

    internal Core.DynamicArrayParameters? Recipe;
    internal int PreparedSourceCount => _sources.Count;

    internal void SetSources(IEnumerable<Control> controls)
    {
        _owner.Children.Clear(); _sources.Clear(); _firstCell.Clear();
        foreach (var source in controls)
        {
            _sources.Add((source, source.Opacity));
            // Keep one resource/layout owner; suppress the source's second native paint.
            source.Opacity = 0;
            _owner.Children.Add(source);
        }
        InvalidateMeasure(); InvalidateVisual();
    }
    internal void SetFirstCellSource(Control source, Control editing)
    {
        _firstCell[source] = (editing, editing.Opacity); editing.Opacity = 0; _owner.Children.Add(editing);
        InvalidateMeasure(); InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        _owner.Measure(Size.Infinity);
        return _extent;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        _owner.Arrange(new Rect(finalSize));
        foreach (var (source, _) in _sources) source.Arrange(new Rect(source.DesiredSize));
        foreach (var (source, _) in _firstCell.Values) source.Arrange(new Rect(source.DesiredSize));
        return finalSize;
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        for (long index = 0; index < _count; index++)
        {
            var opacityFactor=Recipe?.Layout?.Opacity(index,Recipe)??1;
            if(opacityFactor<=0)continue;
            using var alpha=context.PushOpacity(opacityFactor);
            // Derive each position from its indices, never by cumulative translation.
            using (context.PushTransform(_placement(index) * Matrix.CreateTranslation(-_origin.X,-_origin.Y)))
            using (context.PushOpacity(_sourceEditing && index != 0 ? .4 : 1))
            foreach (var item in _sources)
            {
                var (source, opacity) = index == 0 && _firstCell.TryGetValue(item.Control, out var editing) ? editing : item;
                var left = double.IsFinite(Canvas.GetLeft(source)) ? Canvas.GetLeft(source) : 0;
                var top = double.IsFinite(Canvas.GetTop(source)) ? Canvas.GetTop(source) : 0;
                using (context.PushTransform(Matrix.CreateTranslation(left, top)))
                    Paint(context, source, opacity,Recipe?.Layout is {} variation&&variation.Color(index) is int c&&c>=0?Brush.Parse(variation.Palette[c]):null);
            }
        }
    }

    private static void Paint(DrawingContext context, Control control, double opacity,IBrush? tint)
    {
        if (!control.IsVisible || opacity <= 0) return;
        var origin = control.RenderTransformOrigin.ToPixels(control.Bounds.Size);
        var matrix = Matrix.CreateTranslation(-origin.X, -origin.Y) *
            (control.RenderTransform?.Value ?? Matrix.Identity) * Matrix.CreateTranslation(origin.X, origin.Y);
        using (context.PushTransform(matrix))
        using (context.PushOpacity(opacity))
        using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = RenderOptions.GetBitmapInterpolationMode(control) }))
        {
            if(tint!=null&&control is Avalonia.Controls.Shapes.Shape {Fill:not null,RenderedGeometry:{} path} shape)
                context.DrawGeometry(tint,shape.Stroke==null?null:new Pen(shape.Stroke,shape.StrokeThickness),path);
            else control.Render(context);
            foreach (var child in control.GetVisualChildren().OfType<Control>())
                using (context.PushTransform(Matrix.CreateTranslation(child.Bounds.X, child.Bounds.Y)))
                    Paint(context, child, child.Opacity,tint);
        }
    }
}
