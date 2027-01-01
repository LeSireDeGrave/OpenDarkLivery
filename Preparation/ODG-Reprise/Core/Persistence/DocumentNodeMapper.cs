// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Linq;
using System.Collections.Generic;

namespace OpenDarkLivery.Candidate.Core.Persistence;

/// <summary>Point unique de conversion récursive entre la hiérarchie runtime et le DTO v7.</summary>
public sealed class DocumentNodeMapper
{
    private readonly ShapeDataMapper _shapeMapper = new();
    private readonly Func<Guid, IShape?> _resolve;
    private readonly Action<IShape, DocumentAffine>? _deferCloneTransform;
    private readonly Action<IShape,IShape>? _migrateComposedMaster;
    internal string? DestinationPath { get; set; }
    internal Dictionary<string,RasterAssetData>? RasterAssets { get; }
    internal Dictionary<string,ImagePixels> RasterSources { get; }=new();
    internal IReadOnlyDictionary<string,ImagePixels>? ReadRasterAssets { get; set; }
    private readonly bool _sharedRaster;
    private readonly Dictionary<string,ImagePixels> _inlineRasterSources=new();
    internal DocumentNodeMapper(bool sharedRaster, bool captureRasterBytes = true) : this()
    {
        _sharedRaster = sharedRaster;
        if (sharedRaster && captureRasterBytes) RasterAssets = new();
    }
    public DocumentNodeMapper(Func<Guid, IShape?>? resolve = null) => _resolve = resolve ?? (_ => null);
    internal DocumentNodeMapper(Func<Guid, IShape?> resolve, Action<IShape, DocumentAffine> deferCloneTransform,
        Action<IShape,IShape>? migrateComposedMaster = null) : this(resolve)
    {
        _deferCloneTransform = deferCloneTransform;
        _migrateComposedMaster = migrateComposedMaster;
    }

    public DocumentNodeData ToData(IShape node)
    {
        var data = ToDataCore(node);
        data.LightBurnCutIndex = LightBurnGraphicMetadata.Get(node);
        data.ExperimentalVectorizationProfile=ExperimentalVectorizationMetadata.Get(node);
        data.DocumentTransform = node.DocumentTransform.IsIdentity ? null : node.DocumentTransform;
        if (node is GroupShape { AffinePivot: { } pivot }) data.AffineGroupPivot = new PointData { X = pivot.X, Y = pivot.Y };
        data.IsFlattened = node.IsFlattened;
        data.EditingLocks = node.EditingLocks;
        return data;
    }

    private DocumentNodeData ToDataCore(IShape node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node is VectorMasterShape master) return new DocumentNodeData
        {
            VectorMaster = new VectorMasterData
            {
                Geometry = ToPathData(master.Geometry), Reflection = master.Reflection,
                Appearance = master.IsComposed ? master.Appearance.Select(ToPathData).ToList() : null,
                InitialWidth = master.InitialWidth, InitialHeight = master.InitialHeight,
                ContourTransforms = master.Geometry is CompoundPathShape compound
                    ? compound.Contours.Select(c => c.DocumentTransform).ToArray() : null
            }
        };
        if (node is ImageShape image) return new DocumentNodeData { Image = ImageShapeMapper.Write(image,RasterAssets,_sharedRaster ? RasterSources : null,DestinationPath) };
        if (node is LinkedCloneShape clone)
            return new DocumentNodeData { Clone = new LinkedCloneData { Id = clone.Id, SourceId = clone.SourceId,
                Name = clone.Name, Transform = clone.Transform, IsLocked = clone.IsLocked, IsVisible = clone.IsVisible } };
        if (node is ITypedPathShape path)
            return new DocumentNodeData { Path = ToPathData(path) };
        if (node is ITextShape text)
            return new DocumentNodeData { Text = ToTextData(text) };
        if (node is not IGroupShape group)
            return new DocumentNodeData { Shape = _shapeMapper.ToData(node) };

        return new DocumentNodeData
        {
            Group = new GroupNodeData
            {
                Array = (group as DynamicArrayShape)?.PortableParameters,
                Id = group.Id,
                Name = group.Name,
                IsVisible = group.IsVisible,
                IsLocked = group.IsLocked,
                Opacity = group is DynamicArrayShape || group.VisualStyle.Opacity == 1 ? null : group.VisualStyle.Opacity,
                Children = group.Children.Select(ToData).ToList()
            }
        };
    }

    public IShape FromData(DocumentNodeData node)
    {
        if ((node.EditingLocks & ~ShapeEditingLocks.All) != 0) throw new ArgumentException("Verrous partiels invalides.");
        var shape = FromDataCore(node);
        LightBurnGraphicMetadata.Set(shape, node.LightBurnCutIndex);
        if(node.ExperimentalVectorizationProfile is{} profile)ExperimentalVectorizationMetadata.MarkTree(shape,profile);
        var transform = node.DocumentTransform ?? DocumentAffine.Identity;
        // A clone (including one inside a transformed group) needs its source for affine validation.
        if (_deferCloneTransform != null && GroupHierarchy.Leaves(shape).Any(s => s is LinkedCloneShape))
            _deferCloneTransform(shape, transform);
        else shape.DocumentTransform = transform;
        if (shape is GroupShape group && node.AffineGroupPivot is { } pivot) group.AffinePivot = new(pivot.X, pivot.Y);
        shape.EditingLocks = node.EditingLocks;
        shape.IsFlattened = node.IsFlattened;
        if (_migrateComposedMaster != null && shape is VectorMasterShape { IsComposed: true, IsFlattened: true } master &&
            master.VisualStyle.StainedGlass == null)
        {
            var standard = master.StandardGeometry();
            _migrateComposedMaster(master,standard);
            return standard;
        }
        return shape;
    }

    private IShape FromDataCore(DocumentNodeData node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node.VectorMaster is { } master)
        {
            var geometry = (ITypedPathShape)FromPathData(master.Geometry);
            ((ShapeBase)geometry).SetReflection(master.Reflection);
            ((ShapeBase)geometry).RestoreInitialSizeReference(master.InitialWidth, master.InitialHeight);
            if (geometry is CompoundPathShape compound && master.ContourTransforms is { } transforms)
                for (var i = 0; i < compound.Contours.Count; i++) compound.Contours[i].DocumentTransform = transforms[i];
            return new VectorMasterShape(geometry, master.Appearance?.Select(p => (ITypedPathShape)FromPathData(p)));
        }
        if (node.Image != null) return ImageShapeMapper.Read(node.Image,ReadRasterAssets,_inlineRasterSources);
        if (node.Clone is { } clone) return new LinkedCloneShape(clone.SourceId, _resolve, clone.Transform, clone.Id, clone.Name)
            { IsVisible = clone.IsVisible, IsLocked = clone.IsLocked };
        if (node.Path != null) return FromPathData(node.Path);
        if (node.Text != null) return FromTextData(node.Text);
        if (node.Shape != null)
            return _shapeMapper.FromData(node.Shape);
        var data = node.Group ?? throw new ArgumentException("Le nœud ne contient aucune branche.", nameof(node));
        if (data.Array is { } parameters)
            return new DynamicArrayShape(FromData(data.Children.Single()), parameters, data.Id, data.Name, preserveSourcePlacement: true)
                { IsVisible = data.IsVisible, IsLocked = data.IsLocked };
        var result = new GroupShape(data.Children.Select(FromData), data.Id, data.Name)
        {
            IsVisible = data.IsVisible,
            IsLocked = data.IsLocked
        };
        result.VisualStyle.Opacity = data.Opacity ?? 1;
        return result;
    }

    private static TextShapeData ToTextData(ITextShape text) => new()
    {
        Id = text.Id, Name = text.Name, Content = text.Content,
        IsVisible = text.IsVisible, IsLocked = text.IsLocked,
        FontFamilyName = text.FontFamilyName, FontSize = text.FontSize,
        NameFit=(text as TextShape)?.NameFit, ReservedWidth=(text as TextShape)?.ReservedWidth??0,
        TrackingEm = text.TrackingEm, LineHeightFactor = text.LineHeightFactor,
        WordSpacingEm = text.WordSpacingEm, BaselineShiftEm = text.BaselineShiftEm,
        PathBinding = text.PathBinding,
        ScaleX = text.ScaleX, ScaleY = text.ScaleY,
        Reflection = text.Reflection.IsIdentity ? null : text.Reflection,
        IsBold = text.IsBold, IsItalic = text.IsItalic, Alignment = text.TextAlignment,
        IsUnderline = text.IsUnderline, IsOverlineEnabled = text.IsOverlineEnabled,
        IsStrikethrough = text.IsStrikethrough,
        IsHighlightEnabled = text.IsHighlightEnabled, HighlightColor = text.HighlightColor.ToHex(),
        PositionX = text.PositionX, PositionY = text.PositionY, RotationDegrees = text.RotationDegrees,
        RotationPivotMode = text.RotationPivotMode, RotationPivotX = text.RotationPivotX,
        RotationPivotY = text.RotationPivotY, VisualStyle = VisualStyleMapper.ToData(text.VisualStyle)
    };

    private IShape FromTextData(TextShapeData data)
    {
        var text = new TextShape(new Point(data.PositionX, data.PositionY), data.Content,
            data.FontFamilyName, data.FontSize, data.IsBold, data.IsItalic, data.Alignment,
            data.Id, data.Name, data.RotationDegrees, data.IsUnderline, data.IsStrikethrough,
            data.IsHighlightEnabled, VectorColor.Parse(data.HighlightColor), data.IsOverlineEnabled);
        text.TrackingEm = data.TrackingEm; text.LineHeightFactor = data.LineHeightFactor;
        text.NameFit=data.NameFit;text.ReservedWidth=data.ReservedWidth;
        text.WordSpacingEm = data.WordSpacingEm; text.BaselineShiftEm = data.BaselineShiftEm;
        text.PathBinding = data.PathBinding is { IsValid: true } binding ? binding : null;
        text.AttachPathResolver(_resolve);
        text.ScaleX = data.ScaleX; text.ScaleY = data.ScaleY;
        if (data.Reflection is { } reflection)
        {
            text.SetReflection(reflection);
            text.MoveTo(text.PositionX, text.PositionY);
        }
        text.IsVisible = data.IsVisible; text.IsLocked = data.IsLocked;
        VisualStyleMapper.Apply(data.VisualStyle, text.VisualStyle);
        if (data.RotationPivotMode == RotationPivotMode.Custom)
            text.SetRotationPivot(new Point(data.RotationPivotX, data.RotationPivotY));
        return text;
    }

    private static PathShapeData ToPathData(ITypedPathShape path) => new()
    {
        DimensionCalibration = (path as PathShape)?.DimensionCalibration,
        FillRule = path is CompoundPathShape filled ? filled.FillRule : PathFillRule.Legacy,
        Id = path.Id, Name = path.Name, IsVisible = path.IsVisible, IsLocked = path.IsLocked,
        RotationDegrees = path.RotationDegrees, IsClosed = path.IsClosed,
        RotationPivotMode = path.RotationPivotMode, RotationPivotX = path.RotationPivotX, RotationPivotY = path.RotationPivotY,
        Nodes = path is CompoundPathShape ? new() : path.Nodes.Select(node => new PathNodeData { Id = node.Id, X = node.Position.X, Y = node.Position.Y,
            CornerRadius = node.CornerRadius, CornerProfile = node.CornerProfile, NodeType = node.NodeType }).ToList(),
        Segments = path is CompoundPathShape ? new() : path.Segments.Select(segment => new PathSegmentData { Id = segment.Id, Kind = segment.Kind,
            StartNodeId = segment.StartNodeId, EndNodeId = segment.EndNodeId,
            Control1 = segment is PathCubicBezierSegment cubic ? new PointData { X = cubic.Control1.X, Y = cubic.Control1.Y } : null,
            Control2 = segment is PathCubicBezierSegment cubic2 ? new PointData { X = cubic2.Control2.X, Y = cubic2.Control2.Y } : null }).ToList(),
        Contours = path is CompoundPathShape compound
            ? compound.Contours.Select(ToContourData).ToList() : null,
        VisualStyle = VisualStyleMapper.ToData(path.VisualStyle),
        Stroke = new LineShapeData { Width = path.Stroke.Width, Cap = path.Stroke.Cap, DashStyle = path.Stroke.DashStyle,
            DashPattern = path.Stroke.DashPattern.ToArray(), DashOffset = path.Stroke.DashOffset,
            StartMarker = path.Stroke.StartMarker, EndMarker = path.Stroke.EndMarker, MarkerSize = path.Stroke.MarkerSize }
    };

    private static IShape FromPathData(PathShapeData data)
    {
        var stroke = new StrokeStyle { Width = data.Stroke.Width, Cap = data.Stroke.Cap, DashStyle = data.Stroke.DashStyle,
            DashOffset = data.Stroke.DashOffset, StartMarker = data.Stroke.StartMarker, EndMarker = data.Stroke.EndMarker, MarkerSize = data.Stroke.MarkerSize };
        if (data.Stroke.DashPattern.Length > 0) stroke.DashPattern = data.Stroke.DashPattern;
        if (data.Contours is { Count: > 0 })
        {
            var compound = new CompoundPathShape(data.Contours.Select(FromContourData), data.Name,
                data.RotationDegrees, data.Id) { FillRule = data.FillRule };
            compound.VisualStyle.Stroke = stroke;
            VisualStyleMapper.Apply(data.VisualStyle, compound.VisualStyle);
            compound.IsVisible = data.IsVisible; compound.IsLocked = data.IsLocked;
            if (data.RotationPivotMode == RotationPivotMode.Custom)
                compound.SetRotationPivot(new Point(data.RotationPivotX, data.RotationPivotY));
            return compound;
        }
        var path = new PathShape(data.Nodes.Select(node => new PathNode(new Point(node.X, node.Y), node.Id,
            node.CornerRadius, node.CornerProfile, node.NodeType ?? BezierNodeType.Angle)),
            data.Segments.Select(segment => segment.Kind == PathSegmentKind.CubicBezier
                ? (IPathSegment)new PathCubicBezierSegment(segment.Id, segment.StartNodeId, segment.EndNodeId,
                    new Point(segment.Control1!.X, segment.Control1.Y), new Point(segment.Control2!.X, segment.Control2.Y))
                : new PathLineSegment(segment.Id, segment.StartNodeId, segment.EndNodeId)),
            data.IsClosed, stroke, data.Id, data.Name, data.RotationDegrees);
        path.DimensionCalibration = data.DimensionCalibration;
        VisualStyleMapper.Apply(data.VisualStyle, path.VisualStyle);
        path.IsVisible = data.IsVisible; path.IsLocked = data.IsLocked;
        if (data.RotationPivotMode == RotationPivotMode.Custom)
            path.SetRotationPivot(new Point(data.RotationPivotX, data.RotationPivotY));
        return path;
    }

    private static PathContourData ToContourData(ITypedPathShape path) => new()
    {
        IsClosed = path.IsClosed,
        Nodes = path.Nodes.Select(node => new PathNodeData { Id = node.Id, X = node.Position.X, Y = node.Position.Y,
            CornerRadius = node.CornerRadius, CornerProfile = node.CornerProfile, NodeType = node.NodeType }).ToList(),
        Segments = path.Segments.Select(segment => new PathSegmentData { Id = segment.Id, Kind = segment.Kind,
            StartNodeId = segment.StartNodeId, EndNodeId = segment.EndNodeId,
            Control1 = segment is PathCubicBezierSegment cubic ? new PointData { X = cubic.Control1.X, Y = cubic.Control1.Y } : null,
            Control2 = segment is PathCubicBezierSegment cubic2 ? new PointData { X = cubic2.Control2.X, Y = cubic2.Control2.Y } : null }).ToList()
    };

    private static ITypedPathShape FromContourData(PathContourData data) => new PathShape(
        data.Nodes.Select(node => new PathNode(new Point(node.X, node.Y), node.Id, node.CornerRadius,
            node.CornerProfile, node.NodeType ?? BezierNodeType.Angle)),
        data.Segments.Select(segment => segment.Kind == PathSegmentKind.CubicBezier
            ? (IPathSegment)new PathCubicBezierSegment(segment.Id, segment.StartNodeId, segment.EndNodeId,
                new Point(segment.Control1!.X, segment.Control1.Y), new Point(segment.Control2!.X, segment.Control2.Y))
            : new PathLineSegment(segment.Id, segment.StartNodeId, segment.EndNodeId)),
        data.IsClosed, new StrokeStyle());
}
