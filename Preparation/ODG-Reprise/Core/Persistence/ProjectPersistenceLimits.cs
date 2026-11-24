namespace OpenDarkLivery.Candidate.Core.Persistence;

/// <summary>
/// Bornes défensives du format JSON. Elles restent très supérieures à un projet
/// laser courant tout en limitant les allocations provoquées par un fichier hostile.
/// </summary>
public static class ProjectPersistenceLimits
{
    public const long MaxFileSizeBytes = 50L * 1024 * 1024;
    // Une chaîne de 32 groupes utilise environ trois niveaux JSON par groupe
    // (Node/Group/Children), plus l'enveloppe du document.
    public const int MaxJsonDepth = 128;
    public const int MaxLayers = 256;
    public const int MaxGuides = 10_000;
    public const int MaxShapesPerLayer = 10_000;
    public const int MaxTotalShapes = 50_000;
    public const int MaxTotalNodes = 50_000;
    public const int MaxGroupDepth = IGroupShape.MaxNestingDepth;
    public const int MaxPointsPerShape = GeometryConstants.MaxPoints;
    public const int MaxTotalPoints = 500_000;
    public const int MaxNameLength = GeometryConstants.MaxShapeNameLength;
    public const int MaxMetadataLength = 4_096;
    public const int MaxTextContentLength = TextShape.MaxContentLength;
    public const int MaxFontFamilyLength = TextShape.MaxFontFamilyLength;
    public const double MaxCoordinateMagnitude = 1_000_000;
    // 100 metres leaves ample room for large-format laser projects while
    // preventing hostile or accidental document extents.
    public const double MaxDocumentDimensionMm = 100_000;
}
