// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Views;

/// <summary>One alpha-silhouette effect for every existing vector renderer.
/// The child's object transform is inside the effect; only the document viewport
/// transform is outside. Thus offset and blur remain in document axes and mm.</summary>
internal sealed class ShadowPresenter : Decorator
{
    internal ShadowStyle Shadow { get; }
    internal DropShadowEffect ShadowEffect { get; }
    private readonly double _documentLeft, _documentTop;
    private double _visualOpacity;
    private Size _sourceSize;
    private Matrix _sourceTransform;
    private Rect _inkBounds, _effectBounds;
    internal Rect GeometryVisualBounds => _inkBounds.Translate(new Vector(_documentLeft, _documentTop));
    internal Rect VisualBounds => _effectBounds.Translate(new Vector(_documentLeft, _documentTop));
    private ShadowPresenter(Control source, ShadowStyle shadow)
    {
        Shadow = shadow;
        UseLayoutRounding = false;
        ClipToBounds = false;
        IsHitTestVisible = false; // Selection continues to use document geometry.
        Tag = source.Tag;
        _visualOpacity = source.Opacity;
        // Draw the existing leaf renderer in this effect's display list. A separate
        // child display list can be culled when only its offset shadow is on screen.
        // Keep the child attached for layout/resources but suppress its second paint.
        source.Opacity = 0;
        _documentLeft = double.IsFinite(Canvas.GetLeft(source)) ? Canvas.GetLeft(source) : 0;
        _documentTop = double.IsFinite(Canvas.GetTop(source)) ? Canvas.GetTop(source) : 0;
        source.ClearValue(Canvas.LeftProperty);
        source.ClearValue(Canvas.TopProperty);
        Child = source;
        ShadowEffect = new DropShadowEffect
        {
            OffsetX = shadow.OffsetX, OffsetY = shadow.OffsetY, BlurRadius = shadow.Blur,
            Color = Color.FromArgb(shadow.Color.A, shadow.Color.R, shadow.Color.G, shadow.Color.B),
            Opacity = shadow.Opacity
        };
    }

    internal static Control Wrap(Control source, IShape shape) => shape.VisualStyle.Shadow.Enabled
        ? new ShadowPresenter(source, shape.VisualStyle.Shadow) { Tag = shape } : source;

    internal void SetVisualOpacity(double opacity)
    {
        _visualOpacity = opacity;
        OpenDarkLivery.Candidate.Core.InteractionPerformance.Count("ODG.InvalidateVisual");
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Child is not Control source) return default;
        source.Measure(Size.Infinity);
        _sourceSize = source.DesiredSize;
        // The leaf keeps its original layout size and transform. Only this appearance
        // host gets an expanded visual extent; document dimensions/handles stay fixed.
        source.Arrange(new Rect(_sourceSize));
        UpdateBounds(source);
        return _effectBounds.Size;
    }
    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Child is Control source) source.Arrange(new Rect(_sourceSize));
        return finalSize;
    }
    private void UpdateBounds(Control source)
    {
        var origin = source.RenderTransformOrigin.ToPixels(_sourceSize);
        _sourceTransform = Matrix.CreateTranslation(-origin.X, -origin.Y) *
            (source.RenderTransform?.Value ?? Matrix.Identity) * Matrix.CreateTranslation(origin.X, origin.Y);
        var localInk = source switch
        {
            VectorTextControl text => text.VisualBounds ?? new Rect(_sourceSize),
            Avalonia.Controls.Shapes.Shape { RenderedGeometry: { } geometry } vector =>
                vector.Stroke == null ? geometry.Bounds : geometry.GetRenderBounds(new Pen(vector.Stroke, vector.StrokeThickness,
                    lineCap: vector.StrokeLineCap, lineJoin: vector.StrokeJoin, miterLimit: vector.StrokeMiterLimit)),
            _ => new Rect(_sourceSize)
        };
        _inkBounds = localInk.TransformToAABB(_sourceTransform);
        _effectBounds = EffectVisualBounds(_inkBounds);
        Canvas.SetLeft(this, _documentLeft + _effectBounds.X);
        Canvas.SetTop(this, _documentTop + _effectBounds.Y);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (Child is not Control source) return;
        // A mask composites global opacity ONCE after the complete effect. Passing it
        // as PushOpacity into a drop-shadow filter can multiply caster alpha twice.
        using (context.PushOpacityMask(new SolidColorBrush(Colors.White, _visualOpacity), new Rect(_effectBounds.Size)))
        using (context.PushTransform(Matrix.CreateTranslation(-_effectBounds.X, -_effectBounds.Y)))
        using (context.PushEffect(ShadowEffect, _inkBounds))
        using (context.PushTransform(_sourceTransform)) source.Render(context);
    }

    // Effect bounds are intentionally separate from LayoutBounds and selection bounds.
    // The host's layout covers this extent so both immediate and retained rendering
    // keep the effect when its caster is outside the viewport.
    internal Rect EffectVisualBounds(Rect transformedInkBounds) =>
        transformedInkBounds.Union(transformedInkBounds.Translate(new Vector(Shadow.OffsetX, Shadow.OffsetY)).Inflate(Shadow.Blur));
}
