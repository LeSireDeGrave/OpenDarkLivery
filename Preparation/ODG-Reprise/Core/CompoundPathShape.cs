// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Fill semantics shared by all subpaths of one native path.</summary>
public enum PathFillRule
{
    // Existing native files used nonzero rendering but parity hit-testing. Keep
    // that contract until a producer explicitly supplies a documentary SVG rule.
    Legacy = 0, NonZero = 1, EvenOdd = 2
}

internal sealed class CompoundPathShape : ShapeBase, ITypedPathShape
{
    private readonly List<PathShape> _contours;
    private readonly ContourView<PathNode> _nodes;
    private readonly ContourView<IPathSegment> _segments;
    private readonly Dictionary<DocumentAffine, ShapeBounds> _geometryBounds = new();
    private ShapeBounds? _paintBounds;
    private readonly record struct PaintBoundsKey(bool Enabled,double Width,StrokeJoin Join,StrokeCap Cap,double Miter);
    private PaintBoundsKey _paintKey;
    internal long GeometryRevision { get; private set; }
    public CompoundPathShape(IEnumerable<ITypedPathShape> contours, string? name = null, double rotation = 0,
        Guid? id = null, bool preserveContourIds = true, bool preserveContourNames = false) : base(ShapeType.Path, id, name, rotation)
    {
        // Independent derived snapshots can preserve private names without
        // reserving hundreds of automatic document names on their worker.
        _contours = contours.Select(contour => CloneContour(contour, preserveContourIds,preserveContourNames)).ToList();
        if (_contours.Count == 0)
            throw new ArgumentException("Un chemin composé requiert au moins un contour.", nameof(contours));
        _nodes = new(this, c => c.Nodes);
        _segments = new(this, c => c.Segments);
        foreach (var contour in _contours) contour.GeometryInvalidated += InvalidateGeometry;
        SyncPoints(); CaptureInitialSizeReference(Width, Height);
    }

    public IReadOnlyList<ITypedPathShape> Contours => _contours;
    internal void RestoreOdlContours(IReadOnlyList<PathShape> paths)
    {
        if (paths.Count != _contours.Count || paths.Count == 0) throw new ArgumentException("Sous-contours ODL incohérents.");
        foreach (var path in _contours) path.GeometryInvalidated -= InvalidateGeometry;
        _contours.Clear(); _contours.AddRange(paths);
        foreach (var path in _contours) path.GeometryInvalidated += InvalidateGeometry;
        InvalidateGeometry(); SyncPoints();
    }
    public IReadOnlyList<PathNode> Nodes => _nodes;
    public IReadOnlyList<IPathSegment> Segments => _segments;
    private void InvalidateGeometry() { GeometryRevision++; _geometryBounds.Clear(); _paintBounds=null; }
    internal ShapeBounds GeometryBounds(DocumentAffine matrix)
    {
        if (_geometryBounds.TryGetValue(matrix, out var bounds)) return bounds;
        bounds = AffineGeometry.PathBounds(_contours[0],matrix);
        for(var i=1;i<_contours.Count;i++)bounds=ShapeBoundsIndex.Union(bounds,AffineGeometry.PathBounds(_contours[i],matrix));
        // Native and current transformed envelope; arbitrary transform previews
        // must not grow a document-lifetime matrix cache.
        if (_geometryBounds.Count >= 2) _geometryBounds.Clear();
        _geometryBounds[matrix] = bounds;
        return bounds;
    }

    // A stable live read-only view. No full compound array per property read,
    // including while a selected node moves or canonical history is restored.
    private sealed class ContourView<T> : IReadOnlyList<T>
    {
        private readonly CompoundPathShape _owner;
        private readonly Func<PathShape, IReadOnlyList<T>> _items;
        private int[] _ends;
        private long _revision = -1;
        internal ContourView(CompoundPathShape owner, Func<PathShape, IReadOnlyList<T>> items)
        { _owner = owner; _items = items; _ends = new int[owner._contours.Count]; }
        private void EnsureCounts()
        {
            if (_revision == _owner.GeometryRevision) return;
            if (_ends.Length != _owner._contours.Count) Array.Resize(ref _ends, _owner._contours.Count);
            var count = 0;
            for (var i = 0; i < _ends.Length; i++) _ends[i] = count += _items(_owner._contours[i]).Count;
            _revision = _owner.GeometryRevision;
        }
        public int Count { get { EnsureCounts(); return _ends[^1]; } }
        public T this[int index]
        {
            get
            {
                EnsureCounts();
                if ((uint)index >= (uint)_ends[^1]) throw new ArgumentOutOfRangeException(nameof(index));
                var contour = Array.BinarySearch(_ends, index + 1);
                if (contour < 0) contour = ~contour;
                return _items(_owner._contours[contour])[index - (contour == 0 ? 0 : _ends[contour - 1])];
            }
        }
        public IEnumerator<T> GetEnumerator()
        { foreach (var contour in _owner._contours) foreach (var item in _items(contour)) yield return item; }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
    public StrokeStyle Stroke => VisualStyle.Stroke;
    public bool IsClosed => _contours.All(c => c.IsClosed);
    public PathFillRule FillRule { get; set; } = PathFillRule.Legacy;
    public double TotalLength => _contours.Sum(contour => contour.TotalLength);
    public override double Width { get => AffineGeometry.PathBounds(this, DocumentAffine.Identity).Width; set => Resize(value, Height); }
    public override double Height { get => AffineGeometry.PathBounds(this, DocumentAffine.Identity).Height; set => Resize(Width, value); }
    public RoundedPolygonGeometry RoundedGeometry => _contours[0].RoundedGeometry;
    public override List<Point> Points { get; } = new();
    public override bool IsSelected { get; set; }
    public override object? Tag { get; set; }

    public override void Translate(double dx, double dy)
    { using var paintTransform = GradientGeometry.Track(this); foreach (var contour in _contours) contour.Translate(dx, dy); SyncPoints(); }
    public override void MoveTo(double x, double y) => Translate(x - PositionX, y - PositionY);
    public override void Resize(double width, double height)
    {
        if (!double.IsFinite(width) || width < 0 || width > GeometryConstants.MaxCoordinate * 2)
            throw new ArgumentOutOfRangeException(nameof(width));
        if (!double.IsFinite(height) || height < 0 || height > GeometryConstants.MaxCoordinate * 2)
            throw new ArgumentOutOfRangeException(nameof(height));
        using var paintTransform = GradientGeometry.Track(this);
        var before = AffineGeometry.PathBounds(this, DocumentAffine.Identity);
        // A missing axis cannot be created by scaling, as for PathShape.Resize.
        // Preserve it instead of passing 0 * (0 / 0) to a contour's resize.
        var sx = before.Width == 0 ? 1 : width / before.Width;
        var sy = before.Height == 0 ? 1 : height / before.Height;
        foreach (var contour in _contours)
        {
            var x = before.CenterX + (contour.PositionX - before.CenterX) * sx;
            var y = before.CenterY + (contour.PositionY - before.CenterY) * sy;
            contour.Resize(contour.Width * sx, contour.Height * sy); contour.MoveTo(x, y);
        }
        SyncPoints();
    }
    public override void Rotate(double degrees)
    {
        var center = new Point(PositionX, PositionY);
        foreach (var contour in _contours)
            RotationGeometry.RotateAround(contour, center, degrees);
        base.Rotate(degrees); SyncPoints();
    }
    internal override ShapeBounds GetNativeBounds()
    {
        var key=new PaintBoundsKey(Stroke.IsEnabled,Stroke.Width,Stroke.LineJoin,Stroke.Cap,Stroke.MiterLimit);
        if (_paintBounds is { } saved && _paintKey==key) return saved;
        using var timing=InteractionPerformance.Measure("Compound.PaintBounds.Compute");
        var bounds = _contours.Select(contour => PathRoundedGeometry.Bounds(contour)).ToArray();
        var halfStroke = Stroke.IsEnabled ? Stroke.Width / 2 : 0;
        var result = PathStrokeGeometry.IncludeBounds(this, new(bounds.Min(b => b.MinX) - halfStroke, bounds.Min(b => b.MinY) - halfStroke,
            bounds.Max(b => b.MaxX) + halfStroke, bounds.Max(b => b.MaxY) + halfStroke));
        _paintKey=key;_paintBounds=result;return result;
    }
    public override IShape Clone()
    {
        var clone = new CompoundPathShape(_contours, Name, RotationDegrees, preserveContourIds: false);
        LightBurnGraphicMetadata.Copy(this, clone);
        ExperimentalVectorizationMetadata.Copy(this, clone);
        clone.FillRule = FillRule;
        clone.VisualStyle.FillEnabled = VisualStyle.FillEnabled;
        clone.VisualStyle.FillColor = VisualStyle.FillColor; clone.VisualStyle.FillKey=VisualStyle.FillKey; clone.VisualStyle.FillGradient = VisualStyle.FillGradient; clone.VisualStyle.StainedGlass = VisualStyle.StainedGlass;
        clone.VisualStyle.Opacity = VisualStyle.Opacity;
        clone.VisualStyle.Stroke = VisualStyle.Stroke.Clone();
        clone.IsVisible = IsVisible; clone.IsLocked = IsLocked; clone.EditingLocks = EditingLocks;
        clone.DocumentTransform = DocumentTransform;
        clone.IsFlattened = IsFlattened;
        clone.IsSelected = IsSelected; clone.Tag = Tag;
        if (RotationPivotMode == RotationPivotMode.Custom) clone.SetRotationPivot(new Point(RotationPivotX, RotationPivotY));
        return clone;
    }

    public void SetCornerRadius(IEnumerable<Guid> ids, double radius) => ForContours(ids, (c, selected) => c.SetCornerRadius(selected, radius));
    public void SetCorner(IEnumerable<Guid> ids, CornerProfile profile, double radius) => ForContours(ids, (c, selected) => c.SetCorner(selected, profile, radius));
    public void SetNodeType(IEnumerable<Guid> ids, BezierNodeType type) => ForContours(ids, (c, selected) => c.SetNodeType(selected, type));
    public void MoveNodes(IEnumerable<Guid> ids, double dx, double dy) { ForContours(ids, (c, selected) => c.MoveNodes(selected, dx, dy)); SyncPoints(); }
    public void SetSegmentCubicBezier(Guid id, Point c1, Point c2) => ContourForSegment(id).SetSegmentCubicBezier(id, c1, c2);
    public void SetSegmentLine(Guid id) => ContourForSegment(id).SetSegmentLine(id);
    public void SetBezierControl(Guid id, int index, Point point) => ContourForSegment(id).SetBezierControl(id, index, point);
    public PathNode InsertNode(Guid id, Point point)
    {
        if(VisualStyle.StainedGlass==null){var node=ContourForSegment(id).InsertNode(id,point);SyncPoints();return node;}
        var contour=StainedGlassPath.FromPath(ContourForSegment(id));
        return InsertNode(id,StainedGlassAttachments.ParameterAt(contour,contour.Segments.Single(s=>s.Id==id),point));
    }
    public PathNode InsertNode(Guid id, double parameter)
    {
        using var glassEdit=StainedGlassTopologyEdit.Begin(this);
        var contour=ContourForSegment(id);var node=contour.InsertNode(id,parameter);SyncPoints();
        glassEdit?.Split(id,contour.Segments.Single(s=>s.StartNodeId==node.Id).Id,parameter);
        return node;
    }
    public bool RemoveNodes(IEnumerable<Guid> ids) => RemoveNodesWithResult(ids).Removed;
    public PathNodeRemovalResult RemoveNodesWithResult(IEnumerable<Guid> ids)
    {
        var result=PrepareNodeRemoval(ids.ToHashSet(),out var apply);
        if(result.Removed)apply!();
        return result;
    }
    internal PathNodeRemovalResult PrepareNodeRemoval(IReadOnlySet<Guid> selected, out Action? apply, bool allowTwoNodeClosedCurve = false)
    {
        apply=null;
        if (selected.Count == 0 || VisualStyle.StainedGlass != null && selected.Count != 1)
            return new(false, PathNodeRemovalFailure.InvalidSelection);
        var pending = new List<Action>(); var found = 0;var removed=new HashSet<int>();
        for(var index=0;index<_contours.Count;index++)
        {
            var contour=_contours[index];
            var local = contour.Nodes.Where(n => selected.Contains(n.Id)).Select(n => n.Id).ToHashSet();
            if (local.Count == 0) continue;
            found += local.Count;
            if(local.Count==contour.Nodes.Count){removed.Add(index);continue;}
            var result = contour.PrepareNodeRemoval(local, out var update, allowTwoNodeClosedCurve);
            if (!result.Removed) return result with {ContourIndex=index+1};
            pending.Add(update!);
        }
        if (found != selected.Count) return new(false, PathNodeRemovalFailure.InvalidSelection);
        // The document-level plan handles this case without empty geometry.
        if(removed.Count==_contours.Count)return new(false,PathNodeRemovalFailure.InvalidSelection);
        if(PathNodeDeletionPlan.UnselectedNestedContour(this,removed) is {} nested)
            return new(false,PathNodeRemovalFailure.InvalidSelection){ContourIndex=nested+1,
                Detail="Ce sous-chemin est imbriqué dans un contour supprimé. Sélectionnez aussi ses nœuds pour éviter d'inverser son remplissage."};
        var discarded=removed.Select(i=>_contours[i]).ToArray();
        apply=()=>
        {
            using var glassEdit=StainedGlassTopologyEdit.Begin(this);
            foreach (var update in pending) update();
            foreach(var contour in discarded){contour.GeometryInvalidated-=InvalidateGeometry;_contours.Remove(contour);}
            if(discarded.Length>0)InvalidateGeometry();
            SyncPoints();
            if (glassEdit != null) glassEdit.Remove(selected.Single());
        };
        return new(true, PathNodeRemovalFailure.None);
    }
    public IEnumerable<StrokeSegment> EnumerateLineSegments() => _contours.SelectMany(c => c.EnumerateLineSegments());
    public PathNode AppendNode(Point position) => throw new InvalidOperationException("Ajouter un contour explicitement.");
    public PathNode PrependNode(Point position) => throw new InvalidOperationException("Ajouter un contour explicitement.");
    public void ClosePath() { foreach (var contour in _contours) contour.ClosePath(); SyncPoints(); }
    public void OpenPath() => throw new InvalidOperationException("Les contours de glyphe restent topologiquement fermés.");
    public void Simplify(double tolerance)
    {
        // Certify the complete compound, including holes, before restoring any contour.
        var result = PathSimplification.Calculate(this, new(PathSimplificationMode.Controlled, tolerance), AffineGeometry.EffectiveTransform(this));
        if (result.CanApply) PathCanonicalState.Restore(this, result.State);
    }
    public List<Point> GetNodes() => Nodes.Select(node => node.Position).ToList();

    private PathShape ContourForSegment(Guid id) => _contours.FirstOrDefault(c => c.Segments.Any(s => s.Id == id))
        ?? throw new ArgumentException("Segment étranger au chemin composé.", nameof(id));
    private void ForContours(IEnumerable<Guid> ids, Action<PathShape, Guid[]> action)
    {
        var set = ids.ToHashSet();
        foreach (var contour in _contours)
        {
            var selected = contour.Nodes.Where(n => set.Contains(n.Id)).Select(n => n.Id).ToArray();
            if (selected.Length > 0) action(contour, selected);
        }
    }
    private void SyncPoints() { Points.Clear(); Points.AddRange(_contours.SelectMany(c => c.Nodes).Select(n => n.Position)); }
    internal void RestoreCanonical(PathCanonicalState state)
    {
        if(state.Contours.Length==0)throw new InvalidOperationException("Un chemin composé ne peut pas être vide.");
        if(state.Contours.Length==_contours.Count)
        {
            FillRule=state.FillRule;
            for(var i=0;i<_contours.Count;i++)_contours[i].RestoreCanonical(state.Contours[i]);
            SyncPoints();return;
        }
        var membership=_contours.SelectMany(c=>c.Nodes.Select(n=>(n.Id,Contour:c))).ToDictionary(pair=>pair.Id,pair=>pair.Contour);
        var restored=new List<PathShape>();var used=new HashSet<PathShape>();
        foreach(var contour in _contours)contour.GeometryInvalidated-=InvalidateGeometry;
        foreach(var contour in state.Contours)
        {
            var existing=contour.Nodes.Select(n=>membership.GetValueOrDefault(n.Id)).FirstOrDefault(c=>c!=null&&!used.Contains(c));
            var path=existing??new PathShape(contour.Nodes.Select(n=>new PathNode(n.Position,n.Id,n.CornerRadius,n.CornerProfile,n.NodeType)),
                contour.Segments.Select(s=>s.Kind==PathSegmentKind.CubicBezier
                    ?(IPathSegment)new PathCubicBezierSegment(s.Id,s.Start,s.End,s.Control1,s.Control2):new PathLineSegment(s.Id,s.Start,s.End)),
                contour.IsClosed,Stroke.Clone(),name:Name);
            path.RestoreCanonical(contour);used.Add(path);restored.Add(path);
        }
        _contours.Clear();_contours.AddRange(restored);
        foreach(var contour in _contours)contour.GeometryInvalidated+=InvalidateGeometry;
        FillRule = state.FillRule;
        InvalidateGeometry();
        SyncPoints();
    }
    private static PathShape CloneContour(ITypedPathShape contour, bool preserveIds,bool preserveName)
    {
        var nodes = contour.Nodes.Select(n => new PathNode(n.Position, preserveIds ? n.Id : null,
            n.CornerRadius, n.CornerProfile, n.NodeType)).ToArray();
        var map = contour.Nodes.Select((node, index) => (OldId: node.Id, NewId: nodes[index].Id))
            .ToDictionary(item => item.OldId, item => item.NewId);
        var segments = contour.Segments.Select(segment => segment is PathCubicBezierSegment cubic
            ? (IPathSegment)new PathCubicBezierSegment(preserveIds ? cubic.Id : Guid.NewGuid(), map[cubic.StartNodeId],
                map[cubic.EndNodeId], cubic.Control1, cubic.Control2)
            : new PathLineSegment(preserveIds ? segment.Id : Guid.NewGuid(), map[segment.StartNodeId], map[segment.EndNodeId]));
        return new PathShape(nodes, segments, contour.IsClosed, contour.Stroke.Clone(),name:preserveName?contour.Name:null);
    }
}
