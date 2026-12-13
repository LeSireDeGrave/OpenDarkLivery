// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using OpenDarkLivery.Candidate.Viewport;

namespace OpenDarkLivery.Candidate.Core;

public enum MirrorDirection { Horizontal, Vertical }

/// <summary>Document-mm axis. The UI currently exposes horizontal/vertical axes only.</summary>
public readonly record struct ReflectionAxis(Point Origin, Point Direction)
{
    public static ReflectionAxis Horizontal(double y) => new(new Point(0, y), new Point(1, 0));
    public static ReflectionAxis Vertical(double x) => new(new Point(x, 0), new Point(0, 1));
    public double AngleDegrees => Math.Atan2(Direction.Y, Direction.X) * 180 / Math.PI;
    public double SignedDistance(Point p)
    {
        var length = Math.Sqrt(Direction.X * Direction.X + Direction.Y * Direction.Y);
        if (!double.IsFinite(length) || length <= 0 || !double.IsFinite(Origin.X) || !double.IsFinite(Origin.Y))
            throw new ContourToolException("L’axe de réflexion est invalide.");
        return ((p.X - Origin.X) * -Direction.Y + (p.Y - Origin.Y) * Direction.X) / length;
    }
    public Point Project(Point p)
    {
        var d = SignedDistance(p); var length = Math.Sqrt(Direction.X * Direction.X + Direction.Y * Direction.Y);
        return new Point(p.X + d * Direction.Y / length, p.Y - d * Direction.X / length);
    }
    public Point Reflect(Point p)
    {
        var onAxis = Project(p);
        return new Point(2 * onAxis.X - p.X, 2 * onAxis.Y - p.Y);
    }
}

/// <summary>Extra orientation, separate from editable positive dimensions and nominal rotation.</summary>
public readonly record struct ReflectionState(bool FlipY, double RotationOffset)
{
    public bool IsIdentity => !FlipY && RotationOffset == 0;
    public void Validate()
    {
        if (!double.IsFinite(RotationOffset) || RotationOffset < 0 || RotationOffset >= 360)
            throw new ArgumentException("Orientation de réflexion invalide.");
    }
    public ReflectionState Reflected(double nominalRotation, ReflectionAxis axis) =>
        new(!FlipY, Normalize(2 * axis.AngleDegrees - 2 * nominalRotation - RotationOffset));
    private static double Normalize(double angle) { var n = angle % 360; return n < 0 ? n + 360 : n; }
}

public static class ReflectionGeometry
{
    public static bool IsParametric(IShape shape) => shape is ITextShape or IRectangleShape or ITriangleShape or IDiamondShape or
        IRegularPolygonShape or IStarShape or ISpiralShape || shape.Type is ShapeType.Circle or ShapeType.Ellipse;
    public static double VisualRotation(IShape shape) => shape.RotationDegrees + shape.Reflection.RotationOffset;
    public static Point RotateVector(Point p, double degrees)
    {
        var radians = degrees * Math.PI / 180; var c = Math.Cos(radians); var s = Math.Sin(radians);
        return new Point(p.X * c - p.Y * s, p.X * s + p.Y * c);
    }
    public static Point GeneratedPoint(IShape shape, Point p, Point center, bool inverse = false)
    {
        var state = shape.Reflection; if (state.IsIdentity) return p;
        var local = RotateVector(new Point(p.X - center.X, p.Y - center.Y),
            -(shape.RotationDegrees + (inverse ? state.RotationOffset : 0)));
        if (state.FlipY) local = new Point(local.X, -local.Y);
        var result = RotateVector(local, shape.RotationDegrees + (inverse ? 0 : state.RotationOffset));
        return new Point(center.X + result.X, center.Y + result.Y);
    }
    public static void TransformPath(ITypedPathShape path, Func<Point, Point> transform)
    {
        var paint = path.VisualStyle.FillGradient; var glass=path.VisualStyle.StainedGlass;
        var state = PathCanonicalState.Capture(path);
        PathCanonicalState.Restore(path, new(state.Contours.Select(c => new PathContourState(
            c.Nodes.Select(n => n with { Position = transform(n.Position) }).ToArray(),
            c.Segments.Select(s => s.Kind == PathSegmentKind.CubicBezier
                ? s with { Control1 = transform(s.Control1), Control2 = transform(s.Control2) } : s).ToArray(), c.IsClosed)).ToArray()));
        path.VisualStyle.FillGradient = paint?.Transform(transform); path.VisualStyle.StainedGlass=glass?.Transform(transform);
    }
    public static void ReflectInPlace(IShape shape, ReflectionAxis axis)
    {
        if (shape is LinkedCloneShape clone) { clone.Reflect(axis); return; }
        if (shape is VectorMasterShape master) { master.ChangeGeometry(() => ReflectInPlace(master.Geometry, axis)); return; }
        if (shape is IGroupShape group) { foreach (var child in group.Children) ReflectInPlace(child, axis); return; }
        if (shape is ITypedPathShape path) { TransformPath(path, axis.Reflect); return; }
        var paint = shape.VisualStyle.FillGradient; var glass=shape.VisualStyle.StainedGlass;
        var points = shape.Points.Select(axis.Reflect).ToArray();
        if (IsParametric(shape) && shape is ShapeBase canonical)
        {
            var center = axis.Reflect(new Point(shape.PositionX, shape.PositionY));
            canonical.SetReflection(shape.Reflection.Reflected(shape.RotationDegrees, axis));
            shape.MoveTo(center.X, center.Y);
        }
        shape.Points.Clear(); shape.Points.AddRange(points);
        shape.VisualStyle.FillGradient = paint?.Transform(axis.Reflect); shape.VisualStyle.StainedGlass=glass?.Transform(axis.Reflect);
    }
    public static IShape ReflectedCopy(IShape shape, ReflectionAxis axis)
    {
        var copy = shape is ITypedPathShape path ? ContourGeometry.PathCopy(path) : shape.Clone();
        ReflectInPlace(copy, axis); return copy;
    }
}

/// <summary>Exact state for reflection transactions, including canonical parameter centers and raw point order.</summary>
internal sealed class ReflectionSnapshot
{
    private readonly IShapeStateSnapshot? _masterState;
    private readonly CloneTransform? _cloneTransform;
    private readonly IShape _shape;
    private readonly Point[] _points;
    private readonly Point _center;
    private readonly ReflectionState _reflection;
    private readonly PathCanonicalState? _path;
    private readonly GradientFill? _paint;
    private readonly StainedGlassFill? _glass;
    public ReflectionSnapshot(IShape shape)
    {
        _masterState = shape is VectorMasterShape ? ShapeStateCapture.Capture(shape) : null;
        _cloneTransform = (shape as LinkedCloneShape)?.Transform;
        _paint = shape.VisualStyle.FillGradient; _glass=shape.VisualStyle.StainedGlass;
        _shape = shape; _points = shape.Points.ToArray(); _center = new(shape.PositionX, shape.PositionY);
        _reflection = shape.Reflection; _path = shape is ITypedPathShape p ? PathCanonicalState.Capture(p) : null;
    }
    public void Restore()
    {
        if (_masterState != null) { _masterState.Restore(); return; }
        if (_shape is LinkedCloneShape clone && _cloneTransform != null) { clone.Transform = _cloneTransform; return; }
        if (_path != null) { PathCanonicalState.Restore((ITypedPathShape)_shape, _path); _shape.VisualStyle.FillGradient = _paint; _shape.VisualStyle.StainedGlass=_glass; return; }
        if (_shape is ShapeBase b) b.SetReflection(_reflection);
        if (ReflectionGeometry.IsParametric(_shape)) _shape.MoveTo(_center.X, _center.Y);
        _shape.Points.Clear(); _shape.Points.AddRange(_points);
        _shape.VisualStyle.FillGradient = _paint; _shape.VisualStyle.StainedGlass=_glass;
    }
}

public static class MirrorService
{
    public static void Apply(IDocument document, IReadOnlyList<IShape> selection, MirrorDirection direction,
        Action<IReadOnlyList<IShape>>? select = null)
    {
        // SelectionService exposes a live read-only view; history needs its own
        // stable list even when the selection callback clears that service.
        selection = selection.ToArray();
        if (selection.Count == 0 || !Enum.IsDefined(direction)) throw new ContourToolException("Sélectionnez une ou plusieurs formes.");
        var nodes = selection.SelectMany(GroupHierarchy.Nodes).Distinct().ToArray();
        if (nodes.Any(s => s is ImageShape or DynamicArrayShape || !AffineGeometry.EffectiveTransform(s).IsIdentity))
        {
            foreach (var shape in selection) ContourGeometry.ValidateSource(document,shape,allowLinked:true);
            if (nodes.OfType<LinkedCloneShape>().Any(c => nodes.Any(s => s.Id == c.SourceId)))
                throw new ContourToolException("Appliquez le miroir à la source ou à ses clones séparément.");
            var box = AffineShear.Bounds(selection);
            var center = new Point(box.CenterX,box.CenterY);
            var delta = DocumentAffine.Around(center,DocumentAffine.Scale(direction == MirrorDirection.Vertical ? -1 : 1,direction == MirrorDirection.Horizontal ? -1 : 1));
            var initial = ShapeStateCapture.CaptureMany(selection);
            try { AffineGeometry.ApplyWorld(selection,delta); }
            catch (ArgumentException error) { throw new ContourToolException(error.Message); }
            document.History.Record(ShapeStateCapture.Command("Miroir",initial,ShapeStateCapture.CaptureMany(selection),restored:document.NotifyModified,select:select));
            document.NotifyModified(); return;
        }
        foreach (var shape in selection) ContourGeometry.ValidateSource(document, shape, allowLinked: true);
        var leaves = selection.SelectMany(GroupHierarchy.Leaves).Distinct().ToArray();
        if (leaves.OfType<LinkedCloneShape>().Any(c => leaves.Any(s => s.Id == c.SourceId)))
            throw new ContourToolException("Appliquez le miroir à la source ou à ses clones séparément, ou rompez les liens avant un miroir commun.");
        if (leaves.Length == 0 || leaves.Any(s => s.IsLocked || s is not ShapeBase and not LinkedCloneShape and not VectorMasterShape))
            throw new ContourToolException("Un descendant est verrouillé ou incompatible avec le miroir.");
        var bounds = selection.Select(s => s.GetWorldBounds()).ToArray();
        var axis = direction == MirrorDirection.Horizontal
            ? ReflectionAxis.Horizontal((bounds.Min(b => b.MinY) + bounds.Max(b => b.MaxY)) / 2)
            : ReflectionAxis.Vertical((bounds.Min(b => b.MinX) + bounds.Max(b => b.MaxX)) / 2);
        foreach (var leaf in leaves)
        {
            var points = leaf.Points.AsEnumerable();
            if (leaf is VectorMasterShape master) points = points.Concat(master.Geometry.Segments.OfType<PathCubicBezierSegment>().SelectMany(c => new[] { c.Control1, c.Control2 }));
            if (leaf is ITypedPathShape path) points = points.Concat(path.Segments.OfType<PathCubicBezierSegment>().SelectMany(c => new[] { c.Control1, c.Control2 }));
            if (points.Select(axis.Reflect).Any(p => !double.IsFinite(p.X) || !double.IsFinite(p.Y) || Math.Abs(p.X) > GeometryConstants.MaxCoordinate || Math.Abs(p.Y) > GeometryConstants.MaxCoordinate))
                throw new ContourToolException("Le miroir dépasserait les limites du document.");
            if (DocumentHierarchyLocator.Find(document, leaf)!.IsEffectivelyLocked)
                throw new ContourToolException("Un groupe descendant est verrouillé.");
        }
        var before = leaves.Select(s => new ReflectionSnapshot(s)).ToArray(); ReflectionSnapshot[]? after = null;
        document.History.Push(new UndoableAction(direction == MirrorDirection.Horizontal ? "Miroir horizontal" : "Miroir vertical",
            () => { foreach (var state in before) state.Restore(); select?.Invoke(selection); document.NotifyModified(); },
            () =>
            {
                if (after != null) foreach (var state in after) state.Restore();
                else
                {
                    try { foreach (var leaf in leaves) ReflectionGeometry.ReflectInPlace(leaf, axis); after = leaves.Select(s => new ReflectionSnapshot(s)).ToArray(); }
                    catch { foreach (var state in before) state.Restore(); throw; }
                }
                select?.Invoke(selection); document.NotifyModified();
            }));
    }
}
