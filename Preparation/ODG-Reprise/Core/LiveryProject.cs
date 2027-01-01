// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate.Core;

internal sealed record LiveryZone(string Name, double U, double V, double Width, double Height,
    bool Protected, string? Surface = null);
internal sealed record LiveryModel(string Path, string Sha256, bool UvConfirmed,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    int? UvSet = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    int? Material = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    bool UseSourceTexture = false,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    AutoMeshProfile? AutoMesh = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    AutoMeshMultiViewReport? AutoMeshComparison = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    bool DenseReconstruction = false,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    bool FusedReconstruction = false,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    int ReconstructionVersion = 0,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    IslandSettings? Islands=null);
internal sealed record IslandSettings(Guid Session,int Mode=0,string Color="#00BDEB",int Stroke=2,
    double Alpha=.85,int[]? Selection=null,int[]? Hidden=null,bool Clip=false,bool Overlap=false,
    System.Collections.Generic.Dictionary<int,string>? Names=null,
    System.Collections.Generic.Dictionary<int,byte[]>? Materials=null,Guid? BodyLayer=null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    StudioDestination? Destination=null);
internal sealed record StudioDestination(string Game,string Vehicle,string Category,string Variant,string Profile,string Body,int Channel);
internal sealed record LiveryVariant(string Name, string Driver, string Number, string Country, string Sponsor, string Category,
    Guid? CustomLayer = null, Guid? VariantId = null, VariantChange[]? Changes = null, bool Detached = false,
    Guid[]? LocalLayers = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    VariantComposition? Composition=null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    CrewIdentity? Crew=null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    System.Collections.Generic.Dictionary<Guid,string>? TeamInks=null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? DisplayName=null)
{
    internal string LiveryName => string.IsNullOrWhiteSpace(DisplayName) ? Name : DisplayName.Trim();
    internal bool Owns(Guid layer) => CustomLayer == layer || LocalLayers?.Contains(layer) == true;
    internal LiveryVariant Set(VariantChange change) => this with
    {
        Changes = (Changes ?? []).Where(x => x.Shape != change.Shape)
            .Concat(change.Empty ? [] : new[] { change }).ToArray()
    };
}
internal sealed record IRacingPaint(bool Team, bool CustomNumber, bool Alpha);
internal sealed record Ams2SlotObservation(string Vehicle, string Build, int Slot)
{
    internal bool IsValid => Slot >= 0 && Vehicle is { Length: > 0 and <= 128 }
        && Vehicle.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_' or '-')
        && Build is { Length: > 0 and <= 20 } && Build.All(char.IsAsciiDigit);
}
internal sealed record RallyPaint(bool Stickers, double Roughness, double Metallic, double WindowRoughness)
{
    internal bool IsValid => Roughness is >= 0 and <= 1 && Metallic is >= 0 and <= 1 && WindowRoughness is >= 0 and <= 1;
}
internal sealed record LiveryRoutePoint(double X, double Y)
{
    internal bool IsValid => X is >= 0 and <= 1 && Y is >= 0 and <= 1;
}

internal sealed record LiverySurfaceAnchor(int Triangle, double B, double C)
{
    internal bool IsValid => Triangle >= 0 && B is >= 0 and <= 1 && C is >= 0 and <= 1 && B + C <= 1.000001;
}

internal sealed record LiveryContinuity(Guid Group, string MeshHash, double Yaw, double Pitch, double Distance,
    double PanX, double PanY, int ViewWidth, int ViewHeight, LiveryRoutePoint[] Points, double Width,
    string Color, bool ManualJoins, bool Curve = true, LiverySurfaceAnchor[]? SurfaceAnchors = null)
{
    internal bool IsValid => Group != Guid.Empty && MeshHash is { Length: 64 } && MeshHash.All(Uri.IsHexDigit)
        && Yaw is >= -7 and <= 7 && Pitch is >= -7 and <= 7 && Distance is >= 1.25 and <= 15
        && PanX is >= -2 and <= 2 && PanY is >= -2 and <= 2
        && ViewWidth >= 2 && ViewHeight >= 2 && (long)ViewWidth * ViewHeight <= Array.MaxLength
        && Points is { Length: >= 2 } && Points.All(p => p is { IsValid: true })
        && (SurfaceAnchors == null || (SurfaceAnchors.Length == Points.Length
            && SurfaceAnchors.All(anchor => anchor is { IsValid: true })))
        && Width is >= .005 and <= .2 && Color is { Length: 7 or 9 } && Color[0] == '#'
        && Color.Skip(1).All(Uri.IsHexDigit);
}
internal sealed record LiverySymmetry(string Source, string Target, bool MirrorU, bool MirrorV)
{
    internal (double U, double V) Map(LiveryZone source, LiveryZone target, double u, double v)
    {
        var horizontal = (u - source.U) / source.Width;
        var vertical = (v - source.V) / source.Height;
        if (horizontal is < 0 or > 1 || vertical is < 0 or > 1)
            throw new ArgumentException("Le centre de la sélection doit se trouver dans la zone de départ.");
        return (target.U + (MirrorU ? 1 - horizontal : horizontal) * target.Width,
            target.V + (MirrorV ? 1 - vertical : vertical) * target.Height);
    }
}
internal sealed record LiveryLevels(int InputBlack, int InputWhite, double Gamma, int OutputBlack, int OutputWhite)
{
    internal static readonly LiveryLevels Neutral = new(0, 255, 1, 0, 255);
    internal bool IsValid => InputBlack is >= 0 and < 255 && InputWhite > InputBlack && InputWhite <= 255
        && double.IsFinite(Gamma) && Gamma is >= .1 and <= 10 && OutputBlack is >= 0 and <= 255
        && OutputWhite >= OutputBlack && OutputWhite <= 255;
}
internal sealed record AceEvoTarget(string NativeModel, string GuideHash, Guid? CarGuid, string? Profile)
{
    internal static bool ValidModel(string model) => model is { Length: > 0 and <= 128 }
        && model.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_');

    internal bool IsValid(string guideHash) => ValidModel(NativeModel) && GuideHash == guideHash
        && CarGuid != Guid.Empty
        && (CarGuid.HasValue ? Profile is { Length: > 0 and <= 128 } : Profile == null);
}

internal sealed record LiveryBasePaint(Guid Layer, string Game, string Vehicle, string TextureRole, string GuideHash,
    string Origin, string Source, string SourceHash, string? ProtectionHash, string Color, string PixelsHash,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? OriginalSourceHash = null);

internal sealed record LiveryRasterLayer(int Width, int Height, RasterBlend Blend = RasterBlend.Normal)
{
    internal bool IsValid => Width > 0 && Height > 0 && (long)Width * Height <= Array.MaxLength / 4 && Enum.IsDefined(Blend);
}

internal sealed record LiveryUvCoverage(Guid Layer, string GuideHash, string PixelsHash);

internal enum StudioPaintChannel { Metallic = 1, Roughness, Normal, Clearcoat, ClearcoatRoughness, Occlusion, Alpha }
internal enum StudioProceduralSource { None, Constant, Checker, Carbon }
internal sealed record StudioChannelNode(StudioPaintChannel Output, StudioProceduralSource Source, double Low, double High, double Scale)
{
    internal bool IsValid => Enum.IsDefined(Output) && Enum.IsDefined(Source) && Source != StudioProceduralSource.None
        && Low is >= 0 and <= 1 && High is >= 0 and <= 1 && double.IsFinite(Scale) && Scale > 0;
}

internal sealed record UvJoin(Guid Source,Guid Copy,Guid OriginalLayer,int Index,double[] Edges,
    bool Reverse,bool Flip,decimal Angle,decimal X,decimal Y,decimal Scale,decimal Width,decimal Depth,DocumentAffine Map,
    DocumentAffine? LegacyBase=null);

internal sealed record LiveryLayerSettings(Guid Layer, double Opacity = 1, bool? Export = null, string? Group = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    LiveryRasterLayer? Raster = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    StudioPaintChannel? StudioChannel = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    bool MaskDisabled = false,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    LayerComposition? Composition = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    UvJoin? Join = null);

internal sealed record LibreCorsaCredit(string Name, string Author, string License);

internal sealed record LiveryIdentity(int Version,string Name,string Author,string Team,string Number,
    string Description,string Release,string? Thumbnail);

internal sealed record LiveryProject(string Game, string Vehicle, string VehicleClass, string Template, int Width, int Height,
    Guid GuideLayer, Guid? RegionLayer, Guid? ProtectedLayer, bool LevelsPrepared,
    LiveryZone[] Zones, LiveryModel? Model, LiveryVariant[] Variants, string GuideHash,
    string? RegionHash, string? ProtectedHash, string Category = "", int CustomerId = 0,
    string BaseColor = "#FFFFFF", LiveryLevels? Levels = null, LiverySymmetry[]? Symmetries = null,
    bool LmuShowroomFormat = false, LiveryContinuity[]? Continuities = null, IRacingPaint? IRacing = null,
    RallyPaint? Rally = null, int? Ams2Slot = null, Guid[]? TemplateLayers = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    AceEvoTarget? AceEvo = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    LiveryBasePaint? Paint = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    LiveryBasePaint[]? PaintCopies = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    LiveryLayerSettings[]? LayerSettings = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    LiveryUvCoverage? UvCoverage = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    int UvPadding = 0,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    StudioChannelNode[]? StudioMaterialNodes = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    StudioMaterialGraph? StudioGraph = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    LibreCorsaCredit? LibreCorsa = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    Ams2SlotObservation? Ams2ObservedSlot = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? OfficialTemplateHash = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    LiveryIdentity? Identity = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    FolderComposition[]? FolderCompositions = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    System.Collections.Generic.Dictionary<Guid,GraphicStack>? ObjectGraphics=null)
{
    internal bool IsTechnical(Guid id) => id == GuideLayer || id == RegionLayer || id == ProtectedLayer
        || UvCoverage?.Layer == id || TemplateLayers?.Contains(id) == true;
    internal bool IsVariantLayer(Guid id) => Variants?.Any(variant => variant?.Owns(id) == true) == true;
    internal bool IsPaintLayer(Guid id) => Paint?.Layer == id || PaintCopies?.Any(copy => copy.Layer == id) == true;
    internal bool IsRasterLayer(Guid id) => LayerSettings?.Any(settings => settings.Layer == id && settings.Raster != null) == true;
    internal bool IsStudioChannel(Guid id) => LayerSettings?.Any(settings => settings.Layer == id && settings.StudioChannel.HasValue) == true;

    internal LiveryLayerSettings Settings(ILayer layer) =>
        LayerSettings?.FirstOrDefault(settings => settings.Layer == layer.Id) ?? new(layer.Id);

    internal LiveryProject CopyLayerSettings(ILayer source, ILayer copy)
    {
        var ids = source.Shapes.SelectMany(GroupHierarchy.Nodes)
            .Zip(copy.Shapes.SelectMany(GroupHierarchy.Nodes)).ToDictionary(pair => pair.First.Id, pair => pair.Second.Id);
        Guid? Remap(Guid? id) => id is Guid key && ids.TryGetValue(key, out var mapped) ? mapped : id;
        var settings = LayerSettings?.FirstOrDefault(item => item.Layer == source.Id);
        var updated = this;
        if (settings != null)
        {
            var composition = settings.Composition;
            if (composition != null)
                composition = composition with { Mask = Remap(composition.Mask), Anchor = Remap(composition.Anchor) };
            updated = this with { LayerSettings = [.. LayerSettings!, settings with { Layer = copy.Id, Composition = composition }] };
        }
        if (ObjectGraphics == null || !ids.Keys.Any(ObjectGraphics.ContainsKey)) return updated;
        var graphics = ObjectGraphics.ToDictionary(pair => pair.Key, pair => pair.Value);
        foreach (var (original, duplicate) in ids)
            if (ObjectGraphics.TryGetValue(original, out var stack)) graphics[duplicate] = stack;
        return updated with { ObjectGraphics = graphics };
    }

    internal double LayerOpacity(ILayer layer) => LayerSettings?.FirstOrDefault(settings => settings.Layer == layer.Id)?.Opacity ?? 1;

    internal bool IsExportVisible(ILayer layer) =>
        LayerSettings?.FirstOrDefault(settings => settings.Layer == layer.Id)?.Export ?? layer.IsVisibleForExport;

    internal bool IncludesPaintLayer(ILayer layer, LiveryVariant? variant) =>
        !IsTechnical(layer.Id) && !IsStudioChannel(layer.Id)
        && (variant?.Owns(layer.Id) == true || (variant?.Detached != true && !IsVariantLayer(layer.Id)
            && (variant?.Composition?.Layers.FirstOrDefault(l=>l.Id==layer.Id)?.Visible??IsExportVisible(layer))));

    internal void Validate()
    {
        _ = StudioGraph?.Order();
        if(ObjectGraphics?.Any(pair=>pair.Key==Guid.Empty||pair.Value is not {Valid:true,Adjustment:false})==true)
            throw new InvalidDataException("Effets d’objet incorrects.");
        static bool Text(string? value) => value is { Length: <= 256 };
        static bool Hash(string? value) => value is { Length: 64 } && value.All(Uri.IsHexDigit);
        if (OfficialTemplateHash != null && !Hash(OfficialTemplateHash))
            throw new InvalidDataException("Empreinte de gabarit invalide.");
        if (LibreCorsa is { } credit && (Game != "librecorsa" || !Text(credit.Name) || !Text(credit.Author) || !Text(credit.License)))
            throw new System.IO.InvalidDataException("Crédit LibreCorsa invalide.");
        bool ValidPaint(LiveryBasePaint? paint) => paint != null && paint.Layer != Guid.Empty && !IsTechnical(paint.Layer)
            && Variants?.Any(variant => variant?.CustomLayer == paint.Layer) != true
            && Text(paint.Game) && Text(paint.Vehicle) && Text(paint.TextureRole)
            && Hash(paint.GuideHash) && Hash(paint.PixelsHash) && Hash(paint.SourceHash)
            && (paint.ProtectionHash == null || Hash(paint.ProtectionHash))
            && (paint.OriginalSourceHash == null || Hash(paint.OriginalSourceHash))
            && paint.Origin is "PNG" or "Zones" or "Free" or "TemplateMask" && Text(paint.Source) && !string.IsNullOrWhiteSpace(paint.Source)
            && !paint.Source.Contains('/') && !paint.Source.Contains('\\')
            && paint.Color is { Length: 7 } && paint.Color[0] == '#' && paint.Color.Skip(1).All(Uri.IsHexDigit);
        if (!Text(Game) || !Text(Vehicle) || !Text(VehicleClass) || !Text(Template) || !Text(Category)
            || string.IsNullOrWhiteSpace(Game) || string.IsNullOrWhiteSpace(Vehicle) || string.IsNullOrWhiteSpace(Template)
            || Width < 1 || Height < 1 || (long)Width * Height > Array.MaxLength / 4 || GuideLayer == Guid.Empty
            || RegionLayer == Guid.Empty || ProtectedLayer == Guid.Empty || RegionLayer == GuideLayer
            || ProtectedLayer == GuideLayer || (RegionLayer.HasValue && RegionLayer == ProtectedLayer)
            || !Hash(GuideHash) || (RegionLayer.HasValue ? !Hash(RegionHash) : RegionHash != null)
            || (ProtectedLayer.HasValue ? !Hash(ProtectedHash) : ProtectedHash != null)
            || (TemplateLayers is { } technical && (technical.Distinct().Count() != technical.Length
                || technical.Any(id => id == Guid.Empty || id == GuideLayer || id == RegionLayer || id == ProtectedLayer)))
            || BaseColor is not { Length: 7 } || BaseColor[0] != '#' || !BaseColor.Skip(1).All(Uri.IsHexDigit)
            || Levels is { IsValid: false }
            || Rally is { IsValid: false } || (Ams2Slot is < 0)
            || (Ams2ObservedSlot is { } observation && (Game != "ams2" || !observation.IsValid || observation.Slot != Ams2Slot))
            || (AceEvo != null && (Game != "acevo" || !AceEvo.IsValid(GuideHash)))
            || (Paint != null && !ValidPaint(Paint))
            || UvPadding is < 0 or > 32
            || (StudioMaterialNodes is { } nodes && (nodes.Any(node => node is not { IsValid: true })
                || nodes.Select(node => node.Output).Distinct().Count() != nodes.Length))
            || (UvCoverage is { } coverage && (coverage.Layer == Guid.Empty || coverage.Layer == GuideLayer
                || coverage.Layer == RegionLayer || coverage.Layer == ProtectedLayer || TemplateLayers?.Contains(coverage.Layer) == true
                || !Hash(coverage.GuideHash) || !Hash(coverage.PixelsHash)))
            || (LayerSettings is { } settings && (settings.Any(item => item == null || item.Layer == Guid.Empty || IsTechnical(item.Layer)
                    || !double.IsFinite(item.Opacity) || item.Opacity is < 0 or > 1 || item.Raster is { IsValid: false }
                    || item.Composition is { IsValid: false }
                    || item.Raster != null && IsPaintLayer(item.Layer)
                    || item.StudioChannel is { } channel && (!Enum.IsDefined(channel) || item.Raster == null
                        || IsPaintLayer(item.Layer) || IsVariantLayer(item.Layer))
                    || item.Group is { } group && (group.Length > 80 || string.IsNullOrWhiteSpace(group)))
                || settings.Select(item => item.Layer).Distinct().Count() != settings.Length))
            || (FolderCompositions is { } folders && (folders.Any(folder => folder == null || string.IsNullOrWhiteSpace(folder.Path)
                || folder.Path.Contains('\0') || folder.Effect is not { IsValid: true })
                || folders.Select(folder => folder.Path).Distinct(StringComparer.Ordinal).Count() != folders.Length))
            || (PaintCopies is { } copies && (Paint == null || copies.Length > 8 || copies.Any(copy => !ValidPaint(copy))
                || copies.Any(copy => copy.Layer == Paint.Layer) || copies.Select(copy => copy.Layer).Distinct().Count() != copies.Length))
            || (Continuities is { } routes && (routes.Any(r => r is not { IsValid: true })
                || routes.Select(r => r.Group).Distinct().Count() != routes.Length))
            || CustomerId < 0 || Zones is not { Length: <= 256 } || Variants == null
            || Variants.Any(v => v == null || v.VariantId == Guid.Empty || v.Detached && (v.CustomLayer == null || v.Changes?.Length > 0)
                || v.Composition is {Valid:false}
                || v.Changes != null && (v.Changes.Any(c => c == null || !c.Valid)
                    || v.Changes.Select(c => c.Shape).Distinct().Count() != v.Changes.Length))
            || Variants.Where(v => v.VariantId.HasValue).GroupBy(v => v.VariantId).Any(g => g.Count() > 1)
            || Zones.Any(z => z == null || !Text(z.Name) || (z.Surface != null && !Text(z.Surface))
                || !double.IsFinite(z.U) || !double.IsFinite(z.V) || !double.IsFinite(z.Width) || !double.IsFinite(z.Height)
                || z.U < 0 || z.V < 0 || z.Width <= 0 || z.Height <= 0 || z.U + z.Width > 1 || z.V + z.Height > 1)
            || Variants.Any(v => v == null || v.DisplayName is {Length: > 256} || !Text(v.Name) || !Text(v.Driver) || !Text(v.Number)
                || !Text(v.Country) || !Text(v.Sponsor) || !Text(v.Category) || v.Crew?.Valid==false
                || v.TeamInks?.Any(x=>x.Key==Guid.Empty || x.Value==null || !VectorColor.TryParse(x.Value,out _))==true
                || (v.CustomLayer is { } layer && (layer == Guid.Empty || IsTechnical(layer))))
            || Variants.Any(v => v.LocalLayers != null && (!v.Detached || v.LocalLayers.Any(id => id == Guid.Empty || IsTechnical(id) || IsPaintLayer(id))))
            || Variants.SelectMany(v => v.CustomLayer is Guid id ? (v.LocalLayers ?? []).Append(id) : v.LocalLayers ?? [])
                .GroupBy(id => id).Any(group => group.Count() > 1)
            || (Symmetries is { } pairs && pairs.Any(pair => pair == null
                || !Text(pair.Source) || !Text(pair.Target) || pair.Source == pair.Target
                || Zones.Count(z => z.Name == pair.Source) != 1 || Zones.Count(z => z.Name == pair.Target) != 1))
            || (Model is { } m && (m.Path is not { Length: > 0 and <= 4096 }
                || !Hash(m.Sha256) || m.UvSet is < 0 or > 15 || m.Material is < -1)))
            throw new InvalidDataException("Métadonnées de livrée invalides.");
    }

    // Normalized UV origin is the upper left of the texture. OBJ V is converted at import.
    internal (double U, double V) CanvasToUv(ShapeBounds page, double x, double y) =>
        ((x - page.MinX) / page.Width, (y - page.MinY) / page.Height);
}
