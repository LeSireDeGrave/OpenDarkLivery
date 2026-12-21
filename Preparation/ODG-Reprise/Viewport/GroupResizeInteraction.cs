// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Linq;
using OpenDarkLivery.Candidate.Core;
using WorldPoint = OpenDarkLivery.Candidate.Core.Point;

namespace OpenDarkLivery.Candidate.Viewport;

public sealed class GroupResizeInteraction
{
    public const double MinimumGroupDimensionMm = 0.1;
    private readonly Snapshot[] _snapshots;
    private readonly WorldPoint _initialPointer;
    private readonly bool _preserveAspectRatio;
    private readonly IShapeStateSnapshot[]? _affineStates;

    private GroupResizeInteraction(IReadOnlyList<IShape> shapes, TransformationHandleKind handle, WorldPoint pointer,
        bool preserveAspectRatio, bool linkedAffine = false)
    {
        HandleKind = handle;
        InitialBounds = SelectionBounds(shapes);
        CurrentBounds = InitialBounds;
        _initialPointer = pointer;
        _preserveAspectRatio = preserveAspectRatio;
        // The native resize path writes child geometry in its own coordinates.
        // A placed group may have a translated, rotated or scaled parent. In that
        // case apply the document-space delta through those parent matrices.
        if (linkedAffine || shapes.Any(s => s is DynamicArrayShape) ||
            (shapes.All(s => s is not LinkedCloneShape) && shapes.Any(s => !AffineGeometry.EffectiveTransform(s).IsIdentity)))
            _affineStates = shapes.Select(ShapeStateCapture.Capture).ToArray();
        _snapshots = shapes.Select(shape => new Snapshot(
            shape, shape.PositionX, shape.PositionY, shape.Width, shape.Height, shape.RotationDegrees,
            shape.RotationPivotMode, shape.RotationPivotX, shape.RotationPivotY,
            shape is ILineShape ? shape.Points[0] : null,
            shape is ILineShape ? shape.Points[1] : null,
            shape is ISpiralShape spiral ? spiral.StartRadius : null,
            shape is ISpiralShape spiral2 ? spiral2.EndRadius : null,
            NativePath(shape) is { } path ? CapturePath(shape, path) : null,
            shape is ITextShape text ? new TextSnapshot(text.Content, text.FontFamilyName, text.FontSize,
                text.ScaleX, text.ScaleY, text.IsBold, text.IsItalic, text.IsUnderline,
                text.IsOverlineEnabled, text.IsStrikethrough, text.IsHighlightEnabled,
                text.HighlightColor, text.TextAlignment, text.RenderedFontFamilyName, text.IsFontAvailable) : null,
            shape.VisualStyle.Clone(), (shape as LinkedCloneShape)?.Transform)).ToArray();
    }

    public ShapeBounds InitialBounds { get; }
    public TransformationHandleKind HandleKind { get; }
    public ShapeBounds CurrentBounds { get; private set; }
    public bool HasChanged => CurrentBounds.Width != InitialBounds.Width || CurrentBounds.Height != InitialBounds.Height;
    public IReadOnlyList<IShape> Shapes => _snapshots.Select(snapshot => snapshot.Shape).ToArray();

    // Same handle calculation as Apply, without touching documentary geometry.
    internal DocumentAffine Preview(WorldPoint pointer)
    {
        CurrentBounds = CalculateTarget(pointer);
        return DocumentAffine.Around(OppositeAnchor(InitialBounds, HandleKind),
            DocumentAffine.Scale(CurrentBounds.Width / InitialBounds.Width, CurrentBounds.Height / InitialBounds.Height));
    }

    internal static ITypedPathShape? NativePath(IShape shape) => shape as ITypedPathShape ??
        (shape is VectorMasterShape { IsComposed: false } master ? master.Geometry : null);

    public static bool IsResizeHandle(TransformationHandleKind handle) =>
        handle is >= TransformationHandleKind.NorthWest and <= TransformationHandleKind.West;
    public static bool CanResize(IReadOnlyList<IShape> shapes, TransformationHandleKind handle) =>
        shapes.Count >= 2 && IsResizeHandle(handle);

    public static GroupResizeInteraction Begin(IReadOnlyList<IShape> shapes, TransformationHandleKind handle,
        WorldPoint pointer, bool preserveAspectRatio = false, bool linkedAffine = false)
    {
        ArgumentNullException.ThrowIfNull(shapes);
        if (shapes.Count < 2) throw new ArgumentException("Au moins deux objets sont requis.", nameof(shapes));
        if (!CanResize(shapes, handle)) throw new NotSupportedException("La sélection multiple contient une forme non redimensionnable.");
        var bounds = SelectionBounds(shapes);
        if (bounds.Width <= 0 || bounds.Height <= 0) throw new InvalidOperationException("La sélection doit avoir des dimensions positives.");
        return new GroupResizeInteraction(shapes, handle, pointer, preserveAspectRatio, linkedAffine);
    }

    public void Apply(WorldPoint pointer)
    {
        if (!ShapeEditPolicy.CanEdit(null, _snapshots.Select(s => s.Shape), ShapeEditingLocks.Dimensions | ShapeEditingLocks.Position)) return;
        var target = CalculateTarget(pointer);
        var scaleX = target.Width / InitialBounds.Width;
        var scaleY = target.Height / InitialBounds.Height;
        var anchor = OppositeAnchor(InitialBounds, HandleKind);
        if (_affineStates != null)
        {
            foreach (var state in _affineStates) state.Restore();
            AffineGeometry.ApplyWorld(_affineStates.Select(s => s.Shape), DocumentAffine.Around(anchor, DocumentAffine.Scale(scaleX,scaleY)));
            CurrentBounds = SelectionBounds(_affineStates.Select(s => s.Shape)); return;
        }
        foreach (var snapshot in _snapshots) RestoreSnapshot(snapshot);
        foreach (var snapshot in _snapshots.OrderBy(s => s.Shape is LinkedCloneShape ? 1 : 0))
            ApplySnapshot(snapshot, anchor, scaleX, scaleY);
        CurrentBounds = SelectionBounds(_snapshots.Select(snapshot => snapshot.Shape));
    }

    private ShapeBounds CalculateTarget(WorldPoint pointer) => CalculateTarget(InitialBounds, HandleKind, _initialPointer, pointer, _preserveAspectRatio);

    internal static ShapeBounds CalculateTarget(ShapeBounds InitialBounds, TransformationHandleKind HandleKind,
        WorldPoint _initialPointer, WorldPoint pointer, bool _preserveAspectRatio)
    {
        var dx = pointer.X - _initialPointer.X;
        var dy = pointer.Y - _initialPointer.Y;
        var minX = InitialBounds.MinX;
        var minY = InitialBounds.MinY;
        var maxX = InitialBounds.MaxX;
        var maxY = InitialBounds.MaxY;
        if (AffectsWest(HandleKind)) minX = Math.Min(InitialBounds.MinX + dx, maxX - MinimumGroupDimensionMm);
        if (AffectsEast(HandleKind)) maxX = Math.Max(InitialBounds.MaxX + dx, minX + MinimumGroupDimensionMm);
        if (AffectsNorth(HandleKind)) minY = Math.Min(InitialBounds.MinY + dy, maxY - MinimumGroupDimensionMm);
        if (AffectsSouth(HandleKind)) maxY = Math.Max(InitialBounds.MaxY + dy, minY + MinimumGroupDimensionMm);
        if (IsCorner(HandleKind))
        {
            var anchor = OppositeAnchor(InitialBounds, HandleKind);
            var initialHandle = HandlePoint(InitialBounds, HandleKind);
            var moved = new WorldPoint(initialHandle.X + dx, initialHandle.Y + dy);
            var directionX = initialHandle.X - anchor.X;
            var directionY = initialHandle.Y - anchor.Y;
            var scale = ((moved.X - anchor.X) * directionX + (moved.Y - anchor.Y) * directionY) /
                        (directionX * directionX + directionY * directionY);
            scale = Math.Max(scale, MinimumGroupDimensionMm / Math.Min(InitialBounds.Width, InitialBounds.Height));
            var width = InitialBounds.Width * scale;
            var height = InitialBounds.Height * scale;
            minX = AffectsWest(HandleKind) ? anchor.X - width : anchor.X;
            maxX = AffectsWest(HandleKind) ? anchor.X : anchor.X + width;
            minY = AffectsNorth(HandleKind) ? anchor.Y - height : anchor.Y;
            maxY = AffectsNorth(HandleKind) ? anchor.Y : anchor.Y + height;
        }
        else if (_preserveAspectRatio)
        {
            var anchor = OppositeAnchor(InitialBounds, HandleKind);
            var scale = AffectsWest(HandleKind) || AffectsEast(HandleKind)
                ? (maxX - minX) / InitialBounds.Width
                : (maxY - minY) / InitialBounds.Height;
            var width = InitialBounds.Width * scale;
            var height = InitialBounds.Height * scale;
            minX = AffectsWest(HandleKind) ? anchor.X - width : AffectsEast(HandleKind) ? anchor.X : anchor.X - width / 2;
            maxX = AffectsWest(HandleKind) ? anchor.X : AffectsEast(HandleKind) ? anchor.X + width : anchor.X + width / 2;
            minY = AffectsNorth(HandleKind) ? anchor.Y - height : AffectsSouth(HandleKind) ? anchor.Y : anchor.Y - height / 2;
            maxY = AffectsNorth(HandleKind) ? anchor.Y : AffectsSouth(HandleKind) ? anchor.Y + height : anchor.Y + height / 2;
        }
        return new ShapeBounds(minX, minY, maxX, maxY);
    }

    private static void ApplySnapshot(Snapshot snapshot, WorldPoint anchor, double scaleX, double scaleY)
    {
        if (snapshot.Path is { AffineExact: true } initial && NativePath(snapshot.Shape) is { } nativePath)
        {
            var delta = initial.World.Inverse() * DocumentAffine.Around(anchor, DocumentAffine.Scale(scaleX, scaleY)) * initial.World;
            foreach (var p in nativePath.Nodes.Select(n => n.Position).Concat(nativePath.Segments.OfType<PathCubicBezierSegment>()
                         .SelectMany(c => new[] { c.Control1, c.Control2 })))
            {
                var target = delta.Apply(p);
                if (!double.IsFinite(target.X) || !double.IsFinite(target.Y) ||
                    Math.Abs(target.X) > GeometryConstants.MaxCoordinate || Math.Abs(target.Y) > GeometryConstants.MaxCoordinate)
                    throw new ArgumentOutOfRangeException(nameof(scaleX), "Le resize dépasse le domaine des coordonnées du document.");
            }
            ReflectionGeometry.TransformPath(nativePath, delta.Apply);
            if (snapshot.PivotMode == RotationPivotMode.Custom)
                snapshot.Shape.SetRotationPivot(delta.Apply(new(snapshot.PivotX, snapshot.PivotY)));
            return;
        }
        var center = Transform(new WorldPoint(snapshot.X, snapshot.Y), anchor, scaleX, scaleY);
        if (snapshot.Shape is ITextShape text && snapshot.Text is { } textSnapshot)
        {
            var uniform = Math.Abs(scaleX - scaleY) <= GeometryConstants.Tolerance;
            if (uniform)
            {
                var factor = Math.Clamp(scaleX, TextShape.MinFontSize / textSnapshot.FontSize,
                    TextShape.MaxFontSize / textSnapshot.FontSize);
                text.FontSize = textSnapshot.FontSize * factor;
                text.ScaleX = textSnapshot.ScaleX;
                text.ScaleY = textSnapshot.ScaleY;
                text.UpdateRenderMetrics(snapshot.Width / textSnapshot.ScaleX * factor,
                    snapshot.Height / textSnapshot.ScaleY * factor,
                    textSnapshot.RenderedFamily, textSnapshot.IsFontAvailable);
            }
            else
            {
                text.FontSize = textSnapshot.FontSize;
                text.ScaleX = Math.Clamp(textSnapshot.ScaleX * scaleX, TextShape.MinScale, TextShape.MaxScale);
                text.ScaleY = Math.Clamp(textSnapshot.ScaleY * scaleY, TextShape.MinScale, TextShape.MaxScale);
                text.UpdateRenderMetrics(snapshot.Width / textSnapshot.ScaleX,
                    snapshot.Height / textSnapshot.ScaleY,
                    textSnapshot.RenderedFamily, textSnapshot.IsFontAvailable);
            }
            text.MoveTo(center.X, center.Y);
        }
        else if (snapshot.Shape is ILineShape line)
        {
            ApplyLine(line, Transform(snapshot.LineStart!.Value, anchor, scaleX, scaleY),
                Transform(snapshot.LineEnd!.Value, anchor, scaleX, scaleY));
        }
        else if (snapshot.Shape is ISpiralShape spiral)
        {
            var scale = scaleX == 1 ? scaleY : scaleY == 1 ? scaleX : Math.Min(scaleX, scaleY);
            scale = Math.Min(scale, ISpiralShape.MaxRadius / snapshot.SpiralEnd!.Value);
            var startRadius = snapshot.SpiralStart!.Value * scale;
            var endRadius = snapshot.SpiralEnd.Value * scale;
            if (endRadius >= spiral.EndRadius)
            {
                spiral.EndRadius = endRadius;
                spiral.StartRadius = startRadius;
            }
            else
            {
                spiral.StartRadius = startRadius;
                spiral.EndRadius = endRadius;
            }
            spiral.MoveTo(center.X, center.Y);
        }
        else
        {
            var isotropic = snapshot.Shape is ITriangleShape { Kind: TriangleKind.Equilateral };
            var primitiveScaleX = isotropic ? (scaleX == 1 ? scaleY : scaleX) : scaleX;
            var primitiveScaleY = isotropic ? primitiveScaleX : scaleY;
            snapshot.Shape.Resize(
                Math.Max(ShapeResizeInteraction.MinimumDimensionMm * (1 + 1e-9), snapshot.Width * primitiveScaleX),
                Math.Max(ShapeResizeInteraction.MinimumDimensionMm * (1 + 1e-9), snapshot.Height * primitiveScaleY));
            snapshot.Shape.MoveTo(center.X, center.Y);
            if (snapshot.Shape is ITypedPathShape path && snapshot.Path != null)
                ApplyCorners(path, snapshot.Path, Math.Min(scaleX, scaleY));
        }
        if (Math.Abs(snapshot.Shape.RotationDegrees - snapshot.Rotation) > GeometryConstants.Tolerance)
            snapshot.Shape.RotationDegrees = snapshot.Rotation;
        if (snapshot.PivotMode == RotationPivotMode.Custom)
        {
            var pivot = Transform(new WorldPoint(snapshot.PivotX, snapshot.PivotY), anchor, scaleX, scaleY);
            snapshot.Shape.SetRotationPivot(pivot);
        }
    }

    public void Cancel()
    {
        if (_affineStates != null) { foreach (var state in _affineStates) state.Restore(); CurrentBounds = InitialBounds; return; }
        foreach (var snapshot in _snapshots) RestoreSnapshot(snapshot);
        CurrentBounds = InitialBounds;
    }

    private static void RestoreSnapshot(Snapshot snapshot)
    {
        // Restore the owned contours, their Points and paint together. Updating
        // only the aggregate Points left CompoundPath's contour lists stale.
        if (snapshot.Path is { } initialPath) { initialPath.State.Restore(); return; }
        if (snapshot.Shape is LinkedCloneShape clone && snapshot.CloneFrame is { } local) { clone.Transform = local; return; }
        RestoreStyle(snapshot.Shape.VisualStyle, snapshot.Style);
        if (snapshot.Shape is ITextShape text && snapshot.Text is { } textSnapshot)
        {
            text.Content = textSnapshot.Content; text.FontFamilyName = textSnapshot.FontFamilyName;
            text.IsBold = textSnapshot.IsBold; text.IsItalic = textSnapshot.IsItalic;
            text.IsUnderline = textSnapshot.IsUnderline; text.IsOverlineEnabled = textSnapshot.IsOverlineEnabled;
            text.IsStrikethrough = textSnapshot.IsStrikethrough;
            text.IsHighlightEnabled = textSnapshot.IsHighlightEnabled; text.HighlightColor = textSnapshot.HighlightColor;
            text.TextAlignment = textSnapshot.Alignment;
            text.FontSize = textSnapshot.FontSize;
            text.ScaleX = textSnapshot.ScaleX; text.ScaleY = textSnapshot.ScaleY;
            text.UpdateRenderMetrics(snapshot.Width / textSnapshot.ScaleX, snapshot.Height / textSnapshot.ScaleY,
                textSnapshot.RenderedFamily, textSnapshot.IsFontAvailable);
            text.MoveTo(snapshot.X, snapshot.Y);
        }
        else if (snapshot.Shape is ILineShape line)
            ApplyLine(line, snapshot.LineStart!.Value, snapshot.LineEnd!.Value);
        else if (snapshot.Shape is ISpiralShape spiral)
        {
            if (snapshot.SpiralEnd!.Value >= spiral.EndRadius)
            {
                spiral.EndRadius = snapshot.SpiralEnd.Value;
                spiral.StartRadius = snapshot.SpiralStart!.Value;
            }
            else
            {
                spiral.StartRadius = snapshot.SpiralStart!.Value;
                spiral.EndRadius = snapshot.SpiralEnd.Value;
            }
            spiral.MoveTo(snapshot.X, snapshot.Y);
        }
        else
        {
            snapshot.Shape.Resize(snapshot.Width, snapshot.Height);
            snapshot.Shape.MoveTo(snapshot.X, snapshot.Y);
        }
        if (Math.Abs(snapshot.Shape.RotationDegrees - snapshot.Rotation) > GeometryConstants.Tolerance)
            snapshot.Shape.RotationDegrees = snapshot.Rotation;
        if (snapshot.PivotMode == RotationPivotMode.Custom)
            snapshot.Shape.SetRotationPivot(new WorldPoint(snapshot.PivotX, snapshot.PivotY));
        else snapshot.Shape.ResetRotationPivot();
    }

    private static PathSnapshot CapturePath(IShape owner, ITypedPathShape path)
    {
        var exact = path.Nodes.All(n => n.CornerRadius == 0) && path.VisualStyle.StainedGlass == null;
        // Canonical state already owns points and controls. Only the non-affine
        // circular-corner policy needs a separate set of initial radii.
        return new(ShapeStateCapture.Capture(owner), AffineGeometry.EffectiveTransform(owner), exact,
            exact ? Array.Empty<PathNodeSnapshot>() : path.Nodes.Select(node =>
                new PathNodeSnapshot(node.Id, node.CornerRadius, node.CornerProfile)).ToArray());
    }

    private static void ApplyCorners(ITypedPathShape path, PathSnapshot snapshot, double scale)
    {
        // SetCorner already accepts a set of IDs and applies the open-endpoint
        // policy. Preserve that policy while avoiding one full scan per node.
        foreach (var corners in snapshot.Nodes.GroupBy(node => (node.Profile, Radius: node.Radius * scale)))
            path.SetCorner(corners.Select(node => node.Id), corners.Key.Profile, corners.Key.Radius);
    }

    private static void RestoreStyle(ShapeVisualStyle target, ShapeVisualStyle source)
    {
        target.FillEnabled = source.FillEnabled; target.FillColor = source.FillColor; target.Opacity = source.Opacity;
        target.Stroke = source.Stroke.Clone();
    }

    private static void ApplyLine(ILineShape line, WorldPoint start, WorldPoint end)
    {
        var dx = end.X - start.X;
        var dy = end.Y - start.Y;
        var length = Math.Sqrt(dx * dx + dy * dy);
        var center = new WorldPoint((start.X + end.X) / 2, (start.Y + end.Y) / 2);
        var angle = length == 0 ? line.AngleDegrees : Math.Atan2(dy, dx) * 180 / Math.PI;
        line.Length = Math.Max(ILineShape.MinLength * (1 + 1e-9), length);
        line.AngleDegrees = angle;
        line.MoveTo(center.X, center.Y);
    }

    private static WorldPoint Transform(WorldPoint point, WorldPoint anchor, double sx, double sy) =>
        new(anchor.X + (point.X - anchor.X) * sx, anchor.Y + (point.Y - anchor.Y) * sy);
    private static ShapeBounds SelectionBounds(IEnumerable<IShape> shapes) => new(
        shapes.Min(shape => shape.GetWorldBounds().MinX), shapes.Min(shape => shape.GetWorldBounds().MinY),
        shapes.Max(shape => shape.GetWorldBounds().MaxX), shapes.Max(shape => shape.GetWorldBounds().MaxY));
    private static bool IsCorner(TransformationHandleKind h) => h is TransformationHandleKind.NorthWest or TransformationHandleKind.NorthEast or TransformationHandleKind.SouthEast or TransformationHandleKind.SouthWest;
    private static bool AffectsWest(TransformationHandleKind h) => h is TransformationHandleKind.NorthWest or TransformationHandleKind.West or TransformationHandleKind.SouthWest;
    private static bool AffectsEast(TransformationHandleKind h) => h is TransformationHandleKind.NorthEast or TransformationHandleKind.East or TransformationHandleKind.SouthEast;
    private static bool AffectsNorth(TransformationHandleKind h) => h is TransformationHandleKind.NorthWest or TransformationHandleKind.North or TransformationHandleKind.NorthEast;
    private static bool AffectsSouth(TransformationHandleKind h) => h is TransformationHandleKind.SouthWest or TransformationHandleKind.South or TransformationHandleKind.SouthEast;
    internal static WorldPoint OppositeAnchor(ShapeBounds b, TransformationHandleKind h) => HandlePoint(b, h switch
    {
        TransformationHandleKind.NorthWest => TransformationHandleKind.SouthEast, TransformationHandleKind.North => TransformationHandleKind.South,
        TransformationHandleKind.NorthEast => TransformationHandleKind.SouthWest, TransformationHandleKind.East => TransformationHandleKind.West,
        TransformationHandleKind.SouthEast => TransformationHandleKind.NorthWest, TransformationHandleKind.South => TransformationHandleKind.North,
        TransformationHandleKind.SouthWest => TransformationHandleKind.NorthEast, TransformationHandleKind.West => TransformationHandleKind.East,
        _ => throw new NotSupportedException()
    });
    private static WorldPoint HandlePoint(ShapeBounds b, TransformationHandleKind h) => h switch
    {
        TransformationHandleKind.NorthWest => new(b.MinX, b.MinY), TransformationHandleKind.North => new(b.CenterX, b.MinY),
        TransformationHandleKind.NorthEast => new(b.MaxX, b.MinY), TransformationHandleKind.East => new(b.MaxX, b.CenterY),
        TransformationHandleKind.SouthEast => new(b.MaxX, b.MaxY), TransformationHandleKind.South => new(b.CenterX, b.MaxY),
        TransformationHandleKind.SouthWest => new(b.MinX, b.MaxY), TransformationHandleKind.West => new(b.MinX, b.CenterY),
        _ => throw new NotSupportedException()
    };

    private sealed record Snapshot(IShape Shape, double X, double Y, double Width, double Height, double Rotation,
        RotationPivotMode PivotMode, double PivotX, double PivotY, WorldPoint? LineStart, WorldPoint? LineEnd,
        double? SpiralStart, double? SpiralEnd, PathSnapshot? Path, TextSnapshot? Text, ShapeVisualStyle Style, CloneTransform? CloneFrame);
    private sealed record TextSnapshot(string Content, string FontFamilyName, double FontSize,
        double ScaleX, double ScaleY, bool IsBold, bool IsItalic, bool IsUnderline,
        bool IsOverlineEnabled, bool IsStrikethrough, bool IsHighlightEnabled,
        VectorColor HighlightColor, TextHorizontalAlignment Alignment,
        string RenderedFamily, bool IsFontAvailable);
    private sealed record PathSnapshot(IShapeStateSnapshot State, DocumentAffine World, bool AffineExact, PathNodeSnapshot[] Nodes);
    private sealed record PathNodeSnapshot(Guid Id, double Radius, CornerProfile Profile);
}
