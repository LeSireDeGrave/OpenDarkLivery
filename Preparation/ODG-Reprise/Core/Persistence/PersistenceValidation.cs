using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core.Persistence;

/// <summary>
/// Validation structurelle et métier exécutée avant toute reconstruction ou
/// modification du document courant.
/// </summary>
public static class PersistenceValidation
{
    private static IEnumerable<DocumentNodeData> DescendantNodes(DocumentNodeData node)
    {
        yield return node;
        if (node.Group != null) foreach (var child in node.Group.Children.SelectMany(DescendantNodes)) yield return child;
    }
    public static void Validate(DocumentData data, int formatVersion) => Validate(data,formatVersion,null);
    internal static void Validate(DocumentData data, int formatVersion, IReadOnlyDictionary<string,ImagePixels>? rasterAssets)
    {
        if (data == null)
            throw new ArgumentNullException(nameof(data));
        rasterAssets ??= RasterAssetData.ReadTable(data);
        if(data.RasterAssets!=null && formatVersion<DocumentData.SharedRasterFormatVersion)
            throw new InvalidDataException("Shared raster resources require ODG v34.");

        ValidateRequiredString(data.Title, nameof(data.Title), ProjectPersistenceLimits.MaxMetadataLength);
        ValidateRequiredString(data.Author, nameof(data.Author), ProjectPersistenceLimits.MaxMetadataLength);

        if (formatVersion >= 5)
        {
            ValidateDocumentDimension(data.WidthMm, nameof(data.WidthMm));
            ValidateDocumentDimension(data.HeightMm, nameof(data.HeightMm));
        }
        if (formatVersion >= DocumentData.PageBoundsFormatVersion)
        {
            ValidateCoordinate(data.PageOriginXmm, nameof(data.PageOriginXmm));
            ValidateCoordinate(data.PageOriginYmm, nameof(data.PageOriginYmm));
            ValidateCoordinate(data.PageOriginXmm + data.WidthMm, "PageRight");
            ValidateCoordinate(data.PageOriginYmm + data.HeightMm, "PageBottom");
        }

        if (data.Layers == null)
            throw new InvalidDataException("La collection de calques est manquante.");

        if (data.Guides == null)
            throw new InvalidDataException("La collection de guides est invalide.");
        if (data.Guides.Count > ProjectPersistenceLimits.MaxGuides)
            throw ImportDiagnostics.WithKind(new InvalidDataException($"Le projet dépasse la limite de {ProjectPersistenceLimits.MaxGuides} guides."), ImportDiagnosticKind.Limit);
        var guideIds = new HashSet<Guid>();
        var axes = new HashSet<Guid>();
        var activeAxis = false;
        foreach (var guide in data.Guides)
        {
            if (guide == null || guide.Id == Guid.Empty || !guideIds.Add(guide.Id) ||
                !Enum.IsDefined(guide.Orientation) || !double.IsFinite(guide.Angle) || Math.Abs(guide.Angle) > 360 ||
                guide.IsActive && (activeAxis || guide.Symmetry == null) || guide.Name?.Length > GeometryConstants.MaxShapeNameLength)
                throw new InvalidDataException("Un guide persistant est invalide.");
            if (guide.Symmetry is { } symmetry)
            {
                if (!Enum.IsDefined(symmetry.SourceSide) || !Enum.IsDefined(symmetry.ContentOrientation))
                    throw new InvalidDataException("Les paramètres de symétrie des guides sont invalides.");
                axes.Add(guide.Id);
                activeAxis |= guide.IsActive;
            }
            ValidateCoordinate(guide.PositionMm, nameof(guide.PositionMm));
        }

        var totalShapes = 0;
        var totalPoints = 0;
        var totalNodes = 0;
        var nodeIds = new HashSet<Guid>();
        var visitedNodes = new HashSet<DocumentNodeData>(ReferenceEqualityComparer.Instance);
        var activeNodes = new HashSet<DocumentNodeData>(ReferenceEqualityComparer.Instance);
        var layerIds = new HashSet<Guid>();

        foreach (var layer in data.Layers)
        {
            if (layer == null)
                throw new InvalidDataException("Un calque ne peut pas être null.");

            ValidateRequiredString(layer.Name, "Layer.Name", ProjectPersistenceLimits.MaxNameLength);
            ValidateRequiredString(layer.Color, "Layer.Color", ProjectPersistenceLimits.MaxNameLength);
            if (formatVersion >= 20 && (layer.Id == Guid.Empty || !layerIds.Add(layer.Id)))
                throw new InvalidDataException("Chaque calque v20 doit avoir un identifiant unique et non vide.");
            if (formatVersion == 0)
            {
                if (layer.ShapeCount < 0)
                    throw new InvalidDataException("ShapeCount ne peut pas être négatif.");
                continue;
            }

            if (formatVersion >= 7)
            {
                if (layer.Nodes == null)
                    throw new InvalidDataException("La collection de nœuds d'un calque v7 est manquante.");
                if (layer.Shapes is { Count: > 0 })
                    throw new InvalidDataException("Un calque v7 ne peut pas mélanger Shapes et Nodes.");
                if (layer.Nodes.Count > ProjectPersistenceLimits.MaxShapesPerLayer)
                    throw ImportDiagnostics.WithKind(new InvalidDataException("Un calque contient trop de nœuds racines."), ImportDiagnosticKind.Limit);

                foreach (var node in layer.Nodes)
                    ValidateNode(node, 0, formatVersion, nodeIds, visitedNodes, activeNodes,
                        ref totalNodes, ref totalShapes, ref totalPoints,rasterAssets);
                continue;
            }

            if (layer.Shapes == null)
                throw new InvalidDataException("La collection de formes d'un calque est manquante.");
            if (layer.Shapes.Count > ProjectPersistenceLimits.MaxShapesPerLayer)
            {
                throw ImportDiagnostics.WithKind(new InvalidDataException(
                    $"Un calque dépasse la limite de {ProjectPersistenceLimits.MaxShapesPerLayer} formes."), ImportDiagnosticKind.Limit);
            }

            totalShapes += layer.Shapes.Count;
            if (totalShapes > ProjectPersistenceLimits.MaxTotalShapes)
                throw ImportDiagnostics.WithKind(new InvalidDataException($"Le projet dépasse la limite de {ProjectPersistenceLimits.MaxTotalShapes} formes."), ImportDiagnosticKind.Limit);

            foreach (var shape in layer.Shapes)
            {
                if (shape == null)
                    throw new InvalidDataException("Une forme ne peut pas être null.");
                if (formatVersion >= 2 && (!shape.Id.HasValue || shape.Id == Guid.Empty))
                    throw new InvalidDataException("L'identifiant d'une forme v2 est obligatoire et non vide.");
                if (formatVersion >= 3 && string.IsNullOrWhiteSpace(shape.Name))
                    throw new InvalidDataException("Le nom d'une forme v3 est obligatoire et non vide.");
                if (shape.Name != null && shape.Name.Length > ProjectPersistenceLimits.MaxNameLength)
                    throw new InvalidDataException(
                        $"Le nom d'une forme dépasse {ProjectPersistenceLimits.MaxNameLength} caractères.");
                if (!double.IsFinite(shape.RotationDegrees))
                    throw new InvalidDataException("La rotation d'une forme doit être finie.");
                ValidateRotationPivot(shape);
                ValidateReflection(shape.Reflection);
                ValidateInitialSizeReference(shape);
                ValidateInitialSpiralReference(shape);
                if (!Enum.IsDefined(shape.Type))
                    throw new InvalidDataException($"Type de forme inconnu : {shape.Type}.");
                if (formatVersion >= 6)
                    ShapeSpecificDataValidator.Validate(shape.Type, shape.SpecificData);
                if (shape.Points == null)
                    throw new InvalidDataException("La collection de points d'une forme est manquante.");
                if (shape.Points.Count > ProjectPersistenceLimits.MaxPointsPerShape)
                {
                    throw ImportDiagnostics.WithKind(new InvalidDataException(
                        $"Une forme dépasse la limite de {ProjectPersistenceLimits.MaxPointsPerShape} points."), ImportDiagnosticKind.Limit);
                }

                totalPoints += shape.Points.Count;
                if (totalPoints > ProjectPersistenceLimits.MaxTotalPoints)
                    throw ImportDiagnostics.WithKind(new InvalidDataException($"Le projet dépasse la limite de {ProjectPersistenceLimits.MaxTotalPoints} points."), ImportDiagnosticKind.Limit);

                foreach (var point in shape.Points)
                {
                    if (point == null)
                        throw new InvalidDataException("Un point ne peut pas être null.");
                    ValidateCoordinate(point.X, "X");
                    ValidateCoordinate(point.Y, "Y");
                }
            }
        }

        var documentNodes = formatVersion >= 7 ? data.Layers.SelectMany(l => l.Nodes ?? new()).SelectMany(DescendantNodes).ToArray() : Array.Empty<DocumentNodeData>();
        var sources = documentNodes.Where(n => n.Clone == null && (n.Group == null ||
            formatVersion >= DocumentData.VectorGroupFormatVersion &&
            !DescendantNodes(n).Any(c => c.Clone != null || c!=n && c.Group?.Array != null)))
            .Select(n => n.Shape?.Id ?? n.Path?.Id ?? n.Text?.Id ?? n.Image?.Geometry?.Id ?? n.VectorMaster?.Geometry?.Id ?? n.Group?.Id ?? Guid.Empty).ToHashSet();
        foreach (var clone in documentNodes.Where(n => n.Clone != null).Select(n => n.Clone!))
            if (clone.Transform.GuidePlacement?.GuideId is { } id && !axes.Contains(id))
                throw new InvalidDataException("Axe de symétrie du clone absent.");
            else if (!sources.Contains(clone.SourceId) || clone.Id == clone.SourceId)
                throw new InvalidDataException($"La source du clone {clone.Name} est absente ou n’est pas une source racine valide.");
        if (formatVersion >= 20 && data.Layers.Count > 0 && !layerIds.Contains(data.ActiveLayerId))
            throw new InvalidDataException("Le calque actif v20 est invalide.");
    }

    private static void ValidateNode(
        DocumentNodeData? node,
        int groupDepth,
        int formatVersion,
        HashSet<Guid> ids,
        HashSet<DocumentNodeData> visited,
        HashSet<DocumentNodeData> active,
        ref int totalNodes,
        ref int totalShapes,
        ref int totalPoints, IReadOnlyDictionary<string,ImagePixels> rasterAssets)
    {
        if (node == null)
            throw new InvalidDataException("Un nœud de document ne peut pas être null.");
        if (node.AffineGroupPivot is { } pivot && (node.Group == null || formatVersion < DocumentData.AffineFormatVersion ||
            !double.IsFinite(pivot.X) || !double.IsFinite(pivot.Y) || Math.Abs(pivot.X) > 1e9 || Math.Abs(pivot.Y) > 1e9))
            throw new InvalidDataException("Pivot affine de groupe invalide.");
        if (node.DocumentTransform is { } affine)
        {
            if (formatVersion < DocumentData.AffineFormatVersion || !affine.TryInverse(out _))
                throw new InvalidDataException("Transformation documentaire affine invalide ou version incompatible.");
            try { affine.Validate(); }
            catch(ArgumentException error) { throw new InvalidDataException("Transformation documentaire affine hors limites.",error); }
        }
        if (active.Contains(node))
            throw new InvalidDataException("La hiérarchie contient un cycle ou une auto-référence.");
        if (!visited.Add(node))
            throw new InvalidDataException("Un même nœud ne peut apparaître plusieurs fois.");
        if (++totalNodes > ProjectPersistenceLimits.MaxTotalNodes)
            throw ImportDiagnostics.WithKind(new InvalidDataException($"Le projet dépasse la limite de {ProjectPersistenceLimits.MaxTotalNodes} nœuds."), ImportDiagnosticKind.Limit);

        var hasShape = node.Shape != null;
        var hasGroup = node.Group != null;
        var hasPath = node.Path != null;
        var hasText = node.Text != null;
        if ((node.VectorMaster != null ? 1 : 0) + (node.Image != null ? 1 : 0) + (node.Clone != null ? 1 : 0) + (hasShape ? 1 : 0) + (hasGroup ? 1 : 0) + (hasPath ? 1 : 0) + (hasText ? 1 : 0) != 1)
            throw new InvalidDataException("Un nœud doit contenir exactement une branche Shape, Group, Path, Text, Image ou Clone.");
        if (hasText && formatVersion < 14)
            throw new InvalidDataException("La branche Text nécessite le format ODG v14.");

        active.Add(node);
        try
        {
            if (node.VectorMaster is { } master)
            {
                if (formatVersion < DocumentData.VectorMasterFormatVersion || master.Geometry == null ||
                    formatVersion < DocumentData.ComposedVectorMasterFormatVersion && (master.Appearance != null || master.Geometry.VisualStyle?.StainedGlass != null))
                    throw new InvalidDataException("La Forme vectorielle sans Vitrail nécessite le format ODG v30.");
                ValidatePath(master.Geometry, formatVersion, ids, ref totalShapes, ref totalPoints);
                if (master.Appearance is { } appearance)
                {
                    if (appearance.Count == 0 || appearance.Count > 10000) throw new InvalidDataException("Apparence composée invalide.");
                    foreach (var region in appearance)
                    {
                        if (region == null || !region.IsClosed || region.Contours?.Any(c => !c.IsClosed) == true || region.VisualStyle?.StainedGlass != null)
                            throw new InvalidDataException("Région composée invalide.");
                        ValidatePath(region, formatVersion, ids, ref totalShapes, ref totalPoints);
                    }
                }
                master.Reflection.Validate();
                if (!double.IsFinite(master.InitialWidth) || !double.IsFinite(master.InitialHeight) || master.InitialWidth < 0 || master.InitialHeight < 0)
                    throw new InvalidDataException("Dimensions initiales de Forme vectorielle invalides.");
                if (master.ContourTransforms is { } transforms)
                {
                    if (master.Geometry.Contours == null || transforms.Length != master.Geometry.Contours.Count)
                        throw new InvalidDataException("Transformations des contours de Forme vectorielle invalides.");
                    foreach (var transform in transforms) transform.Validate();
                }
                return;
            }
            if (node.Image is { } image)
            {
                if((image.Link!=null || image.Sampling!=ImageSampling.Default) && formatVersion<DocumentData.LinkedImageFormatVersion)
                    throw new InvalidDataException("Les sources liées et modes de rendu exigent ODG v37.");
                if((image.Adjustments!=null||image.Crop!=null)&&formatVersion<DocumentData.ImageAdjustmentsFormatVersion)
                    throw new InvalidDataException("Les réglages et le recadrage image nécessitent le format ODG v35.");
                if (formatVersion < DocumentData.ImageFormatVersion || image.Geometry == null)
                    throw new InvalidDataException("La branche Image nécessite le format ODG v26.");
                ValidateV7Shape(image.Geometry,formatVersion,ids,ref totalShapes,ref totalPoints,allowImage:true);
                if((image.RasterAssetId!=null || image.Clip!=null) && formatVersion<DocumentData.SharedRasterFormatVersion)
                    throw new InvalidDataException("Shared raster images require ODG v34.");
                if(image.Clip is { } clip)
                {
                    ValidateRasterClip(clip);
                    totalPoints+=clip.Contours?.Sum(c=>c.Nodes.Count) ?? clip.Nodes.Count;
                    if(totalPoints>ProjectPersistenceLimits.MaxTotalPoints)throw new InvalidDataException("Raster clips exceed the existing geometry budget.");
                }
                _ = ImageShapeMapper.Read(image,rasterAssets);
                return;
            }
            if (node.Clone is { } clone)
            {
                if (formatVersion < DocumentData.LinkedCloneFormatVersion || clone.Id == Guid.Empty || !ids.Add(clone.Id) || clone.SourceId == Guid.Empty || clone.Transform == null)
                    throw new InvalidDataException("Identité ou version du clone lié invalide.");
                ValidateRequiredString(clone.Name, "Clone.Name", ProjectPersistenceLimits.MaxNameLength);
                clone.Transform.Validate();
                if (++totalShapes > ProjectPersistenceLimits.MaxTotalShapes) throw ImportDiagnostics.WithKind(new InvalidDataException("Trop de clones liés."), ImportDiagnosticKind.Limit);
                return;
            }
            if (node.Shape is { } shape)
            {
                ValidateV7Shape(shape, formatVersion, ids, ref totalShapes, ref totalPoints);
                return;
            }
            if (node.Path is { } path)
            {
                ValidatePath(path, formatVersion, ids, ref totalShapes, ref totalPoints);
                return;
            }
            if (node.Text is { } text)
            {
                ValidateText(text, ids, ref totalShapes, ref totalPoints);
                return;
            }

            var group = node.Group!;
            if (group.Opacity is { } opacity && (formatVersion < DocumentData.VectorGroupFormatVersion ||
                !double.IsFinite(opacity) || opacity < 0 || opacity > 1))
                throw new InvalidDataException("Opacité ou version du groupe invalide.");
            var nextDepth = groupDepth + 1;
            if (nextDepth > ProjectPersistenceLimits.MaxGroupDepth)
                throw ImportDiagnostics.WithKind(new InvalidDataException($"La profondeur des groupes dépasse {ProjectPersistenceLimits.MaxGroupDepth}."), ImportDiagnosticKind.Limit);
            if (group.Id == Guid.Empty || !ids.Add(group.Id))
                throw new InvalidDataException("L'identifiant d'un groupe est vide ou dupliqué.");
            if (string.IsNullOrWhiteSpace(group.Name))
                throw new InvalidDataException("Le nom d'un groupe est obligatoire.");
            if (group.Name.Length > ProjectPersistenceLimits.MaxNameLength)
                throw new InvalidDataException("Le nom d'un groupe est trop long.");
            if (group.Children == null)
                throw new InvalidDataException("La collection d'enfants d'un groupe est manquante.");
            if (group.Array is { } array)
            {
                if (formatVersion < DocumentData.DynamicArrayFormatVersion || group.Children.Count != 1)
                    throw new InvalidDataException("Invalid dynamic array source or format version.");
                array.Validate();
                if (array.Mode == DynamicRepeatMode.Circular && (formatVersion < DocumentData.DynamicRepeatFormatVersion || !array.CentreX.HasValue))
                    throw new InvalidDataException("Invalid circular repetition format or centre.");
            }

            foreach (var child in group.Children)
                ValidateNode(child, nextDepth, formatVersion, ids, visited, active,
                    ref totalNodes, ref totalShapes, ref totalPoints,rasterAssets);
        }
        finally
        {
            active.Remove(node);
        }
    }

    private static void ValidateText(TextShapeData text, HashSet<Guid> ids, ref int totalShapes, ref int totalPoints)
    {
        if (text.PathBinding?.InternalPath is { } internalPath)
        {
            if (!text.PathBinding.IsValid) throw new InvalidDataException("Le chemin interne du texte est invalide.");
            totalPoints += internalPath.Segments.Length * 4;
            if (totalPoints > ProjectPersistenceLimits.MaxTotalPoints)
                throw ImportDiagnostics.WithKind(new InvalidDataException("Le projet contient trop de points de chemins internes."), ImportDiagnosticKind.Limit);
            foreach (var segment in internalPath.Segments)
                foreach (var point in new[] { segment.A, segment.B, segment.C, segment.D })
                {
                    ValidateCoordinate(point.X, "Text.InternalPath.X");
                    ValidateCoordinate(point.Y, "Text.InternalPath.Y");
                }
            try { _ = TextPathGeometry.FromSegments(internalPath.Segments, internalPath.IsClosed); }
            catch (ArgumentException error) { throw new InvalidDataException("Le chemin interne du texte est dégénéré.", error); }
        }
        if (text.Id == Guid.Empty || !ids.Add(text.Id)) throw new InvalidDataException("L'identifiant Text est vide ou dupliqué.");
        ValidateRequiredString(text.Name, "Text.Name", ProjectPersistenceLimits.MaxNameLength);
        ValidateReflection(text.Reflection);
        if (text.Content == null || text.Content.Length > ProjectPersistenceLimits.MaxTextContentLength)
            throw new InvalidDataException("Le contenu Text est invalide.");
        ValidateRequiredString(text.FontFamilyName, "Text.FontFamilyName", ProjectPersistenceLimits.MaxFontFamilyLength);
        if (!double.IsFinite(text.FontSize) || text.FontSize is < TextShape.MinFontSize or > TextShape.MaxFontSize)
            throw new InvalidDataException("La taille de police Text est invalide.");
        if(!double.IsFinite(text.TrackingEm) || text.TrackingEm is < TextShape.MinTrackingEm or > TextShape.MaxTrackingEm ||
            !double.IsFinite(text.LineHeightFactor) || text.LineHeightFactor is < TextShape.MinLineHeightFactor or > TextShape.MaxLineHeightFactor)
            throw new InvalidDataException("L’espacement typographique Text est invalide.");
        if(!double.IsFinite(text.WordSpacingEm) || text.WordSpacingEm is < TextShape.MinWordSpacingEm or > TextShape.MaxWordSpacingEm ||
            !double.IsFinite(text.BaselineShiftEm) || text.BaselineShiftEm is < TextShape.MinBaselineShiftEm or > TextShape.MaxBaselineShiftEm)
            throw new InvalidDataException("L’espacement des mots ou le décalage de ligne de base Text est invalide.");
        if (!double.IsFinite(text.ScaleX) || !double.IsFinite(text.ScaleY) ||
            text.ScaleX is < TextShape.MinScale or > TextShape.MaxScale ||
            text.ScaleY is < TextShape.MinScale or > TextShape.MaxScale)
            throw new InvalidDataException("L'échelle vectorielle Text est invalide.");
        if (!Enum.IsDefined(text.Alignment) || !Enum.IsDefined(text.RotationPivotMode) || !double.IsFinite(text.RotationDegrees))
            throw new InvalidDataException("Le style ou la transformation Text est invalide.");
        if (!VectorColor.TryParse(text.HighlightColor, out _))
            throw new InvalidDataException("La couleur de surlignage Text est invalide.");
        ValidateCoordinate(text.PositionX, "Text.PositionX"); ValidateCoordinate(text.PositionY, "Text.PositionY");
        ValidateCoordinate(text.RotationPivotX, "Text.RotationPivotX"); ValidateCoordinate(text.RotationPivotY, "Text.RotationPivotY");
        ValidateVisualStyle(text.VisualStyle, 14);
        if (++totalShapes > ProjectPersistenceLimits.MaxTotalShapes)
            throw ImportDiagnostics.WithKind(new InvalidDataException($"Le projet dépasse la limite de {ProjectPersistenceLimits.MaxTotalShapes} formes."), ImportDiagnosticKind.Limit);
    }

    internal static void ValidateRasterClip(PathShapeData path)
    {
        var shapes=0;var points=0;
        ValidatePath(path,DocumentData.SharedRasterFormatVersion,new(),ref shapes,ref points);
        if(!path.IsClosed || path.Contours?.Any(c=>!c.IsClosed)==true)
            throw new InvalidDataException("Raster clips must be closed.");
    }

    private static void ValidatePath(PathShapeData path, int formatVersion, HashSet<Guid> ids, ref int totalShapes, ref int totalPoints)
    {
        if (path.DimensionCalibration is { } frame &&
            (!double.IsFinite(frame.WidthScale) || !double.IsFinite(frame.HeightScale) ||
             frame.WidthScale <= 0 || frame.HeightScale <= 0 ||
             // Rotating the admitted native coordinate domain spans less than four times its magnitude.
             frame.WidthScale > double.MaxValue / (4 * ProjectPersistenceLimits.MaxCoordinateMagnitude) ||
             frame.HeightScale > double.MaxValue / (4 * ProjectPersistenceLimits.MaxCoordinateMagnitude) || path.Contours != null))
            throw new InvalidDataException("Le repère de dimensions du Path est invalide.");
        if (path.Id == Guid.Empty || !ids.Add(path.Id) || string.IsNullOrWhiteSpace(path.Name) || !double.IsFinite(path.RotationDegrees))
            throw new InvalidDataException("L'identité ou les métadonnées du Path sont invalides.");
        if (!Enum.IsDefined(path.RotationPivotMode) || !double.IsFinite(path.RotationPivotX) || !double.IsFinite(path.RotationPivotY))
            throw new InvalidDataException("Le pivot du Path est invalide.");
        if (!Enum.IsDefined(path.FillRule)) throw new InvalidDataException("Invalid path fill rule.");
        if ((path.FillRule != PathFillRule.Legacy || path.Contours?.Any(c => !c.IsClosed) == true) && formatVersion < DocumentData.PathFillRuleFormatVersion)
            throw new InvalidDataException("La règle de remplissage explicite et les sous-chemins ouverts requièrent le format v29.");
        if (path.Contours != null)
        {
            if (formatVersion < 18 || path.Contours.Count == 0)
                throw new InvalidDataException("Les sous-chemins multiples requièrent le format v18.");
            foreach (var contour in path.Contours)
                ValidatePathChain(contour.Nodes, contour.Segments, contour.IsClosed, formatVersion, ids, ref totalPoints);
            ValidatePathPresentation(path, formatVersion, ref totalShapes);
            return;
        }
        ValidatePathChain(path.Nodes, path.Segments, path.IsClosed, formatVersion, ids, ref totalPoints);
        ValidatePathPresentation(path, formatVersion, ref totalShapes);
    }

    private static void ValidatePathChain(List<PathNodeData> nodes, List<PathSegmentData> segments, bool isClosed,
        int formatVersion, HashSet<Guid> ids, ref int totalPoints)
    {
        if (nodes == null || nodes.Count < 2 || nodes.Count > ProjectPersistenceLimits.MaxPointsPerShape || segments == null)
            throw new InvalidDataException("Les nœuds ou segments du Path sont invalides.");
        var nodeIds = new HashSet<Guid>();
        foreach (var node in nodes)
        {
            if (node.Id == Guid.Empty || !nodeIds.Add(node.Id) || !ids.Add(node.Id)) throw new InvalidDataException("Identité de nœud Path vide ou dupliquée.");
            ValidateCoordinate(node.X, "X"); ValidateCoordinate(node.Y, "Y");
            if (!double.IsFinite(node.CornerRadius) || node.CornerRadius < 0)
                throw new InvalidDataException("Rayon d'angle Path invalide.");
            if (node.CornerProfile.HasValue && !Enum.IsDefined(node.CornerProfile.Value))
                throw new InvalidDataException("Profil d'angle Path invalide.");
            if (node.CornerProfile == CornerProfile.Sharp && node.CornerRadius > GeometryConstants.Tolerance)
                throw new InvalidDataException("Un angle vif ne peut pas porter un rayon positif.");
            if (node.NodeType.HasValue && (formatVersion < 12 || !Enum.IsDefined(node.NodeType.Value)))
                throw new InvalidDataException("Type de nœud Bézier invalide.");
        }
        var segmentIds = new HashSet<Guid>();
        foreach (var segment in segments)
            if (segment.Id == Guid.Empty || !segmentIds.Add(segment.Id) || !ids.Add(segment.Id) || !Enum.IsDefined(segment.Kind) ||
                !nodeIds.Contains(segment.StartNodeId) || !nodeIds.Contains(segment.EndNodeId) ||
                segment.Kind == PathSegmentKind.Line && (segment.Control1 != null || segment.Control2 != null) ||
                segment.Kind == PathSegmentKind.CubicBezier && (formatVersion < 11 || !ValidControl(segment.Control1) || !ValidControl(segment.Control2)))
                throw new InvalidDataException("Segment Path invalide ou non pris en charge.");
        var expectedSegments = isClosed ? nodes.Count : nodes.Count - 1;
        if (segments.Count != expectedSegments)
            throw new InvalidDataException("Le nombre de segments ne correspond pas à l'état ouvert/fermé du Path.");
        for (var index = 0; index < nodes.Count - 1; index++)
            if (segments[index].StartNodeId != nodes[index].Id ||
                segments[index].EndNodeId != nodes[index + 1].Id)
                throw new InvalidDataException("Les segments du Path ne suivent pas l'ordre canonique de ses nœuds.");
        if (isClosed && (segments[^1].StartNodeId != nodes[^1].Id ||
                         segments[^1].EndNodeId != nodes[0].Id))
            throw new InvalidDataException("Le segment de fermeture du Path est invalide.");
        totalPoints += nodes.Count;
        if (totalPoints > ProjectPersistenceLimits.MaxTotalPoints) throw ImportDiagnostics.WithKind(new InvalidDataException("Trop de points."), ImportDiagnosticKind.Limit);
    }

    private static void ValidatePathPresentation(PathShapeData path, int formatVersion, ref int totalShapes)
    {
        if (path.Stroke == null || path.Stroke.DashPattern == null) throw new InvalidDataException("Stroke Path manquant.");
        try
        {
            var stroke = new StrokeStyle { Width = path.Stroke.Width, Cap = path.Stroke.Cap,
                DashStyle = path.Stroke.DashStyle, DashOffset = path.Stroke.DashOffset,
                StartMarker = path.Stroke.StartMarker, EndMarker = path.Stroke.EndMarker,
                MarkerSize = path.Stroke.MarkerSize };
            if (path.Stroke.DashPattern.Length > 0) stroke.DashPattern = path.Stroke.DashPattern;
            stroke.Validate();
        }
        catch (ArgumentException exception) { throw new InvalidDataException("Stroke Path invalide.", exception); }
        ValidateVisualStyle(path.VisualStyle, formatVersion);
        if (++totalShapes > ProjectPersistenceLimits.MaxTotalShapes) throw ImportDiagnostics.WithKind(new InvalidDataException("Trop de formes."), ImportDiagnosticKind.Limit);
    }

    private static bool ValidControl(PointData? point) => point != null && double.IsFinite(point.X) && double.IsFinite(point.Y);

    private static void ValidateV7Shape(
        ShapeData shape,
        int formatVersion,
        HashSet<Guid> ids,
        ref int totalShapes,
        ref int totalPoints, bool allowImage = false)
    {
        if(shape.Type==ShapeType.Image&&!allowImage)throw new InvalidDataException("Une image doit utiliser la branche Image.");
        if (!shape.Id.HasValue || shape.Id == Guid.Empty || !ids.Add(shape.Id.Value))
            throw new InvalidDataException("L'identifiant d'une forme v7 est vide ou dupliqué.");
        if (shape.Type == ShapeType.Group)
            throw new InvalidDataException("Un groupe doit utiliser la branche Group et non Shape.");
        if (shape.Type == ShapeType.Path)
            throw new InvalidDataException("Un Path doit utiliser la branche Path canonique et non Shape.");
        if (string.IsNullOrWhiteSpace(shape.Name) || shape.Name.Length > ProjectPersistenceLimits.MaxNameLength)
            throw new InvalidDataException("Le nom d'une forme v7 est invalide.");
        if (!double.IsFinite(shape.RotationDegrees))
            throw new InvalidDataException("La rotation d'une forme doit être finie.");
        if (!Enum.IsDefined(shape.Type))
            throw new InvalidDataException($"Type de forme inconnu : {shape.Type}.");
        ValidateRotationPivot(shape);
        ValidateReflection(shape.Reflection);
        ValidateInitialSizeReference(shape);
        ValidateInitialSpiralReference(shape);
        ShapeSpecificDataValidator.Validate(shape.Type, shape.SpecificData);
        ValidateVisualStyle(shape.VisualStyle, formatVersion);
        if (shape.Points == null || shape.Points.Count > ProjectPersistenceLimits.MaxPointsPerShape)
            throw ImportDiagnostics.WithKind(new InvalidDataException("La collection de points d'une forme est invalide."), shape.Points == null ? ImportDiagnosticKind.Invalid : ImportDiagnosticKind.Limit);
        if (++totalShapes > ProjectPersistenceLimits.MaxTotalShapes)
            throw ImportDiagnostics.WithKind(new InvalidDataException($"Le projet dépasse la limite de {ProjectPersistenceLimits.MaxTotalShapes} formes."), ImportDiagnosticKind.Limit);
        totalPoints += shape.Points.Count;
        if (totalPoints > ProjectPersistenceLimits.MaxTotalPoints)
            throw ImportDiagnostics.WithKind(new InvalidDataException($"Le projet dépasse la limite de {ProjectPersistenceLimits.MaxTotalPoints} points."), ImportDiagnosticKind.Limit);
        foreach (var point in shape.Points)
        {
            if (point == null)
                throw new InvalidDataException("Un point ne peut pas être null.");
            ValidateCoordinate(point.X, "X");
            ValidateCoordinate(point.Y, "Y");
        }
    }

    private static void ValidateVisualStyle(ShapeVisualStyleData? data, int formatVersion)
    {
        if (formatVersion >= 13 && data == null)
            throw new InvalidDataException("Le style visuel v13 est obligatoire.");
        if (data == null) return;
        try
        {
            var style = new ShapeVisualStyle
            {
                FillEnabled = data.FillEnabled,
                FillColor = VectorColor.Parse(data.FillColor),
                FillGradient = VisualStyleMapper.FromData(data.FillGradient),
                StainedGlass = StainedGlassMapper.Read(data.StainedGlass),
                Opacity = data.Opacity,
                Shadow = VisualStyleMapper.FromData(data.Shadow)
            };
            style.Stroke.IsEnabled = data.StrokeEnabled;
            style.Stroke.Color = VectorColor.Parse(data.StrokeColor);
            style.Stroke.Width = data.StrokeWidth;
            style.Stroke.LineJoin = data.StrokeJoin;
            style.Stroke.MiterLimit = data.StrokeMiterLimit;
            style.Validate();
        }
        catch (Exception exception) when (exception is ArgumentException or FormatException)
        {
            throw new InvalidDataException("Le style visuel est invalide.", exception);
        }
    }



    private static void ValidateCoordinate(double value, string name)
    {
        ValidateFinite(value, name);
        if (Math.Abs(value) > ProjectPersistenceLimits.MaxCoordinateMagnitude)
        {
            throw new InvalidDataException(
                $"La coordonnée {name} dépasse l'amplitude maximale de {ProjectPersistenceLimits.MaxCoordinateMagnitude}.");
        }
    }

    private static void ValidateRotationPivot(ShapeData shape)
    {
        if (shape.RotationPivotMode == null && shape.RotationPivotX == null && shape.RotationPivotY == null)
            return;
        if (shape.RotationPivotMode != Core.RotationPivotMode.Custom ||
            !shape.RotationPivotX.HasValue || !shape.RotationPivotY.HasValue)
            throw new InvalidDataException("Le pivot de rotation personnalisé est incomplet.");
        ValidateCoordinate(shape.RotationPivotX.Value, nameof(shape.RotationPivotX));
        ValidateCoordinate(shape.RotationPivotY.Value, nameof(shape.RotationPivotY));
    }

    private static void ValidateInitialSizeReference(ShapeData shape)
    {
        if (shape.InitialSizeReference == null) return;
        var width = shape.InitialSizeReference.Width;
        var height = shape.InitialSizeReference.Height;
        if (!double.IsFinite(width) || !double.IsFinite(height) || width <= 0 || height <= 0 ||
            width > ProjectPersistenceLimits.MaxCoordinateMagnitude * 2 ||
            height > ProjectPersistenceLimits.MaxCoordinateMagnitude * 2)
            throw new InvalidDataException("La référence de taille initiale est invalide.");
    }

    private static void ValidateInitialSpiralReference(ShapeData shape)
    {
        if (shape.InitialSpiralReference == null) return;
        var initial = shape.InitialSpiralReference;
        if (shape.Type != ShapeType.Spiral ||
            !double.IsFinite(initial.StartRadius) || initial.StartRadius < 0 ||
            !double.IsFinite(initial.EndRadius) || initial.EndRadius <= initial.StartRadius ||
            initial.EndRadius > ISpiralShape.MaxRadius ||
            !double.IsFinite(initial.Turns) || initial.Turns < ISpiralShape.MinTurns ||
            initial.Turns > ISpiralShape.MaxTurns || !Enum.IsDefined(initial.Direction))
            throw new InvalidDataException("La référence initiale Spiral est invalide.");
    }

    private static void ValidateReflection(ReflectionState? state)
    {
        try { state?.Validate(); }
        catch (ArgumentException e) { throw new InvalidDataException(e.Message, e); }
    }

    private static void ValidateFinite(double value, string name)
    {
        if (!double.IsFinite(value))
            throw new InvalidDataException($"{name} doit être une valeur finie.");
    }

    private static void ValidateDocumentDimension(double value, string name)
    {
        ValidateFinite(value, name);
        if (value <= 0 || value > ProjectPersistenceLimits.MaxDocumentDimensionMm)
        {
            throw new InvalidDataException(
                $"{name} doit être strictement positif et inférieur ou égal à " +
                $"{ProjectPersistenceLimits.MaxDocumentDimensionMm} mm.");
        }
    }

    private static void ValidateRequiredString(string? value, string name, int maxLength)
    {
        if (value == null)
            throw new InvalidDataException($"{name} est manquant.");
        if (value.Length > maxLength)
            throw new InvalidDataException($"{name} dépasse la longueur maximale de {maxLength} caractères.");
    }
}
