using System;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Services;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate.ViewModels;

public sealed partial class ShapePropertiesViewModel : INotifyPropertyChanged, IDisposable
{
    private bool _isAspectRatioLocked = true;
    private readonly ISelectionService _selectionService;
    private readonly Action<IShape>? _shapeChanged;
    private readonly Func<PropertyUpdateKind, IDisposable>? _beginUpdate;
    private readonly Action<IReadOnlyList<IShape>>? _validateEdit;
    private int _selectionUpdateDepth;
    private PropertyUpdateKind _selectionUpdateKind;
    private readonly UserFontLibraryService? _userFontLibrary;
    private readonly CultureInfo _culture;
    private readonly Func<IShape, bool> _isEffectivelyLocked;
    private readonly Func<IShape, bool> _canEditPaint;
    private readonly Func<IShape, ShapeEditingLocks, bool> _canEditOperation;
    private readonly Action<string, IReadOnlyList<IShapeStateSnapshot>, IReadOnlyList<IShapeStateSnapshot>>? _recordHistory;
    internal Func<IShape, string, double?>? LinkedNumericValue { get; set; }
    internal Func<IShape, string, double, bool>? LinkedNumericTransform { get; set; }
    private string _errorMessage = "";
    private ITypedPathShape? _editedPath;
    private IReadOnlyCollection<Guid> _selectedPathNodeIds = Array.Empty<Guid>();
    private IReadOnlyList<TextFontChoice> _availableTextFonts;

    public ShapePropertiesViewModel(
        ISelectionService selectionService,
        Action<IShape>? shapeChanged = null,
        UserFontLibraryService? userFontLibrary = null,
        CultureInfo? culture = null,
        Func<IShape, bool>? isEffectivelyLocked = null,
        Action<string, IReadOnlyList<IShapeStateSnapshot>, IReadOnlyList<IShapeStateSnapshot>>? recordHistory = null,
        Func<IShape, bool>? canEditPaint = null,
        Func<IShape, ShapeEditingLocks, bool>? canEditOperation = null,
        Func<PropertyUpdateKind, IDisposable>? beginUpdate = null,
        OpenDarkLivery.Candidate.Viewport.GroupTransformationState? groupTransformationState = null,
        Action<IReadOnlyList<IShape>>? validateEdit = null)
    {
        _selectionService = selectionService ?? throw new ArgumentNullException(nameof(selectionService));
        _shapeChanged = shapeChanged;
        _beginUpdate = beginUpdate;
        _validateEdit = validateEdit;
        _propertyGroupTransformation = groupTransformationState ?? new();
        _userFontLibrary = userFontLibrary;
        _culture = culture ?? CultureInfo.CurrentCulture;
        _isEffectivelyLocked = isEffectivelyLocked ?? (shape => shape.IsLocked);
        _canEditPaint = shape => shape is not LinkedCloneShape && (canEditPaint?.Invoke(shape) ?? (shape.IsVisible && !_isEffectivelyLocked(shape)));
        _recordHistory = recordHistory;
        _canEditOperation = canEditOperation ?? ((shape, operation) => !_isEffectivelyLocked(shape) && ShapeEditPolicy.CanEdit(null, shape, operation));
        _availableTextFonts = TextFontResolver.AvailableChoices();
        _selectionService.SelectionChanged += OnSelectionChanged;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public event Action<string>? ColorApplied;

    public int SelectionCount => _selectionService.GetSelectionCount();
    public bool HasNoSelection => SelectionCount == 0;
    public bool HasSingleSelection => SelectionCount == 1;
    public bool HasMultipleSelection => SelectionCount > 1;
    public string SelectionStatus => HasNoSelection
        ? "Aucun objet sélectionné"
        : $"{SelectionCount} objets sélectionnés";
    public string SelectedTypes => HasMultipleSelection
        ? string.Join(", ", _selectionService.GetSelectedShapes().Select(shape => shape.Type).Distinct())
        : "";
    public bool HasLinkedCloneSelection => _selectionService.GetSelectedShapes().Any(s => s is LinkedCloneShape);
    public bool ShowsAppearance => SelectionCount > 0 && _selectionService.GetSelectedShapes().Any(shape => shape is not IGroupShape and not LinkedCloneShape);
    public bool ShowsStroke => _selectionService.GetSelectedShapes().Any(shape => shape is not IGroupShape and not LinkedCloneShape);
    public bool? StrokeEnabled
    {
        get => CommonValue<bool>(shape => shape.VisualStyle.Stroke.IsEnabled);
        set { if (value.HasValue) ApplySelection(shape => shape.VisualStyle.Stroke.IsEnabled = value.Value); }
    }
    public string StrokeColor
    {
        get => CommonText(shape => shape.VisualStyle.Stroke.Color.ToHex());
        set => ApplyColor(value, (shape, color) => shape.VisualStyle.Stroke.Color = color, nameof(StrokeColor));
    }
    public string StrokeColorPreview => StrokeColor == "Multiple" ? "#00000000" : StrokeColor;
    public string CommonStrokeWidth
    {
        get => CommonText(shape => shape.VisualStyle.Stroke.Width.ToString("F2", _culture));
        set => ApplyCommonNumber(value, (shape, number) => shape.VisualStyle.Stroke.Width = number, nameof(CommonStrokeWidth));
    }
    public bool ShowsFill => _selectionService.GetSelectedShapes().Any(CanFill);
    public bool? FillEnabled
    {
        get => CommonValue<bool>(shape => CanFill(shape) ? shape.VisualStyle.FillEnabled : null);
        set { if (value.HasValue) ApplySelection(shape => { if (CanFill(shape)) shape.VisualStyle.FillEnabled = value.Value; }); }
    }
    public string FillColor
    {
        get => CommonText(shape => CanFill(shape) ? shape.VisualStyle.FillGradient != null ? "Multiple" : shape.VisualStyle.FillColor.ToHex() : null);
        set => ApplyColor(value, (shape, color) => { if (CanFill(shape)) { if(shape.VisualStyle.StainedGlass is { } glass) { if(glass.ActiveRegionId is { } id)shape.VisualStyle.StainedGlass=glass.Paint(id,color); } else { shape.VisualStyle.FillColor = color; shape.VisualStyle.FillGradient = null; } } }, nameof(FillColor));
    }
    public string FillColorPreview => FillColor == "Multiple" ? "#00000000" : FillColor;
    public void SwapFillAndStroke()
    {
        EndGradientInteraction();
        var shapes = _selectionService.GetSelectedShapes().Where(_canEditPaint).ToArray();
        if (shapes.Any(shape => !CanFill(shape) || shape is IGroupShape ||
            shape.VisualStyle.FillGradient != null || shape.VisualStyle.StainedGlass != null))
        {
            ErrorMessage = "Permutation impossible : le contour accepte uniquement une couleur unie et chaque objet doit accepter un remplissage. Aucun style modifié.";
            return;
        }
        ApplySelection(shape =>
        {
            var style = shape.VisualStyle;
            var keys=(style.FillKey,style.Stroke.Key);
            (style.FillColor, style.Stroke.Color) = (style.Stroke.Color, style.FillColor);
            (style.Stroke.Key,style.FillKey)=keys;
            (style.FillEnabled, style.Stroke.IsEnabled) = (style.Stroke.IsEnabled, style.FillEnabled);
        }, "Permuter Contour ↔ Remplissage", _canEditPaint);
    }
    public string StyleOpacity
    {
        get => CommonText(shape => shape.VisualStyle.Opacity.ToString("F2", _culture));
        set => ApplyCommonNumber(value, (shape, number) => shape.VisualStyle.Opacity = number, nameof(StyleOpacity));
    }

    public string Name
    {
        get => GetSelectedShape()?.Name ?? "";
        set => Apply(shape => shape.Name = value, nameof(Name));
    }

    public string Type => GetSelectedShape() is { } selectedShape
        ? selectedShape is CompoundPathShape ? "Chemin composé" : ShapeCatalog.Get(selectedShape.Type).DisplayName
        : "";
    public bool IsGroup => GetSelectedShape() is IGroupShape;
    public bool ShowsText => GetSelectedShape() is ITextShape;
    public string TextContent
    {
        get => (GetSelectedShape() as ITextShape)?.Content ?? "";
        set => Apply(shape => ((ITextShape)shape).Content = value, nameof(TextContent));
    }
    public IReadOnlyList<string> AvailableFontFamilies =>
        _availableTextFonts.Select(choice => choice.FamilyName).ToArray();
    public IReadOnlyList<TextFontChoice> AvailableTextFonts => _availableTextFonts;
    public TextFontChoice? SelectedTextFont
    {
        get => GetSelectedShape() is ITextShape text
            ? AvailableTextFonts.FirstOrDefault(choice => string.Equals(choice.FamilyName,text.FontFamilyName,StringComparison.OrdinalIgnoreCase))
                ?? new TextFontChoice(text.FontFamilyName,TextFontSource.System)
            : null;
        set
        {
            if (value == null || string.Equals(value.FamilyName, TextFontFamily, StringComparison.OrdinalIgnoreCase))
                return;
            TextFontFamily = value.FamilyName;
        }
    }
    public bool CanDeleteSelectedTextFont => GetSelectedShape() is ITextShape text && TextFontResolver.IsUserFont(text.FontFamilyName);
    public bool ShowsUserFontClassification => SelectedUserFont != null;
    public string[] UserFontClassificationLabels { get; } = { "Standard", "Trait fin", "Single-Stroke", "Stencil" };
    public string SelectedUserFontClassificationLabel
    {
        get => SelectedUserFont?.Classification switch
        {
            UserFontClassification.FineStroke => "Trait fin",
            UserFontClassification.SingleStroke => "Single-Stroke",
            UserFontClassification.Stencil => "Stencil",
            _ => "Standard"
        };
        set
        {
            var font = SelectedUserFont;
            if (font == null || _userFontLibrary == null) return;
            var classification = value switch
            {
                "Trait fin" => UserFontClassification.FineStroke,
                "Single-Stroke" => UserFontClassification.SingleStroke,
                "Stencil" => UserFontClassification.Stencil,
                _ => UserFontClassification.Standard
            };
            if (font.Classification == classification) return;
            var result = _userFontLibrary.SetClassification(font.FamilyName, classification);
            if (!result.Succeeded) { ErrorMessage = result.Diagnostic ?? "Classification impossible."; return; }
            RefreshAvailableFonts();
            NotifyFontMetadataProperties();
        }
    }
    public string UserFontCenterlineStatus => SelectedUserFont?.CenterlineGeometryAvailable == true
        ? "Géométrie centerline disponible"
        : "Géométrie centerline indisponible";
    public string TextFontFamily
    {
        get => (GetSelectedShape() as ITextShape)?.FontFamilyName ?? "";
        set
        {
            // Un ComboBox Avalonia éditable émet brièvement "" lorsqu'il remplace
            // son texte par un élément sélectionné. Ce n'est pas une demande de
            // changement canonique et ne doit pas produire une fausse erreur.
            if (string.IsNullOrWhiteSpace(value)) return;
            if (string.Equals(value, (GetSelectedShape() as ITextShape)?.FontFamilyName,
                StringComparison.OrdinalIgnoreCase)) return;
            Apply(shape => ((ITextShape)shape).FontFamilyName = value, nameof(TextFontFamily));
        }
    }
    /// <summary>Corps typographique édité et stocké en points (pt).</summary>
    public string TextFontSizePoints
    {
        get => Format((GetSelectedShape() as ITextShape)?.FontSize);
        set => ApplyNumber(value, (shape, points) =>
            ((ITextShape)shape).FontSize = points,
            nameof(TextFontSizePoints));
    }
    public bool TextBold
    {
        get => (GetSelectedShape() as ITextShape)?.IsBold ?? false;
        set => Apply(shape => ((ITextShape)shape).IsBold = value, nameof(TextBold));
    }
    public string TextTrackingEm
    {
        get => Format((GetSelectedShape() as ITextShape)?.TrackingEm);
        set => ApplyNumber(value,(shape,number)=>((ITextShape)shape).TrackingEm=number,nameof(TextTrackingEm));
    }
    public string TextLineHeightPercent
    {
        get => Format((GetSelectedShape() as ITextShape)?.LineHeightFactor*100);
        set => ApplyNumber(value,(shape,number)=>((ITextShape)shape).LineHeightFactor=number/100,nameof(TextLineHeightPercent));
    }
    public bool TextItalic
    {
        get => (GetSelectedShape() as ITextShape)?.IsItalic ?? false;
        set => Apply(shape => ((ITextShape)shape).IsItalic = value, nameof(TextItalic));
    }
    public string TextWordSpacingEm
    {
        get => Format((GetSelectedShape() as ITextShape)?.WordSpacingEm);
        set => ApplyNumber(value,(shape,number)=>((ITextShape)shape).WordSpacingEm=number,nameof(TextWordSpacingEm));
    }
    public string TextBaselineShiftEm
    {
        get => Format((GetSelectedShape() as ITextShape)?.BaselineShiftEm);
        set => ApplyNumber(value,(shape,number)=>((ITextShape)shape).BaselineShiftEm=number,nameof(TextBaselineShiftEm));
    }
    public bool TextUnderline
    {
        get => (GetSelectedShape() as ITextShape)?.IsUnderline ?? false;
        set => Apply(shape => ((ITextShape)shape).IsUnderline = value, nameof(TextUnderline));
    }
    public bool TextOverline
    {
        get => (GetSelectedShape() as ITextShape)?.IsOverlineEnabled ?? false;
        set => Apply(shape => ((ITextShape)shape).IsOverlineEnabled = value, nameof(TextOverline));
    }
    public bool TextStrikethrough
    {
        get => (GetSelectedShape() as ITextShape)?.IsStrikethrough ?? false;
        set => Apply(shape => ((ITextShape)shape).IsStrikethrough = value, nameof(TextStrikethrough));
    }
    public bool TextHighlightEnabled
    {
        get => (GetSelectedShape() as ITextShape)?.IsHighlightEnabled ?? false;
        set => Apply(shape => ((ITextShape)shape).IsHighlightEnabled = value, nameof(TextHighlightEnabled));
    }
    public string TextHighlightColor
    {
        get => (GetSelectedShape() as ITextShape)?.HighlightColor.ToHex() ?? "#80FFFF00";
        set => ApplyColor(value, (shape, color) => ((ITextShape)shape).HighlightColor = color, nameof(TextHighlightColor));
    }
    public string[] TextAlignmentLabels { get; } = { "Gauche", "Centre", "Droite" };
    public bool IsTextAlignedLeft => (GetSelectedShape() as ITextShape)?.TextAlignment == TextHorizontalAlignment.Left;
    public bool IsTextAlignedCenter => (GetSelectedShape() as ITextShape)?.TextAlignment == TextHorizontalAlignment.Center;
    public bool IsTextAlignedRight => (GetSelectedShape() as ITextShape)?.TextAlignment == TextHorizontalAlignment.Right;
    public void SetTextAlignment(TextHorizontalAlignment alignment)
    {
        if (!Enum.IsDefined(alignment)) throw new ArgumentOutOfRangeException(nameof(alignment));
        if ((GetSelectedShape() as ITextShape)?.TextAlignment == alignment) return;
        Apply(shape => ((ITextShape)shape).TextAlignment = alignment, nameof(TextAlignmentLabel));
    }
    public string TextAlignmentLabel
    {
        get => (GetSelectedShape() as ITextShape)?.TextAlignment switch
        { TextHorizontalAlignment.Center => "Centre", TextHorizontalAlignment.Right => "Droite", _ => "Gauche" };
        set => Apply(shape => ((ITextShape)shape).TextAlignment = value switch
        { "Centre" => TextHorizontalAlignment.Center, "Droite" => TextHorizontalAlignment.Right, _ => TextHorizontalAlignment.Left }, nameof(TextAlignmentLabel));
    }
    public bool IsTextFontMissing => GetSelectedShape() is ITextShape { IsFontAvailable: false };
    public string TextFontStatus => IsTextFontMissing
        ? $"Police manquante — rendu avec {(GetSelectedShape() as ITextShape)?.RenderedFontFamilyName}" : "";
    public string Surface
    {
        get
        {
            using var timing=InteractionPerformance.Measure("Properties.Surface.Calculate");
            return ReadSurface();
        }
    }
    public bool ShowsDimensionSection => ShowsAspectRatioControl || HasSingleSelection && !IsGroup;
    public bool ShowsDimensions => HasSingleSelection && !IsGroup && !IsLine && !ShowsRegularPolygonGeometry && !ShowsStarGeometry && !ShowsSpiralGeometry;
    public bool ShowsAspectRatioControl => ShowsDimensions || HasMultipleSelection;
    public bool ShowsRotation => HasSingleSelection && !IsGroup && !IsLine;
    public string RotationHeading => GetSelectedShape() is LinkedCloneShape { IsGuideClone: true } ? "ROTATION LOCALE" : "ROTATION";
    public bool ShowsRotationPivot => HasSingleSelection && !IsGroup;
    public bool ShowsResetActions => HasSingleSelection && !IsGroup && !IsLine && !HasLinkedCloneSelection;
    public bool CanResetSize => GetSelectedShape() is { } shape && ShapeResetService.CanResetSize(shape);
    public string RotationPivotStatus => GetSelectedShape()?.RotationPivotMode == RotationPivotMode.Custom
        ? "Pivot personnalisé" : "Pivot au centre";
    public bool ShowsLineGeometry => HasSingleSelection && IsLine;
    public bool ShowsPathInformation => HasSingleSelection && GetSelectedShape() is ITypedPathShape;
    public int PathNodeCount => (GetSelectedShape() as ITypedPathShape)?.Nodes.Count ?? 0;
    public string PathState => GetSelectedShape() is ITypedPathShape path
        ? path.IsClosed ? "Fermé" : "Ouvert"
        : "";
    public bool ShowsPathCornerInformation => ShowsPathInformation && _editedPath != null && _selectedPathNodeIds.Count > 0;
    public string PathBezierNodeType
    {
        get
        {
            var types = SelectedPathNodes().Select(node => node.NodeType).Distinct().ToArray();
            if (types.Length != 1) return types.Length == 0 ? "" : "Multiple";
            return types[0] switch
            {
                BezierNodeType.Angle => "Angle", BezierNodeType.Smooth => "Lisse",
                BezierNodeType.Symmetric => "Symétrique", _ => ""
            };
        }
    }
    public string PathCornerProfile
    {
        get
        {
            var nodes = SelectedPathNodes().ToArray();
            if (nodes.Length == 0) return "";
            if (nodes.Select(node => node.CornerProfile).Distinct().Count() > 1 ||
                nodes.Select(node => node.CornerRadius).Distinct().Count() > 1) return "Multiple";
            return nodes[0].CornerProfile switch
            {
                CornerProfile.Sharp => "Vif", CornerProfile.Rounded => "Arrondi",
                CornerProfile.InvertedRounded => "Creux", _ => ""
            };
        }
    }
    public string PathCornerRadius
    {
        get
        {
            var nodes = SelectedPathNodes().ToArray();
            if (nodes.Length == 0) return "";
            var signed = nodes.Select(node => node.CornerProfile == CornerProfile.InvertedRounded
                ? -node.CornerRadius : node.CornerRadius).Distinct().ToArray();
            return signed.Length == 1 ? $"{signed[0].ToString("F2", _culture)} mm" : "Multiple";
        }
    }
    public bool ShowsRotationPresets => HasSingleSelection;
    public bool ShowsTriangleVariant => GetSelectedShape() is ITriangleShape;
    public TriangleKind[] TriangleKinds { get; } = Enum.GetValues<TriangleKind>();
    public TriangleKind TriangleKind
    {
        get => (GetSelectedShape() as ITriangleShape)?.Kind ?? TriangleKind.Equilateral;
        set => Apply(shape => ((ITriangleShape)shape).Kind = value, nameof(TriangleKind));
    }
    public string[] TriangleKindLabels { get; } = TriangleKindDisplay.Labels;
    public string TriangleKindLabel
    {
        get => TriangleKindDisplay.ToLabel(TriangleKind);
        set => TriangleKind = TriangleKindDisplay.FromLabel(value, TriangleKind);
    }
    public bool CanEditHeight => GetSelectedShape() is not ITriangleShape triangle || triangle.IsHeightEditable;
    public bool ShowsRegularPolygonGeometry => GetSelectedShape() is IRegularPolygonShape;
    public string SideCount
    {
        get => (GetSelectedShape() as IRegularPolygonShape)?.SideCount.ToString(_culture) ?? "";
        set
        {
            if (!int.TryParse(value, NumberStyles.Integer, _culture, out var count))
            {
                ErrorMessage = "Le nombre de côtés doit être un entier.";
                RaisePropertyChanged();
                return;
            }
            Apply(shape => ((IRegularPolygonShape)shape).SideCount = count, nameof(SideCount));
        }
    }
    public string Diameter
    {
        get => Format((GetSelectedShape() as IRegularPolygonShape)?.Diameter);
        set => ApplyPositiveDimension(value,
            (shape, number) => ((IRegularPolygonShape)shape).Diameter = number,
            nameof(Diameter));
    }
    public string PolygonOuterWidth
    {
        get => Format((GetSelectedShape() as IRegularPolygonShape)?.OuterWidth);
        set => ApplyPositiveDimension(value,
            (shape, number) => ((IRegularPolygonShape)shape).OuterWidth = number,
            nameof(PolygonOuterWidth));
    }
    public string PolygonOuterHeight
    {
        get => Format((GetSelectedShape() as IRegularPolygonShape)?.OuterHeight);
        set => ApplyPositiveDimension(value,
            (shape, number) => ((IRegularPolygonShape)shape).OuterHeight = number,
            nameof(PolygonOuterHeight));
    }
    public bool ShowsStarGeometry => GetSelectedShape() is IStarShape;
    public bool ShowsRoundedCorners => GetSelectedShape() is IRectangleShape or ITriangleShape or IRegularPolygonShape or IDiamondShape;
    public bool ShowsStarRoundedCorners => GetSelectedShape() is IStarShape;
    public string CornerRadius
    {
        get => Format(GetSelectedShape() switch
        {
            IRectangleShape rectangle => rectangle.CornerRadius,
            IDiamondShape diamond => diamond.CornerRadius,
            ITriangleShape triangle => triangle.CornerRadius,
            IRegularPolygonShape polygon => polygon.CornerRadius,
            _ => null
        });
        set => ApplyNumber(value, (shape, number) =>
        {
            if (number < 0) throw new ArgumentOutOfRangeException(nameof(value));
            switch (shape)
            {
                case IRectangleShape rectangle: rectangle.CornerRadius = number; break;
                case IDiamondShape diamond: diamond.CornerRadius = number; break;
                case ITriangleShape triangle: triangle.CornerRadius = number; break;
                case IRegularPolygonShape polygon: polygon.CornerRadius = number; break;
            }
        }, nameof(CornerRadius));
    }
    public string OuterCornerRadius
    {
        get => Format((GetSelectedShape() as IStarShape)?.OuterCornerRadius);
        set => ApplyNumber(value, (shape, number) => ((IStarShape)shape).OuterCornerRadius = number, nameof(OuterCornerRadius));
    }
    public string InnerCornerRadius
    {
        get => Format((GetSelectedShape() as IStarShape)?.InnerCornerRadius);
        set => ApplyNumber(value, (shape, number) => ((IStarShape)shape).InnerCornerRadius = number, nameof(InnerCornerRadius));
    }
    public string StarPointCount
    {
        get => (GetSelectedShape() as IStarShape)?.PointCount.ToString(_culture) ?? "";
        set
        {
            if (!int.TryParse(value, NumberStyles.Integer, _culture, out var count))
            {
                ErrorMessage = "Le nombre de branches doit être un entier.";
                RaisePropertyChanged();
                return;
            }
            Apply(shape => ((IStarShape)shape).PointCount = count, nameof(StarPointCount));
        }
    }
    public string StarOuterWidth
    {
        get => Format((GetSelectedShape() as IStarShape)?.OuterWidth);
        set => ApplyPositiveDimension(value,
            (shape, number) => ((IStarShape)shape).OuterWidth = number,
            nameof(StarOuterWidth));
    }
    public string StarOuterHeight
    {
        get => Format((GetSelectedShape() as IStarShape)?.OuterHeight);
        set => ApplyPositiveDimension(value,
            (shape, number) => ((IStarShape)shape).OuterHeight = number,
            nameof(StarOuterHeight));
    }
    public string InnerRadiusPercent
    {
        get => Format((GetSelectedShape() as IStarShape)?.InnerRadiusRatio * 100);
        set => ApplyNumber(value,
            (shape, number) => ((IStarShape)shape).InnerRadiusRatio = number / 100,
            nameof(InnerRadiusPercent));
    }
    public bool ShowsSpiralGeometry => GetSelectedShape() is ISpiralShape;
    public string StartRadius
    {
        get => Format((GetSelectedShape() as ISpiralShape)?.StartRadius);
        set => ApplyNumber(value,
            (shape, number) => ((ISpiralShape)shape).StartRadius = number,
            nameof(StartRadius));
    }
    public string EndRadius
    {
        get => Format((GetSelectedShape() as ISpiralShape)?.EndRadius);
        set => ApplyPositiveDimension(value,
            (shape, number) => ((ISpiralShape)shape).EndRadius = number,
            nameof(EndRadius));
    }
    public string Turns
    {
        get => Format((GetSelectedShape() as ISpiralShape)?.Turns);
        set => ApplyPositiveDimension(value,
            (shape, number) => ((ISpiralShape)shape).Turns = number,
            nameof(Turns));
    }
    public string[] SpiralDirectionLabels { get; } = SpiralDirectionDisplay.Labels;
    public string SpiralDirectionLabel
    {
        get => SpiralDirectionDisplay.ToLabel(
            (GetSelectedShape() as ISpiralShape)?.Direction ?? SpiralDirection.CounterClockwise);
        set
        {
            var current = (GetSelectedShape() as ISpiralShape)?.Direction ?? SpiralDirection.CounterClockwise;
            var direction = SpiralDirectionDisplay.FromLabel(value, current);
            Apply(shape => ((ISpiralShape)shape).Direction = direction, nameof(SpiralDirectionLabel));
        }
    }

    public string PositionX
    {
        get => Format(GetSelectedShape() is { } shape ? LinkedNumericValue?.Invoke(shape, nameof(PositionX)) ?? shape.PositionX : null);
        set => ApplyNumber(value, (shape, number) => shape.PositionX = number, nameof(PositionX));
    }

    public string PositionY
    {
        get => Format(GetSelectedShape() is { } shape ? LinkedNumericValue?.Invoke(shape, nameof(PositionY)) ?? shape.PositionY : null);
        set => ApplyNumber(value, (shape, number) => shape.PositionY = number, nameof(PositionY));
    }

    public bool IsAspectRatioLocked
    {
        get => _isAspectRatioLocked;
        set
        {
            if (_isAspectRatioLocked == value) return;
            _isAspectRatioLocked = value;
            RaisePropertyChanged(); RaisePropertyChanged(nameof(AspectRatioIcon));
            RaisePropertyChanged(nameof(AspectRatioToolTip));
        }
    }
    public string AspectRatioIcon => IsAspectRatioLocked ? "🔒 Ratio" : "🔓 Ratio";
    public string AspectRatioToolTip => IsAspectRatioLocked ? "Conserver les proportions" : "Proportions libres";

    public string Width
    {
        get => Format(GetSelectedShape() is { } shape ? LinkedNumericValue?.Invoke(shape, nameof(Width)) ?? PathPropertyDimensions.Width(shape) : null);
        set => ApplyPositiveDimension(value, (shape, number) =>
        {
            if (shape is (ITextShape or ImageShape) && IsAspectRatioLocked)
            {
                var factor = number / shape.Width;
                shape.Resize(number, shape.Height * factor);
            }
            else if (shape is PathShape { DimensionCalibration: not null })
                PathPropertyDimensions.Resize(shape, number, PathPropertyDimensions.Height(shape));
            else shape.Width = number;
        }, nameof(Width));
    }

    public string Height
    {
        get => Format(GetSelectedShape() is { } shape ? LinkedNumericValue?.Invoke(shape, nameof(Height)) ?? PathPropertyDimensions.Height(shape) : null);
        set => ApplyPositiveDimension(value, (shape, number) =>
        {
            if (shape is (ITextShape or ImageShape) && IsAspectRatioLocked)
            {
                var factor = number / shape.Height;
                shape.Resize(shape.Width * factor, number);
            }
            else if (shape is PathShape { DimensionCalibration: not null })
                PathPropertyDimensions.Resize(shape, PathPropertyDimensions.Width(shape), number);
            else shape.Height = number;
        }, nameof(Height));
    }

    public bool IsLine => GetSelectedShape() is ILineShape;

    public string Length
    {
        get => Format((GetSelectedShape() as ILineShape)?.Length);
        set => ApplyPositiveDimension(value, (shape, number) =>
            ((ILineShape)shape).Length = number, nameof(Length));
    }

    public string Angle
    {
        get => Format((GetSelectedShape() as ILineShape)?.AngleDegrees);
        set => ApplyNumber(value, (shape, number) =>
            ((ILineShape)shape).AngleDegrees = number, nameof(Angle));
    }

    public string StrokeWidth
    {
        get => Format((GetSelectedShape() as ILineShape)?.Stroke.Width);
        set => ApplyPositiveDimension(value, (shape, number) => ((ILineShape)shape).Stroke.Width = number, nameof(StrokeWidth));
    }
    public string MarkerSize
    {
        get => Format((GetSelectedShape() as ILineShape)?.Stroke.MarkerSize);
        set => ApplyPositiveDimension(value, (shape, number) => ((ILineShape)shape).Stroke.MarkerSize = number, nameof(MarkerSize));
    }
    public string[] StrokeCapLabels { get; } = { "Plate", "Ronde", "Carrée" };
    public string StrokeCapLabel
    {
        get => StrokeCapLabels[(int)((GetSelectedShape() as ILineShape)?.Stroke.Cap ?? StrokeCap.Round)];
        set { var index = Array.IndexOf(StrokeCapLabels, value); if (index >= 0) Apply(shape => ((ILineShape)shape).Stroke.Cap = (StrokeCap)index, nameof(StrokeCapLabel)); }
    }
    public string[] StrokeDashLabels { get; } = { "Continu", "Tirets", "Pointillés", "Tiret-point", "Personnalisé" };
    public string StrokeDashLabel
    {
        get => StrokeDashLabels[(int)((GetSelectedShape() as ILineShape)?.Stroke.DashStyle ?? StrokeDashStyle.Solid)];
        set { var index = Array.IndexOf(StrokeDashLabels, value); if (index >= 0) Apply(shape =>
        {
            var stroke = ((ILineShape)shape).Stroke;
            stroke.DashStyle = (StrokeDashStyle)index;
            if (stroke.DashStyle == StrokeDashStyle.Custom && stroke.DashPattern.Count == 0)
                stroke.DashPattern = new[] { 5d, 2d, 1d, 2d };
        }, nameof(StrokeDashLabel)); }
    }
    public string[] StrokeMarkerLabels { get; } = { "Aucun", "Flèche", "Flèche ouverte", "Cercle", "Carré", "Losange" };
    public string StartMarkerLabel
    {
        get => StrokeMarkerLabels[(int)((GetSelectedShape() as ILineShape)?.Stroke.StartMarker ?? StrokeMarker.None)];
        set { var index = Array.IndexOf(StrokeMarkerLabels, value); if (index >= 0) Apply(shape => ((ILineShape)shape).Stroke.StartMarker = (StrokeMarker)index, nameof(StartMarkerLabel)); }
    }
    public string EndMarkerLabel
    {
        get => StrokeMarkerLabels[(int)((GetSelectedShape() as ILineShape)?.Stroke.EndMarker ?? StrokeMarker.None)];
        set { var index = Array.IndexOf(StrokeMarkerLabels, value); if (index >= 0) Apply(shape => ((ILineShape)shape).Stroke.EndMarker = (StrokeMarker)index, nameof(EndMarkerLabel)); }
    }
    public bool ShowsMarkerSize => GetSelectedShape() is ILineShape line &&
        (line.Stroke.StartMarker != StrokeMarker.None || line.Stroke.EndMarker != StrokeMarker.None);

    public string RotationDegrees
    {
        get => Format((GetSelectedShape() is { } selected ? LinkedNumericValue?.Invoke(selected, nameof(RotationDegrees)) : null) ?? (GetSelectedShape() is IGroupShape group
            ? ReferenceEquals(_propertyRotation?.Shape, group) ? _propertyRotation.Angle : 0
            : GetSelectedShape()?.RotationDegrees));
        set
        {
            if (GetSelectedShape() is not IGroupShape group)
            {
                ApplyNumber(value, (shape, number) => shape.RotationDegrees = number, nameof(RotationDegrees));
                return;
            }
            if (!TryParseNumber(value, out var degrees) || !double.IsFinite(degrees))
            {
                ErrorMessage = "La valeur numérique est invalide.";
                RaisePropertyChanged();
                return;
            }
            if (LinkedNumericTransform?.Invoke(group, nameof(RotationDegrees), degrees) == true) return;
            ApplyPropertyRotation(group, degrees);
        }
    }

    public void ApplyRotationPreset(double degrees)
    {
        if (!double.IsFinite(degrees))
            throw new ArgumentOutOfRangeException(nameof(degrees));
        var selectedShape = GetSelectedShape();
        if (selectedShape == null)
            return;
        if (LinkedNumericTransform?.Invoke(selectedShape, nameof(RotationDegrees), degrees) == true) return;
        if (selectedShape is IGroupShape group)
        {
            ApplyPropertyRotation(group, degrees);
            return;
        }

        Apply(shape =>
        {
            if (shape is ILineShape line)
                line.AngleDegrees = degrees;
            else
                shape.RotationDegrees = degrees;
        }, IsLine ? nameof(Angle) : nameof(RotationDegrees));
    }

    public void ResetRotationPivot() => Reset(ShapeResetOperation.Pivot);
    public void SetRotationPivotAnchor(RotationPivotAnchor anchor)
    {
        var shape = GetSelectedShape();
        if (shape == null || shape is IGroupShape) return;
        var pivot = AffineGeometry.ToNative(shape, RotationPivotPlacement.Resolve(shape.GetWorldBounds(), anchor));
        if (shape.RotationPivotMode == RotationPivotMode.Custom &&
            Math.Abs(shape.RotationPivotX - pivot.X) < 1e-9 && Math.Abs(shape.RotationPivotY - pivot.Y) < 1e-9) return;
        Apply(item => item.SetRotationPivot(pivot), nameof(RotationPivotStatus));
    }
    public bool IsPivotAnchorActive(RotationPivotAnchor anchor)
    {
        var shape = GetSelectedShape(); if (shape == null || shape is IGroupShape) return false;
        var expected = AffineGeometry.ToNative(shape, RotationPivotPlacement.Resolve(shape.GetWorldBounds(), anchor));
        return Math.Abs(shape.RotationPivotX - expected.X) < 1e-8 && Math.Abs(shape.RotationPivotY - expected.Y) < 1e-8;
    }
    public bool IsPivotTopLeft => IsPivotAnchorActive(RotationPivotAnchor.TopLeft);
    public bool IsPivotTopCenter => IsPivotAnchorActive(RotationPivotAnchor.TopCenter);
    public bool IsPivotTopRight => IsPivotAnchorActive(RotationPivotAnchor.TopRight);
    public bool IsPivotMiddleLeft => IsPivotAnchorActive(RotationPivotAnchor.MiddleLeft);
    public bool IsPivotCenter => IsPivotAnchorActive(RotationPivotAnchor.Center);
    public bool IsPivotMiddleRight => IsPivotAnchorActive(RotationPivotAnchor.MiddleRight);
    public bool IsPivotBottomLeft => IsPivotAnchorActive(RotationPivotAnchor.BottomLeft);
    public bool IsPivotBottomCenter => IsPivotAnchorActive(RotationPivotAnchor.BottomCenter);
    public bool IsPivotBottomRight => IsPivotAnchorActive(RotationPivotAnchor.BottomRight);
    public void ResetSize() => Reset(ShapeResetOperation.Size);
    public void ResetRotation()
    {
        if (GetSelectedShape() is IGroupShape group) ApplyPropertyRotation(group, 0);
        else Reset(ShapeResetOperation.Rotation);
    }
    public void ResetShape() => Reset(ShapeResetOperation.Shape);

    private void Reset(ShapeResetOperation operation)
    {
        EndShearPropertyEdit();
        Apply(shape => ShapeResetService.Reset(shape, operation), operation == ShapeResetOperation.Shape ? nameof(ResetShape) : nameof(RotationDegrees), operation switch { ShapeResetOperation.Size => ShapeEditingLocks.Dimensions, ShapeResetOperation.Rotation => ShapeEditingLocks.Rotation, ShapeResetOperation.Pivot => ShapeEditingLocks.Pivot, _ => ShapeEditingLocks.All });
    }

    public string ErrorMessage
    {
        get => _errorMessage;
        private set
        {
            if (_errorMessage == value)
                return;
            _errorMessage = value;
            RaisePropertyChanged();
            RaisePropertyChanged(nameof(HasError));
        }
    }

    public bool HasError => ErrorMessage.Length > 0;

    public void Refresh() => NotifyShapeProperties();
    // Filled area may run the topology engine. Keep gesture coordinates and
    // dimensions live; its informational area is refreshed on normal release,
    // cancellation or selection change through the existing full refresh.
    public void RefreshPathGesture()
    {
        _surfaceGesture=true;
        using var timing=InteractionPerformance.Measure("Properties.PathGesture");
        using var hierarchy=new DocumentHierarchyReadScope();
        if (_selectionUpdateDepth > 0) return;
        // The gesture changes geometry, not fonts, paint, locks or topology.
        // Full refresh on release/cancel still publishes every property.
        RaisePropertyChanged(nameof(PositionX)); RaisePropertyChanged(nameof(PositionY));
        RaisePropertyChanged(nameof(Width)); RaisePropertyChanged(nameof(Height));
        RaisePropertyChanged(nameof(CanResetSize)); RaisePropertyChanged(nameof(RotationPivotStatus));
        RaisePropertyChanged(nameof(IsPivotTopLeft)); RaisePropertyChanged(nameof(IsPivotTopCenter));
        RaisePropertyChanged(nameof(IsPivotTopRight)); RaisePropertyChanged(nameof(IsPivotMiddleLeft));
        RaisePropertyChanged(nameof(IsPivotCenter)); RaisePropertyChanged(nameof(IsPivotMiddleRight));
        RaisePropertyChanged(nameof(IsPivotBottomLeft)); RaisePropertyChanged(nameof(IsPivotBottomCenter));
        RaisePropertyChanged(nameof(IsPivotBottomRight)); RaisePropertyChanged(nameof(PathCornerRadius));
    }

    public void RefreshTranslation()
    {
        using var timing=InteractionPerformance.Measure("Properties.Translation");
        if(_selectionService.GetSelectedShapes().Any(shape=>shape is ITextShape or LinkedCloneShape or DynamicArrayShape))
        {RefreshInteractiveTransform();return;}
        // Rigid object translation changes position/pivot coordinates. Paint,
        // topology, area, dimensions, fonts and command eligibility stay valid.
        using var hierarchy=new DocumentHierarchyReadScope();
        RaisePropertyChanged(nameof(PositionX));RaisePropertyChanged(nameof(PositionY));
        RaisePropertyChanged(nameof(RotationPivotStatus));
        NotifyShearProperties();
        RaisePropertyChanged(nameof(IsPivotTopLeft));RaisePropertyChanged(nameof(IsPivotTopCenter));RaisePropertyChanged(nameof(IsPivotTopRight));
        RaisePropertyChanged(nameof(IsPivotMiddleLeft));RaisePropertyChanged(nameof(IsPivotCenter));RaisePropertyChanged(nameof(IsPivotMiddleRight));
        RaisePropertyChanged(nameof(IsPivotBottomLeft));RaisePropertyChanged(nameof(IsPivotBottomCenter));RaisePropertyChanged(nameof(IsPivotBottomRight));
    }

    public void RefreshInteractiveTransform()
    {
        using var geometryReads = new PathGeometryCache.ReadScope();
        NotifyShearProperties();
        if (_selectionService.GetSelectedShapes().Any(shape => shape is not ITypedPathShape and not IGroupShape))
        {
            Refresh();
            return;
        }
        RaisePropertyChanged(nameof(PositionX));
        RaisePropertyChanged(nameof(PositionY));
        RaisePropertyChanged(nameof(Width));
        RaisePropertyChanged(nameof(Height));
        RaisePropertyChanged(nameof(Surface));
        RaisePropertyChanged(nameof(RotationDegrees));
        RaisePropertyChanged(nameof(RotationPivotStatus));
        RaisePropertyChanged(nameof(PathCornerRadius));
    }

    public void RefreshAvailableFonts()
    {
        var refreshed = TextFontResolver.AvailableChoices();
        if (_availableTextFonts.SequenceEqual(refreshed)) return;
        _availableTextFonts = refreshed;
        RaisePropertyChanged(nameof(AvailableFontFamilies));
        RaisePropertyChanged(nameof(AvailableTextFonts));
        RaisePropertyChanged(nameof(SelectedTextFont));
        RaisePropertyChanged(nameof(CanDeleteSelectedTextFont));
    }

    public void SetPathNodeSelection(ITypedPathShape? path, IReadOnlyCollection<Guid>? nodeIds)
    {
        _editedPath = path;
        _selectedPathNodeIds = nodeIds ?? Array.Empty<Guid>();
        RaisePropertyChanged(nameof(ShowsPathCornerInformation));
        RaisePropertyChanged(nameof(PathBezierNodeType));
        RaisePropertyChanged(nameof(PathCornerProfile));
        RaisePropertyChanged(nameof(PathCornerRadius));
    }

    public void Dispose() { DisposeSurface(); EndGradientInteraction(); _selectionService.SelectionChanged -= OnSelectionChanged; }

    private IShape? GetSelectedShape()
    {
        var selected = _selectionService.GetSelectedShapes();
        return selected.Count == 1 ? selected[0] : null;
    }

    private UserFontEntry? SelectedUserFont => GetSelectedShape() is ITextShape text
        ? _userFontLibrary?.Fonts.FirstOrDefault(font => string.Equals(font.FamilyName, text.FontFamilyName, StringComparison.OrdinalIgnoreCase))
        : null;

    private void NotifyFontMetadataProperties()
    {
        RaisePropertyChanged(nameof(ShowsUserFontClassification));
        RaisePropertyChanged(nameof(SelectedUserFontClassificationLabel));
        RaisePropertyChanged(nameof(UserFontCenterlineStatus));
    }

    private void Apply(Action<IShape> edit, string propertyName, ShapeEditingLocks? operation = null)
    {
        var shape = GetSelectedShape();
        if (shape == null || !_canEditOperation(shape, operation ?? PropertyOperation(propertyName)))
            return;

        try
        {
            var before = ShapeStateCapture.CaptureMany(new[] { shape });
            edit(shape);
            try { _validateEdit?.Invoke(new[] { shape }); }
            catch { foreach (var snapshot in before) snapshot.Restore(); throw; }
            var after = ShapeStateCapture.CaptureMany(new[] { shape });
            if (!ShapeStateCapture.Equivalent(before, after)) _recordHistory?.Invoke(propertyName, before, after);
            ErrorMessage = "";
            NotifyShapeProperties();
            _shapeChanged?.Invoke(shape);
        }
        catch (Exception exception) when (
            exception is ArgumentException or InvalidOperationException)
        {
            ErrorMessage = exception.Message;
            RaisePropertyChanged(propertyName);
        }
    }

    private bool ApplySelection(Action<IShape> edit, string? historyName = null, Func<IShape,bool>? eligible = null,
        PropertyUpdateKind updateKind = PropertyUpdateKind.Geometry)
    {
        if (_selectionUpdateDepth++ == 0) _selectionUpdateKind = updateKind;
        else if (updateKind > _selectionUpdateKind) _selectionUpdateKind = updateKind;
        try
        {
            using var update = _beginUpdate?.Invoke(updateKind);
            var shapes = _selectionService.GetSelectedShapes().Where(shape => shape is not IGroupShape and not LinkedCloneShape && !_isEffectivelyLocked(shape) && (eligible?.Invoke(shape) ?? true)).ToArray();
            var before = ShapeStateCapture.CaptureMany(shapes);
            try
            {
                foreach (var shape in shapes){edit(shape);StainedGlassEditing.RefreshOutline(shape);}
                _validateEdit?.Invoke(shapes);
            }
            catch(Exception exception) when(exception is InvalidOperationException or ArgumentException or BooleanGeometryException)
            {
                foreach(var snapshot in before)snapshot.Restore();
                ErrorMessage=exception.Message;return false;
            }
            var after = ShapeStateCapture.CaptureMany(shapes);
            var changed=!ShapeStateCapture.Equivalent(before, after);
            foreach(var shape in shapes)_shapeChanged?.Invoke(shape);
            if (changed)
            {
                _recordHistory?.Invoke(historyName ?? "Modifier les propriétés", before, after);
            }
            ErrorMessage = "";
            return changed;
        }
        finally
        {
            if (--_selectionUpdateDepth == 0)
            {
                if (_selectionUpdateKind == PropertyUpdateKind.Paint) NotifyAppearanceProperties();
                else NotifyShapeProperties();
            }
        }
    }

    internal bool SolidRgbChange {get;private set;}
    private void ApplyColor(string text, Action<IShape, VectorColor> edit, string propertyName)
    {
        if (text == "Multiple") return;
        try {
            var color = VectorColor.Parse(text);
            SolidRgbChange=propertyName is nameof(StrokeColor) or nameof(FillColor) &&
                _selectionService.GetSelectedShapes().All(shape=>{
                    var style=shape.VisualStyle;
                    return style.StainedGlass==null && style.FillGradient==null &&
                        (propertyName==nameof(StrokeColor)?style.Stroke.Color:style.FillColor).A==color.A;
                });
            if(ApplySelection(shape => edit(shape, color),
            updateKind: propertyName is nameof(StrokeColor) or nameof(FillColor) ? PropertyUpdateKind.Paint : PropertyUpdateKind.Geometry))ColorApplied?.Invoke(color.ToHex()); }
        catch (FormatException exception) { ErrorMessage = exception.Message; RaisePropertyChanged(propertyName); }
        finally { SolidRgbChange=false; }
    }

    private void ApplyCommonNumber(string text, Action<IShape, double> edit, string propertyName)
    {
        if (text == "Multiple") return;
        if (!TryParseNumber(text, out var number)) { ErrorMessage = "La valeur numérique est invalide."; RaisePropertyChanged(propertyName); return; }
        try { ApplySelection(shape => edit(shape, number), updateKind: propertyName == nameof(StyleOpacity)
            ? PropertyUpdateKind.Paint : PropertyUpdateKind.VisualBounds); }
        catch (ArgumentException exception) { ErrorMessage = exception.Message; RaisePropertyChanged(propertyName); }
    }

    private T? CommonValue<T>(Func<IShape, T?> selector) where T : struct
    {
        var values = _selectionService.GetSelectedShapes().Where(shape => shape is not IGroupShape and not LinkedCloneShape)
            .Select(selector).Where(value => value.HasValue).Select(value => value!.Value).Distinct().ToArray();
        return values.Length == 1 ? values[0] : null;
    }

    private string CommonText(Func<IShape, string?> selector)
    {
        var values = _selectionService.GetSelectedShapes().Where(shape => shape is not IGroupShape and not LinkedCloneShape)
            .Select(selector).Where(value => value != null).Distinct().ToArray();
        return values.Length == 1 ? values[0]! : values.Length > 1 ? "Multiple" : "";
    }

    internal static bool CanFill(IShape shape) => shape switch
    {
        LinkedCloneShape => false,
        VectorMasterShape master => CanFill(master.Geometry),
        ITypedPathShape path => path.IsClosed,
        ILineShape or ISpiralShape => false,
        _ => ShapeCatalog.Get(shape.Type).GeometryKind is ShapeGeometryKind.ClosedPolygon or ShapeGeometryKind.Circle or ShapeGeometryKind.Ellipse
    };

    private void ApplyNumber(
        string text,
        Action<IShape, double> edit,
        string propertyName)
    {
        if (!TryParseNumber(text, out var value) || !double.IsFinite(value))
        {
            ErrorMessage = "La valeur numérique est invalide.";
            RaisePropertyChanged(propertyName);
            return;
        }

        if (GetSelectedShape() is { } shape && LinkedNumericTransform?.Invoke(shape, propertyName, value) == true) return;
        Apply(item => edit(item, value), propertyName);
    }

    private void ApplyPositiveDimension(
        string text,
        Action<IShape, double> edit,
        string propertyName)
    {
        if (!TryParseNumber(text, out var value) || !double.IsFinite(value) || value <= 0)
        {
            ErrorMessage = "La dimension doit être strictement positive.";
            RaisePropertyChanged(propertyName);
            return;
        }

        if (GetSelectedShape() is { } shape && LinkedNumericTransform?.Invoke(shape, propertyName, value) == true) return;
        Apply(item => edit(item, value), propertyName);
    }

    private bool TryParseNumber(string? text, out double value)
    {
        const NumberStyles styles = NumberStyles.Float;
        return double.TryParse(text, styles, _culture, out value) ||
               double.TryParse(text, styles, CultureInfo.InvariantCulture, out value);
    }

    private string Format(double? value) => value.HasValue
        ? value.Value.ToString("F2", _culture)
        : "";

    private void OnSelectionChanged(SelectionChangedEventArgs args)
    {
        using var performance = OpenDarkLivery.Candidate.Core.InteractionPerformance.Measure("ShapePropertiesViewModel.OnSelectionChanged");
        InvalidateSurfaceSelection();
        EndShearPropertyEdit();
        EndGradientInteraction();
        ErrorMessage = "";
        NotifySelectionProperties();
        NotifyShapeProperties();
    }

    private void NotifySelectionProperties()
    {
        RaisePropertyChanged(nameof(SelectionCount));
        RaisePropertyChanged(nameof(HasNoSelection));
        RaisePropertyChanged(nameof(HasSingleSelection));
        RaisePropertyChanged(nameof(HasMultipleSelection));
        RaisePropertyChanged(nameof(SelectionStatus));
        RaisePropertyChanged(nameof(SelectedTypes));
        RaisePropertyChanged(nameof(HasLinkedCloneSelection));
        RaisePropertyChanged(nameof(ShowsAppearance));
        RaisePropertyChanged(nameof(ShowsStroke));
    }

    private void NotifyShapeProperties(bool includeSurface=true)
    {
        if(includeSurface)_surfaceGesture=false;
        using var hierarchy = new DocumentHierarchyReadScope();
        using var geometryReads = new PathGeometryCache.ReadScope();
        using var performance = OpenDarkLivery.Candidate.Core.InteractionPerformance.Measure("ShapePropertiesViewModel.NotifyShapeProperties");
        NotifyShearProperties();
        if (_selectionUpdateDepth > 0) return;
        NotifyLockProperties();
        NotifyTextPathProperties();
        NotifyShadowProperties();
        RaisePropertyChanged(nameof(Name));
        RaisePropertyChanged(nameof(Type));
        RaisePropertyChanged(nameof(PositionX));
        RaisePropertyChanged(nameof(PositionY));
        RaisePropertyChanged(nameof(Width));
        if(includeSurface)RaisePropertyChanged(nameof(Surface));
        RaisePropertyChanged(nameof(ShowsDimensionSection));
        RaisePropertyChanged(nameof(Height));
        RaisePropertyChanged(nameof(RotationDegrees));
        RaisePropertyChanged(nameof(IsLine));
        RaisePropertyChanged(nameof(IsGroup));
        RaisePropertyChanged(nameof(ShowsText));
        RaisePropertyChanged(nameof(TextContent));
        RaisePropertyChanged(nameof(SelectedTextFont));
        RaisePropertyChanged(nameof(CanDeleteSelectedTextFont));
        RaisePropertyChanged(nameof(TextFontFamily));
        RaisePropertyChanged(nameof(TextFontSizePoints));
        RaisePropertyChanged(nameof(TextTrackingEm));
        RaisePropertyChanged(nameof(TextLineHeightPercent));
        RaisePropertyChanged(nameof(TextWordSpacingEm));
        RaisePropertyChanged(nameof(TextBaselineShiftEm));
        RaisePropertyChanged(nameof(TextBold));
        RaisePropertyChanged(nameof(TextItalic));
        RaisePropertyChanged(nameof(TextUnderline));
        RaisePropertyChanged(nameof(TextOverline));
        RaisePropertyChanged(nameof(TextStrikethrough));
        RaisePropertyChanged(nameof(TextHighlightEnabled));
        RaisePropertyChanged(nameof(TextHighlightColor));
        RaisePropertyChanged(nameof(TextAlignmentLabel));
        RaisePropertyChanged(nameof(IsTextAlignedLeft));
        RaisePropertyChanged(nameof(IsTextAlignedCenter));
        RaisePropertyChanged(nameof(IsTextAlignedRight));
        NotifyFontMetadataProperties();
        RaisePropertyChanged(nameof(IsTextFontMissing));
        RaisePropertyChanged(nameof(TextFontStatus));
        RaisePropertyChanged(nameof(ShowsDimensions));
        RaisePropertyChanged(nameof(ShowsAspectRatioControl));
        RaisePropertyChanged(nameof(ShowsRotation));
        RaisePropertyChanged(nameof(RotationHeading));
        RaisePropertyChanged(nameof(ShowsRotationPivot));
        RaisePropertyChanged(nameof(RotationPivotStatus));
        RaisePropertyChanged(nameof(IsPivotTopLeft));
        RaisePropertyChanged(nameof(IsPivotTopCenter));
        RaisePropertyChanged(nameof(IsPivotTopRight));
        RaisePropertyChanged(nameof(IsPivotMiddleLeft));
        RaisePropertyChanged(nameof(IsPivotCenter));
        RaisePropertyChanged(nameof(IsPivotMiddleRight));
        RaisePropertyChanged(nameof(IsPivotBottomLeft));
        RaisePropertyChanged(nameof(IsPivotBottomCenter));
        RaisePropertyChanged(nameof(IsPivotBottomRight));
        RaisePropertyChanged(nameof(ShowsResetActions));
        RaisePropertyChanged(nameof(CanResetSize));
        RaisePropertyChanged(nameof(ShowsLineGeometry));
        RaisePropertyChanged(nameof(HasLinkedCloneSelection));
        RaisePropertyChanged(nameof(ShowsAppearance));
        NotifyAppearanceProperties();
        RaisePropertyChanged(nameof(ShowsPathInformation));
        RaisePropertyChanged(nameof(PathNodeCount));
        RaisePropertyChanged(nameof(PathState));
        RaisePropertyChanged(nameof(ShowsPathCornerInformation));
        RaisePropertyChanged(nameof(PathBezierNodeType));
        RaisePropertyChanged(nameof(PathCornerProfile));
        RaisePropertyChanged(nameof(PathCornerRadius));
        RaisePropertyChanged(nameof(ShowsRotationPresets));
        RaisePropertyChanged(nameof(ShowsTriangleVariant));
        RaisePropertyChanged(nameof(TriangleKind));
        RaisePropertyChanged(nameof(TriangleKindLabel));
        RaisePropertyChanged(nameof(CanEditHeight));
        RaisePropertyChanged(nameof(ShowsRegularPolygonGeometry));
        RaisePropertyChanged(nameof(SideCount));
        RaisePropertyChanged(nameof(Diameter));
        RaisePropertyChanged(nameof(PolygonOuterWidth));
        RaisePropertyChanged(nameof(PolygonOuterHeight));
        RaisePropertyChanged(nameof(ShowsStarGeometry));
        RaisePropertyChanged(nameof(ShowsRoundedCorners));
        RaisePropertyChanged(nameof(ShowsStarRoundedCorners));
        RaisePropertyChanged(nameof(CornerRadius));
        RaisePropertyChanged(nameof(OuterCornerRadius));
        RaisePropertyChanged(nameof(InnerCornerRadius));
        RaisePropertyChanged(nameof(StarPointCount));
        RaisePropertyChanged(nameof(StarOuterWidth));
        RaisePropertyChanged(nameof(StarOuterHeight));
        RaisePropertyChanged(nameof(InnerRadiusPercent));
        RaisePropertyChanged(nameof(ShowsSpiralGeometry));
        RaisePropertyChanged(nameof(StartRadius));
        RaisePropertyChanged(nameof(EndRadius));
        RaisePropertyChanged(nameof(Turns));
        RaisePropertyChanged(nameof(SpiralDirectionLabel));
        RaisePropertyChanged(nameof(Length));
        RaisePropertyChanged(nameof(Angle));
        RaisePropertyChanged(nameof(StrokeWidth));
        RaisePropertyChanged(nameof(MarkerSize));
        RaisePropertyChanged(nameof(StrokeCapLabel));
        RaisePropertyChanged(nameof(StrokeDashLabel));
        RaisePropertyChanged(nameof(StartMarkerLabel));
        RaisePropertyChanged(nameof(EndMarkerLabel));
        RaisePropertyChanged(nameof(ShowsMarkerSize));
    }

    private void NotifyAppearanceProperties()
    {
        NotifyGradientProperties();
        RaisePropertyChanged(nameof(StrokeEnabled));
        RaisePropertyChanged(nameof(StrokeColor));
        RaisePropertyChanged(nameof(StrokeColorPreview));
        RaisePropertyChanged(nameof(CommonStrokeWidth));
        RaisePropertyChanged(nameof(ShowsFill));
        RaisePropertyChanged(nameof(FillEnabled));
        RaisePropertyChanged(nameof(FillColor));
        RaisePropertyChanged(nameof(FillColorPreview));
        RaisePropertyChanged(nameof(StyleOpacity));
    }

    private void RaisePropertyChanged([CallerMemberName] string? propertyName = null)
    {
        using var timing = InteractionPerformance.Measure(InteractionPerformance.Enabled ? "Properties.Notify." + propertyName : "Properties.Notify");
        InteractionPerformance.Count("Properties.PropertyChanged");
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    private IEnumerable<PathNode> SelectedPathNodes() => _editedPath?.Nodes
        .Where(node => _selectedPathNodeIds.Contains(node.Id)) ?? Enumerable.Empty<PathNode>();
}

internal static class TriangleKindDisplay
{
    public static string[] Labels { get; } = { "Équilatéral", "Isocèle", "Rectangle" };

    public static string ToLabel(TriangleKind kind) => kind switch
    {
        TriangleKind.Equilateral => Labels[0],
        TriangleKind.Isosceles => Labels[1],
        TriangleKind.Right => Labels[2],
        _ => ""
    };

    public static TriangleKind FromLabel(string? label, TriangleKind fallback)
    {
        var index = Array.IndexOf(Labels, label);
        return index >= 0 ? (TriangleKind)index : fallback;
    }
}

internal static class SpiralDirectionDisplay
{
    public static string[] Labels { get; } = { "Horaire", "Antihoraire" };

    public static string ToLabel(SpiralDirection direction) => direction switch
    {
        SpiralDirection.Clockwise => Labels[0],
        SpiralDirection.CounterClockwise => Labels[1],
        _ => ""
    };

    public static SpiralDirection FromLabel(string? label, SpiralDirection fallback)
    {
        var index = Array.IndexOf(Labels, label);
        return index >= 0 ? (SpiralDirection)index : fallback;
    }
}
