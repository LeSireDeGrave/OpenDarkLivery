// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Clipper2Lib;

namespace OpenDarkLivery.Candidate.Core;

public sealed record SymmetryResult(IShape Shape, string Message);

/// <summary>Build a detached editable result; never changes the half or a document.</summary>
public static class SymmetryGeometry
{
    public const double AxisToleranceMm = .000001;
    public static SymmetryResult Calculate(ITypedPathShape half, ReflectionAxis axis, CancellationToken token = default)
    {
        axis.SignedDistance(default);
        if(half.VisualStyle.StainedGlass!=null)throw new ContourToolException("Le Mode Vitrail doit être développé en chemins avant la construction symétrique. Cette conversion sera proposée ultérieurement.");
        token.ThrowIfCancellationRequested();
        var original = (IShape)half;
        var coordinates = half.Nodes.Select(n => n.Position).Concat(half.Segments.OfType<PathCubicBezierSegment>().SelectMany(c => new[] { c.Control1, c.Control2 })).ToArray();
        if (coordinates.Concat(coordinates.Select(axis.Reflect)).Any(p => !double.IsFinite(p.X) || !double.IsFinite(p.Y) || Math.Abs(p.X) > GeometryConstants.MaxCoordinate || Math.Abs(p.Y) > GeometryConstants.MaxCoordinate))
            throw new ContourToolException("La symétrie dépasserait les limites du document.");
        var sampled = ContourGeometry.Contours(half).SelectMany(c => ContourGeometry.Flatten(c, OffsetGeometry.CurveToleranceMm, token)).ToArray();
        // Project cubics onto the axis normal and inspect analytic extrema,
        // so a narrow excursion cannot hide between preview samples.
        var distances = sampled.Select(axis.SignedDistance).ToList();
        var positions = half.Nodes.ToDictionary(n => n.Id, n => n.Position);
        foreach (var c in half.Segments.OfType<PathCubicBezierSegment>())
        {
            Point Normal(Point p) => new(axis.SignedDistance(p), 0);
            var bounds = CubicBezierGeometry.Bounds(Normal(positions[c.StartNodeId]), Normal(c.Control1), Normal(c.Control2), Normal(positions[c.EndNodeId]));
            distances.Add(bounds.MinX); distances.Add(bounds.MaxX);
        }
        var signs = distances.Where(d => Math.Abs(d) > AxisToleranceMm).Select(Math.Sign).Distinct().ToArray();
        if (signs.Length != 1) throw new ContourToolException("La moitié doit rester d’un seul côté de l’axe et contenir une aire exploitable.");
        if (half.IsClosed)
        {
            // Existing closed areas, including holes/islands, use the same nonzero
            // topology engine as booleans. No flattening is committed to the path.
            var mirrored = ReflectionGeometry.ReflectedCopy(original, axis);
            BooleanGeometryResult result;
            try { result = BooleanGeometry.Calculate(original, mirrored, BooleanOperation.Union,
                _ => throw new ContourToolException("La symétrie assistée attend un chemin vectoriel.")); }
            catch (BooleanGeometryException e) { throw new ContourToolException(e.Message); }
            token.ThrowIfCancellationRequested();
            return new(result.Shape ?? throw new ContourToolException("La symétrie ne produit aucune aire."), "Une géométrie composée conserve les contreformes et les îlots.");
        }
        var nodes = half.Nodes.Select(n => new PathNode(n.Position, n.Id, n.CornerRadius, n.CornerProfile, n.NodeType)).ToList();
        var segments = half.Segments.ToList();
        for (var i = 1; i < nodes.Count - 1; i++)
        {
            var node = nodes[i];
            if (Math.Abs(axis.SignedDistance(node.Position)) > AxisToleranceMm) continue;
            var projected = axis.Project(node.Position); var delta = new Point(projected.X-node.Position.X, projected.Y-node.Position.Y);
            nodes[i] = new PathNode(projected,node.Id,node.CornerRadius,node.CornerProfile,node.NodeType);
            if (segments[i-1] is PathCubicBezierSegment incoming) segments[i-1] = incoming with { Control2 = Add(incoming.Control2,delta) };
            if (segments[i] is PathCubicBezierSegment outgoing) segments[i] = outgoing with { Control1 = Add(outgoing.Control1,delta) };
        }
        // Nearby endpoints are snapped with their adjacent handles. Further
        // endpoints get an explicit straight connection to their projection.
        for (var end = 0; end < 2; end++)
        {
            var i = end == 0 ? 0 : nodes.Count - 1; var node = nodes[i]; var projected = axis.Project(node.Position);
            var delta = new Point(projected.X - node.Position.X, projected.Y - node.Position.Y);
            if (node.Position.DistanceTo(projected) <= AxisToleranceMm)
            {
                nodes[i] = new PathNode(projected, node.Id, node.CornerRadius, node.CornerProfile, node.NodeType);
                var s = end == 0 ? 0 : segments.Count - 1;
                if (segments[s] is PathCubicBezierSegment c)
                    segments[s] = end == 0 ? c with { Control1 = Add(c.Control1, delta) } : c with { Control2 = Add(c.Control2, delta) };
            }
            else
            {
                var bridge = new PathNode(projected);
                if (end == 0) { nodes.Insert(0, bridge); segments.Insert(0, new PathLineSegment(Guid.NewGuid(), bridge.Id, node.Id)); }
                else { nodes.Add(bridge); segments.Add(new PathLineSegment(Guid.NewGuid(), node.Id, bridge.Id)); }
            }
        }
        // An interior contact with the axis splits the half into closed lobes;
        // shared axis nodes never become duplicate consecutive nodes.
        var contacts = nodes.Select((n, i) => (n, i)).Where(v => Math.Abs(axis.SignedDistance(v.n.Position)) <= AxisToleranceMm).Select(v => v.i).ToArray();
        var contours = new List<ITypedPathShape>();
        for (var part = 0; part < contacts.Length - 1; part++)
        {
            var start = contacts[part]; var end = contacts[part + 1];
            if (end == start + 1 && segments[start] is PathLineSegment) continue; // edge lying on the axis has no area
            var sourceNodes = nodes.Skip(start).Take(end - start + 1).ToArray();
            if (sourceNodes[0].Position.DistanceTo(sourceNodes[^1].Position) <= AxisToleranceMm)
                throw new ContourToolException("Deux raccords à l’axe se confondent. Écartez-les avant de fermer.");
            var finalNodes = sourceNodes.ToList(); var finalSegments = segments.Skip(start).Take(end - start).ToList();
            var mirrorIds = sourceNodes.ToDictionary(n => n.Id, n => n == sourceNodes[0] || n == sourceNodes[^1] ? n.Id : Guid.NewGuid());
            for (var i = sourceNodes.Length - 2; i > 0; i--)
            {
                var n = sourceNodes[i]; finalNodes.Add(new PathNode(axis.Reflect(n.Position), mirrorIds[n.Id], n.CornerRadius, n.CornerProfile, n.NodeType));
            }
            foreach (var segment in segments.Skip(start).Take(end - start).Reverse())
                finalSegments.Add(segment is PathCubicBezierSegment c
                    ? new PathCubicBezierSegment(Guid.NewGuid(), mirrorIds[c.EndNodeId], mirrorIds[c.StartNodeId], axis.Reflect(c.Control2), axis.Reflect(c.Control1))
                    : new PathLineSegment(Guid.NewGuid(), mirrorIds[segment.EndNodeId], mirrorIds[segment.StartNodeId]));
            contours.Add(new PathShape(finalNodes, finalSegments, true, half.Stroke.Clone()));
        }
        if (contours.Count == 0) throw new ContourToolException("La moitié ne définit pas de contour fermé non dégénéré.");
        var polygons = new PathsD(contours.Select(c => new PathD(ContourGeometry.Flatten(c, OffsetGeometry.CurveToleranceMm, token).Select(p => new PointD(p.X, p.Y)))));
        foreach (var p in polygons) if (p.Count > 1 && p[0] == p[^1]) p.RemoveAt(p.Count - 1);
        if (polygons.Any(p => Math.Abs(Clipper.Area(p)) <= AxisToleranceMm * AxisToleranceMm) || OffsetGeometry.HasCrossings(polygons, token))
            throw new ContourToolException("La fermeture introduirait une intersection ou un contour dégénéré. Ajustez la moitié source.");
        IShape shape = contours.Count == 1 ? (IShape)contours[0] : new CompoundPathShape(contours, preserveContourIds: false);
        ContourGeometry.CopyStyle(original, shape); shape.Name = original.Name + " — symétrie";
        if (PathRepairGeometry.Analyze((ITypedPathShape)shape, new(AxisToleranceMm)).Any(a => a.Kind is RepairAnomalyKind.TinySegment))
            throw new ContourToolException("La fermeture contiendrait un micro-segment. Ajustez les points proches de l’axe.");
        return new(shape, "Fermer / Valider joint les extrémités à l’axe et crée un seul résultat éditable.");
    }
    private static Point Add(Point a, Point b) => new(a.X + b.X, a.Y + b.Y);
}

public sealed class SymmetryPreviewSession
{
    private readonly IDocument _document;
    private readonly ILayer _layer;
    private readonly IGroupShape? _parent;
    private readonly DocumentAffine _parentAtStart;
    private readonly int _index;
    private readonly IShapeStateSnapshot? _before;
    private readonly IShape[] _siblingsAtStart;
    private IShapeStateSnapshot? _shownHalf;
    private ReflectionAxis _shownAxis;
    private SymmetryResult? _result;
    private bool _finished;
    public IShape? Source { get; }
    public ITypedPathShape? Half { get; set; }
    public SymmetryPreviewSession(IDocument document, ITypedPathShape? source = null, IGroupShape? parent = null)
    {
        _document = document;
        if (source != null)
        {
            var location = ContourGeometry.ValidateSource(document, source);
            Source = source; _before = ShapeStateCapture.Capture(source); _layer = location.Layer; _parent = location.ParentGroup; _index = location.Index;
            Half = (ITypedPathShape)ContourGeometry.PathCopy(source);
            var world = AffineGeometry.EffectiveTransform(source);
            if (!world.IsIdentity) ReflectionGeometry.TransformPath(Half,world.Apply);
        }
        else { _layer = document.ActiveLayer; _parent = parent; _index = parent?.Children.Count ?? _layer.Shapes.Count; }
        _parentAtStart = _parent == null ? DocumentAffine.Identity : AffineGeometry.EffectiveTransform(_parent);
        _siblingsAtStart = (_parent?.Children ?? _layer.Shapes.ToArray()).ToArray();
        if (!IsCurrent()) throw new ContourToolException("Le contexte doit être visible et déverrouillé.");
    }
    public bool IsCurrent()
    {
        if (_finished || !_document.Layers.Contains(_layer) || _layer.IsLocked || !_layer.IsVisible) return false;
        if (_parent != null)
        {
            try { if (ContourGeometry.ValidateSource(_document, _parent).Layer != _layer ||
                AffineGeometry.EffectiveTransform(_parent) != _parentAtStart) return false; }
            catch (ContourToolException) { return false; }
        }
        if (Source == null) return _siblingsAtStart.SequenceEqual(_parent?.Children ?? _layer.Shapes.ToArray());
        try
        {
            var location = ContourGeometry.ValidateSource(_document, Source);
            return location.Layer == _layer && location.ParentGroup == _parent && location.Index == _index && _before!.StateEquals(ShapeStateCapture.Capture(Source));
        }
        catch (ContourToolException) { return false; }
    }
    public SymmetryResult Calculate(ReflectionAxis axis, CancellationToken token = default)
    {
        if (Half == null || !IsCurrent()) throw new ContourToolException("Dessinez au moins deux points dans un contexte valide.");
        _result = null;
        var result = SymmetryGeometry.Calculate(Half, axis, token);
        AcceptPreview(result, axis, ShapeStateCapture.Capture(Half)); return result;
    }
    internal void AcceptPreview(SymmetryResult result, ReflectionAxis axis, IShapeStateSnapshot expectedHalf)
    {
        if (!IsCurrent() || Half == null || !expectedHalf.StateEquals(ShapeStateCapture.Capture(Half)))
            throw new ContourToolException("La moitié a changé pendant le calcul.");
        _shownHalf = expectedHalf; _shownAxis = axis; _result = result;
    }
    public void Cancel() => _finished = true;
    public IShape Apply(ReflectionAxis axis, Action<IReadOnlyList<IShape>>? select = null)
    {
        if (!IsCurrent() || _result == null || Half == null || axis != _shownAxis || !_shownHalf!.StateEquals(ShapeStateCapture.Capture(Half)))
            throw new ContourToolException("La prévisualisation doit être recalculée avant validation.");
        var result = _result.Shape;
        if (!_parentAtStart.IsIdentity)
            result.DocumentTransform = _parentAtStart.Inverse() * result.DocumentTransform;
        _finished = true;
        void Insert(IShape shape) { if (_parent != null) _parent.InsertChild(_index, shape); else _layer.Shapes.Insert(_index, shape); }
        void Remove(IShape shape) { if (_parent != null) _parent.RemoveChild(shape); else _layer.RemoveShape(shape); }
        _document.History.Push(new UndoableAction("Symétrie assistée",
            () => { Remove(result); if (Source != null) Insert(Source); select?.Invoke(Source == null ? Array.Empty<IShape>() : new[] { Source }); _document.NotifyModified(); },
            () => { if (Source != null) Remove(Source); Insert(result); select?.Invoke(new[] { result }); _document.NotifyModified(); }));
        return result;
    }
}
