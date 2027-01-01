using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

public interface IShapeStateSnapshot
{
    IShape Shape { get; }
    void Restore();
    bool StateEquals(IShapeStateSnapshot other);
}

// These commands restore state on existing objects; they never change hierarchy.
internal interface IShapeStateHistoryCommand { }

public static class ShapeStateCapture
{
    public static IShapeStateSnapshot Capture(IShape shape)
    {
        using var timing = InteractionPerformance.Measure("History.CaptureShape");
        var state = CaptureCore(shape);
        var reflected = shape is ShapeBase b ? new ReflectedState(state, b.Reflection) : state;
        return new AffineState(new EditingLockState(new FlattenedState(reflected, shape.IsFlattened), shape.EditingLocks, shape.IsLocked), shape.DocumentTransform, (shape as GroupShape)?.AffinePivot);
    }
    private sealed record AffineState(IShapeStateSnapshot Inner, DocumentAffine Transform, Point? GroupPivot) : IShapeStateSnapshot
    {
        public IShape Shape => Inner.Shape;
        public void Restore() { Inner.Restore(); Shape.DocumentTransform = Transform; if (Shape is GroupShape group) group.AffinePivot = GroupPivot; }
        public bool StateEquals(IShapeStateSnapshot other) => other is AffineState state && Transform == state.Transform && Nullable.Equals(GroupPivot, state.GroupPivot) && Inner.StateEquals(state.Inner);
    }
    private sealed record EditingLockState(IShapeStateSnapshot Inner, ShapeEditingLocks Locks, bool Global) : IShapeStateSnapshot
    {
        public IShape Shape => Inner.Shape;
        public void Restore() { Inner.Restore(); Shape.EditingLocks = Locks; Shape.IsLocked = Global; }
        public bool StateEquals(IShapeStateSnapshot other) => other is EditingLockState state && Locks == state.Locks && Global == state.Global && Inner.StateEquals(state.Inner);
    }
    private sealed record FlattenedState(IShapeStateSnapshot Inner, bool IsFlattened) : IShapeStateSnapshot
    {
        public IShape Shape => Inner.Shape;
        public void Restore() { Inner.Restore(); Shape.IsFlattened = IsFlattened; }
        public bool StateEquals(IShapeStateSnapshot other) => other is FlattenedState state &&
            IsFlattened == state.IsFlattened && Inner.StateEquals(state.Inner);
    }
    private sealed record ReflectedState(IShapeStateSnapshot Inner, ReflectionState Reflection) : IShapeStateSnapshot
    {
        public IShape Shape => Inner.Shape;
        public void Restore() { ((ShapeBase)Shape).SetReflection(Reflection); Inner.Restore(); }
        public bool StateEquals(IShapeStateSnapshot other) => other is ReflectedState r && Reflection == r.Reflection && Inner.StateEquals(r.Inner);
    }
    private static IShapeStateSnapshot CaptureCore(IShape shape) => shape switch
    {
        VectorMasterShape master => new MasterState(master, Capture(master.Geometry), master.Appearance.Select(Capture).ToArray()),
        LinkedCloneShape clone => new CloneState(clone, clone.Transform, clone.Name, clone.IsVisible, clone.IsLocked),
        DynamicArrayShape array => new ArrayState(array, array.Parameters, Capture(array.Source), array.Name, array.IsVisible, array.IsLocked),
        IGroupShape group => new GroupState(group, group.Children.Select(Capture).ToArray(), group.IsVisible, group.IsLocked, group.Name, group.VisualStyle.Opacity),
        TextShape text => TextState.Capture(text),
        CompoundPathShape compound => PathState.Capture(compound),
        PathShape path => PathState.Capture(path),
        LineShape line => new LineState(line, line.Points[0], line.Points[1], GeometryState.Capture(line)),
        ShapeBase primitive => ExactGeometryState.Capture(primitive),
        _ => GeometryState.Capture(shape)
    };

    public static IReadOnlyList<IShapeStateSnapshot> CaptureMany(IEnumerable<IShape> shapes) => shapes.Select(Capture).ToArray();
    private sealed record ArrayState(DynamicArrayShape Shape, DynamicArrayParameters Parameters, IShapeStateSnapshot Source,
        string Name, bool Visible, bool Locked) : IShapeStateSnapshot
    {
        IShape IShapeStateSnapshot.Shape => Shape;
        public void Restore() { Source.Restore(); Shape.RestoreParameters(Parameters); Shape.Name = Name; Shape.IsVisible = Visible; Shape.IsLocked = Locked; }
        public bool StateEquals(IShapeStateSnapshot other) => other is ArrayState state && ReferenceEquals(Shape, state.Shape) &&
            Parameters == state.Parameters && Name == state.Name && Visible == state.Visible && Locked == state.Locked && Source.StateEquals(state.Source);
    }
    private sealed record MasterState(VectorMasterShape Master, IShapeStateSnapshot Geometry, IShapeStateSnapshot[] Appearance) : IShapeStateSnapshot
    {
        public IShape Shape => Master;
        public void Restore() { Geometry.Restore(); foreach (var region in Appearance) region.Restore(); }
        public bool StateEquals(IShapeStateSnapshot other) => other is MasterState state &&
            ReferenceEquals(Master, state.Master) && Geometry.StateEquals(state.Geometry) && Equivalent(Appearance, state.Appearance);
    }
    private sealed record CloneState(LinkedCloneShape Shape, CloneTransform Transform, string Name, bool Visible, bool Locked) : IShapeStateSnapshot
    {
        IShape IShapeStateSnapshot.Shape => Shape;
        public void Restore() { Shape.Transform = Transform; Shape.Name = Name; Shape.IsVisible = Visible; Shape.IsLocked = Locked; }
        public bool StateEquals(IShapeStateSnapshot other) => other is CloneState state && ReferenceEquals(Shape, state.Shape) &&
            Transform == state.Transform && Name == state.Name && Visible == state.Visible && Locked == state.Locked;
    }

    public static bool Equivalent(IReadOnlyList<IShapeStateSnapshot> first, IReadOnlyList<IShapeStateSnapshot> second) =>
        first.Count == second.Count && first.Zip(second).All(pair => pair.First.StateEquals(pair.Second));

    public static ICommand Command(string name, IReadOnlyList<IShapeStateSnapshot> before, IReadOnlyList<IShapeStateSnapshot> after,
        Action? restored = null, string? coalesceKey = null, Action<IReadOnlyList<IShape>>? select = null,
        IReadOnlyList<IShape>? selectionBefore = null, IReadOnlyList<IShape>? selectionAfter = null) =>
        new ShapeStateCommand(name, before, after, restored, coalesceKey, select, selectionBefore, selectionAfter);

    private sealed class ShapeStateCommand : ICommand, ICoalescibleCommand, IShapeStateHistoryCommand
    {
        private readonly IReadOnlyList<IShapeStateSnapshot> _before; private IReadOnlyList<IShapeStateSnapshot> _after;
        private readonly Action? _restored; private readonly string? _key; private DateTime _lastChange = DateTime.UtcNow;
        private readonly Action<IReadOnlyList<IShape>>? _select;
        private readonly IShape[] _selectionBefore; private IShape[] _selectionAfter;
        public ShapeStateCommand(string name, IReadOnlyList<IShapeStateSnapshot> before, IReadOnlyList<IShapeStateSnapshot> after,
            Action? restored, string? key, Action<IReadOnlyList<IShape>>? select,
            IReadOnlyList<IShape>? selectionBefore, IReadOnlyList<IShape>? selectionAfter)
        {
            Name = name; _before = before; _after = after; _restored = restored; _key = key; _select = select;
            _selectionBefore = (selectionBefore ?? before.Select(state => state.Shape).ToArray()).ToArray();
            _selectionAfter = (selectionAfter ?? after.Select(state => state.Shape).ToArray()).ToArray();
        }
        public string Name { get; }
        public void Execute() { using (InteractionPerformance.Measure("History.RestoreModel")) foreach (var state in _after) state.Restore(); _select?.Invoke(_selectionAfter); _restored?.Invoke(); }
        public void Undo() { using (InteractionPerformance.Measure("History.RestoreModel")) foreach (var state in _before) state.Restore(); _select?.Invoke(_selectionBefore); _restored?.Invoke(); }
        public bool TryCoalesce(ICommand newer)
        {
            if (_key == null || newer is not ShapeStateCommand next || next._key != _key ||
                DateTime.UtcNow - _lastChange > TimeSpan.FromSeconds(1.5) ||
                !_after.Select(state => state.Shape).SequenceEqual(next._before.Select(state => state.Shape)) ||
                !_selectionAfter.SequenceEqual(next._selectionBefore)) return false;
            _after = next._after; _selectionAfter = next._selectionAfter; _lastChange = DateTime.UtcNow; return true;
        }
    }

    private sealed record ExactGeometryState(ShapeBase Shape, ShapeGeometrySnapshot Geometry,
        ShapeVisualStyle Style, string Name, bool Visible, bool Locked) : IShapeStateSnapshot
    {
        IShape IShapeStateSnapshot.Shape => Shape;
        public static ExactGeometryState Capture(ShapeBase shape) => new(shape, shape.CaptureGeometrySnapshot(),
            shape.VisualStyle.Clone(), shape.Name, shape.IsVisible, shape.IsLocked);
        public void Restore()
        {
            Shape.RestoreGeometrySnapshot(Geometry); RestoreStyle(Shape.VisualStyle, Style);
            Shape.Name = Name; Shape.IsVisible = Visible; Shape.IsLocked = Locked;
        }
        public bool StateEquals(IShapeStateSnapshot other) => other is ExactGeometryState value && ReferenceEquals(Shape, value.Shape) &&
            Geometry.StateEquals(value.Geometry) && Name == value.Name && Visible == value.Visible && Locked == value.Locked && StyleEquals(Style, value.Style);
    }

    private sealed record LineState(LineShape Shape, Point Start, Point End, GeometryState Geometry) : IShapeStateSnapshot
    {
        IShape IShapeStateSnapshot.Shape => Shape;
        public void Restore()
        {
            Shape.Points[0] = Start; Shape.Points[1] = End;
            Geometry.RestoreProperties();
        }
        public bool StateEquals(IShapeStateSnapshot other) => other is LineState line &&
            Start.Equals(line.Start) && End.Equals(line.End) && Geometry.StateEquals(line.Geometry);
    }

    private sealed record GeometryState(IShape Shape, double X, double Y, double Width, double Height, double Rotation,
        RotationPivotMode PivotMode, Point Pivot, ShapeVisualStyle Style, string Name, bool Visible, bool Locked) : IShapeStateSnapshot
    {
        public static GeometryState Capture(IShape shape) => new(shape, shape.PositionX, shape.PositionY, shape.Width, shape.Height,
            shape.RotationDegrees, shape.RotationPivotMode, new Point(shape.RotationPivotX, shape.RotationPivotY),
            shape.VisualStyle.Clone(), shape.Name, shape.IsVisible, shape.IsLocked);
        public void Restore()
        {
            Shape.RotationDegrees = Rotation; Shape.Resize(Width, Height); Shape.MoveTo(X, Y);
            RestoreProperties();
        }
        public void RestoreProperties()
        {
            if (PivotMode == RotationPivotMode.Custom) Shape.SetRotationPivot(Pivot); else Shape.ResetRotationPivot();
            RestoreStyle(Shape.VisualStyle, Style); Shape.Name = Name; Shape.IsVisible = Visible; Shape.IsLocked = Locked;
        }
        public bool StateEquals(IShapeStateSnapshot other) => other is GeometryState v && ReferenceEquals(Shape, v.Shape) &&
            X == v.X && Y == v.Y && Width == v.Width && Height == v.Height && Rotation == v.Rotation &&
            PivotMode == v.PivotMode && Pivot.Equals(v.Pivot) && Name == v.Name && Visible == v.Visible && Locked == v.Locked && StyleEquals(Style, v.Style);
    }

    private sealed record TextState(TextShape Shape, string Content, string Family, double FontSize, double ScaleX, double ScaleY,
        double TrackingEm, double LineHeightFactor, double WordSpacingEm, double BaselineShiftEm, TextPathBinding? PathBinding,
        bool Bold, bool Italic, bool Underline, bool Overline, bool Strike, bool Highlight, VectorColor HighlightColor,
        TextHorizontalAlignment Alignment, double X, double Y, double Rotation, RotationPivotMode PivotMode, Point Pivot,
        double LayoutWidth, double LayoutHeight, string RenderedFamily, bool FontAvailable, ShapeVisualStyle Style) : IShapeStateSnapshot
    {
        IShape IShapeStateSnapshot.Shape => Shape;
        public static TextState Capture(TextShape text) => new(text, text.Content, text.FontFamilyName, text.FontSize, text.ScaleX,
            text.ScaleY, text.TrackingEm, text.LineHeightFactor, text.WordSpacingEm, text.BaselineShiftEm, text.PathBinding, text.IsBold, text.IsItalic, text.IsUnderline, text.IsOverlineEnabled, text.IsStrikethrough,
            text.IsHighlightEnabled, text.HighlightColor, text.TextAlignment, text.PositionX, text.PositionY, text.RotationDegrees,
            text.RotationPivotMode, new Point(text.RotationPivotX, text.RotationPivotY), text.Width / text.ScaleX,
            text.Height / text.ScaleY, text.RenderedFontFamilyName, text.IsFontAvailable, text.VisualStyle.Clone());
        public void Restore()
        {
            Shape.Content = Content; Shape.FontFamilyName = Family; Shape.FontSize = FontSize; Shape.IsBold = Bold; Shape.IsItalic = Italic;
            Shape.TrackingEm = TrackingEm; Shape.LineHeightFactor = LineHeightFactor;
            Shape.WordSpacingEm = WordSpacingEm; Shape.BaselineShiftEm = BaselineShiftEm;
            Shape.PathBinding = PathBinding;
            Shape.IsUnderline = Underline; Shape.IsOverlineEnabled = Overline; Shape.IsStrikethrough = Strike;
            Shape.IsHighlightEnabled = Highlight; Shape.HighlightColor = HighlightColor; Shape.TextAlignment = Alignment;
            Shape.ScaleX = ScaleX; Shape.ScaleY = ScaleY; Shape.UpdateRenderMetrics(LayoutWidth, LayoutHeight, RenderedFamily, FontAvailable);
            Shape.RotationDegrees = Rotation; Shape.MoveTo(X, Y);
            if (PivotMode == RotationPivotMode.Custom) Shape.SetRotationPivot(Pivot); else Shape.ResetRotationPivot();
            RestoreStyle(Shape.VisualStyle, Style);
        }
        public bool StateEquals(IShapeStateSnapshot other) => other is TextState v && ReferenceEquals(Shape, v.Shape) &&
            Content == v.Content && Family == v.Family && FontSize == v.FontSize && ScaleX == v.ScaleX && ScaleY == v.ScaleY &&
            TrackingEm == v.TrackingEm && LineHeightFactor == v.LineHeightFactor &&
            WordSpacingEm == v.WordSpacingEm && BaselineShiftEm == v.BaselineShiftEm && PathBinding == v.PathBinding &&
            Bold == v.Bold && Italic == v.Italic && Underline == v.Underline && Overline == v.Overline && Strike == v.Strike &&
            Highlight == v.Highlight && HighlightColor == v.HighlightColor && Alignment == v.Alignment && X == v.X && Y == v.Y &&
            Rotation == v.Rotation && PivotMode == v.PivotMode && Pivot.Equals(v.Pivot) && LayoutWidth == v.LayoutWidth &&
            LayoutHeight == v.LayoutHeight && RenderedFamily == v.RenderedFamily && FontAvailable == v.FontAvailable && StyleEquals(Style, v.Style);
    }

    private sealed record PathState(ITypedPathShape Path, PathCanonicalState Canonical, ExactGeometryState Geometry) : IShapeStateSnapshot
    {
        private PathDimensionCalibration? DimensionCalibration { get; init; }
        private long GeometryRevision { get; init; }
        public IShape Shape => (IShape)Path;
        public static PathState Capture(ITypedPathShape path) => new(path, PathCanonicalState.Capture(path), ExactGeometryState.Capture((ShapeBase)path))
            { GeometryRevision = path is PathShape concrete ? concrete.GeometryRevision : -1,
                DimensionCalibration = (path as PathShape)?.DimensionCalibration };
        public void Restore()
        {
            if (Path is PathShape calibrated) calibrated.DimensionCalibration = DimensionCalibration;
            if (Path is PathShape concrete && concrete.GeometryRevision == GeometryRevision)
            {
                // A transform/style undo retains canonical nodes and derived geometry.
                concrete.RestoreTransformState(Geometry.Geometry.Transform);
                RestoreStyle(concrete.VisualStyle, Geometry.Style);
                concrete.Name = Geometry.Name; concrete.IsVisible = Geometry.Visible; concrete.IsLocked = Geometry.Locked;
                return;
            }
            InteractionPerformance.Count("History.PathGeometryRestore");
            PathCanonicalState.Restore(Path, Canonical); Geometry.Restore();
        }
        public bool StateEquals(IShapeStateSnapshot other) => other is PathState value && ReferenceEquals(Path, value.Path) &&
            DimensionCalibration == value.DimensionCalibration &&
            Canonical.FillRule == value.Canonical.FillRule && Canonical.Contours.Length == value.Canonical.Contours.Length && Canonical.Contours.Zip(value.Canonical.Contours).All(pair =>
                pair.First.IsClosed == pair.Second.IsClosed && pair.First.Transform == pair.Second.Transform && pair.First.Nodes.SequenceEqual(pair.Second.Nodes) &&
                pair.First.Segments.SequenceEqual(pair.Second.Segments)) && Geometry.StateEquals(value.Geometry);
    }

    private sealed record GroupState(IGroupShape Shape, IShapeStateSnapshot[] Children, bool Visible, bool Locked, string Name, double Opacity) : IShapeStateSnapshot
    {
        IShape IShapeStateSnapshot.Shape => Shape;
        public void Restore() { foreach (var child in Children) child.Restore(); Shape.IsVisible = Visible; Shape.IsLocked = Locked; Shape.Name = Name; Shape.VisualStyle.Opacity = Opacity; }
        public bool StateEquals(IShapeStateSnapshot other) => other is GroupState value && ReferenceEquals(Shape, value.Shape) &&
            Visible == value.Visible && Locked == value.Locked && Name == value.Name && Opacity == value.Opacity && Equivalent(Children, value.Children);
    }

    private static void RestoreStyle(ShapeVisualStyle target, ShapeVisualStyle source)
    { target.FillEnabled = source.FillEnabled; target.FillColor = source.FillColor; target.FillKey=source.FillKey; target.Pattern=source.Pattern; target.FillGradient = source.FillGradient; target.StainedGlass = source.StainedGlass; target.Opacity = source.Opacity; target.Stroke = source.Stroke.Clone(); target.Shadow = source.Shadow; }
    internal static bool StyleEquals(ShapeVisualStyle a, ShapeVisualStyle b) => a.FillEnabled == b.FillEnabled && a.FillColor == b.FillColor && a.Pattern==b.Pattern && a.FillKey==b.FillKey && a.Stroke.Key==b.Stroke.Key && Equals(a.FillGradient, b.FillGradient) && ReferenceEquals(a.StainedGlass,b.StainedGlass) &&
        a.Shadow == b.Shadow && a.Opacity == b.Opacity && a.Stroke.IsEnabled == b.Stroke.IsEnabled && a.Stroke.Color == b.Stroke.Color && a.Stroke.Width == b.Stroke.Width &&
        a.Stroke.LineJoin == b.Stroke.LineJoin && a.Stroke.MiterLimit == b.Stroke.MiterLimit &&
        a.Stroke.Cap == b.Stroke.Cap && a.Stroke.DashStyle == b.Stroke.DashStyle &&
        a.Stroke.DashOffset == b.Stroke.DashOffset && a.Stroke.DashPattern.SequenceEqual(b.Stroke.DashPattern);
}

public sealed record PathNodeState(Guid Id, Point Position, double CornerRadius, CornerProfile CornerProfile, BezierNodeType NodeType);
public sealed record PathSegmentState(Guid Id, PathSegmentKind Kind, Guid Start, Guid End, Point Control1, Point Control2);
public sealed record PathContourState(PathNodeState[] Nodes, PathSegmentState[] Segments, bool IsClosed)
{
    internal ShapeTransformState? Transform { get; init; }
}
public sealed record PathCanonicalState(PathContourState[] Contours)
{
    public PathFillRule FillRule { get; init; }
    public static PathCanonicalState Capture(ITypedPathShape path) => path is CompoundPathShape compound
        ? new(compound.Contours.Select(CaptureContour).ToArray()) { FillRule = compound.FillRule } : new(new[] { CaptureContour(path) });
    internal static void Restore(ITypedPathShape path, PathCanonicalState state)
    { if (path is CompoundPathShape compound) compound.RestoreCanonical(state); else ((PathShape)path).RestoreCanonical(state.Contours.Single()); }
    private static PathContourState CaptureContour(ITypedPathShape path) => new(
        path.Nodes.Select(n => new PathNodeState(n.Id, n.Position, n.CornerRadius, n.CornerProfile, n.NodeType)).ToArray(),
        path.Segments.Select(s => s is PathCubicBezierSegment c
            ? new PathSegmentState(s.Id, s.Kind, s.StartNodeId, s.EndNodeId, c.Control1, c.Control2)
            : new PathSegmentState(s.Id, s.Kind, s.StartNodeId, s.EndNodeId, default, default)).ToArray(), path.IsClosed)
        { Transform = (path as ShapeBase)?.CaptureTransformState() };
}
