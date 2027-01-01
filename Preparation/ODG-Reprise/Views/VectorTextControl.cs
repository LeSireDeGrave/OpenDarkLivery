// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Views;

/// <summary>
/// Rendu vectoriel canonique du texte. BuildGeometry fournit les contours réels
/// des glyphes et décorations ; cette frontière est réutilisable par Texte→courbes.
/// </summary>
internal sealed class VectorTextControl : Control
{
    private readonly ITextShape _text;
    private readonly FontFamily _fontFamily;
    private readonly TextBox? _inputBackend;
    private readonly IBrush? _editingForeground;
    private readonly IBrush? _selectionBrush;
    private FormattedText? _formatted;
    private Geometry? _geometry;
    private Geometry? _highlightGeometry;
    private IReadOnlyList<TextDecorationSegment> _decorationSegments = Array.Empty<TextDecorationSegment>();
    private double _padding;
    private Size _layoutSize;
    private TextPathLayout? _pathLayout;
    private Matrix _pathWorldToLocal;
    internal TextPathLayout? PathLayout => _pathLayout;

    // Only the local, read-only outlines are common. Placement, brushes and
    // selection belong to the individual control. Drop the index after drawing.
    internal sealed class LayoutPass
    {
        private readonly Dictionary<string, ResolvedTextFont> _fonts = new();
        private readonly Dictionary<LayoutKey, VectorTextControl> _layouts = new();

        internal ResolvedTextFont Resolve(string name)
        {
            if (!_fonts.TryGetValue(name, out var font))
                _fonts.Add(name, font = TextFontResolver.Resolve(name));
            return font;
        }

        internal void Measure(VectorTextControl control)
        {
            if (control._inputBackend == null &&
                control._text is TextShape { PathBinding: null, OdlV1Box: null } text &&
                TextSpacingLayout.IsDefault(text))
            {
                var key = new LayoutKey(control._fontFamily, text.Content, text.FontSize,
                    text.IsBold, text.IsItalic, text.TextAlignment, OutlineInflation(text),
                    DecorationRenderPlan(text), CultureInfo.CurrentCulture);
                text.PathVisualState = null;
                if (_layouts.TryGetValue(key, out var first))
                {
                    control._geometry = first._geometry;
                    control._highlightGeometry = first._highlightGeometry;
                    control._layoutSize = first._layoutSize;
                    control._padding = first._padding;
                    control._decorationSegments = first._decorationSegments;
                    control.ReferenceMetrics = first.ReferenceMetrics;
                }
                else _layouts.Add(key, control);
                control._fixedLayout = true;
            }
            control.Measure(Size.Infinity);
        }

        private readonly record struct LayoutKey(FontFamily Family, string Content, double Size,
            bool Bold, bool Italic, TextHorizontalAlignment Alignment, double Padding,
            TextDecorationRenderPlan Decorations, CultureInfo Culture);
    }

    private bool _fixedLayout;

    public VectorTextControl(ITextShape text, FontFamily fontFamily, TextBox? inputBackend = null,
        IBrush? editingForeground = null, IBrush? selectionBrush = null)
    {
        _text = text ?? throw new ArgumentNullException(nameof(text));
        _fontFamily = fontFamily ?? throw new ArgumentNullException(nameof(fontFamily));
        _inputBackend = inputBackend;
        _editingForeground = editingForeground;
        _selectionBrush = selectionBrush;
        IsHitTestVisible = inputBackend == null;
        Tag = text;
        DetachedFromVisualTree += (_, _) => _pathLayout?.Dispose();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (!_fixedLayout || ReferenceMetrics == null) BuildGeometry();
        if (_text is TextShape { OdlV1Box: { } box }) return new Size(box.Width, box.Height);
        return new Size(
            Math.Max(_layoutSize.Width + _padding * 2,
                TypographyUnits.PointsToMillimeters(_text.FontSize) * .25),
            Math.Max(_layoutSize.Height + _padding * 2,
                TypographyUnits.PointsToMillimeters(_text.FontSize)));
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (_geometry == null) BuildGeometry();
        if (_text is TextShape { OdlV1Box: { } box } && _inputBackend == null)
        {
            using (context.PushClip(new Rect(0, 0, box.Width, box.Height)))
                context.DrawText(_formatted!, default);
            return;
        }
        if (_inputBackend != null)
        {
            RenderEditingSurface(context);
            return;
        }
        if (_text.IsHighlightEnabled && _highlightGeometry != null)
            context.DrawGeometry(Brush(_text.HighlightColor), null, _highlightGeometry);
        IBrush fill = _text.VisualStyle.FillEnabled ? _text.VisualStyle.FillGradient is { } paint
            ? GradientBrushFactory.Create(paint,_geometry?.Bounds??default,p=>GradientBrushFactory.TextLocal(_text,p)) : Brush(_text.VisualStyle.FillColor) : Brushes.Transparent;
        var pen = _text.VisualStyle.Stroke.IsEnabled
            ? new Pen(Brush(_text.VisualStyle.Stroke.Color), _text.VisualStyle.Stroke.Width)
            : null;
        if (_geometry != null)
        {
            context.DrawGeometry(fill, _pathLayout == null ? pen : null, _geometry);
            if (_pathLayout is { } path && pen != null)
                using (context.PushTransform(_pathWorldToLocal)) context.DrawGeometry(null, pen, path.GlyphGeometry);
        }
        DrawDecorations(context, null);
    }

    internal Geometry? GlyphGeometry => _geometry;
    internal Geometry? HighlightGeometry => _highlightGeometry;
    internal IReadOnlyList<TextDecorationSegment> DecorationSegments => _decorationSegments;
    internal TextReferenceMetrics? ReferenceMetrics { get; private set; }
    // Selection only: neither MeasureOverride nor glyph/decorations positioning uses this.
    internal Rect? VisualBounds
    {
        get
        {
            if (_pathLayout is { } path) return path.VisualBounds.TransformToAABB(_pathWorldToLocal);
            Rect? bounds=null;
            void Include(Rect rect)
            {
                if(rect.Width>0 && rect.Height>0) bounds=bounds?.Union(rect) ?? rect;
            }
            if(_geometry is { } glyphs && (_inputBackend!=null || _text.VisualStyle.FillEnabled || _text.VisualStyle.Stroke.IsEnabled))
            {
                if(glyphs.Bounds.Width>0 && glyphs.Bounds.Height>0)
                    Include(_inputBackend==null && _text.VisualStyle.Stroke.IsEnabled
                        ? glyphs.GetRenderBounds(new Pen(Brushes.Black,_text.VisualStyle.Stroke.Width)) : glyphs.Bounds);
            }
            foreach(var segment in _decorationSegments)
                Include(new Rect(segment.Start.X,segment.Start.Y-segment.Thickness/2,
                    segment.End.X-segment.Start.X,segment.Thickness));
            if(_inputBackend==null && _text.IsHighlightEnabled && _highlightGeometry is { } highlight)
                Include(highlight.Bounds);
            // Blank text retains a typographic fallback at its actual editing baseline.
            return bounds ?? (_text.BaselineShiftEm!=0
                ? new Rect(_layoutSize).Translate(new Vector(_padding,_padding+TextSpacingLayout.BaselineOffset(_text))) : null);
        }
    }
    internal void UpdateDocumentRenderMetrics(string renderedFamilyName,bool available)
    {
        var visual=VisualBounds;
        _text.UpdateRenderMetrics(DesiredSize.Width,DesiredSize.Height,renderedFamilyName,available,
            visual is { } r ? new ShapeBounds(r.Left,r.Top,r.Right,r.Bottom) : null);
        if (_text is TextShape text && _pathLayout == null && _inputBackend == null)
        {
            var ink = new List<Geometry>();
            if (_geometry is { } glyphs && glyphs.Bounds.Width > 0 && glyphs.Bounds.Height > 0)
            {
                if (text.VisualStyle.FillEnabled) ink.Add(glyphs);
                if (text.VisualStyle.Stroke.IsEnabled)
                    ink.Add(glyphs.GetWidenedGeometry(new Pen(Brushes.Black, text.VisualStyle.Stroke.Width)));
            }
            if (text.IsHighlightEnabled && _highlightGeometry is { } highlight)
                ink.Add(highlight);
            foreach (var segment in _decorationSegments)
                ink.Add(new LineGeometry(segment.Start, segment.End)
                    .GetWidenedGeometry(new Pen(Brushes.Black, segment.Thickness)));
            text.DistanceToRenderedInk = new TextInkHitGeometry(ink).DistanceTo;
        }
    }
    internal Geometry? EditingSelectionGeometry
    {
        get
        {
            if (_formatted == null) BuildGeometry();
            if (_formatted == null || _inputBackend == null) return null;
            var (start, count) = EditingSelectionRange(_inputBackend.SelectionStart, _inputBackend.SelectionEnd);
            if (_pathLayout is { } path) return count == 0 ? null : PathLocal(path.Selection(start, count));
            if(!TextSpacingLayout.IsDefault(_text))
            {
                using var layout=TextSpacingLayout.Create(_text,_fontFamily,_inputBackend.Text ?? "");
                return count==0 ? null : TextSpacingLayout.Highlight(layout,new Avalonia.Point(_padding,_padding+TextSpacingLayout.BaselineOffset(_text)),start,count);
            }
            return count == 0 ? null : _formatted.BuildHighlightGeometry(new Avalonia.Point(_padding, _padding), start, count);
        }
    }
    internal int EditingIndexAt(Avalonia.Point local)
    {
        using var layout=CreateEditingLayout();
        return layout.HitTestPoint(new(local.X-_padding,local.Y-_padding-TextSpacingLayout.BaselineOffset(_text))).TextPosition;
    }

    internal Rect EditingCaretBounds
    {
        get
        {
            if (_inputBackend == null) return default;
            var origin = new Avalonia.Point(_padding, _padding+TextSpacingLayout.BaselineOffset(_text));
            using var layout=CreateEditingLayout();
            var caret = layout.HitTestTextPosition(
                Math.Clamp(_inputBackend.CaretIndex, 0, (_inputBackend.Text ?? string.Empty).Length));
            return new Rect(origin.X + caret.X, origin.Y + caret.Y,
                Math.Max(.2, _inputBackend.FontSize / 24), caret.Height);
        }
    }
    internal static double OutlineInflation(ITextShape text) =>
        text.VisualStyle.Stroke.IsEnabled ? text.VisualStyle.Stroke.Width / 2 : 0;
    internal static (int Start, int Count) EditingSelectionRange(int selectionStart, int selectionEnd) =>
        (Math.Min(selectionStart, selectionEnd), Math.Abs(selectionEnd - selectionStart));
    internal static TextDecorationRenderPlan DecorationRenderPlan(ITextShape text) =>
        new(text.IsUnderline, text.IsOverlineEnabled, text.IsStrikethrough);

    private void DrawDecorations(DrawingContext context, IBrush? overrideBrush)
    {
        if (_pathLayout is { } path)
        {
            var brush = overrideBrush ?? (_text.VisualStyle.FillEnabled || !_text.VisualStyle.Stroke.IsEnabled
                ? Brush(_text.VisualStyle.FillColor) : Brush(_text.VisualStyle.Stroke.Color));
            using (context.PushTransform(_pathWorldToLocal))
                foreach (var decoration in path.Decorations)
                    context.DrawGeometry(null, new Pen(brush, decoration.Thickness), decoration.Geometry);
            return;
        }
        if (_decorationSegments.Count == 0) return;
        var color = overrideBrush ?? (_text.VisualStyle.FillEnabled || !_text.VisualStyle.Stroke.IsEnabled
            ? Brush(_text.VisualStyle.FillColor)
            : Brush(_text.VisualStyle.Stroke.Color));
        foreach (var segment in _decorationSegments)
            context.DrawLine(new Pen(color, segment.Thickness), segment.Start, segment.End);
    }

    private void RenderEditingSurface(DrawingContext context)
    {
        if (_formatted == null || _inputBackend == null) return;
        var origin = new Avalonia.Point(_padding, _padding);
        var selection = EditingSelectionGeometry;
        if (selection != null) context.DrawGeometry(_selectionBrush ?? Brushes.DodgerBlue, null, selection);
        if (_geometry != null)
            context.DrawGeometry(_editingForeground ?? Brushes.White, null, _geometry);
        DrawDecorations(context, _editingForeground ?? Brushes.White);

        if (_pathLayout is { } path)
        {
            using (context.PushTransform(_pathWorldToLocal))
                context.DrawGeometry(null, new Pen(_editingForeground ?? Brushes.White,
                    Math.Max(.05, TypographyUnits.PointsToMillimeters(_text.FontSize) / 24)), path.Caret(_inputBackend.CaretIndex));
            return;
        }
        var caret = EditingCaretBounds;
        context.DrawLine(new Pen(_editingForeground ?? Brushes.White, caret.Width),
            caret.TopLeft, caret.BottomLeft);
    }

    private TextLayout CreateEditingLayout()
    {
        var backend = _inputBackend ?? throw new InvalidOperationException("Aucun backend d'édition actif.");
        if(!TextSpacingLayout.IsDefault(_text))return TextSpacingLayout.Create(_text,_fontFamily,backend.Text ?? "");
        return new TextLayout(backend.Text ?? string.Empty,
            new Typeface(_fontFamily, backend.FontStyle, backend.FontWeight),
            backend.FontSize, _editingForeground ?? Brushes.White,
            backend.TextAlignment, TextWrapping.NoWrap, TextTrimming.None,
            MainWindow.CreateTextDecorations(_text));
    }

    private void BuildGeometry()
    {
        var fontSize = TypographyUnits.PointsToMillimeters(_text.FontSize);
        var typeface = new Typeface(_fontFamily,
            _text.IsItalic ? FontStyle.Italic : FontStyle.Normal,
            _text.IsBold ? FontWeight.Bold : FontWeight.Normal);
        _formatted = new FormattedText(_inputBackend?.Text ?? _text.Content, CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight, typeface, fontSize,
            _inputBackend != null
                ? _editingForeground ?? Brushes.White
                : _text.VisualStyle.FillEnabled ? Brush(_text.VisualStyle.FillColor) : Brushes.Transparent)
        {
            TextAlignment = _text.TextAlignment switch
            {
                TextHorizontalAlignment.Center => TextAlignment.Center,
                TextHorizontalAlignment.Right => TextAlignment.Right,
                _ => TextAlignment.Left
            }
        };
        _padding = OutlineInflation(_text);
        var origin = new Avalonia.Point(_padding, _padding+TextSpacingLayout.BaselineOffset(_text));
        if (_text is TextShape { OdlV1Box: { } box })
        {
            _padding = 0;
            _formatted.MaxTextWidth = box.Width;
            _formatted.MaxTextHeight = box.Height;
            _layoutSize = new Size(box.Width, box.Height);
            _geometry = _formatted.BuildGeometry(default);
            _highlightGeometry = _formatted.BuildHighlightGeometry(default);
            _decorationSegments = Array.Empty<TextDecorationSegment>();
            return;
        }
        _layoutSize=new Size(_formatted.WidthIncludingTrailingWhitespace,_formatted.Height);
        if(!TextSpacingLayout.IsDefault(_text))
        {
            var content=_inputBackend?.Text ?? _text.Content;
            using var layout=TextSpacingLayout.Create(_text,_fontFamily,content);
            _layoutSize=new Size(layout.WidthIncludingTrailingWhitespace,layout.Height);
            _geometry=TextSpacingLayout.GlyphGeometry(layout,origin);
            _highlightGeometry=TextSpacingLayout.Highlight(layout,origin,0,content.Length);
            var frame=new Size(Math.Max(_layoutSize.Width+_padding*2,fontSize*.25),Math.Max(_layoutSize.Height+_padding*2,fontSize));
            ReferenceMetrics=TextReferenceMetrics.Measure(layout,typeface,fontSize,origin,frame,_geometry);
            _decorationSegments=ReferenceMetrics.Decorations(DecorationRenderPlan(_text),_padding);
            BuildPathGeometry();
            return;
        }
        _geometry = _formatted.BuildGeometry(origin);
        _highlightGeometry = _formatted.BuildHighlightGeometry(origin);
        _decorationSegments = BuildDecorationSegments(typeface, fontSize, origin);
        BuildPathGeometry();
    }

    private Geometry PathLocal(Geometry world)
    {
        var local = new GeometryGroup { FillRule = FillRule.NonZero, Transform = new MatrixTransform(_pathWorldToLocal) };
        local.Children.Add(world); return local;
    }
    private void BuildPathGeometry()
    {
        _pathLayout?.Dispose(); _pathLayout = null;
        if (_text is not TextShape text) return;
        text.PathVisualState = null;
        var content = _inputBackend?.Text ?? text.Content;
        if (text.PathBinding == null || content.Contains('\r') || content.Contains('\n') ||
            !text.TryResolvePathGeometry(out var path)) return;
        _pathLayout = new TextPathLayout(text, _fontFamily, path, content);
        var fontSize = TypographyUnits.PointsToMillimeters(text.FontSize);
        var width = Math.Max(_layoutSize.Width + _padding * 2, fontSize * .25);
        var height = Math.Max(_layoutSize.Height + _padding * 2, fontSize);
        var toWorld = Matrix.CreateTranslation(-width / 2, -height / 2) *
            Matrix.CreateScale(text.ScaleX, text.ScaleY * (text.Reflection.FlipY ? -1 : 1)) *
            Matrix.CreateRotation(ReflectionGeometry.VisualRotation(text) * Math.PI / 180) *
            Matrix.CreateTranslation(text.PositionX, text.PositionY);
        _pathWorldToLocal = toWorld.Invert();
        _geometry = PathLocal(_pathLayout.GlyphGeometry);
        _highlightGeometry = PathLocal(_pathLayout.HighlightGeometry);
        _decorationSegments = Array.Empty<TextDecorationSegment>();
        var bounds = _pathLayout.VisualBounds;
        text.PathVisualState = new(new ShapeBounds(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom),
            _pathLayout.Anchor.Position, _pathLayout.Anchor.Tangent, _pathLayout.DistanceToInk, _pathLayout.Overflows, _pathLayout.AdvanceMm);
    }

    private IReadOnlyList<TextDecorationSegment> BuildDecorationSegments(Typeface typeface, double fontSize, Avalonia.Point origin)
    {
        using var layout = new TextLayout(_inputBackend?.Text ?? _text.Content, typeface, fontSize, Brushes.Black,
            _formatted?.TextAlignment ?? TextAlignment.Left, TextWrapping.NoWrap, TextTrimming.None);
        var frame=new Size(Math.Max((_formatted?.WidthIncludingTrailingWhitespace ?? 0)+_padding*2,fontSize*.25),
            Math.Max((_formatted?.Height ?? 0)+_padding*2,fontSize));
        ReferenceMetrics=TextReferenceMetrics.Measure(layout,typeface,fontSize,origin,frame,_geometry);
        return ReferenceMetrics.Decorations(DecorationRenderPlan(_text),_padding);
    }

    internal static IReadOnlyList<TextDecorationSegment> CreateDecorationSegments(
        TextDecorationRenderPlan plan,
        IReadOnlyList<TextDecorationLineMetrics> lines,
        double underlineOffset, double underlineThickness,
        double overlineOffset, double overlineThickness,
        double strikethroughOffset, double strikethroughThickness)
    {
        var result = new List<TextDecorationSegment>();
        foreach (var line in lines)
        {
            if (line.Width <= 0) continue;
            if (plan.Underline)
                result.Add(new TextDecorationSegment(
                    new Avalonia.Point(line.Left, line.Baseline + underlineOffset),
                    new Avalonia.Point(line.Left + line.Width, line.Baseline + underlineOffset), underlineThickness));
            if (plan.Overline)
                result.Add(new TextDecorationSegment(
                    new Avalonia.Point(line.Left, line.Baseline + overlineOffset),
                    new Avalonia.Point(line.Left + line.Width, line.Baseline + overlineOffset), overlineThickness));
            if (plan.Strikethrough)
                result.Add(new TextDecorationSegment(
                    new Avalonia.Point(line.Left, line.Baseline + strikethroughOffset),
                    new Avalonia.Point(line.Left + line.Width, line.Baseline + strikethroughOffset), strikethroughThickness));
        }
        return result;
    }

    private static SolidColorBrush Brush(VectorColor color) =>
        new(Color.FromArgb(color.A, color.R, color.G, color.B));
}

internal readonly record struct TextDecorationSegment(Avalonia.Point Start, Avalonia.Point End, double Thickness);
internal readonly record struct TextDecorationLineMetrics(double Left, double Width, double Baseline);
internal readonly record struct TextDecorationRenderPlan(bool Underline, bool Overline, bool Strikethrough);
