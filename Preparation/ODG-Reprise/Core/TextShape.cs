// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

public enum TextHorizontalAlignment { Left, Center, Right }

public interface ITextShape : IShape
{
    string Content { get; set; }
    string FontFamilyName { get; set; }
    /// <summary>Corps typographique canonique exprimé en points (pt).</summary>
    double FontSize { get; set; }
    double TrackingEm { get; set; }
    double LineHeightFactor { get; set; }
    double WordSpacingEm { get; set; }
    double BaselineShiftEm { get; set; }
    TextPathBinding? PathBinding { get; set; }
    double ScaleX { get; set; }
    double ScaleY { get; set; }
    bool IsBold { get; set; }
    bool IsItalic { get; set; }
    bool IsUnderline { get; set; }
    bool IsOverlineEnabled { get; set; }
    bool IsStrikethrough { get; set; }
    bool IsHighlightEnabled { get; set; }
    VectorColor HighlightColor { get; set; }
    TextHorizontalAlignment TextAlignment { get; set; }
    bool IsFontAvailable { get; }
    string RenderedFontFamilyName { get; }
    TextRenderBounds RenderBounds { get; }
    void UpdateRenderMetrics(double width, double height, string renderedFamilyName, bool isFontAvailable,
        ShapeBounds? visualBounds = null);
}

/// <summary>
/// Objet texte canonique indépendant de l'UI. PositionX/Y désigne le centre de sa
/// boîte typographique. FontSize est exprimé en points typographiques et les
/// bounds sont exprimés en millimètres monde. Un resize proportionnel modifie
/// exclusivement FontSize : aucun facteur d'échelle résiduel n'est conservé.
/// </summary>
internal sealed class TextShape : ShapeBase, ITextShape
{
    // Persisted compatibility layout, carried by the existing text object and renderer.
    internal Persistence.OdlTextBox? OdlV1Box { get; private set; }
    internal void SetOdlV1Box(Persistence.OdlTextBox box)
    {
        if (!double.IsFinite(box.Width + box.Height) || box.Width <= 0 || box.Height <= 0 || box.Width > 10000 || box.Height > 10000)
            throw new ArgumentException("Boîte de texte V1 invalide.");
        OdlV1Box = box;
        RecalculatePortableMetrics();
    }
    public const string DefaultContent = "Texte";
    public const string DefaultFontFamily = "Default";
    internal string? NameFit { get; set; }
    internal double ReservedWidth { get; set; }
    public const double DefaultFontSize = 28;
    public const double MinFontSize = 0.1;
    public const double MaxFontSize = 1_000;
    public const double MinTrackingEm = -.1;
    public const double MaxTrackingEm = 1;
    public const double MinLineHeightFactor = .5;
    public const double MaxLineHeightFactor = 3;
    public const double MinWordSpacingEm = -.1;
    public const double MaxWordSpacingEm = 1;
    public const double MinBaselineShiftEm = -2;
    public const double MaxBaselineShiftEm = 2;
    public const double MinScale = 0.001;
    public const double MaxScale = 1_000;
    public const int MaxContentLength = 100_000;
    public const int MaxFontFamilyLength = 512;

    private readonly List<Point> _points = new(4);
    private string _content;
    private string _fontFamilyName;
    private double _fontSize;
    private double _trackingEm;
    private double _lineHeightFactor = 1;
    private double _wordSpacingEm;
    private double _baselineShiftEm;
    private double _scaleX = 1;
    private double _scaleY = 1;
    private bool _isBold;
    private bool _isItalic;
    private bool _isUnderline;
    private bool _isOverlineEnabled;
    private bool _isStrikethrough;
    private bool _isHighlightEnabled;
    private VectorColor _highlightColor;
    private TextHorizontalAlignment _textAlignment;
    private double _centerX;
    private double _centerY;
    private double _layoutWidth;
    private double _layoutHeight;
    private TextPathBinding? _pathBinding;
    private Func<Guid, IShape?>? _pathSupportResolver;
    internal TextPathVisualState? PathVisualState { get; set; }
    public TextPathBinding? PathBinding
    {
        get => _pathBinding;
        set
        {
            if (value is { IsValid: false }) throw new ArgumentException("Invalid text path binding.", nameof(value));
            _pathBinding = value;
            PathVisualState = null;
        }
    }
    internal IShape? ResolvePathSupport() => PathBinding is { InternalPath: null } link ? _pathSupportResolver?.Invoke(link.SupportId) : null;
    internal bool TryResolvePathGeometry(out TextPathGeometry geometry)
    {
        if (PathBinding?.InternalPath is { } path) { geometry = path.Resolve(this); return true; }
        if(!TextPathGeometry.TryCreate(ResolvePathSupport(),out geometry))return false;
        geometry=geometry.Transformed(AffineGeometry.ParentTransform(this).Inverse());
        return true;
    }
    internal void AttachPathDocument(IDocument document) =>
        _pathSupportResolver = id => LinkedCloneService.Leaves(document).FirstOrDefault(shape => shape.Id == id);
    internal void AttachPathResolver(Func<Guid, IShape?> resolver) => _pathSupportResolver = resolver;
    internal override ShapeBounds GetNativeBounds() => PathBinding != null && PathVisualState is { } path
        ? path.Bounds : base.GetNativeBounds();

    public TextShape(Point position, string content = DefaultContent,
        string fontFamilyName = DefaultFontFamily, double fontSize = DefaultFontSize,
        bool isBold = false, bool isItalic = false,
        TextHorizontalAlignment textAlignment = TextHorizontalAlignment.Left,
        Guid? id = null, string? name = null, double rotationDegrees = 0,
        bool isUnderline = false, bool isStrikethrough = false,
        bool isHighlightEnabled = false, VectorColor? highlightColor = null,
        bool isOverlineEnabled = false)
        : base(ShapeType.Text, id, name, rotationDegrees)
    {
        ValidatePoint(position);
        _centerX = position.X; _centerY = position.Y;
        _content = ValidateContent(content);
        _fontFamilyName = ValidateFamily(fontFamilyName);
        _fontSize = ValidateFontSize(fontSize);
        _isBold = isBold; _isItalic = isItalic;
        _isUnderline = isUnderline; _isStrikethrough = isStrikethrough;
        _isOverlineEnabled = isOverlineEnabled;
        _isHighlightEnabled = isHighlightEnabled;
        _highlightColor = highlightColor ?? new VectorColor(255, 255, 0, 128);
        _textAlignment = Enum.IsDefined(textAlignment) ? textAlignment
            : throw new ArgumentOutOfRangeException(nameof(textAlignment));
        VisualStyle.Stroke.IsEnabled = false;
        VisualStyle.FillEnabled = true;
        VisualStyle.FillColor = VectorColor.Black;
        RenderedFontFamilyName = DefaultFontFamily;
        RecalculatePortableMetrics();
        CaptureInitialSizeReference(_layoutWidth, _layoutHeight);
    }

    public override List<Point> Points => _points;
    public override bool IsSelected { get; set; }
    public override object? Tag { get; set; }
    public string Content { get => _content; set { _content = ValidateContent(value); RecalculatePortableMetrics(); } }
    public string FontFamilyName
    {
        get => _fontFamilyName;
        set
        {
            var validated = ValidateFamily(value);
            if (string.Equals(_fontFamilyName, validated, StringComparison.Ordinal)) return;
            _fontFamilyName = validated;
            RecalculatePortableMetrics();
        }
    }
    public double FontSize
    {
        get => _fontSize;
        set
        {
            var validated = ValidateFontSize(value);
            if (Math.Abs(_fontSize - validated) <= GeometryConstants.Tolerance) return;
            _fontSize = validated;
            RecalculatePortableMetrics();
        }
    }
    public bool IsBold { get => _isBold; set { _isBold = value; RecalculatePortableMetrics(); } }
    /// <summary>Additional glyph spacing in em, scaled by FontSize, never screen pixels.</summary>
    public double TrackingEm
    {
        get => _trackingEm;
        set { if(!double.IsFinite(value) || value is < MinTrackingEm or > MaxTrackingEm) throw new ArgumentOutOfRangeException(nameof(value));
            if(_trackingEm==value)return;_trackingEm=value;RecalculatePortableMetrics(); }
    }
    /// <summary>Multiplier of the natural typographic line height; 1 retains native automatic layout.</summary>
    public double LineHeightFactor
    {
        get => _lineHeightFactor;
        set { if(!double.IsFinite(value) || value is < MinLineHeightFactor or > MaxLineHeightFactor) throw new ArgumentOutOfRangeException(nameof(value));
            if(_lineHeightFactor==value)return;_lineHeightFactor=value;RecalculatePortableMetrics(); }
    }
    public double ScaleX { get => _scaleX; set { var v = ValidateScale(value); if (Math.Abs(_scaleX - v) <= GeometryConstants.Tolerance) return; _scaleX = v; RebuildPoints(); } }
    /// <summary>Extra advance per word separator, in em; letters keep their native shaping.</summary>
    public double WordSpacingEm
    {
        get => _wordSpacingEm;
        set { if(!double.IsFinite(value) || value is < MinWordSpacingEm or > MaxWordSpacingEm) throw new ArgumentOutOfRangeException(nameof(value));
            if(_wordSpacingEm==value)return;_wordSpacingEm=value;RecalculatePortableMetrics(); }
    }
    /// <summary>Whole-object baseline offset in em. Positive raises ink in local text coordinates.
    /// The natural layout, document position and rotation pivot do not move.</summary>
    public double BaselineShiftEm
    {
        get => _baselineShiftEm;
        set { if(!double.IsFinite(value) || value is < MinBaselineShiftEm or > MaxBaselineShiftEm) throw new ArgumentOutOfRangeException(nameof(value));
            if(_baselineShiftEm==value)return;_baselineShiftEm=value;RecalculatePortableMetrics(); }
    }
    public double ScaleY { get => _scaleY; set { var v = ValidateScale(value); if (Math.Abs(_scaleY - v) <= GeometryConstants.Tolerance) return; _scaleY = v; RebuildPoints(); } }
    public bool IsItalic { get => _isItalic; set { _isItalic = value; RecalculatePortableMetrics(); } }
    public bool IsUnderline { get => _isUnderline; set => _isUnderline = value; }
    public bool IsOverlineEnabled { get => _isOverlineEnabled; set => _isOverlineEnabled = value; }
    public bool IsStrikethrough { get => _isStrikethrough; set => _isStrikethrough = value; }
    public bool IsHighlightEnabled { get => _isHighlightEnabled; set => _isHighlightEnabled = value; }
    public VectorColor HighlightColor { get => _highlightColor; set => _highlightColor = value; }
    public TextHorizontalAlignment TextAlignment { get => _textAlignment; set => _textAlignment = Enum.IsDefined(value)
        ? value : throw new ArgumentOutOfRangeException(nameof(value)); }
    public bool IsFontAvailable { get; private set; } = true;
    public string RenderedFontFamilyName { get; private set; }
    public TextRenderBounds RenderBounds { get; private set; } = new(default,null);
    internal Func<ITextShape, Point, double>? DistanceToRenderedInk { get; set; }
    public override double PositionX { get => _centerX; set => MoveTo(value, _centerY); }
    public override double PositionY { get => _centerY; set => MoveTo(_centerX, value); }
    public override double Width { get => _layoutWidth * ScaleX; set => Resize(value, Height); }
    public override double Height { get => _layoutHeight * ScaleY; set => Resize(Width, value); }

    public override void MoveTo(double x, double y)
    {
        ValidatePoint(new Point(x, y));
        _centerX = x; _centerY = y; RebuildPoints();
    }

    public override void Translate(double deltaX, double deltaY) => MoveTo(_centerX + deltaX, _centerY + deltaY);
    public override void Resize(double width, double height)
    {
        if (!double.IsFinite(width) || !double.IsFinite(height) || width <= 0 || height <= 0)
            throw new ArgumentOutOfRangeException(nameof(width));
        var currentWidth = Width;
        var currentHeight = Height;
        if (currentWidth <= GeometryConstants.Tolerance || currentHeight <= GeometryConstants.Tolerance)
            throw new InvalidOperationException("Le texte ne possède pas de dimensions redimensionnables.");
        if (OdlV1Box != null)
        {
            // Keep V1's clipping frame and implicit font metrics; resize through
            // the existing text affine scales instead of changing its font size.
            ScaleX = ValidateScale(ScaleX * width / currentWidth);
            ScaleY = ValidateScale(ScaleY * height / currentHeight);
            return;
        }
        var factorX = width / currentWidth;
        var factorY = height / currentHeight;
        if (Math.Abs(factorX - factorY) <= GeometryConstants.Tolerance * Math.Max(1, Math.Max(factorX, factorY)))
            FontSize = ValidateFontSize(FontSize * ((factorX + factorY) / 2));
        else
        {
            ScaleX = ValidateScale(ScaleX * factorX);
            ScaleY = ValidateScale(ScaleY * factorY);
        }
    }
    public override void Rotate(double deltaDegrees)
    {
        var pivot = new Point(RotationPivotX, RotationPivotY);
        var radians = deltaDegrees * Math.PI / 180;
        var cosine = Math.Cos(radians);
        var sine = Math.Sin(radians);
        var relativeX = _centerX - pivot.X;
        var relativeY = _centerY - pivot.Y;
        base.Rotate(deltaDegrees);
        _centerX = pivot.X + relativeX * cosine - relativeY * sine;
        _centerY = pivot.Y + relativeX * sine + relativeY * cosine;
        RebuildPoints();
    }

    public void UpdateRenderMetrics(double width, double height, string renderedFamilyName, bool isFontAvailable,
        ShapeBounds? visualBounds = null)
    {
        if (!double.IsFinite(width) || !double.IsFinite(height) || width < 0 || height < 0)
            throw new ArgumentOutOfRangeException(nameof(width));
        var fontSizeMm = TypographyUnits.PointsToMillimeters(FontSize);
        _layoutWidth = OdlV1Box is { } box ? box.Width : Math.Max(width, fontSizeMm * .25);
        _layoutHeight = OdlV1Box is { } frame ? frame.Height : Math.Max(height, fontSizeMm);
        RenderBounds = new(new ShapeBounds(0,0,_layoutWidth,_layoutHeight),visualBounds);
        RenderedFontFamilyName = string.IsNullOrWhiteSpace(renderedFamilyName) ? DefaultFontFamily : renderedFamilyName;
        IsFontAvailable = isFontAvailable;
        RebuildPoints();
    }

    public override IShape Clone()
    {
        var clone = new TextShape(new Point(_centerX, _centerY), Content, FontFamilyName, FontSize,
            IsBold, IsItalic, TextAlignment, name: Name, rotationDegrees: RotationDegrees,
            isUnderline: IsUnderline, isStrikethrough: IsStrikethrough,
            isHighlightEnabled: IsHighlightEnabled, highlightColor: HighlightColor,
            isOverlineEnabled: IsOverlineEnabled);
        clone.NameFit=NameFit;clone.ReservedWidth=ReservedWidth;
        clone.TrackingEm = TrackingEm; clone.LineHeightFactor = LineHeightFactor;
        clone.WordSpacingEm = WordSpacingEm; clone.BaselineShiftEm = BaselineShiftEm;
        clone.ScaleX = ScaleX; clone.ScaleY = ScaleY;
        if (OdlV1Box is { } box) clone.SetOdlV1Box(box);
        clone.PathBinding = PathBinding is { InternalPath: { } path } binding
            ? binding with { InternalPath = path.DeepCopy() } : PathBinding;
        clone._pathSupportResolver = _pathSupportResolver;
        clone.UpdateRenderMetrics(_layoutWidth, _layoutHeight, RenderedFontFamilyName, IsFontAvailable,RenderBounds.VisualBounds);
        clone.DistanceToRenderedInk = DistanceToRenderedInk;
        return CompleteCanonicalClone(clone);
    }

    private void RecalculatePortableMetrics()
    {
        if (OdlV1Box is { } box)
        {
            UpdateRenderMetrics(box.Width, box.Height, FontFamilyName, true);
            return;
        }
        var lines = Content.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        var columns = Math.Max(1, lines.Max(line => line.Length));
        var widthFactor = .6 * (IsBold ? 1.06 : 1) + (IsItalic ? .04 : 0);
        var fontSizeMm = TypographyUnits.PointsToMillimeters(FontSize);
        var wordSpaceColumns = lines.Max(line => line.Count(IsWordSeparator));
        UpdateRenderMetrics(Math.Max(0,columns * fontSizeMm * widthFactor + Math.Max(0,columns-1)*TrackingEm*fontSizeMm + wordSpaceColumns*WordSpacingEm*fontSizeMm),
            Math.Max(1, lines.Length) * fontSizeMm * 1.2 * LineHeightFactor,
            DefaultFontFamily, true);
    }

    // Ordinary and non-breaking word separators; tabs and line breaks keep their own meaning.
    internal static bool IsWordSeparator(char character) => character is ' ' or '\u00a0' or '\u202f';

    private void RebuildPoints()
    {
        using var paintTransform = GradientGeometry.Track(this);
        var halfWidth = _layoutWidth * ScaleX / 2; var halfHeight = _layoutHeight * ScaleY / 2;
        var local = new[] { new Point(-halfWidth, -halfHeight), new Point(halfWidth, -halfHeight),
            new Point(halfWidth, halfHeight), new Point(-halfWidth, halfHeight) };
        var radians = RotationDegrees * Math.PI / 180; var cosine = Math.Cos(radians); var sine = Math.Sin(radians);
        _points.Clear();
        _points.AddRange(local.Select(point => new Point(_centerX + point.X * cosine - point.Y * sine,
            _centerY + point.X * sine + point.Y * cosine)));
        ApplyGeneratedReflection(new Point(_centerX, _centerY));
    }

    private static string ValidateContent(string value) => value == null
        ? throw new ArgumentNullException(nameof(value))
        : value.Length <= MaxContentLength ? value : throw new ArgumentException("Le contenu texte est trop long.", nameof(value));
    private static string ValidateFamily(string value) => string.IsNullOrWhiteSpace(value) || value.Length > MaxFontFamilyLength
        ? throw new ArgumentException("La famille de police est invalide.", nameof(value)) : value;
    private static double ValidateFontSize(double value) => double.IsFinite(value) && value is >= MinFontSize and <= MaxFontSize
        ? value : throw new ArgumentOutOfRangeException(nameof(value));
    private static double ValidateScale(double value) => double.IsFinite(value) && value is >= MinScale and <= MaxScale
        ? value : throw new ArgumentOutOfRangeException(nameof(value));
    private static void ValidatePoint(Point point)
    {
        if (!double.IsFinite(point.X) || !double.IsFinite(point.Y) || Math.Abs(point.X) > GeometryConstants.MaxCoordinate || Math.Abs(point.Y) > GeometryConstants.MaxCoordinate)
            throw new ArgumentOutOfRangeException(nameof(point));
    }
}
