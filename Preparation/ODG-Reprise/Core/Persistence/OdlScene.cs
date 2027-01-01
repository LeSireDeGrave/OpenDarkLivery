// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate.Core.Persistence;

// ODL's graph is deliberately independent of the historical recursive native envelope.
internal sealed class OdlScene
{
#if ODL_INTEGRATION_007B
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ProjectionRecipe[]? Studio007B { get; init; }
#endif
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public LiveryProject? Livery { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GlobalInk[]? GlobalColors {get;init;}
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FinishSet? Finishes { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string[]? PortableModel { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string[]? UvProfile { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public OdlStoredAtlases? Atlases { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public OdlStoredStudio? Presentation { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public BlenderLink? BlenderLink { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public LayeredSource? LayeredSource { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string[]? BrowserFolders { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, int>? BrowserFolderSlots { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TransformLinks? TransformationLinks { get; init; }
    public required Guid Id { get; init; }
    public required string Title { get; init; }
    public required string Author { get; init; }
    public required DateTime Created { get; init; }
    public required DateTime Modified { get; init; }
    public required OdlPage Page { get; init; }
    public required Guid ActiveLayer { get; init; }
    public required List<OdlLayer> Layers { get; init; }
    public required List<OdlNode> Objects { get; init; }
    public required List<WorkspaceGuideData> Guides { get; init; }
    public required List<OdlRaster> Resources { get; init; }
}
internal sealed record OdlStoredStudio(StudioShot[] Shots, StudioKey[] Keys, double Duration, bool Loop,
    StudioBoard Board, OdlStoredStudioAsset[] Assets)
{
    internal static OdlStoredStudio Capture(StudioPresentation studio, Dictionary<string, byte[]>? blobs) =>
        new(studio.Shots, studio.Keys, studio.Duration, studio.Loop, studio.Board,
            Array.ConvertAll(studio.Assets, asset => new OdlStoredStudioAsset(asset.Id, asset.Name, asset.Kind, asset.Content.Capture(blobs))));

    internal StudioPresentation Restore(Dictionary<string, byte[]> blobs, HashSet<string> used)
    {
        OdlArchive.Require(Assets != null, "Ressources du studio photo absentes.");
        var result = new StudioPresentation(Shots, Keys, Duration, Loop, Board, Array.ConvertAll(Assets!, asset =>
        {
            OdlArchive.Require(asset?.Parts != null, "Ressource du studio photo absente.");
            return new StudioAsset(asset!.Id, asset.Name, asset.Kind, OdlAttachment.Restore(asset.Parts, blobs, used)!);
        }));
        OdlArchive.Require(result.IsValid, "Configurations du studio photo invalides.");
        return result with { Keys = System.Linq.Enumerable.ToArray(System.Linq.Enumerable.OrderBy(result.Keys, key => key.Time)) };
    }
}
internal sealed record OdlStoredStudioAsset(Guid Id, string Name, StudioAssetKind Kind, string[] Parts);
internal sealed record OdlPage(double X, double Y, double Width, double Height);
internal sealed record OdlLayer(Guid Id, string Name, string Color, bool Visible, bool Locked, Guid[] Children,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? ExportVisibility = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? BrowserFolder = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] LayerFill? Fill = null);
internal sealed record OdlGroup(string Name, bool IsVisible, bool IsLocked, DynamicArrayParameters? Array);
internal sealed record OdlTextBox(double Width, double Height);
internal sealed class OdlNode
{
    public required Guid Id { get; init; }
    public required string Kind { get; init; }
    public required JsonElement State { get; init; }
    public required Guid[] Children { get; init; }
    public required DocumentAffine Transform { get; init; }
    public required ShapeEditingLocks EditingLocks { get; init; }
    public required bool Flattened { get; init; }
    public required PointData? Pivot { get; init; }
    public required ShapeVisualStyleData Style { get; init; }
    public required LineShapeData Stroke { get; init; }
    public required OdlShapeReference? Reference { get; init; }
    public required List<OdlOwnedPath> OwnedPaths { get; init; }
    public required string? VectorizationProfile { get; init; }
    public required int? ImportedColorIndex { get; init; }
    public required OdlTextBox? V1TextBox { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string[]? DdsSource { get; init; }
    public required string? OriginalImage { get; init; }
}
internal sealed record OdlShapeReference(ReflectionState Reflection, double InitialWidth, double InitialHeight);
internal sealed record OdlOwnedPath(PathShapeData Geometry, DocumentAffine Transform, OdlShapeReference Reference,
    ShapeEditingLocks EditingLocks, bool Flattened, ShapeVisualStyleData Style, LineShapeData Stroke, List<OdlOwnedPath> Contours);
internal sealed record OdlRaster(string Id, string Path, int Width, int Height, double DpiX, double DpiY,
    ImageDpiOrigin OriginX, ImageDpiOrigin OriginY, ImageOrientation Orientation, string[] Originals, string[] Parts);
internal sealed record OdlOriginalImage(string Hash, string Pixels);
internal sealed record OdlSnapshot(OdlScene Scene, Dictionary<string, byte[]> Blobs)
{
    internal OdlRawBlocks? Raw { get; init; }
}
internal sealed record OdlManifest(string Format, int SchemaVersion, Guid DocumentId, string DocumentSha256);
internal sealed record OdlLoaded(Document Document, int SchemaVersion);
