// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Viewport;

public enum PathNodeVisualState { Normal, FreeEndpoint, Hover, ClosureTarget, Selected, Active }
public enum BezierControlKind { Control1 = 1, Control2 = 2 }
public enum BezierControlVisualState { Normal, Hover, Active }
public enum PathEditingExitTrigger { Escape, EmptyPrimaryClick, OtherShapePrimaryClick, EditedPathPrimaryClick }
public static class PathEditingExitPolicy
{
    public static bool ShouldExit(PathEditingExitTrigger trigger, bool isPathCreationActive) =>
        !isPathCreationActive && trigger is PathEditingExitTrigger.Escape or
            PathEditingExitTrigger.EmptyPrimaryClick or PathEditingExitTrigger.OtherShapePrimaryClick;
}
public static class BezierControlVisualMetrics
{
    public const double ScreenHitRadius = EditingInteractionMetrics.ScreenHitTolerancePx;
    public static double ScreenDiameter(BezierControlVisualState state) => state switch
    { BezierControlVisualState.Normal => 9, BezierControlVisualState.Hover => 10, BezierControlVisualState.Active => 11, _ => throw new ArgumentOutOfRangeException(nameof(state)) };
}

public sealed class PathSegmentEditingInteraction
{
    private readonly ITypedPathShape _path;
    private readonly LineAngularConstraintPreferences _preferences;
    private Point _pointerStart;
    private Point _controlStart;
    private Guid? _dragSegmentId;
    private BezierControlKind? _dragControl;
    private (Guid SegmentId, BezierControlKind Kind, Point Point)? _oppositeSnapshot;
    private Point _anchorSnapshot;
    public Guid? SelectedSegmentId { get; private set; }
    public bool IsDragging => _dragSegmentId.HasValue;
    public TransformationFeedback? AngleFeedback { get; private set; }
    public PathSegmentEditingInteraction(ITypedPathShape path, LineAngularConstraintPreferences preferences)
    { _path = path; _preferences = preferences; }
    public IPathSegment? SelectedSegment => SelectedSegmentId is { } id ? _path.Segments.FirstOrDefault(s => s.Id == id) : null;
    public void Select(Guid? segmentId)
    {
        if (segmentId.HasValue && !_path.Segments.Any(s => s.Id == segmentId)) throw new ArgumentException("Segment étranger.", nameof(segmentId));
        SelectedSegmentId = segmentId;
    }
    public void ConvertSelectedToBezier()
    {
        if (SelectedSegment is not PathLineSegment line) return;
        var p0 = _path.Nodes.First(n => n.Id == line.StartNodeId).Position;
        var p1 = _path.Nodes.First(n => n.Id == line.EndNodeId).Position;
        _path.SetSegmentCubicBezier(line.Id, Lerp(p0, p1, 1d / 3), Lerp(p0, p1, 2d / 3));
    }
    public void ConvertSelectedToLine() { if (SelectedSegmentId is { } id) _path.SetSegmentLine(id); }
    public void BeginControlDrag(BezierControlKind control, Point pointer)
    {
        pointer=AffineGeometry.ToNative(_path,pointer);
        if (SelectedSegment is not PathCubicBezierSegment cubic) throw new InvalidOperationException("Aucune Bézier sélectionnée.");
        _dragSegmentId = cubic.Id; _dragControl = control; _pointerStart = pointer;
        _controlStart = control == BezierControlKind.Control1 ? cubic.Control1 : cubic.Control2;
        var nodeId = control == BezierControlKind.Control1 ? cubic.StartNodeId : cubic.EndNodeId;
        _anchorSnapshot = _path.Nodes.First(n => n.Id == nodeId).Position;
        _oppositeSnapshot = OppositeHandle(nodeId, cubic.Id, control);
    }
    public bool ApplyControlDrag(Point pointer, bool shift)
    {
        pointer=AffineGeometry.ToNative(_path,pointer);
        if (!ShapeEditPolicy.CanEdit(null, _path, ShapeEditingLocks.Geometry | ShapeEditingLocks.Dimensions | ShapeEditingLocks.Position)) return false;
        if (_dragSegmentId is not { } id || _dragControl is not { } control) return false;
        var cubic = (PathCubicBezierSegment)_path.Segments.First(s => s.Id == id);
        if (pointer.Equals(_pointerStart))
        {
            // A zero delta restores the recorded controls, without angular snapping
            // or recomputing the opposite handle through length/normalization.
            var current = control == BezierControlKind.Control1 ? cubic.Control1 : cubic.Control2;
            if (!current.Equals(_controlStart)) _path.SetBezierControl(id, (int)control, _controlStart);
            if (_oppositeSnapshot is { } original)
            {
                var oppositeSegment = (PathCubicBezierSegment)_path.Segments.First(s => s.Id == original.SegmentId);
                var point = original.Kind == BezierControlKind.Control1 ? oppositeSegment.Control1 : oppositeSegment.Control2;
                if (!point.Equals(original.Point)) _path.SetBezierControl(original.SegmentId, (int)original.Kind, original.Point);
            }
            AngleFeedback = null;
            return false;
        }
        var target = new Point(_controlStart.X + (pointer.X - _pointerStart.X), _controlStart.Y + (pointer.Y - _pointerStart.Y));
        var constrained = LineAngularConstraint.Apply(_anchorSnapshot, target, shift, _preferences);
        target = constrained.Target;
        AngleFeedback = TransformationFeedback.Direction(AffineGeometry.ToWorld(_path, _anchorSnapshot),
            AffineGeometry.ToWorld(_path, target), constrained.IsConstrained);
        _path.SetBezierControl(id, (int)control, target);
        var nodeId = control == BezierControlKind.Control1 ? cubic.StartNodeId : cubic.EndNodeId;
        var nodeType = _path.Nodes.First(n => n.Id == nodeId).NodeType;
        if (nodeType != BezierNodeType.Angle && _oppositeSnapshot is { } opposite)
        {
            var originalLength = opposite.Point.DistanceTo(_anchorSnapshot);
            var length = nodeType == BezierNodeType.Symmetric ? target.DistanceTo(_anchorSnapshot) : originalLength;
            var propagated = Opposite(_anchorSnapshot, target, length, opposite.Point);
            _path.SetBezierControl(opposite.SegmentId, (int)opposite.Kind, propagated);
        }
        // Even a sub-micron edit is visible at high zoom and must enter Undo history.
        return !target.Equals(_controlStart);
    }
    public void EndControlDrag() { _dragSegmentId = null; _dragControl = null; _oppositeSnapshot = null; AngleFeedback = null; }
    public void SetNodeType(Guid nodeId, BezierNodeType nodeType)
    {
        var node = _path.Nodes.FirstOrDefault(n => n.Id == nodeId) ?? throw new ArgumentException("Nœud étranger.", nameof(nodeId));
        _path.SetNodeType(new[] { nodeId }, nodeType);
        if (nodeType == BezierNodeType.Angle) return;
        var handles = Handles(nodeId).ToArray();
        if (handles.Length < 2) return; // extrémité ouverte : aucune poignée fictive
        var reference = handles.FirstOrDefault(h => h.Kind == BezierControlKind.Control1);
        var other = handles.First(h => h.SegmentId != reference.SegmentId || h.Kind != reference.Kind);
        var length = nodeType == BezierNodeType.Symmetric ? reference.Point.DistanceTo(node.Position) : other.Point.DistanceTo(node.Position);
        _path.SetBezierControl(other.SegmentId, (int)other.Kind, Opposite(node.Position, reference.Point, length, other.Point));
    }
    private (Guid SegmentId, BezierControlKind Kind, Point Point)? OppositeHandle(Guid nodeId, Guid segmentId, BezierControlKind kind) =>
        Handles(nodeId).FirstOrDefault(handle => handle.SegmentId != segmentId || handle.Kind != kind) is var value && value.SegmentId != Guid.Empty ? value : null;
    private IEnumerable<(Guid SegmentId, BezierControlKind Kind, Point Point)> Handles(Guid nodeId)
    {
        foreach (var segment in _path.Segments.OfType<PathCubicBezierSegment>())
        {
            if (segment.StartNodeId == nodeId) yield return (segment.Id, BezierControlKind.Control1, segment.Control1);
            if (segment.EndNodeId == nodeId) yield return (segment.Id, BezierControlKind.Control2, segment.Control2);
        }
    }
    private static Point Opposite(Point anchor, Point moved, double length, Point fallback)
    {
        var dx = moved.X - anchor.X; var dy = moved.Y - anchor.Y; var magnitude = Math.Sqrt(dx * dx + dy * dy);
        if (magnitude <= GeometryConstants.Tolerance)
        {
            dx = anchor.X - fallback.X; dy = anchor.Y - fallback.Y; magnitude = Math.Sqrt(dx * dx + dy * dy);
            if (magnitude <= GeometryConstants.Tolerance) { dx = 1; dy = 0; magnitude = 1; }
        }
        return new Point(anchor.X - dx / magnitude * length, anchor.Y - dy / magnitude * length);
    }
    private static Point Lerp(Point a, Point b, double t) => new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);
}
public static class PathNodeVisualMetrics
{
    public static double ScreenDiameter(PathNodeVisualState state) => state switch
    {
        PathNodeVisualState.Normal => 8,
        PathNodeVisualState.FreeEndpoint => 9,
        PathNodeVisualState.Hover or PathNodeVisualState.ClosureTarget or PathNodeVisualState.Selected => 10,
        PathNodeVisualState.Active => 11,
        _ => throw new ArgumentOutOfRangeException(nameof(state))
    };
}

public static class PathNodeVisualStateResolver
{
    public static PathNodeVisualState Resolve(ITypedPathShape path, int nodeIndex,
        bool selected = false, bool active = false, bool hovered = false, bool closureTarget = false)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (nodeIndex < 0 || nodeIndex >= path.Nodes.Count) throw new ArgumentOutOfRangeException(nameof(nodeIndex));
        if (active) return PathNodeVisualState.Active;
        if (selected) return PathNodeVisualState.Selected;
        if (closureTarget) return PathNodeVisualState.ClosureTarget;
        if (hovered) return PathNodeVisualState.Hover;
        return !path.IsClosed && (nodeIndex == 0 || nodeIndex == path.Nodes.Count - 1)
            ? PathNodeVisualState.FreeEndpoint
            : PathNodeVisualState.Normal;
    }
}

public readonly record struct PathNodeContextActions(bool CanDeleteNodes, string ToggleClosedLabel,
    bool CanContinuePath = false, bool CanRoundCorners = false, bool CanSetNodeType = false)
{
    public static PathNodeContextActions For(ITypedPathShape path, int selectedNodeCount, Guid? contextNodeId = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        var endpoint = contextNodeId.HasValue && !path.IsClosed &&
            (contextNodeId == path.Nodes[0].Id || contextNodeId == path.Nodes[^1].Id);
        var round = contextNodeId.HasValue && (path.IsClosed ||
            (contextNodeId != path.Nodes[0].Id && contextNodeId != path.Nodes[^1].Id));
        return new(selectedNodeCount == 1, path.IsClosed ? "Ouvrir le tracé" : "Fermer le tracé", endpoint, round,
            selectedNodeCount > 0);
    }
}

public static class PathClosurePolicy
{
    public static void SetClosed(ITypedPathShape path, bool closed)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (path.IsClosed == closed) return;
        var nodes = path.Nodes.ToArray();
        var ids = nodes.Select(node => node.Id).ToArray();
        var positions = nodes.Select(node => node.Position).ToArray();
        if (closed) path.ClosePath(); else path.OpenPath();
        if (path.Nodes.Count != nodes.Length || !path.Nodes.SequenceEqual(nodes) ||
            !path.Nodes.Select(node => node.Id).SequenceEqual(ids) ||
            !path.Nodes.Select(node => node.Position).SequenceEqual(positions))
            throw new InvalidOperationException("Ouvrir/fermer un Path ne doit jamais modifier ses nœuds.");
        var expectedSegments = closed ? nodes.Length : nodes.Length - 1;
        if (path.Segments.Count != expectedSegments)
            throw new InvalidOperationException("Le nombre de segments du Path est incohérent après ouverture/fermeture.");
    }
}

public static class PathNodeDeletionPolicy
{
    public static bool DeleteSelected(PathNodeEditingInteraction editor)
    {
        ArgumentNullException.ThrowIfNull(editor);
        return editor.SelectedNodeIds.Count > 0 && editor.DeleteSelected();
    }
}

public static class PathDirectInsertionPolicy
{
    public static bool ShouldInsert(IPathSegment segment, int clickCount) =>
        segment is PathLineSegment or PathCubicBezierSegment && clickCount >= 2;
}

public static class PathSegmentInteractionGeometry
{
    public static Point ClosestPoint(IPathSegment segment, Point start, Point end, Point candidate)
    {
        ArgumentNullException.ThrowIfNull(segment);
        if (segment is PathCubicBezierSegment cubic)
        {
            var parameter = CubicBezierGeometry.FindClosestParameter(
                start, cubic.Control1, cubic.Control2, end, candidate);
            return CubicBezierGeometry.Evaluate(start, cubic.Control1, cubic.Control2, end, parameter);
        }
        return PathNodeEditingInteraction.Project(candidate, start, end);
    }

    public static double Distance(IPathSegment segment, Point start, Point end, Point candidate) =>
        candidate.DistanceTo(ClosestPoint(segment, start, end, candidate));
}

public readonly record struct PathCornerWheelResult(bool Applied, double Radius, double Step, CornerProfile Profile);
public static class PathCornerRadiusPolicy
{
    public static bool IsRoundable(ITypedPathShape path, int index) => path.IsClosed || index > 0 && index < path.Nodes.Count - 1;

    public static double MaximumRadius(ITypedPathShape path, int index)
    {
        if (!IsRoundable(path, index)) return 0;
        var count = path.Nodes.Count; var current = path.Nodes[index].Position;
        var previous = path.Nodes[(index - 1 + count) % count].Position;
        var next = path.Nodes[(index + 1) % count].Position;
        var a = new Point(previous.X - current.X, previous.Y - current.Y);
        var b = new Point(next.X - current.X, next.Y - current.Y);
        var la = Math.Sqrt(a.X * a.X + a.Y * a.Y); var lb = Math.Sqrt(b.X * b.X + b.Y * b.Y);
        if (la <= GeometryConstants.Tolerance || lb <= GeometryConstants.Tolerance) return 0;
        var half = Math.Acos(Math.Clamp((a.X * b.X + a.Y * b.Y) / (la * lb), -1, 1)) / 2;
        var maximum = Math.Min(la, lb) / 2 * Math.Tan(half);
        return double.IsFinite(maximum) && maximum > 0 ? maximum : 0;
    }

    public static PathCornerWheelResult ApplyWheel(PathNodeEditingInteraction editor, Guid hoveredNodeId,
        double wheelDelta, bool shift, bool commandModifier)
    {
        ArgumentNullException.ThrowIfNull(editor);
        if (wheelDelta == 0 || !editor.SelectedNodeIds.Contains(hoveredNodeId)) return default;
        var hoveredIndex = editor.Path.Nodes.ToList().FindIndex(node => node.Id == hoveredNodeId);
        if (hoveredIndex < 0 || !IsRoundable(editor.Path, hoveredIndex)) return default;
        var step = commandModifier ? 0.01 : shift ? 1.0 : 0.1;
        var direction = Math.Sign(wheelDelta);
        var changed = false;
        foreach (var id in editor.SelectedNodeIds.ToArray())
        {
            var index = editor.Path.Nodes.ToList().FindIndex(node => node.Id == id);
            if (index < 0 || !IsRoundable(editor.Path, index)) continue;
            var node = editor.Path.Nodes[index];
            var maximum = MaximumRadius(editor.Path, index);
            if (maximum <= GeometryConstants.Tolerance) continue;
            var signed = node.CornerProfile == CornerProfile.InvertedRounded ? -node.CornerRadius : node.CornerRadius;
            var next = Math.Clamp(signed + direction * step, -maximum, maximum);
            var profile = next > GeometryConstants.Tolerance ? CornerProfile.Rounded :
                next < -GeometryConstants.Tolerance ? CornerProfile.InvertedRounded : CornerProfile.Sharp;
            var radius = Math.Abs(next);
            changed |= Math.Abs(radius - node.CornerRadius) > GeometryConstants.Tolerance || profile != node.CornerProfile;
            node.CornerRadius = radius; node.CornerProfile = profile;
        }
        var hovered = editor.Path.Nodes[hoveredIndex];
        return new(changed, hovered.CornerRadius, step, hovered.CornerProfile);
    }
}

public sealed class PathCreationInteraction
{
    private readonly LineAngularConstraintPreferences _preferences;
    private readonly List<PathNode> _nodes = new();
    private readonly List<IPathSegment> _segments = new();
    private Point? _gestureStart;
    private Point? _gestureCurrent;
    private Point? _pendingOutgoingControl;
    public IReadOnlyList<Point> Points => _nodes.Select(node => node.Position).ToArray();
    public IReadOnlyList<PathNode> Nodes => _nodes;
    public IReadOnlyList<IPathSegment> Segments => _segments;
    public Point? PreviewPoint { get; private set; }
    public bool IsGestureActive => _gestureStart.HasValue;
    public bool HasValidPath => _nodes.Count >= 2;
    public TransformationFeedback? AngleFeedback { get; private set; }

    public PathCreationInteraction(LineAngularConstraintPreferences preferences) =>
        _preferences = preferences ?? throw new ArgumentNullException(nameof(preferences));

    public Point UpdatePreview(Point candidate, bool shift, bool preservePosition = false)
    {
        if (_gestureStart.HasValue)
        {
            _gestureCurrent = Constrain(_gestureStart.Value, candidate, shift);
            return _gestureCurrent.Value;
        }
        PreviewPoint = _nodes.Count == 0 || preservePosition ? candidate : Constrain(_nodes[^1].Position, candidate, shift);
        return PreviewPoint.Value;
    }

    // A caller with an exact geometric snap may preserve the anchor; free Path creation keeps its existing constraints.
    public Point BeginGesture(Point candidate, bool shift, bool preservePosition = false)
    {
        var point = _nodes.Count == 0 || preservePosition ? candidate : Constrain(_nodes[^1].Position, candidate, shift);
        _gestureStart = point;
        _gestureCurrent = point;
        PreviewPoint = point;
        return point;
    }

    public bool CommitGesture(double dragThresholdMm)
    {
        if (!_gestureStart.HasValue || !_gestureCurrent.HasValue) return false;
        if (!double.IsFinite(dragThresholdMm) || dragThresholdMm < 0) throw new ArgumentOutOfRangeException(nameof(dragThresholdMm));
        var point = _gestureStart.Value;
        var delta = new Point(_gestureCurrent.Value.X - point.X, _gestureCurrent.Value.Y - point.Y);
        var dragged = point.DistanceTo(_gestureCurrent.Value) >= dragThresholdMm;
        if (_nodes.Count > 0 && _nodes[^1].Position.DistanceTo(point) <= GeometryConstants.Tolerance)
        {
            CancelGesture();
            return false;
        }
        var node = new PathNode(point, nodeType: dragged ? BezierNodeType.Smooth : BezierNodeType.Angle);
        if (_nodes.Count > 0)
        {
            var previous = _nodes[^1];
            if (dragged)
            {
                var c1 = _pendingOutgoingControl ?? previous.Position;
                var c2 = new Point(point.X - delta.X, point.Y - delta.Y);
                _segments.Add(new PathCubicBezierSegment(Guid.NewGuid(), previous.Id, node.Id, c1, c2));
            }
            else _segments.Add(new PathLineSegment(Guid.NewGuid(), previous.Id, node.Id));
        }
        _nodes.Add(node);
        _pendingOutgoingControl = dragged ? new Point(point.X + delta.X, point.Y + delta.Y) : null;
        CancelGesture();
        PreviewPoint = point;
        return true;
    }

    public void CancelGesture()
    {
        _gestureStart = null;
        _gestureCurrent = null;
        AngleFeedback = null;
    }

    public (Point Anchor, Point Control)? ActiveTangent => _gestureStart.HasValue && _gestureCurrent.HasValue
        ? (_gestureStart.Value, _gestureCurrent.Value) : null;
    public IReadOnlyList<Point> PreviewSegmentPoints()
    {
        if (_nodes.Count == 0 || !_gestureStart.HasValue || !_gestureCurrent.HasValue) return Array.Empty<Point>();
        var end = _gestureStart.Value;
        var delta = new Point(_gestureCurrent.Value.X - end.X, _gestureCurrent.Value.Y - end.Y);
        var start = _nodes[^1].Position;
        return CubicBezierGeometry.Tessellate(start, _pendingOutgoingControl ?? start,
            new Point(end.X - delta.X, end.Y - delta.Y), end);
    }

    public Point AddPoint(Point candidate, bool shift)
    {
        var point = BeginGesture(candidate, shift);
        CommitGesture(GeometryConstants.Tolerance);
        return point;
    }

    public ITypedPathShape? Build(bool close)
    {
        if (!HasValidPath) return null;
        var path = new PathShape(_nodes.Select(node => new PathNode(node.Position, node.Id, node.CornerRadius,
            node.CornerProfile, node.NodeType)), _segments, close, new StrokeStyle());
        return path;
    }

    private Point Constrain(Point anchor, Point candidate, bool shift)
    {
        var result = LineAngularConstraint.Apply(
            new Point(anchor.X, anchor.Y), new Point(candidate.X, candidate.Y), shift, _preferences);
        AngleFeedback = TransformationFeedback.Direction(anchor, result.Target, result.IsConstrained);
        return new Point(result.Target.X, result.Target.Y);
    }
}

public static class PathCreationFinalization
{
    public static ITypedPathShape? Commit(PathCreationInteraction creation, bool close, Action<IShape> addToDocument)
    {
        ArgumentNullException.ThrowIfNull(creation);
        ArgumentNullException.ThrowIfNull(addToDocument);
        var path = creation.Build(close);
        if (path == null) return null;
        if (path.Nodes.Count < 2 || path.Segments.Count < 1)
            throw new InvalidOperationException("Un Path finalisé doit contenir au moins deux nœuds et un segment.");
        addToDocument((IShape)path);
        return path;
    }
}

public sealed class PathExtensionInteraction
{
    public TransformationFeedback? AngleFeedback { get; private set; }
    private readonly ITypedPathShape _path;
    private readonly LineAngularConstraintPreferences _preferences;
    public bool FromStart { get; }
    public ITypedPathShape Path => _path;
    private Point NativeAnchor => FromStart ? _path.Nodes[0].Position : _path.Nodes[^1].Position;
    public Point Anchor => AffineGeometry.ToWorld(_path, NativeAnchor);
    public Point OppositeEndpoint => AffineGeometry.ToWorld(_path,
        FromStart ? _path.Nodes[^1].Position : _path.Nodes[0].Position);
    public Guid OppositeEndpointNodeId => FromStart ? _path.Nodes[^1].Id : _path.Nodes[0].Id;
    public Point? PreviewPoint { get; private set; }
    public int AddedNodeCount { get; private set; }

    public PathExtensionInteraction(ITypedPathShape path, Guid endpointNodeId,
        LineAngularConstraintPreferences preferences)
    {
        _path = path ?? throw new ArgumentNullException(nameof(path));
        _preferences = preferences ?? throw new ArgumentNullException(nameof(preferences));
        if (path.IsClosed) throw new InvalidOperationException("Il faut ouvrir le Path avant de le prolonger.");
        if (endpointNodeId == path.Nodes[0].Id) FromStart = true;
        else if (endpointNodeId == path.Nodes[^1].Id) FromStart = false;
        else throw new ArgumentException("Seule une extrémité libre peut prolonger le Path.", nameof(endpointNodeId));
    }

    public Point UpdatePreview(Point candidate, bool shift)
    {
        var constrained = LineAngularConstraint.Apply(Anchor, candidate, shift, _preferences);
        AngleFeedback = TransformationFeedback.Direction(Anchor, constrained.Target, constrained.IsConstrained);
        PreviewPoint = constrained.Target;
        return constrained.Target;
    }

    public PathNode AddNode(Point candidate, bool shift)
    {
        // Input, angular constraint and preview are documentary; only storage is native.
        var point = AffineGeometry.ToNative(_path, UpdatePreview(candidate, shift));
        if (NativeAnchor.DistanceTo(point) <= GeometryConstants.Tolerance)
            throw new ArgumentException("Le nouveau nœud doit être distinct de l'extrémité active.", nameof(candidate));
        var node = FromStart ? _path.PrependNode(point) : _path.AppendNode(point);
        AddedNodeCount++;
        PreviewPoint = AffineGeometry.ToWorld(_path, node.Position);
        return node;
    }

    public void CloseToOppositeEndpoint() => PathClosurePolicy.SetClosed(_path, true);
}

public sealed class PathNodeEditingInteraction
{
    private readonly ITypedPathShape _path;
    private readonly LineAngularConstraintPreferences _preferences;
    private readonly HashSet<Guid> _selection = new();
    private readonly HashSet<Guid> _nodeMembership = new();
    private long _nodeMembershipRevision = -1;
    private Guid? _primaryNodeId;
    private Dictionary<Guid, Point>? _dragSnapshot;
    private sealed record DragNode(PathNode Node, Point Start, ITypedPathShape Contour, int LocalIndex, int FlatIndex);
    private DragNode[] _dragNodes = Array.Empty<DragNode>();
    private PathNode? _dragAdjacent;
    private int _dragNodeCount;
    private SnapAnchor[] _stationaryAnchors = Array.Empty<SnapAnchor>();
    private BoundsIndex<(SnapAnchor Anchor,int Order,ShapeBounds Bounds)>? _stationaryIndex;
    private HashSet<Guid>? _stationaryExcluded;
    private DocumentAffine _stationaryMatrix;
    private Guid _stationaryOwner;
    private IReadOnlyList<SmartGuideLine> _externalSnapLines = Array.Empty<SmartGuideLine>();
    private bool _localGuideReferences;
    internal IReadOnlyList<Point> FrozenAlignmentPoints => _dragAlignmentPoints;
    private Point[]? _frozenProjectionPoints;
    private PathNode[] _projectionMovingNodes=Array.Empty<PathNode>();
    internal IReadOnlyList<Point> FrozenProjectionPoints => _frozenProjectionPoints??_dragAlignmentPoints;
    internal IReadOnlyList<PathNode> ProjectionMovingNodes => _projectionMovingNodes;
    internal bool HasAdditionalProjectionNodes {get;private set;}
    internal IEnumerable<PathNode> DragNodes => _dragNodes.Select(n=>n.Node);
    internal SnapAnchor[] StationaryAnchors(Guid owner,IReadOnlySet<Guid> moving)
    {
        var matrix=AffineGeometry.EffectiveTransform(_path);
        if (_stationaryIndex != null && _stationaryOwner==owner && _stationaryMatrix==matrix && _stationaryExcluded!.SetEquals(moving)) return _stationaryAnchors;
        using var timing=InteractionPerformance.Measure("PathEditing.SnapIndex.Build");
        _stationaryAnchors=_path.Nodes.Where(n=>!moving.Contains(n.Id)).Select(n=>new SnapAnchor(matrix.Apply(n.Position),SnapAnchorKind.PathNode,owner,n.Id)).ToArray();
        _projectionMovingNodes=_path.Nodes.Where(n=>moving.Contains(n.Id)).ToArray();
        HasAdditionalProjectionNodes=!moving.SetEquals(_selection);
        _frozenProjectionPoints=_stationaryAnchors.Select(a=>a.Position).Concat(DragAlignmentCenter is { } center?new[]{center}:Array.Empty<Point>()).ToArray();
        _stationaryIndex=new(_stationaryAnchors.Select((a,i)=>(Anchor:a,Order:i,Bounds:new ShapeBounds(a.Position.X,a.Position.Y,a.Position.X,a.Position.Y))),a=>a.Bounds);
        _stationaryExcluded=moving.ToHashSet();_stationaryOwner=owner;_stationaryMatrix=matrix;
        return _stationaryAnchors;
    }
    internal IEnumerable<SnapAnchor> StationaryAnchorsNear(Point point,double tolerance,Guid owner,IReadOnlySet<Guid> moving)
    {
        _=StationaryAnchors(owner,moving);
        var vertical=new ShapeBounds(point.X-tolerance,double.NegativeInfinity,point.X+tolerance,double.PositiveInfinity);
        var horizontal=new ShapeBounds(double.NegativeInfinity,point.Y-tolerance,double.PositiveInfinity,point.Y+tolerance);
        return _stationaryIndex!.Query(vertical).Concat(_stationaryIndex.Query(horizontal)).DistinctBy(a=>a.Order).OrderBy(a=>a.Order).Select(a=>a.Anchor);
    }
    internal void SetLocalGuideReferences(IReadOnlyList<SmartGuideLine> external,Point point,double tolerance,Guid owner,IReadOnlySet<Guid> moving)
    {
        _externalSnapLines=external;_localGuideReferences=true;
        SetLocalGuideLines(point,tolerance,owner,moving);
    }
    private void SetLocalGuideLines(Point point,double tolerance,Guid owner,IReadOnlySet<Guid> moving)
    {
        var own=SmartGuideService.ReferenceAlignmentLines(Array.Empty<(ShapeBounds,Guid)>(),StationaryAnchorsNear(point,tolerance,owner,moving));
        DragSmartGuideLines=_externalSnapLines.Concat(own).DistinctBy(l=>(l.Axis,l.PositionMm)).ToArray();
    }
    internal void RefreshLocalGuideFeedback(double tolerance)
    {
        if (!_localGuideReferences || PrimaryDragNodeId is not { } primary) return;
        var node=_dragNodes.First(n=>n.Node.Id==primary).Node;
        SetLocalGuideLines(AffineGeometry.ToWorld(_path,node.Position),tolerance,_stationaryOwner,_stationaryExcluded!);
    }
    private Point _pointerStart;

    public ITypedPathShape Path => _path;
    public IReadOnlySet<Guid> SelectedNodeIds => _selection;
    public bool IsDragging => _dragSnapshot != null;
    public TransformationFeedback? AngleFeedback { get; private set; }
    public Point? DragAlignmentCenter { get; private set; }
    private IReadOnlyList<SmartGuideLine>? _dragAlignmentLines;
    private Point[] _dragAlignmentPoints = Array.Empty<Point>();
    private SmartGuideService.PointAlignmentQuery? _dragAlignmentQuery;
    public IReadOnlyList<SmartGuideLine> DragAlignmentLines => _dragAlignmentLines ??= SmartGuideService.PointAlignmentLines(_dragAlignmentPoints);
    private readonly HashSet<SmartGuideLine> _dragAlignmentLineSet = new();
    internal bool IsDragAlignmentLine(SmartGuideLine line)
    {
        // Target metadata must not change the established geometric identity
        // used for projection/clipping and the frozen virtual-centre guide.
        var geometry = line with { ReferenceAnchor = null };
        if(DragAlignmentCenter is { } center && (line.Axis==SmartGuideAxis.Vertical&&line.PositionMm==center.X ||
            line.Axis==SmartGuideAxis.Horizontal&&line.PositionMm==center.Y)) return true;
        return _dragAlignmentLineSet.Contains(geometry) || (_dragAlignmentLines?.Contains(geometry) ?? false);
    }

    internal IReadOnlyList<SmartGuideLine> AlignmentLinesNear(Point point, double tolerance)
    {
        var lines = _dragAlignmentLines ?? (_dragAlignmentQuery ??= new(_dragAlignmentPoints)).Near(point, tolerance);
        _dragAlignmentLineSet.UnionWith(lines);
        return lines;
    }
    internal void BeginAlignmentFeedback() => _dragAlignmentLineSet.Clear();
    internal IReadOnlyList<SmartGuideLine> AlignmentLinesNear(Point[] moving,double tolerance)
    {
        // Interactive feedback is bounded even on small reference sets. The
        // exhaustive compatibility API is never a source of interactive lines.
        var lines=(_dragAlignmentQuery??=new(_dragAlignmentPoints)).NearMany(moving,tolerance,bounded:true,includeAxes:DragSmartGuideLines==null);
        _dragAlignmentLineSet.UnionWith(lines);return lines;
    }
    public IReadOnlyList<SmartGuideLine>? DragSmartGuideLines { get; private set; }
    public IReadOnlyList<SnapAnchor> SnapReferenceTargets { get; private set; } = Array.Empty<SnapAnchor>();
    public Guid? PrimaryDragNodeId { get; private set; }

    public PathNodeEditingInteraction(ITypedPathShape path, LineAngularConstraintPreferences preferences)
    {
        _path = path ?? throw new ArgumentNullException(nameof(path));
        _preferences = preferences ?? throw new ArgumentNullException(nameof(preferences));
    }

    public void Select(Guid nodeId, bool additive)
    {
        var revision=_path switch {PathShape p=>p.GeometryRevision,CompoundPathShape p=>p.GeometryRevision,_=>-1};
        bool valid;
        if(additive && revision>=0)
        {
            if(_nodeMembershipRevision!=revision)
            {
                using var timing=InteractionPerformance.Measure("PathEditing.NodeMembership.Build");
                _nodeMembership.Clear();foreach(var node in _path.Nodes)_nodeMembership.Add(node.Id);
                _nodeMembershipRevision=revision;
            }
            valid=_nodeMembership.Contains(nodeId);
        }
        else valid=_path.Nodes.Any(node=>node.Id==nodeId);
        if (!valid) throw new ArgumentException("Nœud étranger au Path.", nameof(nodeId));
        if (!additive) _selection.Clear();
        if (additive && _selection.Contains(nodeId)) _selection.Remove(nodeId);
        else { _selection.Add(nodeId); _primaryNodeId = nodeId; }
        if (_selection.Count == 0) _primaryNodeId = null;
    }
    public void ClearSelection() { _selection.Clear(); _primaryNodeId = null; }
    internal void ReplaceSelection(IEnumerable<Guid> ids)
    {
        var valid = _path.Nodes.Select(n => n.Id).ToHashSet();
        _selection.Clear();
        foreach (var id in ids) if (valid.Contains(id)) _selection.Add(id);
        _primaryNodeId = _selection.Count == 0 ? null : _selection.First();
    }

    internal Point DragCandidate(Point pointer)
    {
        var native = AffineGeometry.ToNative(_path, pointer);
        var start = _dragSnapshot![PrimaryDragNodeId!.Value];
        return AffineGeometry.ToWorld(_path, new Point(start.X + (native.X - _pointerStart.X), start.Y + (native.Y - _pointerStart.Y)));
    }
    internal void SetDragSmartGuideLines(IReadOnlyList<SmartGuideLine> lines) => DragSmartGuideLines = lines;

    public void BeginDrag(Point pointer, IReadOnlyList<SmartGuideLine>? smartGuideLines = null)
    {
        using var timing=InteractionPerformance.Measure("PathEditing.BeginDrag");
        pointer=AffineGeometry.ToNative(_path,pointer);
        if (_selection.Count == 0) throw new InvalidOperationException("Aucun nœud sélectionné.");
        _pointerStart = pointer;
        _stationaryIndex=null;_stationaryExcluded=null;_localGuideReferences=false;
        _frozenProjectionPoints=null;_projectionMovingNodes=Array.Empty<PathNode>();HasAdditionalProjectionNodes=false;
        _dragSnapshot = _path.Nodes.Where(node => _selection.Contains(node.Id)).ToDictionary(node => node.Id, node => node.Position);
        PrimaryDragNodeId = _primaryNodeId is { } selected && _selection.Contains(selected) ? selected : _selection.First();
        var selectedNodes = new List<DragNode>(_selection.Count);
        var flat = 0;
        foreach (var contour in ContourGeometry.Contours(_path))
        for (var i = 0; i < contour.Nodes.Count; i++,flat++)
        {
            var node = contour.Nodes[i];
            if (_selection.Contains(node.Id)) selectedNodes.Add(new(node,node.Position,contour,i,flat));
        }
        _dragNodes = selectedNodes.ToArray(); _dragNodeCount = flat;
        var primaryIndex = _dragNodes.First(n => n.Node.Id == PrimaryDragNodeId).FlatIndex;
        _dragAdjacent = flat > 1 ? _path.Nodes[primaryIndex > 0 ? primaryIndex - 1 : 1] : null;
        DragSmartGuideLines = smartGuideLines?.ToArray();
        SnapReferenceTargets = Array.Empty<SnapAnchor>();
        var bounds = _path is CompoundPathShape
            ? AffineGeometry.PathBounds(_path, DocumentAffine.Identity)
            : PathRoundedGeometry.Bounds(_path);
        // Interaction geometry remains native; all published guide references are document coordinates.
        DragAlignmentCenter = AffineGeometry.ToWorld(_path, new Point(bounds.CenterX, bounds.CenterY));
        _dragAlignmentLines = null;
        _dragAlignmentQuery = null;
        _dragAlignmentPoints = _path.Nodes
            .Where(node => !_selection.Contains(node.Id)).Select(node => AffineGeometry.ToWorld(_path, node.Position))
            .Append(DragAlignmentCenter.Value).ToArray();
        _dragAlignmentLineSet.Clear();
    }

    public bool ApplyDrag(Point candidate, bool shift, IEnumerable<WorkspaceGuide>? guides,
        IEnumerable<Point>? snapNodes, double toleranceMm, bool snapSmartGuides = false,
        Func<Point, PointSnap>? resolvePosition = null, IEnumerable<SnapAnchor>? nodeReferences = null)
    {
        using var timing=InteractionPerformance.Measure("PathEditing.MoveNode");
        var matrix=AffineGeometry.EffectiveTransform(_path);
        SnapReferenceTargets = Array.Empty<SnapAnchor>();
        var usesSmartReferences=matrix.IsIdentity && snapSmartGuides && DragSmartGuideLines != null;
        var nodeAnchors = usesSmartReferences ? null : nodeReferences as SnapAnchor[] ?? nodeReferences?.ToArray();
        if (nodeAnchors != null) snapNodes = nodeAnchors.Select(a=>a.Position);
        if(!matrix.IsIdentity)
        {
            var inverse=matrix.Inverse(); candidate=inverse.Apply(candidate);
            if(snapNodes!=null)snapNodes=snapNodes.Select(inverse.Apply).ToArray();
            // Axis-aligned world guides are not axis-aligned in native space.
            guides=null; snapSmartGuides=false;
            toleranceMm*=inverse.MaxScale;
            if(resolvePosition is { } resolver)resolvePosition=p=> { var r=resolver(matrix.Apply(p)); return r with { Position=inverse.Apply(r.Position) }; };
        }
        if (!ShapeEditPolicy.CanEdit(null, Path, ShapeEditingLocks.Geometry | ShapeEditingLocks.Dimensions | ShapeEditingLocks.Position)) return false;
        if (_dragSnapshot == null) return false;
        var primaryId = _primaryNodeId is { } selected && _selection.Contains(selected) ? selected : _selection.First();
        var primaryStart = _dragSnapshot[primaryId];
        if (candidate.Equals(_pointerStart))
        {
            AngleFeedback = null;
            return ApplyNodeDragDelta(0, 0);
        }
        var target = new Point(primaryStart.X + (candidate.X - _pointerStart.X), primaryStart.Y + (candidate.Y - _pointerStart.Y));
        bool positionSnapped;
        if (resolvePosition != null)
        {
            var resolved = resolvePosition(target);
            if (resolved.ReferenceAnchor is { } anchor) SnapReferenceTargets = new[] { anchor };
            target = resolved.Position;
            positionSnapped = resolved.Kind != PointSnapKind.None;
        }
        else if (snapSmartGuides && DragSmartGuideLines is { } references)
        {
            var smart = new SmartGuideService().CalculatePointSnap(target, references, toleranceMm, guides ?? Array.Empty<WorkspaceGuide>());
            SnapReferenceTargets = smart.ReferenceTargets;
            positionSnapped = smart.SuggestedCorrectionX.HasValue || smart.SuggestedCorrectionY.HasValue;
            target = new Point(target.X + (smart.SuggestedCorrectionX ?? 0), target.Y + (smart.SuggestedCorrectionY ?? 0));
        }
        else
        {
            target = SnapPosition(target, guides, snapNodes, toleranceMm, out positionSnapped, out var snappedNode, out var snappedIndex);
            if (snappedNode is { } point)
                SnapReferenceTargets = new[] { nodeAnchors != null ? nodeAnchors[snappedIndex!.Value] :
                    new SnapAnchor(matrix.Apply(point),SnapAnchorKind.PathNode,Guid.Empty) };
        }
        AngleFeedback = null;
        if (_selection.Count == 1)
        {
            var adjacent = _dragAdjacent?.Position;
            if (adjacent is { } anchor)
            {
                // Exact positional snaps retain priority, except for the existing
                // explicit Shift constraint. Smart guides observe the final nodes.
                var constrained = LineAngularConstraint.Apply(anchor, target, shift, _preferences);
                var useAngle = shift || !positionSnapped;
                if (useAngle)
                {
                    if (!target.Equals(constrained.Target)) SnapReferenceTargets = Array.Empty<SnapAnchor>();
                    target = constrained.Target;
                }
                AngleFeedback = TransformationFeedback.Direction(matrix.Apply(anchor), matrix.Apply(target),
                    useAngle && constrained.IsConstrained);
            }
        }
        var dx = target.X - primaryStart.X;
        var dy = target.Y - primaryStart.Y;
        return ApplyNodeDragDelta(dx, dy);
    }

    private bool ApplyNodeDragDelta(double dx, double dy)
    {
        var changed = false;
        // Only selected nodes and their compatibility slots change. No repeated
        // compound materialization, id scan or complete Points rebuild per node.
        if (_path.Nodes.Count != _dragNodeCount || _dragNodes.Any(n => !ReferenceEquals(_path.Nodes[n.FlatIndex],n.Node)))
        { EndDrag(); return false; }
        foreach (var item in _dragNodes)
        {
            var node = item.Node;
            var position = new Point(dx == 0 ? item.Start.X : item.Start.X + dx,
                dy == 0 ? item.Start.Y : item.Start.Y + dy);
            if (!node.Position.Equals(position))
            {
                node.Position = position;
                item.Contour.Points[item.LocalIndex] = position;
                _path.Points[item.FlatIndex] = position;
            }
            changed |= !position.Equals(item.Start);
        }
        return changed;
    }

    public void EndDrag()
    {
        using var timing=InteractionPerformance.Measure("PathEditing.EndDrag");
        _dragSnapshot = null;
        _dragNodes = Array.Empty<DragNode>(); _dragAdjacent = null;
        _stationaryAnchors=Array.Empty<SnapAnchor>();_stationaryIndex=null;_stationaryExcluded=null;
        _frozenProjectionPoints=null;_projectionMovingNodes=Array.Empty<PathNode>();HasAdditionalProjectionNodes=false;
        _externalSnapLines=Array.Empty<SmartGuideLine>();_localGuideReferences=false;
        AngleFeedback = null;
        DragAlignmentCenter = null;
        _dragAlignmentLines = Array.Empty<SmartGuideLine>();
        _dragAlignmentPoints = Array.Empty<Point>();
        _dragAlignmentQuery = null;
        _dragAlignmentLineSet.Clear();
        DragSmartGuideLines = null; PrimaryDragNodeId = null;
        SnapReferenceTargets = Array.Empty<SnapAnchor>();
    }
    public bool DeleteSelected()
        => DeleteSelectedWithResult().Removed;

    public PathNodeRemovalResult DeleteSelectedWithResult()
    {
        if (_selection.Count == 0) return new(false, PathNodeRemovalFailure.InvalidSelection);
        var removedId = _primaryNodeId ?? _selection.First(); var index = _path.Nodes.ToList().FindIndex(node => node.Id == removedId);
        if (index < 0) return new(false, PathNodeRemovalFailure.InvalidSelection);
        var neighborId = index > 0 ? _path.Nodes[index - 1].Id : _path.Nodes.Count > 1 ? _path.Nodes[1].Id : (Guid?)null;
        var result = _path.RemoveNodesWithResult(_selection);
        if (!result.Removed) return result;
        _selection.Clear();
        if (neighborId is { } neighbor && _path.Nodes.Any(node => node.Id == neighbor))
        { _selection.Add(neighbor); _primaryNodeId = neighbor; }
        else _primaryNodeId = null;
        return result;
    }

    public PathNode InsertNode(Guid segmentId, Point candidate)
    {
        var node = _path.InsertNode(segmentId, AffineGeometry.ToNative(_path, candidate));
        _selection.Clear(); _selection.Add(node.Id); _primaryNodeId = node.Id;
        return node;
    }

    public PathNode InsertNode(Guid segmentId, double parameter)
    {
        var node = _path.InsertNode(segmentId, parameter);
        _selection.Clear(); _selection.Add(node.Id); _primaryNodeId = node.Id;
        return node;
    }

    public void ToggleClosed() => PathClosurePolicy.SetClosed(_path, !_path.IsClosed);

    private static Point SnapPosition(Point point, IEnumerable<WorkspaceGuide>? guides,
        IEnumerable<Point>? nodes, double tolerance, out bool snapped, out Point? snappedNode, out int? snappedIndex)
    {
        snapped = false;
        snappedNode = null;
        snappedIndex = null;
        var x = point.X; var y = point.Y;
        foreach (var guide in guides ?? Array.Empty<WorkspaceGuide>())
        {
            if (!guide.IsVisible) continue;
            if (guide.Orientation == GuideOrientation.Vertical && Math.Abs(x - guide.PositionMm) <= tolerance)
            { x = guide.PositionMm; snapped = true; }
            if (guide.Orientation == GuideOrientation.Horizontal && Math.Abs(y - guide.PositionMm) <= tolerance)
            { y = guide.PositionMm; snapped = true; }
        }
        Point? nearest = null; var distance = double.PositiveInfinity; var index = 0; var nearestIndex = 0;
        foreach (var node in nodes ?? Array.Empty<Point>())
        {
            var candidateDistance = node.DistanceTo(point);
            if (candidateDistance < distance) { distance = candidateDistance; nearest = node; nearestIndex = index; }
            index++;
        }
        if (nearest is { } found && distance <= tolerance) { snapped = true; snappedNode = found; snappedIndex = nearestIndex; return found; }
        return new Point(x, y);
    }

    public static Point Project(Point point, Point start, Point end)
    {
        var dx = end.X - start.X; var dy = end.Y - start.Y;
        var lengthSquared = dx * dx + dy * dy;
        if (lengthSquared == 0) return start;
        var t = Math.Clamp(((point.X - start.X) * dx + (point.Y - start.Y) * dy) / lengthSquared, 0, 1);
        return new Point(start.X + t * dx, start.Y + t * dy);
    }
}
