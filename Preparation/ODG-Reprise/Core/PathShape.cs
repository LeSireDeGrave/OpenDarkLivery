// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

public enum PathSegmentKind { Line, CubicBezier }
public enum CornerProfile { Sharp, Rounded, InvertedRounded }
public enum BezierNodeType { Angle, Smooth, Symmetric }

public enum PathNodeRemovalFailure { None, InvalidSelection, ReconstructionUnavailable, ReconstructionErrorExceeded }
public readonly record struct PathNodeRemovalResult(bool Removed, PathNodeRemovalFailure Failure, double? MaximumErrorMm = null)
{
    public int? ContourIndex { get; init; }
    public string? Detail { get; init; }
}
public sealed class PathNode
{
    public PathNode(Point position, Guid? id = null, double cornerRadius = 0, CornerProfile? cornerProfile = null,
        BezierNodeType nodeType = BezierNodeType.Angle)
    {
        Id = id ?? Guid.NewGuid(); Position = position; CornerRadius = cornerRadius;
        CornerProfile = cornerProfile ?? (cornerRadius > GeometryConstants.Tolerance ? CornerProfile.Rounded : CornerProfile.Sharp);
        if (!Enum.IsDefined(nodeType)) throw new ArgumentOutOfRangeException(nameof(nodeType));
        NodeType = nodeType;
    }
    public Guid Id { get; }
    internal event Action? GeometryChanged;
    private Point _position;
    private double _cornerRadius;
    private CornerProfile _cornerProfile;
    private BezierNodeType _nodeType;
    public Point Position { get => _position; internal set { if (_position.X.Equals(value.X)&&_position.Y.Equals(value.Y)) return; _position = value; GeometryChanged?.Invoke(); } }
    public double CornerRadius { get => _cornerRadius; internal set { if (_cornerRadius == value) return; _cornerRadius = value; GeometryChanged?.Invoke(); } }
    public CornerProfile CornerProfile { get => _cornerProfile; internal set { if (_cornerProfile == value) return; _cornerProfile = value; GeometryChanged?.Invoke(); } }
    public BezierNodeType NodeType { get => _nodeType; internal set { if (_nodeType == value) return; _nodeType = value; GeometryChanged?.Invoke(); } }
}
public interface IPathSegment { Guid Id { get; } PathSegmentKind Kind { get; } Guid StartNodeId { get; } Guid EndNodeId { get; } }
public sealed record PathLineSegment(Guid Id, Guid StartNodeId, Guid EndNodeId) : IPathSegment
{ public PathSegmentKind Kind => PathSegmentKind.Line; }
public sealed record PathCubicBezierSegment(Guid Id, Guid StartNodeId, Guid EndNodeId, Point Control1, Point Control2) : IPathSegment
{ public PathSegmentKind Kind => PathSegmentKind.CubicBezier; }

public interface ITypedPathShape : IPath
{
    IReadOnlyList<PathNode> Nodes { get; }
    IReadOnlyList<IPathSegment> Segments { get; }
    StrokeStyle Stroke { get; }
    double TotalLength { get; }
    RoundedPolygonGeometry RoundedGeometry { get; }
    void SetCornerRadius(IEnumerable<Guid> nodeIds, double radius);
    void SetCorner(IEnumerable<Guid> nodeIds, CornerProfile profile, double radius);
    void SetSegmentCubicBezier(Guid segmentId, Point control1, Point control2);
    void SetSegmentLine(Guid segmentId);
    void SetBezierControl(Guid segmentId, int controlIndex, Point position);
    void SetNodeType(IEnumerable<Guid> nodeIds, BezierNodeType nodeType);
    IEnumerable<StrokeSegment> EnumerateLineSegments();
    PathNode AppendNode(Point position);
    PathNode PrependNode(Point position);
    PathNode InsertNode(Guid segmentId, Point position);
    PathNode InsertNode(Guid segmentId, double parameter);
    bool RemoveNodes(IEnumerable<Guid> nodeIds);
    PathNodeRemovalResult RemoveNodesWithResult(IEnumerable<Guid> nodeIds);
    void MoveNodes(IEnumerable<Guid> nodeIds, double dx, double dy);
    void OpenPath();
}

/// <summary>Canonical world-mm nodes and typed segments. Points is a synchronized compatibility projection.</summary>
internal sealed class PathShape : ShapeBase, ITypedPathShape
{
    internal PathDimensionCalibration? DimensionCalibration { get; set; }
    private readonly List<PathNode> _nodes;
    private readonly List<IPathSegment> _segments;
    internal long GeometryRevision { get; private set; }
    internal event Action? GeometryInvalidated;
    private void GeometryChanged() { GeometryRevision++; GeometryInvalidated?.Invoke(); }
    public override List<Point> Points { get; } = new();
    public override bool IsSelected { get; set; }
    public override object? Tag { get; set; }
    public IReadOnlyList<PathNode> Nodes => _nodes;
    public IReadOnlyList<IPathSegment> Segments => _segments;
    public StrokeStyle Stroke => VisualStyle.Stroke;
    public bool IsClosed { get; private set; }
    public RoundedPolygonGeometry RoundedGeometry => PathGeometryCache.For(this).Rounded ??= CreateRoundedGeometry();
    private RoundedPolygonGeometry CreateRoundedGeometry() => _nodes.Count < 3
        ? new RoundedPolygonGeometry(_nodes.Select(n => new RoundedCorner(n.Position, n.Position, n.Position, 0, 0, 0)).ToArray())
        : RoundedCornerGeometry.Create(_nodes.Select(n => n.Position).ToArray(),
            _nodes.Select((n, i) => !IsClosed && (i == 0 || i == _nodes.Count - 1) ? 0 : n.CornerRadius).ToArray(),
            _nodes.Select((n, i) => !IsClosed && (i == 0 || i == _nodes.Count - 1) ? CornerProfile.Sharp : n.CornerProfile).ToArray());
    public double TotalLength => PathRoundedGeometry.Length(this);
    // Native geometric envelope, without paint. Document affine placement is
    // measured separately by GetWorldBounds, as for the other editable shapes.
    public override double Width { get => PathRoundedGeometry.Bounds(this).Width; set => Resize(value, Height); }
    public override double Height { get => PathRoundedGeometry.Bounds(this).Height; set => Resize(Width, value); }

    public PathShape(IEnumerable<Point> points, bool isClosed = false) : this(
        points.Select(point => new PathNode(point)).ToArray(), null, isClosed, new StrokeStyle()) { }

    internal PathShape(IEnumerable<PathNode> nodes, IEnumerable<IPathSegment>? segments, bool isClosed,
        StrokeStyle stroke, Guid? id = null, string? name = null, double rotation = 0)
        : base(ShapeType.Path, id, name, rotation)
    {
        _nodes = nodes.ToList();
        foreach (var node in _nodes) node.GeometryChanged += GeometryChanged;
        if (_nodes.Count < 2 || _nodes.Select(node => node.Id).Distinct().Count() != _nodes.Count)
            throw new ArgumentException("Un Path requiert au moins deux nœuds d'identité unique.", nameof(nodes));
        _segments = segments?.ToList() ?? Enumerable.Range(0, _nodes.Count - 1)
            .Select(index => (IPathSegment)new PathLineSegment(Guid.NewGuid(), _nodes[index].Id, _nodes[index + 1].Id)).ToList();
        VisualStyle.Stroke = stroke ?? throw new ArgumentNullException(nameof(stroke));
        IsClosed = false;
        if (isClosed)
        {
            if (_segments.Count == _nodes.Count - 1) ClosePath();
            else IsClosed = true;
        }
        ValidateSegments(); SyncPoints(); CaptureInitialSizeReference(Width, Height);
    }

    public void ClosePath()
    {
        if (IsClosed) return;
        if (_segments.Count != _nodes.Count - 1)
            throw new InvalidOperationException("Un Path ouvert doit contenir exactement la chaîne canonique avant fermeture.");
        _segments.Add(new PathLineSegment(Guid.NewGuid(), _nodes[^1].Id, _nodes[0].Id));
        IsClosed = true;
        SyncPoints();
    }
    public void OpenPath()
    {
        if (!IsClosed) return;
        if (_segments.Count != _nodes.Count ||
            _segments[^1].StartNodeId != _nodes[^1].Id || _segments[^1].EndNodeId != _nodes[0].Id)
            throw new InvalidOperationException("Le dernier segment n'est pas la fermeture canonique dernier → premier.");
        _segments.RemoveAt(_segments.Count - 1);
        IsClosed = false;
        SyncPoints();
    }
    public PathNode AppendNode(Point position)
    {
        if (IsClosed) throw new InvalidOperationException("Un Path fermé ne peut pas être prolongé.");
        var previous = _nodes[^1];
        var node = new PathNode(position);
        node.GeometryChanged += GeometryChanged;
        _nodes.Add(node);
        _segments.Add(new PathLineSegment(Guid.NewGuid(), previous.Id, node.Id));
        SyncPoints();
        return node;
    }
    public PathNode PrependNode(Point position)
    {
        if (IsClosed) throw new InvalidOperationException("Un Path fermé ne peut pas être prolongé.");
        var previousFirst = _nodes[0];
        var node = new PathNode(position);
        node.GeometryChanged += GeometryChanged;
        _nodes.Insert(0, node);
        _segments.Insert(0, new PathLineSegment(Guid.NewGuid(), node.Id, previousFirst.Id));
        SyncPoints();
        return node;
    }
    public PathNode InsertNode(Guid segmentId, Point position)
    {
        var segmentIndex = _segments.FindIndex(segment => segment.Id == segmentId);
        if (segmentIndex < 0) throw new ArgumentException("Segment étranger au Path.", nameof(segmentId));
        var segment = _segments[segmentIndex];
        var start = Node(segment.StartNodeId).Position; var end = Node(segment.EndNodeId).Position;
        var parameter = segment is PathCubicBezierSegment cubic
            ? CubicBezierGeometry.FindClosestParameter(start, cubic.Control1, cubic.Control2, end, position)
            : ClosestLineParameter(start, end, position);
        return InsertNode(segmentId, parameter);
    }
    public PathNode InsertNode(Guid segmentId, double parameter)
    {
        var segmentIndex = _segments.FindIndex(segment => segment.Id == segmentId);
        if (segmentIndex < 0) throw new ArgumentException("Segment étranger au Path.", nameof(segmentId));
        if (!double.IsFinite(parameter) || parameter <= 1e-6 || parameter >= 1 - 1e-6)
            throw new ArgumentOutOfRangeException(nameof(parameter), "Le nœud doit rester distinct des extrémités.");
        var segment = _segments[segmentIndex];
        var start = Node(segment.StartNodeId).Position; var end = Node(segment.EndNodeId).Position;
        var endIndex = _nodes.FindIndex(node => node.Id == segment.EndNodeId);
        var insertionIndex = endIndex == 0 && IsClosed ? _nodes.Count : endIndex;
        Point position; IPathSegment left; IPathSegment right;
        if (segment is PathCubicBezierSegment cubic)
        {
            var split = CubicBezierGeometry.SubdivideAt(start, cubic.Control1, cubic.Control2, end, parameter);
            position = split.Point;
            var temporaryId = Guid.NewGuid();
            left = new PathCubicBezierSegment(segment.Id, segment.StartNodeId, temporaryId, split.LeftControl1, split.LeftControl2);
            right = new PathCubicBezierSegment(Guid.NewGuid(), temporaryId, segment.EndNodeId, split.RightControl1, split.RightControl2);
        }
        else
        {
            position = new Point(start.X + (end.X - start.X) * parameter, start.Y + (end.Y - start.Y) * parameter);
            var temporaryId = Guid.NewGuid();
            left = new PathLineSegment(segment.Id, segment.StartNodeId, temporaryId);
            right = new PathLineSegment(Guid.NewGuid(), temporaryId, segment.EndNodeId);
        }
        // Screen-space proximity is handled by the interaction resolver. Here only
        // reject an actual duplicate (including loss of representable precision).
        if (position.Equals(start) || position.Equals(end))
            throw new ArgumentOutOfRangeException(nameof(parameter), "Le nœud doit rester distinct des extrémités.");
        var nodeId = left.EndNodeId;
        var node = new PathNode(position, nodeId, nodeType: segment is PathCubicBezierSegment ? BezierNodeType.Smooth : BezierNodeType.Angle);
        using var glassEdit = StainedGlassTopologyEdit.Begin(this);
        node.GeometryChanged += GeometryChanged;
        _nodes.Insert(insertionIndex, node);
        _segments.RemoveAt(segmentIndex);
        _segments.Insert(segmentIndex, left);
        _segments.Insert(segmentIndex + 1, right);
        SyncPoints();
        glassEdit?.Split(segment.Id, right.Id, parameter);
        return node;
    }
    public bool RemoveNodes(IEnumerable<Guid> nodeIds)
        => RemoveNodesWithResult(nodeIds).Removed;

    public PathNodeRemovalResult RemoveNodesWithResult(IEnumerable<Guid> nodeIds)
    {
        var result = PrepareNodeRemoval(nodeIds.ToHashSet(), out var apply);
        if (result.Removed) apply!();
        return result;
    }

    // Prepare every bridge before publishing any topology, including across contours.
    internal PathNodeRemovalResult PrepareNodeRemoval(IReadOnlySet<Guid> removed, out Action? apply, bool allowTwoNodeClosedCurve = false)
    {
        apply = null;
        var valid = _nodes.Select(n => n.Id).ToHashSet();
        if (removed.Count == 0 || removed.Any(id => !valid.Contains(id)) ||
            _nodes.Count - removed.Count < (IsClosed && !allowTwoNodeClosedCurve ? 3 : 2) ||
            VisualStyle.StainedGlass != null && removed.Count != 1)
            return new(false, PathNodeRemovalFailure.InvalidSelection);
        var indices = Enumerable.Range(0, _nodes.Count).Where(i => !removed.Contains(_nodes[i].Id)).ToArray();
        var remaining = indices.Select(i => _nodes[i]).ToArray();
        if (IsClosed && _segments.All(s => s is PathLineSegment))
        {
            static double Winding(IReadOnlyList<PathNode> nodes)
            {
                var origin = nodes[0].Position; var area = 0d;
                for (var i=1;i<nodes.Count-1;i++)
                    area += (nodes[i].Position.X-origin.X)*(nodes[i+1].Position.Y-origin.Y) -
                        (nodes[i].Position.Y-origin.Y)*(nodes[i+1].Position.X-origin.X);
                return area;
            }
            var before = Winding(_nodes); var after = Winding(remaining);
            if (before != 0 && (after == 0 || Math.Sign(before) != Math.Sign(after)))
                return new(false, PathNodeRemovalFailure.InvalidSelection);
        }
        var rebuilt = new List<IPathSegment>(IsClosed ? remaining.Length : remaining.Length - 1);
        for (var edge = 0; edge < (IsClosed ? indices.Length : indices.Length - 1); edge++)
        {
            var start = indices[edge]; var end = indices[(edge + 1) % indices.Length];
            if ((start + 1) % _nodes.Count == end) { rebuilt.Add(_segments[start]); continue; }
            var nodes = new List<PathNode> { _nodes[start] }; var segments = new List<IPathSegment>();
            for (var i = start; i != end; i = (i + 1) % _nodes.Count)
            {
                segments.Add(_segments[i]); nodes.Add(_nodes[(i + 1) % _nodes.Count]);
            }
            var result = PathNodeRemovalGeometry.ReconstructChain(nodes, segments);
            if (!result.Accepted) return new(false, result.MaximumErrorMm.HasValue
                ? PathNodeRemovalFailure.ReconstructionErrorExceeded : PathNodeRemovalFailure.ReconstructionUnavailable,
                result.MaximumErrorMm);
            rebuilt.Add(result.Segment!);
        }
        if(allowTwoNodeClosedCurve)
        {
            var positions=remaining.ToDictionary(n=>n.Id,n=>n.Position);
            if(rebuilt.Any(s=>positions[s.StartNodeId].DistanceTo(positions[s.EndNodeId])<=GeometryConstants.Tolerance &&
                (s is PathLineSegment || s is PathCubicBezierSegment c &&
                c.Control1.DistanceTo(positions[s.StartNodeId])<=GeometryConstants.Tolerance &&
                c.Control2.DistanceTo(positions[s.StartNodeId])<=GeometryConstants.Tolerance)))
                return new(false,PathNodeRemovalFailure.InvalidSelection){Detail="Le raccord restant serait de longueur nulle."};
            if(IsClosed&&remaining.Length==2)
            {
                var loop=new PathShape(remaining.Select(n=>new PathNode(n.Position,n.Id,n.CornerRadius,n.CornerProfile,n.NodeType)),rebuilt,true,Stroke.Clone(),name:Name);
                var area=ShapeArea.Calculate(loop);
                if(area is not > 1e-12)return new(false,PathNodeRemovalFailure.InvalidSelection)
                    {Detail="Les deux nœuds restants ne forment pas une boucle courbe fermée valide."};
            }
        }
        apply = () =>
        {
            using var glassEdit = StainedGlassTopologyEdit.Begin(this);
            foreach (var node in _nodes.Where(n => removed.Contains(n.Id))) node.GeometryChanged -= GeometryChanged;
            _nodes.Clear(); _nodes.AddRange(remaining); _segments.Clear(); _segments.AddRange(rebuilt);
            ValidateSegments(); SyncPoints();
            if (glassEdit != null) glassEdit.Remove(removed.Single());
        };
        return new(true, PathNodeRemovalFailure.None);
    }
    public void MoveNodes(IEnumerable<Guid> nodeIds, double dx, double dy)
    {
        var moved = nodeIds.ToHashSet();
        foreach (var node in _nodes.Where(node => moved.Contains(node.Id)))
            node.Position = new Point(node.Position.X + dx, node.Position.Y + dy);
        SyncPoints();
    }
    public void SetCornerRadius(IEnumerable<Guid> nodeIds, double radius)
        => SetCorner(nodeIds, radius <= GeometryConstants.Tolerance ? CornerProfile.Sharp : CornerProfile.Rounded, radius);
    public void SetCorner(IEnumerable<Guid> nodeIds, CornerProfile profile, double radius)
    {
        if (!Enum.IsDefined(profile)) throw new ArgumentOutOfRangeException(nameof(profile));
        if (!double.IsFinite(radius) || radius < 0 || profile == CornerProfile.Sharp && radius > GeometryConstants.Tolerance)
            throw new ArgumentOutOfRangeException(nameof(radius));
        var selected = nodeIds.ToHashSet();
        for (var index = 0; index < _nodes.Count; index++)
            if (selected.Contains(_nodes[index].Id) && (IsClosed || index > 0 && index < _nodes.Count - 1))
            {
                _nodes[index].CornerRadius = radius;
                _nodes[index].CornerProfile = radius <= GeometryConstants.Tolerance ? CornerProfile.Sharp : profile;
            }
    }
    public void SetSegmentCubicBezier(Guid segmentId, Point control1, Point control2)
    {
        ValidatePoint(control1, nameof(control1)); ValidatePoint(control2, nameof(control2));
        var index = _segments.FindIndex(segment => segment.Id == segmentId);
        if (index < 0) throw new ArgumentException("Segment étranger au Path.", nameof(segmentId));
        var segment = _segments[index];
        _segments[index] = new PathCubicBezierSegment(segment.Id, segment.StartNodeId, segment.EndNodeId, control1, control2);
        GeometryChanged();
    }
    public void SetSegmentLine(Guid segmentId)
    {
        var index = _segments.FindIndex(segment => segment.Id == segmentId);
        if (index < 0) throw new ArgumentException("Segment étranger au Path.", nameof(segmentId));
        var segment = _segments[index];
        _segments[index] = new PathLineSegment(segment.Id, segment.StartNodeId, segment.EndNodeId);
        GeometryChanged();
    }
    public void SetBezierControl(Guid segmentId, int controlIndex, Point position)
    {
        ValidatePoint(position, nameof(position));
        var index = _segments.FindIndex(segment => segment.Id == segmentId);
        if (index < 0 || _segments[index] is not PathCubicBezierSegment cubic)
            throw new ArgumentException("Segment Bézier étranger au Path.", nameof(segmentId));
        _segments[index] = controlIndex switch
        {
            1 => cubic with { Control1 = position },
            2 => cubic with { Control2 = position },
            _ => throw new ArgumentOutOfRangeException(nameof(controlIndex))
        };
        GeometryChanged();
    }
    public void SetNodeType(IEnumerable<Guid> nodeIds, BezierNodeType nodeType)
    {
        if (!Enum.IsDefined(nodeType)) throw new ArgumentOutOfRangeException(nameof(nodeType));
        var selected = nodeIds.ToHashSet();
        foreach (var node in _nodes.Where(node => selected.Contains(node.Id))) node.NodeType = nodeType;
    }
    public void Simplify(double tolerance = GeometryConstants.Tolerance)
    {
        var result = PathSimplification.Calculate(this, new(PathSimplificationMode.Controlled, tolerance), AffineGeometry.EffectiveTransform(this));
        if (result.CanApply) PathCanonicalState.Restore(this, result.State);
    }
    public List<Point> GetNodes() => _nodes.Select(node => node.Position).ToList();
    public override void Translate(double dx, double dy)
    {
        base.Translate(dx, dy);
        TransformControls(point => new Point(point.X + dx, point.Y + dy)); SyncNodes();
    }
    public override void Resize(double width, double height)
    {
        if (!double.IsFinite(width) || width < 0 || width > GeometryConstants.MaxCoordinate * 2)
            throw new ArgumentOutOfRangeException(nameof(width));
        if (!double.IsFinite(height) || height < 0 || height > GeometryConstants.MaxCoordinate * 2)
            throw new ArgumentOutOfRangeException(nameof(height));
        var bounds = PathRoundedGeometry.Bounds(this);
        var anchor = NodeBounds(); // Keep the existing logical PositionX/Y during numeric resize.
        // An absent dimension cannot be created by scaling. Preserve that axis;
        // changing the topology belongs to node editing, not bbox resizing.
        Point Transform(Point point) => new(
            bounds.Width == 0 ? point.X : anchor.CenterX + ((point.X - anchor.CenterX) / bounds.Width) * width,
            bounds.Height == 0 ? point.Y : anchor.CenterY + ((point.Y - anchor.CenterY) / bounds.Height) * height);
        foreach (var point in Points.Concat(_segments.OfType<PathCubicBezierSegment>()
                     .SelectMany(s => new[] { s.Control1, s.Control2 })))
        {
            var target = Transform(point);
            if (!IsFinite(target) || Math.Abs(target.X) > GeometryConstants.MaxCoordinate || Math.Abs(target.Y) > GeometryConstants.MaxCoordinate)
                throw new ArgumentOutOfRangeException(nameof(width), "Le resize dépasse le domaine des coordonnées du document.");
        }
        VisualStyle.FillGradient = VisualStyle.FillGradient?.Transform(Transform);
        VisualStyle.StainedGlass = VisualStyle.StainedGlass?.Transform(Transform);
        foreach (var node in _nodes) node.Position = Transform(node.Position);
        TransformControls(Transform);
        SyncPoints();
    }
    public override void Rotate(double degrees)
    {
        var bounds = NodeBounds(); var radians = degrees * Math.PI / 180;
        base.Rotate(degrees);
        TransformControls(point => { var x = point.X - bounds.CenterX; var y = point.Y - bounds.CenterY;
            return new Point(bounds.CenterX + x * Math.Cos(radians) - y * Math.Sin(radians),
                bounds.CenterY + x * Math.Sin(radians) + y * Math.Cos(radians)); });
        SyncNodes();
    }
    internal override ShapeBounds GetNativeBounds()
    {
        var cache = PathGeometryCache.For(this);
        var stroke = new PathGeometryCache.Entry.NativeStrokeKey(Stroke.IsEnabled, Stroke.Width, Stroke.Cap, Stroke.LineJoin, Stroke.MiterLimit);
        if (cache.NativeStrokeBounds is { } saved && cache.NativeStroke == stroke) return saved;
        using var timing = InteractionPerformance.Measure("Path.NativeStrokeBounds.Compute");
        var bounds = PathRoundedGeometry.Bounds(this); var half = Stroke.IsEnabled ? Stroke.Width / 2 : 0;
        var result = PathStrokeGeometry.IncludeBounds(this, new ShapeBounds(bounds.MinX - half, bounds.MinY - half, bounds.MaxX + half, bounds.MaxY + half));
        cache.NativeStroke = stroke;
        cache.NativeStrokeBounds = result;
        return result;
    }
    public override IShape Clone()
    {
        var nodes = _nodes.Select(node => new PathNode(node.Position, cornerRadius: node.CornerRadius,
            cornerProfile: node.CornerProfile, nodeType: node.NodeType)).ToArray();
        var map = _nodes.Select((node, index) => (OldId: node.Id, NewId: nodes[index].Id))
            .ToDictionary(item => item.OldId, item => item.NewId);
        var segments = _segments.Select(segment => segment is PathCubicBezierSegment cubic
            ? (IPathSegment)new PathCubicBezierSegment(Guid.NewGuid(), map[segment.StartNodeId], map[segment.EndNodeId], cubic.Control1, cubic.Control2)
            : new PathLineSegment(Guid.NewGuid(), map[segment.StartNodeId], map[segment.EndNodeId])).ToArray();
        return CompleteCanonicalClone(new PathShape(nodes, segments, IsClosed, Stroke.Clone(), rotation: RotationDegrees)
            { DimensionCalibration = DimensionCalibration });
    }

    public IEnumerable<StrokeSegment> EnumerateLineSegments() => PathRoundedGeometry.EnumerateStraightSegments(this);
    private PathNode Node(Guid id) => _nodes.First(node => node.Id == id);
    private void SyncPoints() { GeometryChanged(); Points.Clear(); Points.AddRange(_nodes.Select(node => node.Position)); }
    private void SyncNodes() { for (var i = 0; i < _nodes.Count; i++) _nodes[i].Position = Points[i]; }
    private void ValidateSegments()
    {
        var ids = _nodes.Select(n => n.Id).ToHashSet();
        if (_segments.Count == 0 || _segments.Any(s => !Enum.IsDefined(s.Kind) || !ids.Contains(s.StartNodeId) || !ids.Contains(s.EndNodeId) ||
            s.Kind == PathSegmentKind.Line && s is not PathLineSegment ||
            s.Kind == PathSegmentKind.CubicBezier && s is not PathCubicBezierSegment ||
            s is PathCubicBezierSegment cubic && (!IsFinite(cubic.Control1) || !IsFinite(cubic.Control2))) ||
            _segments.Select(s => s.Id).Distinct().Count() != _segments.Count)
            throw new ArgumentException("Les segments du Path sont invalides.");
        var expected = IsClosed ? _nodes.Count : _nodes.Count - 1;
        if (_segments.Count != expected)
            throw new ArgumentException("Le nombre de segments ne correspond pas à l'état du Path.");
        for (var index = 0; index < _nodes.Count - 1; index++)
            if (_segments[index].StartNodeId != _nodes[index].Id || _segments[index].EndNodeId != _nodes[index + 1].Id)
                throw new ArgumentException("La chaîne des segments ne suit pas l'ordre canonique des nœuds.");
        if (IsClosed && (_segments[^1].StartNodeId != _nodes[^1].Id || _segments[^1].EndNodeId != _nodes[0].Id))
            throw new ArgumentException("Le segment de fermeture canonique est invalide.");
    }
    private (double CenterX, double CenterY, double Width, double Height) NodeBounds()
    {
        var minX = _nodes.Min(n => n.Position.X); var maxX = _nodes.Max(n => n.Position.X);
        var minY = _nodes.Min(n => n.Position.Y); var maxY = _nodes.Max(n => n.Position.Y);
        return ((minX + maxX) / 2, (minY + maxY) / 2, maxX - minX, maxY - minY);
    }
    private void TransformControls(Func<Point, Point> transform)
    {
        GeometryChanged();
        for (var i = 0; i < _segments.Count; i++)
            if (_segments[i] is PathCubicBezierSegment cubic)
                _segments[i] = cubic with { Control1 = transform(cubic.Control1), Control2 = transform(cubic.Control2) };
    }
    private static bool IsFinite(Point point) => double.IsFinite(point.X) && double.IsFinite(point.Y);
    internal void RestoreCanonical(PathContourState state)
    {
        foreach (var node in _nodes) node.GeometryChanged -= GeometryChanged;
        _nodes.Clear(); _nodes.AddRange(state.Nodes.Select(n => new PathNode(n.Position, n.Id, n.CornerRadius, n.CornerProfile, n.NodeType)));
        foreach (var node in _nodes) node.GeometryChanged += GeometryChanged;
        _segments.Clear(); _segments.AddRange(state.Segments.Select(s => s.Kind == PathSegmentKind.CubicBezier
            ? (IPathSegment)new PathCubicBezierSegment(s.Id, s.Start, s.End, s.Control1, s.Control2)
            : new PathLineSegment(s.Id, s.Start, s.End)));
        IsClosed = state.IsClosed; ValidateSegments(); SyncPoints();
        if (state.Transform is { } transform) RestoreTransformState(transform);
    }
    private static void ValidatePoint(Point point, string name)
    { if (!IsFinite(point)) throw new ArgumentOutOfRangeException(name, "Les coordonnées doivent être finies."); }
    private void RebuildSegments(IReadOnlyList<IPathSegment>? previousSegments = null)
    {
        _segments.Clear();
        for (var index = 0; index < _nodes.Count - 1; index++)
            _segments.Add(ExistingOrLine(previousSegments, _nodes[index].Id, _nodes[index + 1].Id));
        if (IsClosed)
            _segments.Add(ExistingOrLine(previousSegments, _nodes[^1].Id, _nodes[0].Id));
    }
    private static IPathSegment ExistingOrLine(IReadOnlyList<IPathSegment>? segments, Guid start, Guid end) =>
        segments?.FirstOrDefault(segment => segment.StartNodeId == start && segment.EndNodeId == end) ??
        new PathLineSegment(Guid.NewGuid(), start, end);
    private static double ClosestLineParameter(Point start, Point end, Point point)
    {
        var dx = end.X - start.X; var dy = end.Y - start.Y; var denominator = dx * dx + dy * dy;
        return denominator == 0 ? 0 :
            Math.Clamp(((point.X - start.X) * dx + (point.Y - start.Y) * dy) / denominator, 0, 1);
    }
}
