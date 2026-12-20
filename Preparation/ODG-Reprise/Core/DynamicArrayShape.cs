// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using OpenDarkLivery.Candidate.Core.Persistence;

namespace OpenDarkLivery.Candidate.Core;

public enum DynamicRepeatMode { Grid, Circular }

public sealed record DynamicArrayParameters(int Columns = 3, int Rows = 2, double GapX = 2, double GapY = 2)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public Distribution? Layout {get;init;}
    public DynamicRepeatMode Mode { get; init; }
    public int InstanceCount { get; init; } = 8;
    public double Radius { get; init; } = 20;
    public double StartAngle { get; init; }
    public double TotalAngle { get; init; } = 360;
    public bool Clockwise { get; init; } = true;
    public bool FollowRotation { get; init; }
    public double? CentreX { get; init; }
    public double? CentreY { get; init; }
    [JsonIgnore]
    public long Occurrences => Mode == DynamicRepeatMode.Circular ? InstanceCount : (long)Columns * Rows;
    public void Validate()
    {
        Layout?.Validate();
        if (Columns < 1 || Rows < 1 || !double.IsFinite(GapX) || !double.IsFinite(GapY) || GapX < 0 || GapY < 0)
            throw new ArgumentException("Invalid dynamic array parameters.");
        if (!Enum.IsDefined(Mode) || InstanceCount < 1 || !double.IsFinite(Radius + StartAngle + TotalAngle) ||
            Radius < 0 || TotalAngle <= 0 || TotalAngle > 360 ||
            CentreX.HasValue != CentreY.HasValue || CentreX is { } x && !double.IsFinite(x) || CentreY is { } y && !double.IsFinite(y))
            throw new ArgumentException("Invalid dynamic repetition parameters.");
    }
}

public sealed record DynamicArrayCost(long Occurrences, long SourceLeaves, long SourcePoints, int SourceDepth,
    double RenderUnits, double HierarchyUnits, double BoundsHitTestUnits, double OverlayUnits)
{
    public double TotalUnits => RenderUnits + HierarchyUnits + BoundsHitTestUnits + OverlayUnits;
}

/// <summary>Read source once before any expansion. Work units are internal, never UI text.</summary>
public static class DynamicArrayPolicy
{
    // Shared-source measurements: 2500 rectangles ~13 ms, 10000 leaf placements ~24 ms.
    // Actual 50x50 group7 ~58–115ms; 100x100 rectangle ~68–113ms.
    // ~22000 measured units, rounded to 25000 as a conservative initial work budget.
    public const double MeasuredWorkBudget = 25_000;
    public static DynamicArrayCost Estimate(IShape source, DynamicArrayParameters parameters, IShape? additional = null)
    {
        parameters.Validate();
        long leaves = 0, points = 0, groups = 0;
        double render = 0, hit = 0, overlays = 0;
        var depth = 0;
        var visited = new HashSet<IShape>(ReferenceEqualityComparer.Instance);
        void Visit(IShape shape, int level)
        {
            if (!visited.Add(shape)) throw new ArgumentException("Cyclic or repeated source node.");
            depth = Math.Max(depth, level);
            if (shape is DynamicArrayShape || shape is LinkedCloneShape)
                throw new ArgumentException("Nested arrays or external linked sources are not array sources in V1.");
            if (shape is IGroupShape group)
            {
                groups++;
                foreach (var child in group.Children) Visit(child, level + 1);
                return;
            }
            leaves++;
            var count = shape is ITypedPathShape path ? path.Nodes.Count + path.Segments.Count * 2L : shape.Points.Count;
            points += count;
            double paint = 1 + count / 16d;
            if (shape is ITextShape text) paint += text.Content.Length / 8d;
            if (shape is ImageShape image) paint += (long)(image.AvailablePixels?.Width ?? image.Link?.PixelWidth ?? 0) * (image.AvailablePixels?.Height ?? image.Link?.PixelHeight ?? 0) / 65536d;
            if (shape is VectorMasterShape master) paint += master.Appearance.Sum(p => p.Nodes.Count + p.Segments.Count * 2L) / 16d;
            var style = shape.VisualStyle;
            if (style.FillGradient != null) paint *= 2;
            if (style.Shadow.Enabled) paint *= 16;
            if (style.StainedGlass is { } glass)
                paint += glass.Regions.Sum(r => r.Contours.Sum(p => 1 + (p.Nodes.Count + p.Segments.Count * 2L) / 16d)) * 2;
            render += paint; hit += 1 + count / 8d;
            overlays += shape is ITypedPathShape ? count : 8;
        }
        Visit(source, 0);
        if (additional != null) Visit(additional, depth + 1);
        return new(parameters.Occurrences, leaves, points, depth,
            parameters.Occurrences * render, (groups + leaves) * (depth + 1),
            parameters.Mode == DynamicRepeatMode.Circular ? parameters.Occurrences * (hit + .25) : hit, overlays);
    }
    public static void Require(IShape source, DynamicArrayParameters parameters, IShape? additional = null)
    {
        var cost = Estimate(source, parameters, additional);
        if (!double.IsFinite(cost.TotalUnits) || cost.TotalUnits > MeasuredWorkBudget)
            throw new DynamicArrayComplexityException();
    }
}

public sealed class DynamicArrayComplexityException : InvalidOperationException
{
    public DynamicArrayComplexityException() : base("DynamicArray.TooComplex") { }
}

/// <summary>Common vector model: one owned source, occurrences represented by affine placements.</summary>
public sealed class DynamicArrayShape : GroupShape
{
    private DynamicArrayParameters _parameters;
    internal Document? Host;
    private long _routeRevision=-1;
    private Guid? _lastGuide;
    private double[]? _route;
    private Distribution ResolveRoute(Distribution layout){
        if(layout.Guide is not Guid id||Host==null)return layout;
        if(_routeRevision!=Host.InkRevision||_lastGuide!=id){
            _lastGuide=id;_routeRevision=Host.InkRevision;_route=null;
            var guide=Host.Layers.SelectMany(l=>l.Shapes).SelectMany(GroupHierarchy.Leaves).FirstOrDefault(s=>s.Id==id);
            if(guide!=null&&guide is not LinkedCloneShape&&!GroupHierarchy.Contains(this,guide)&&(guide is ITypedPathShape or BezierShape or ILineShape or PolylineShape||ShapeToPathConverter.CanConvert(guide))){
                var trace=Distribution.Trace(guide);
                if(trace.Length>=4)_route=trace;
            }
        }
        return _route==null?layout:layout with{Route=_route};
    }
    internal DynamicArrayParameters PortableParameters=>Parameters.Layout is {} layout?Parameters with{Layout=ResolveRoute(layout)}:Parameters;
    private IShapeStateSnapshot? _boundsState;
    private ShapeBounds _sourceBounds;
    public IShape Source => Children.Single();
    public DynamicArrayParameters Parameters => _parameters;
    public DynamicArrayShape(IShape source, DynamicArrayParameters? parameters = null, Guid? id = null, string? name = null, bool preserveSourcePlacement = false)
        : base(Array.Empty<IShape>(), id, name ?? source.Name)
    {
        var candidate = parameters ?? new();
        DynamicArrayPolicy.Require(source, candidate);
        _parameters = ResolveCentre(LocalBounds(source, DocumentAffine.Identity), candidate);
        var bounds = LocalBounds(source, DocumentAffine.Identity);
        var shift = new Point();
        if (_parameters.Mode == DynamicRepeatMode.Circular && !preserveSourcePlacement)
        {
            var first = CirclePoint(_parameters,0); shift = new(first.X-bounds.CenterX,first.Y-bounds.CenterY);
        }
        var transform = DocumentAffine.Translation(shift.X,shift.Y) * source.DocumentTransform;
        AffineGeometry.ValidateTransform(source,transform);
        ValidateExtent(new(bounds.MinX+shift.X,bounds.MinY+shift.Y,bounds.MaxX+shift.X,bounds.MaxY+shift.Y), _parameters);
        base.AddChild(source);
        source.DocumentTransform = transform;
    }
    public ShapeBounds SourceBounds
    {
        get
        {
            var state = ShapeStateCapture.Capture(Source);
            if (_boundsState == null || !_boundsState.StateEquals(state))
            {
                _sourceBounds = LocalBounds(Source, DocumentAffine.Identity); _boundsState = state;
            }
            return _sourceBounds;
        }
    }
    public double StepX => SourceBounds.Width + Parameters.GapX;
    public double StepY => SourceBounds.Height + Parameters.GapY;
    public double TotalX => SourceBounds.Width * Parameters.Columns + Parameters.GapX * (Parameters.Columns - 1L);
    public double TotalY => SourceBounds.Height * Parameters.Rows + Parameters.GapY * (Parameters.Rows - 1L);
    public override double Width { get => base.Width; set => ScaleExtent(value, Height); }
    public override double Height { get => base.Height; set => ScaleExtent(Width, value); }
    private void ScaleExtent(double width, double height)
    {
        if (!double.IsFinite(width + height) || width <= 0 || height <= 0 || Width <= 0 || Height <= 0) throw new ArgumentException("Invalid array dimensions.");
        var b = GetWorldBounds();
        AffineGeometry.ApplyWorld(new[] { (IShape)this }, DocumentAffine.Around(new(b.CenterX,b.CenterY), DocumentAffine.Scale(width / Width,height / Height)));
    }
    public void SetParameters(DynamicArrayParameters candidate)
    {
        DynamicArrayPolicy.Require(Source, candidate);
        candidate = ResolveCentre(SourceBounds, candidate);
        var shift = new Point();
        if (candidate.Mode == DynamicRepeatMode.Circular && candidate.Layout==null)
        {
            var old = Parameters.Mode == DynamicRepeatMode.Circular ? CirclePoint(Parameters, 0) : new Point(SourceBounds.CenterX, SourceBounds.CenterY);
            var first = CirclePoint(candidate, 0); shift = new(first.X - old.X, first.Y - old.Y);
        }
        var b = SourceBounds;
        ValidateExtent(new(b.MinX+shift.X,b.MinY+shift.Y,b.MaxX+shift.X,b.MaxY+shift.Y), candidate);
        var transform = DocumentAffine.Translation(shift.X,shift.Y) * Source.DocumentTransform;
        AffineGeometry.ValidateTransform(Source,transform);
        Source.DocumentTransform = transform; _parameters = candidate;
    }
    internal void RestoreParameters(DynamicArrayParameters candidate)
    { DynamicArrayPolicy.Require(Source,candidate); ValidateExtent(SourceBounds,candidate); _parameters = candidate; }
    public void ValidateSource() { DynamicArrayPolicy.Require(Source, Parameters); ValidateExtent(SourceBounds, Parameters); }
    private static DynamicArrayParameters ResolveCentre(ShapeBounds b, DynamicArrayParameters p)
    {
        if (p.Mode != DynamicRepeatMode.Circular || p.CentreX.HasValue) return p;
        var angle = p.StartAngle % 360 * Math.PI / 180;
        return p with { CentreX = b.CenterX - p.Radius * Math.Cos(angle), CentreY = b.CenterY - p.Radius * Math.Sin(angle) };
    }
    public Point CircleCentre => new(Parameters.CentreX ?? SourceBounds.CenterX,Parameters.CentreY ?? SourceBounds.CenterY);
    public static double InstanceAngle(DynamicArrayParameters p,long index) => p.InstanceCount <= 1 ? 0
        : (p.Clockwise ? 1 : -1) * p.TotalAngle * index / (p.TotalAngle == 360 ? p.InstanceCount : p.InstanceCount - 1L);
    private static Point CirclePoint(DynamicArrayParameters p,long index)
    {
        var angle = ((p.StartAngle + InstanceAngle(p,index)) % 360) * Math.PI / 180;
        return new(p.CentreX!.Value+p.Radius*Math.Cos(angle),p.CentreY!.Value+p.Radius*Math.Sin(angle));
    }
    public Point CirclePosition(long index) => CirclePoint(Parameters,index);
    /// <summary>One placement contract for drawing, hit testing, bounds and explicit conversion.</summary>
    public Func<long,DocumentAffine> CreatePlacementProvider()
    {
        var p = Parameters;
        if(p.Layout is {} layout)return ResolveRoute(layout).Provider(p,SourceBounds);
        if (p.Mode == DynamicRepeatMode.Grid)
        {
            var x = StepX; var y = StepY;
            return i => DocumentAffine.Translation(i % p.Columns * x,i / p.Columns * y);
        }
        var first = CirclePoint(p,0);
        return i =>
        {
            if (i == 0) return DocumentAffine.Identity;
            var position = CirclePoint(p,i);
            return DocumentAffine.Translation(position.X-first.X,position.Y-first.Y) *
                (p.FollowRotation ? DocumentAffine.Around(first,DocumentAffine.Rotation(InstanceAngle(p,i))) : DocumentAffine.Identity);
        };
    }
    private static ShapeBounds LocalBounds(IShape shape, DocumentAffine parent)
    {
        var matrix = parent * shape.DocumentTransform;
        if (shape is not IGroupShape group) return AffineGeometry.TransformBounds(AffineGeometry.NativeBounds(shape), matrix);
        var bounds = group.Children.Select(child => LocalBounds(child, matrix)).ToArray();
        return bounds.Length == 0 ? default : new(bounds.Min(b => b.MinX), bounds.Min(b => b.MinY), bounds.Max(b => b.MaxX), bounds.Max(b => b.MaxY));
    }
    private static void ValidateExtent(ShapeBounds b, DynamicArrayParameters candidate)
    {
        if(candidate.Layout is {} recipe){
            var placement=recipe.Provider(candidate,b);
            for(long i=0;i<candidate.Occurrences;i++){
                var box=AffineGeometry.TransformBounds(b,placement(i));
                if(!double.IsFinite(box.MinX+box.MinY+box.MaxX+box.MaxY)||
                    Math.Max(Math.Max(Math.Abs(box.MinX),Math.Abs(box.MaxX)),Math.Max(Math.Abs(box.MinY),Math.Abs(box.MaxY)))>ProjectPersistenceLimits.MaxCoordinateMagnitude)
                    throw new DynamicArrayComplexityException();
            }
            return;
        }
        if (candidate.Mode == DynamicRepeatMode.Circular)
        {
            var first = CirclePoint(candidate,0);
            var extent = candidate.Radius + Math.Max(Math.Abs(candidate.CentreX!.Value),Math.Abs(candidate.CentreY!.Value)) +
                Math.Sqrt(Math.Pow(Math.Max(Math.Abs(b.MinX-first.X),Math.Abs(b.MaxX-first.X)),2)+
                    Math.Pow(Math.Max(Math.Abs(b.MinY-first.Y),Math.Abs(b.MaxY-first.Y)),2));
            if (!double.IsFinite(extent) || extent > ProjectPersistenceLimits.MaxCoordinateMagnitude) throw new DynamicArrayComplexityException();
            return;
        }
        var x = b.MaxX + (b.Width + candidate.GapX) * (candidate.Columns - 1L);
        var y = b.MaxY + (b.Height + candidate.GapY) * (candidate.Rows - 1L);
        if (!double.IsFinite(x + y) || Math.Max(Math.Abs(x), Math.Abs(y)) > ProjectPersistenceLimits.MaxCoordinateMagnitude)
            throw new DynamicArrayComplexityException();
    }
    public override ShapeBounds GetWorldBounds()
    {
        if (Children.Count == 0) return default;
        if (Parameters.Layout!=null || Parameters.Mode == DynamicRepeatMode.Circular)
        {
            var source = SourceBounds; var outer = AffineGeometry.EffectiveTransform(this); var placement = CreatePlacementProvider();
            var bounds = AffineGeometry.TransformBounds(source,outer*placement(0));
            for (long i = 1; i < Parameters.Occurrences; i++)
            {
                var cell = AffineGeometry.TransformBounds(source,outer * placement(i));
                bounds = new(Math.Min(bounds.MinX,cell.MinX),Math.Min(bounds.MinY,cell.MinY),Math.Max(bounds.MaxX,cell.MaxX),Math.Max(bounds.MaxY,cell.MaxY));
            }
            return bounds;
        }
        var b = Source.GetWorldBounds(); var matrix = AffineGeometry.EffectiveTransform(this);
        var dx = (Parameters.Columns - 1L) * StepX; var dy = (Parameters.Rows - 1L) * StepY;
        var offsets = new[] { new Point(0, 0), new Point(matrix.A * dx, matrix.B * dx),
            new Point(matrix.C * dy, matrix.D * dy), new Point(matrix.A * dx + matrix.C * dy, matrix.B * dx + matrix.D * dy) };
        return new(b.MinX + offsets.Min(p => p.X), b.MinY + offsets.Min(p => p.Y),
            b.MaxX + offsets.Max(p => p.X), b.MaxY + offsets.Max(p => p.Y));
    }
    public bool HitTest(Point world, double tolerance)
    {
        var matrix = AffineGeometry.EffectiveTransform(this); var p = matrix.Inverse().Apply(world); var b = SourceBounds;
        if (Parameters.Layout!=null || Parameters.Mode == DynamicRepeatMode.Circular)
        {
            var placement = CreatePlacementProvider();
            for (long i = Parameters.Occurrences - 1; i >= 0; i--)
            {
                if(Parameters.Layout?.Opacity(i,Parameters)==0)continue;
                var sourcePoint = placement(i).Inverse().Apply(p);
                if (ShapeHitTester.HitTest(Source,matrix.Apply(sourcePoint),tolerance)) return true;
            }
            return false;
        }
        var stepX = b.Width + Parameters.GapX; var stepY = b.Height + Parameters.GapY;
        var column = stepX == 0 ? 0 : (long)Math.Floor((p.X - b.MinX) / stepX);
        var row = stepY == 0 ? 0 : (long)Math.Floor((p.Y - b.MinY) / stepY);
        column = Math.Clamp(column, 0, Parameters.Columns - 1L); row = Math.Clamp(row, 0, Parameters.Rows - 1L);
        for (var y = Math.Max(0, row - 1); y <= Math.Min(Parameters.Rows - 1L, row + 1); y++)
        for (var x = Math.Max(0, column - 1); x <= Math.Min(Parameters.Columns - 1L, column + 1); x++)
        {
            var delta = matrix.Apply(new Point(x * stepX, y * stepY)); var origin = matrix.Apply(new Point(0, 0));
            if (ShapeHitTester.HitTest(Source, new(world.X - delta.X + origin.X, world.Y - delta.Y + origin.Y), tolerance)) return true;
        }
        return false;
    }
    public GroupShape Materialize()
    {
        DynamicArrayPolicy.Require(Source, Parameters);
        var nodes = GroupHierarchy.Nodes(Source).LongCount();
        var points = GroupHierarchy.Leaves(Source).Sum(s => (long)s.Points.Count);
        if (nodes * Parameters.Occurrences > ProjectPersistenceLimits.MaxTotalNodes ||
            points * Parameters.Occurrences > ProjectPersistenceLimits.MaxTotalPoints)
            throw new DynamicArrayComplexityException();
        var placement = CreatePlacementProvider();
        var copies = new List<IShape>();
        for (long i = 0; i < Parameters.Occurrences; i++)
        {
            if(Parameters.Layout?.Opacity(i,Parameters)==0)continue;
            var copy = Source.Clone();
            if(Parameters.Layout is {} layout){
                copy.VisualStyle.Opacity*=layout.Opacity(i,Parameters);
                if(layout.Color(i) is int index && index>=0)
                    foreach(var leaf in GroupHierarchy.Leaves(copy).Where(s=>s is not ImageShape))leaf.VisualStyle.FillColor=VectorColor.Parse(layout.Palette[index]);
            }
            copy.DocumentTransform = placement(i) * copy.DocumentTransform;
            copies.Add(copy);
        }
        var group = new GroupShape(copies, name: Name) { DocumentTransform = DocumentTransform, IsVisible = IsVisible, IsLocked = IsLocked, EditingLocks = EditingLocks };
        group.VisualStyle.Opacity = VisualStyle.Opacity;
        return group;
    }
    public override IShape Clone() => new DynamicArrayShape(Source.Clone(), PortableParameters, name: Name, preserveSourcePlacement: true)
        { DocumentTransform = DocumentTransform, AffinePivot = AffinePivot, IsVisible = IsVisible,
          IsLocked = IsLocked, EditingLocks = EditingLocks, IsFlattened = IsFlattened };
    public override void Translate(double x, double y)
    {
        if (!IsLocked) AffineGeometry.ApplyWorld(new[] { (IShape)this }, DocumentAffine.Translation(x, y));
    }
}
