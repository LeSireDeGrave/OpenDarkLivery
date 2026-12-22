using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace OpenDarkLivery.Candidate.Core.Persistence;

/// <summary>
/// DTO racine du format de persistance OpenDarkLivery.Candidate.
///
/// FormatVersion 0 (champ absent ou égal à 0) : format historique contenant
/// uniquement ShapeCount ; la géométrie des formes est irrécupérable.
/// FormatVersion 1 : géométrie persistée par le type et les points ordonnés,
/// sans identité obligatoire.
/// FormatVersion 2 : ajoute un Guid stable et obligatoire à chaque forme.
/// FormatVersion 3 : ajoute un nom métier stable et obligatoire à chaque forme.
/// FormatVersion 4 : ajoute l'angle de rotation métier, en degrés.
/// FormatVersion 5 : ajoute les dimensions explicites du document en millimètres.
/// FormatVersion 6 : ajoute les données spécifiques fortement typées des formes.
/// Ses extensions optionnelles conservent le pivot personnalisé et la taille
/// initiale ; leur absence prend explicitement l'état chargé comme référence.
/// FormatVersion 7 : remplace la liste plate des formes par une arborescence
/// fortement typée de formes feuilles et de groupes.
/// FormatVersion 8 ajoute une branche Path canonique avec nœuds et segments typés.
/// FormatVersion 9 ajoute le rayon d'angle canonique des nœuds Path.
/// FormatVersion 10 ajoute le profil d'angle typé des nœuds Path.
/// FormatVersion 11 ajoute les deux contrôles canoniques des segments Bézier cubiques.
/// FormatVersion 12 ajoute le type Angle/Lisse/Symétrique des nœuds Path.
/// FormatVersion 13 ajoute l'apparence vectorielle commune aux formes feuilles.
/// FormatVersion 14 ajoute une branche Text canonique et fortement typée.
/// FormatVersion 15 ajoute Souligné, Barré et Surligné au style Text canonique.
/// FormatVersion 16 ajoute les échelles vectorielles non uniformes ScaleX/ScaleY du texte.
/// FormatVersion 17 ajoute le Trait supérieur au style Text canonique.
/// FormatVersion 18 ajoute les sous-chemins multiples d'un Path composé.
/// FormatVersion 19 ajoute visibilité et verrouillage aux nœuds documentaires feuilles.
/// FormatVersion 20 ajoute l'identité stable, l'opération conceptuelle et le calque actif.
/// FormatVersion 21 ajoute l’orientation réfléchie des primitives et du texte éditable.
/// FormatVersion 22 ajoute les dégradés documentaires de remplissage et leurs stops RGBA.
/// FormatVersion 23 ajoute le Mode Vitrail ; 24 ajoute les références de clones liés et leurs transformations locales.
/// FormatVersion 25 ajoute le chemin analytique interne des textes détachés.
/// </summary>
public sealed class DocumentData
{
    public const int CurrentFormatVersion = 22;
    public const int StainedGlassFormatVersion = 23;
    public const int LinkedCloneFormatVersion = 24;
    public const int InternalTextPathFormatVersion = 25;
    public const int ImageFormatVersion = 26;
    public const int SharedRasterFormatVersion = 34;
    public const int ImageAdjustmentsFormatVersion = 35;
    public const int VectorGroupFormatVersion = 36;
    public const int LinkedImageFormatVersion = 37;
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    // Keep the bounded format probe ahead of potentially large raster payloads.
    [JsonPropertyOrder(1)]
    public Dictionary<string,RasterAssetData>? RasterAssets { get; set; }
    public const int AffineFormatVersion = 27;
    public const int PageBoundsFormatVersion = 28;
    public const int PathFillRuleFormatVersion = 29;
    public const int VectorMasterFormatVersion = 30;
    public const int ComposedVectorMasterFormatVersion = 31;
    public const int DynamicArrayFormatVersion = 32;
    public const int DynamicRepeatFormatVersion = 33;

    public int FormatVersion { get; set; } = CurrentFormatVersion;
    public string Title { get; set; } = "";
    public string Author { get; set; } = "";
    public DateTime Created { get; set; }
    public DateTime Modified { get; set; }
    public double WidthMm { get; set; } = Document.DefaultWidthMm;
    public double HeightMm { get; set; } = Document.DefaultHeightMm;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double PageOriginXmm { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double PageOriginYmm { get; set; }
    public Guid ActiveLayerId { get; set; }
    public List<LayerData> Layers { get; set; } = new();
    public List<WorkspaceGuideData> Guides { get; set; } = new();
}

public sealed class WorkspaceGuideData
{
    public Guid Id { get; set; }
    public GuideOrientation Orientation { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double Angle { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsActive { get; set; }
    public double PositionMm { get; set; }
    public bool IsLocked { get; set; }
    public bool IsVisible { get; set; } = true;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GuideSymmetry? Symmetry { get; set; }

    internal static WorkspaceGuideData FromGuide(WorkspaceGuide guide) => new()
    {
        Id = guide.Id, Angle = guide.Angle, IsActive = guide.IsActive, Orientation = guide.Orientation, PositionMm = guide.PositionMm,
        IsLocked = guide.IsLocked, IsVisible = guide.IsVisible, Name = guide.Name, Symmetry = guide.Symmetry
    };

    internal WorkspaceGuide ToGuide()
    {
        var guide = new WorkspaceGuide(Orientation, PositionMm, Id)
        {
            IsLocked = IsLocked, IsVisible = IsVisible, Name = Name, Symmetry = Symmetry, IsActive = IsActive
        };
        guide.SetGeometry(Orientation, PositionMm, Angle);
        return guide;
    }
}

/// <summary>
/// DTO d'un calque du format de persistance version 1.
/// ShapeCount est conservé temporairement pour la compatibilité historique.
/// </summary>
public sealed class LayerData
{
    public bool? ExportVisibility { get; set; }
    public string? BrowserFolder { get; set; }
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public string Color { get; set; } = "#FF0000";

    public bool IsVisible { get; set; } = true;
    public bool IsLocked { get; set; }




    public int ShapeCount { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<ShapeData> Shapes { get; set; } = new();
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<DocumentNodeData>? Nodes { get; set; }
}

/// <summary>Union typée v7 : exactement une branche doit être renseignée.</summary>
public sealed class DocumentNodeData
{
    /// <summary>Optional uncertified vector origin; never authorizes machine use.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ExperimentalVectorizationProfile { get; set; }
    /// <summary>Graphic source index only; never restores LightBurn manufacturing settings.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? LightBurnCutIndex { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public VectorMasterData? VectorMaster { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DocumentAffine? DocumentTransform { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PointData? AffineGroupPivot { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ImageShapeData? Image { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ShapeEditingLocks EditingLocks { get; set; }
    /// <summary>Optional business state. Missing in older documents means not explicitly flattened,
    /// including Path/CompoundPath nodes. Never infer it from the geometry branch.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsFlattened { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public LinkedCloneData? Clone { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ShapeData? Shape { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GroupNodeData? Group { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PathShapeData? Path { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TextShapeData? Text { get; set; }
}

/// <summary>v24 stores identity and local transforms only; source content is never serialized twice.</summary>
public sealed class LinkedCloneData
{
    public Guid Id { get; set; }
    public Guid SourceId { get; set; }
    public string Name { get; set; } = "Clone lié";
    public bool IsVisible { get; set; } = true;
    public bool IsLocked { get; set; }
    public CloneTransform Transform { get; set; } = null!;
}

public sealed class TextShapeData
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TextPathBinding? PathBinding { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ReflectionState? Reflection { get; set; }
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public bool IsVisible { get; set; } = true;
    public bool IsLocked { get; set; }
    public string Content { get; set; } = "";
    public string FontFamilyName { get; set; } = TextShape.DefaultFontFamily;
    /// <summary>Corps typographique en points (pt), depuis l'introduction du texte en v14.</summary>
    // Valeur historique uniquement pour un ancien payload qui omettrait le champ.
    // Le défaut métier des nouveaux TextShape est volontairement indépendant.
    public double FontSize { get; set; } = 8;
    public double TrackingEm { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? NameFit { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public double ReservedWidth { get; set; }
    public double LineHeightFactor { get; set; } = 1;
    public double WordSpacingEm { get; set; }
    public double BaselineShiftEm { get; set; }
    public double ScaleX { get; set; } = 1;
    public double ScaleY { get; set; } = 1;
    public bool IsBold { get; set; }
    public bool IsItalic { get; set; }
    public bool IsUnderline { get; set; }
    public bool IsOverlineEnabled { get; set; }
    public bool IsStrikethrough { get; set; }
    public bool IsHighlightEnabled { get; set; }
    public string HighlightColor { get; set; } = "#80FFFF00";
    public TextHorizontalAlignment Alignment { get; set; }
    public double PositionX { get; set; }
    public double PositionY { get; set; }
    public double RotationDegrees { get; set; }
    public RotationPivotMode RotationPivotMode { get; set; }
    public double RotationPivotX { get; set; }
    public double RotationPivotY { get; set; }
    public ShapeVisualStyleData VisualStyle { get; set; } = new();
}

public sealed class PathShapeData
{
    // Optional presentation metadata: canonical nodes and the document matrix are unchanged.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PathDimensionCalibration? DimensionCalibration { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public PathFillRule FillRule { get; set; }
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public bool IsVisible { get; set; } = true;
    public bool IsLocked { get; set; }
    public double RotationDegrees { get; set; }
    public RotationPivotMode RotationPivotMode { get; set; }
    public double RotationPivotX { get; set; }
    public double RotationPivotY { get; set; }
    public bool IsClosed { get; set; }
    public List<PathNodeData> Nodes { get; set; } = new();
    public List<PathSegmentData> Segments { get; set; } = new();
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<PathContourData>? Contours { get; set; }
    public LineShapeData Stroke { get; set; } = new();
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ShapeVisualStyleData? VisualStyle { get; set; }
}
public sealed class PathContourData
{
    public bool IsClosed { get; set; } = true;
    public List<PathNodeData> Nodes { get; set; } = new();
    public List<PathSegmentData> Segments { get; set; } = new();
}
public sealed class PathNodeData
{
    public Guid Id { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
    public double CornerRadius { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CornerProfile? CornerProfile { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public BezierNodeType? NodeType { get; set; }
}
public sealed class PathSegmentData
{
    public Guid Id { get; set; }
    public PathSegmentKind Kind { get; set; }
    public Guid StartNodeId { get; set; }
    public Guid EndNodeId { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public PointData? Control1 { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public PointData? Control2 { get; set; }
}

/// <summary>Conteneur hiérarchique v7, sans aucune géométrie propre.</summary>
public sealed class GroupNodeData
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Opacity { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DynamicArrayParameters? Array { get; set; }
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public bool IsVisible { get; set; } = true;
    public bool IsLocked { get; set; }
    public List<DocumentNodeData> Children { get; set; } = new();
}

/// <summary>
/// DTO géométrique d'une forme. IsSelected et Tag sont volontairement exclus
/// car ils représentent un état transitoire et non le projet persistant.
/// </summary>
public sealed class ShapeData
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ReflectionState? Reflection { get; set; }
    public Guid? Id { get; set; }
    public string? Name { get; set; }
    public bool IsVisible { get; set; } = true;
    public bool IsLocked { get; set; }
    public double RotationDegrees { get; set; }
    public ShapeType Type { get; set; }
    public List<PointData> Points { get; set; } = new();
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ShapeVisualStyleData? VisualStyle { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RotationPivotMode? RotationPivotMode { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? RotationPivotX { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? RotationPivotY { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public InitialSizeReferenceData? InitialSizeReference { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public InitialSpiralReferenceData? InitialSpiralReference { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ShapeSpecificData? SpecificData { get; set; }
}

public sealed class ShapeVisualStyleData
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PatternRecipe? Pattern {get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public InkKey? FillKey {get;set;}
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public InkKey? StrokeKey {get;set;}
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ShadowStyleData? Shadow { get; set; }
    public bool StrokeEnabled { get; set; } = true;
    public string StrokeColor { get; set; } = "#000000";
    public double StrokeWidth { get; set; } = StrokeStyle.DefaultWidth;
    public StrokeJoin StrokeJoin { get; set; } = StrokeJoin.Miter;
    public double StrokeMiterLimit { get; set; } = 10;
    public bool FillEnabled { get; set; }
    public string FillColor { get; set; } = "#000000";
    public GradientFillData? FillGradient { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public StainedGlassData? StainedGlass { get; set; }
    public double Opacity { get; set; } = 1;
}

public sealed class ShadowStyleData
{
    public bool Enabled { get; set; }
    public string Color { get; set; } = "#000000";
    public double Opacity { get; set; } = .5;
    public double OffsetX { get; set; } = 1.5;
    public double OffsetY { get; set; } = 1.5;
    public double Blur { get; set; } = 1;
}

public sealed class InitialSizeReferenceData
{
    public double Width { get; set; }
    public double Height { get; set; }
}

public sealed class InitialSpiralReferenceData
{
    public double StartRadius { get; set; }
    public double EndRadius { get; set; }
    public double Turns { get; set; }
    public SpiralDirection Direction { get; set; }
}

/// <summary>
/// Coordonnée persistante indépendante d'Avalonia.
/// </summary>
public sealed class PointData
{
    public double X { get; set; }
    public double Y { get; set; }
}

public sealed class GradientFillData
{
    public FillKind Kind { get; set; }
    public PointData Origin { get; set; } = new();
    public PointData End { get; set; } = new();
    public PointData Cross { get; set; } = new();
    public List<ColorStopData> Stops { get; set; } = new();
}
public sealed class ColorStopData
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public InkKey? Key {get;set;}
    public double Position { get; set; }
    public string Color { get; set; } = "#000000";
}
