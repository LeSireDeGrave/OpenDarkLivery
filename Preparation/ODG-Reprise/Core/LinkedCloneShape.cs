// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using OpenDarkLivery.Candidate.Core.Persistence;

namespace OpenDarkLivery.Candidate.Core;

public sealed record GuideCloneDimensions(double X, double Y)
{
    internal bool IsValid => double.IsFinite(X) && double.IsFinite(Y) &&
        X is >= .001 and <= 1000 && Y is >= .001 and <= 1000;
}

public sealed record CloneTransform(double X, double Y, double Rotation = 0, double ScaleX = 1, double ScaleY = 1,
    bool FlipY = false, [property: JsonConverter(typeof(ClonePivotConverter))] Point? Pivot = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GuideClonePlacement? GuidePlacement { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GuideCloneDimensions? GuideDimensions { get; init; }

    public void Validate()
    {
        if (!double.IsFinite(X) || !double.IsFinite(Y) || Math.Abs(X) > GeometryConstants.MaxCoordinate ||
            Math.Abs(Y) > GeometryConstants.MaxCoordinate || !double.IsFinite(Rotation) || Rotation is < 0 or >= 360 ||
            !double.IsFinite(ScaleX) || !double.IsFinite(ScaleY) || ScaleX is < .001 or > 1000 || ScaleY is < .001 or > 1000 ||
            GuidePlacement?.IsValid == false || GuideDimensions is { } dimensions && (GuidePlacement == null || !dimensions.IsValid) ||
            Pivot is { } p && (!double.IsFinite(p.X) || !double.IsFinite(p.Y) || Math.Abs(p.X) > GeometryConstants.MaxCoordinate || Math.Abs(p.Y) > GeometryConstants.MaxCoordinate))
            throw new InvalidDataException("Transformation du clone lié invalide.");
    }
}

/// <summary>The core Point is immutable; explicitly reconstruct the optional persisted pivot.</summary>
internal sealed class ClonePivotConverter : JsonConverter<Point>
{
    public override Point Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        using var value = JsonDocument.ParseValue(ref reader);
        var point = value.RootElement;
        if (point.ValueKind != JsonValueKind.Object || !point.TryGetProperty("X", out var x) || !point.TryGetProperty("Y", out var y) ||
            !x.TryGetDouble(out var px) || !y.TryGetDouble(out var py)) throw new JsonException("Pivot du clone invalide.");
        return new Point(px, py);
    }
    public override void Write(Utf8JsonWriter writer, Point point, JsonSerializerOptions options)
    { writer.WriteStartObject(); writer.WriteNumber("X", point.X); writer.WriteNumber("Y", point.Y); writer.WriteEndObject(); }
}

/// <summary>A document identity and local frame, not a copy of source content. The GUID is authoritative;
/// the resolver and materialized geometry are disposable runtime caches. Sources can be leaves or standard groups.</summary>
public sealed class LinkedCloneShape : IShape
{
    private Func<Guid, IShape?> _resolve;
    private Document? _document;
    internal void AttachDocument(IDocument document)
    {
        _document = document as Document;
        _resolve = id => System.Linq.Enumerable.FirstOrDefault(LinkedCloneService.Nodes(document), s => s.Id == id);
    }
    private CloneTransform _transform;
    private IShapeStateSnapshot? _sourceState;
    private CloneTransform? _renderTransform;
    private IShape? _rendered;

    internal void ReleaseProjection()
    {
        _rendered = null;
        _sourceState = null;
        _renderTransform = null;
    }

    internal static void ReleaseProjections(IEnumerable<IShape> roots)
    {
        foreach (var root in roots)
            foreach (var leaf in GroupHierarchy.Leaves(root))
                if (leaf is LinkedCloneShape clone) clone.ReleaseProjection();
    }

    public LinkedCloneShape(Guid sourceId, Func<Guid, IShape?> resolve, CloneTransform transform, Guid? id = null, string? name = null)
    {
        Id = id ?? Guid.NewGuid(); SourceId = sourceId; _resolve = resolve; transform.Validate(); _transform = transform;
        Name = name ?? "Clone lié";
        if (Id == Guid.Empty || sourceId == Guid.Empty || Id == sourceId) throw new InvalidDataException("Identité du clone lié invalide.");
    }
    public DocumentAffine DocumentTransform { get => AffineGeometry.GetTransform(this); set => AffineGeometry.SetTransform(this, value); }
    public Guid Id { get; }
    public Guid SourceId { get; }
    public IShape Source => (_resolve(SourceId) ?? CloneSourceResolutionScope.Find(SourceId)) is { } source && LinkedCloneReadScope.Supports(source)
        ? source : throw new InvalidDataException($"Source du clone {Name} absente, imbriquée ou invalide : {SourceId}.");
    public CloneTransform Transform { get => _transform; internal set { value.Validate(); _transform = value; } }
    public string Name { get; set; }
    public bool IsVisible { get; set; } = true;
    public bool IsLocked { get; set; }
    public ShapeEditingLocks EditingLocks { get; set; }
    public bool IsFlattened { get; set; }
    public bool IsSelected { get; set; }
    public object? Tag { get; set; }
    public ShapeType Type => Source.Type;
    // Return a detached read value: callers cannot write through to the source or diverge the cache.
    public ShapeVisualStyle VisualStyle => Materialize().VisualStyle.Clone();
    public List<Point> Points => new(Materialize().Points);
    public double PositionX { get => Transform.GuidePlacement != null ? GetWorldBounds().CenterX : Transform.X; set => MoveTo(value, PositionY); }
    public double PositionY { get => Transform.GuidePlacement != null ? GetWorldBounds().CenterY : Transform.Y; set => MoveTo(PositionX, value); }
    internal bool IsGuideClone => Transform.GuidePlacement != null;
    public double Width { get => IsGuideClone ? GetWorldBounds().Width : Materialize().Width; set => Resize(value, Height); }
    public double Height { get => IsGuideClone ? GetWorldBounds().Height : Materialize().Height; set => Resize(Width, value); }
    public double RotationDegrees { get => Transform.Rotation; set => Rotate(value - RotationDegrees); }
    public RotationPivotMode RotationPivotMode => Transform.Pivot.HasValue ? RotationPivotMode.Custom : RotationPivotMode.Center;
    public double RotationPivotX => Transform.Pivot?.X ?? PositionX;
    public double RotationPivotY => Transform.Pivot?.Y ?? PositionY;
    public ShapeBounds GetWorldBounds() => Materialize().GetWorldBounds();
    public void SetRotationPivot(Point pivot) { if (!IsLocked) Transform = Transform with { Pivot = pivot }; }
    public void ResetRotationPivot() { if (!IsLocked) Transform = Transform with { Pivot = null }; }
    public void MoveTo(double x, double y)
    {
        if (IsLocked) return;
        var dx = x - PositionX; var dy = y - PositionY;
        if (Transform.GuidePlacement != null)
        {
            var parent = AffineGeometry.ParentTransform(this);
            var toAdjustment = parent * DocumentTransform.Inverse() * parent.Inverse();
            var offset = toAdjustment.Apply(new(dx, dy));
            var origin = toAdjustment.Apply(default);
            Transform = Transform with
            {
                X = Transform.X + offset.X - origin.X, Y = Transform.Y + offset.Y - origin.Y,
                Pivot = Transform.Pivot is { } pivot ? new(pivot.X + dx, pivot.Y + dy) : null
            };
            return;
        }
        Transform = Transform with { X = x, Y = y, Pivot = Transform.Pivot is { } p ? new Point(p.X + dx, p.Y + dy) : null };
    }
    public void Translate(double x, double y) => MoveTo(PositionX + x, PositionY + y);
    public void Resize(double width, double height)
    {
        if (IsLocked) return;
        var guideBounds = IsGuideClone ? GetWorldBounds() : (ShapeBounds?)null;
        var currentWidth = guideBounds?.Width ?? Width;
        var currentHeight = guideBounds?.Height ?? Height;
        if (!double.IsFinite(width) || !double.IsFinite(height) || width < 0 || height < 0 ||
            currentWidth == 0 && width != 0 || currentHeight == 0 && height != 0 ||
            currentWidth > 0 && width == 0 || currentHeight > 0 && height == 0)
            throw new InvalidOperationException("Dimensions du clone non redimensionnables.");
        if (IsGuideClone)
        {
            var previous = Transform.GuideDimensions ?? new GuideCloneDimensions(1, 1);
            var x = currentWidth == 0 ? previous.X : previous.X * (width / currentWidth);
            var y = currentHeight == 0 ? previous.Y : previous.Y * (height / currentHeight);
            Transform = Transform with { GuideDimensions = x == 1 && y == 1 ? null : new(x, y) };
            return;
        }
        if (Source is IGroupShape)
        {
            var bounds = GetWorldBounds();
            var delta = DocumentAffine.Translation(bounds.CenterX, bounds.CenterY) *
                DocumentAffine.Scale(currentWidth == 0 ? 1 : width/currentWidth, currentHeight == 0 ? 1 : height/currentHeight) *
                DocumentAffine.Translation(-bounds.CenterX, -bounds.CenterY);
            AffineGeometry.ApplyWorld(new[] { (IShape)this }, delta);
            return;
        }
        Transform = Transform with { ScaleX = currentWidth == 0 ? Transform.ScaleX : Transform.ScaleX * width / currentWidth,
            ScaleY = currentHeight == 0 ? Transform.ScaleY : Transform.ScaleY * height / currentHeight };
    }
    public void Rotate(double degrees)
    {
        if (IsLocked) return;
        var pivot = new Point(RotationPivotX, RotationPivotY);
        var offset = ReflectionGeometry.RotateVector(new Point(PositionX - pivot.X, PositionY - pivot.Y), degrees);
        if (Transform.GuidePlacement != null)
        {
            var customPivot = Transform.Pivot;
            MoveTo(pivot.X + offset.X, pivot.Y + offset.Y);
            Transform = Transform with { Rotation = Normalize(RotationDegrees + degrees), Pivot = customPivot };
            return;
        }
        Transform = Transform with { X = pivot.X + offset.X, Y = pivot.Y + offset.Y, Rotation = Normalize(RotationDegrees + degrees) };
    }
    public void Reflect(ReflectionAxis axis)
    {
        if (IsLocked) return;
        var center = axis.Reflect(new Point(PositionX, PositionY));
        if (IsGuideClone)
        {
            var pivot = Transform.Pivot;
            MoveTo(center.X, center.Y);
            Transform = Transform with
            {
                Rotation = Normalize(2 * axis.AngleDegrees - RotationDegrees), FlipY = !Transform.FlipY,
                Pivot = pivot is { } point ? axis.Reflect(point) : null
            };
            return;
        }
        Transform = Transform with { X = center.X, Y = center.Y, Rotation = Normalize(2 * axis.AngleDegrees - RotationDegrees),
            FlipY = !Transform.FlipY, Pivot = Transform.Pivot is { } previousPivot ? axis.Reflect(previousPivot) : null };
    }
    private static double Normalize(double angle) => (angle % 360 + 360) % 360;

    /// <summary>Read-only rendering projection. Rebuild on any canonical source edit, including nodes and text.</summary>
    internal IShape Materialize()
    {
        if (LinkedCloneReadScope.FindProjection(this) is { } cached) return cached;
        var projection = BuildProjection();
        LinkedCloneReadScope.RecordProjection(this, projection);
        return projection;
    }

    private IShape BuildProjection()
    {
        var source = Source;
        var state = LinkedCloneReadScope.SourceState(source);
        if (Transform.GuidePlacement is { } guidePlacement)
        {
            if (_rendered == null || _sourceState == null || !LinkedCloneReadScope.Unchanged(_sourceState, state))
            {
                _rendered = CopyProjection(source, Id);
                _sourceState = state;
            }
            var parent = AffineGeometry.ParentTransform(this);
            var bounds = LinkedCloneReadScope.SourceBounds(source);
            var mapping = guidePlacement.Map(bounds);
            var center = mapping.Apply(new(bounds.CenterX, bounds.CenterY));
            var adjustment = DocumentAffine.Translation(Transform.X, Transform.Y) *
                DocumentAffine.Around(center, DocumentAffine.Rotation(Transform.Rotation) *
                    DocumentAffine.Scale(Transform.ScaleX, Transform.ScaleY * (Transform.FlipY ? -1 : 1)));
            var outer = parent * DocumentTransform * parent.Inverse();
            var projection = outer * adjustment * guidePlacement.Project(source, _rendered, bounds, _document);
            _rendered.DocumentTransform = projection;
            if (Transform.GuideDimensions != null || Transform.Rotation != 0 ||
                Transform.ScaleX != 1 || Transform.ScaleY != 1 || Transform.FlipY)
            {
                var placed = _rendered.GetWorldBounds();
                var target = outer.Apply(new(center.X + Transform.X, center.Y + Transform.Y));
                var dimensions = Transform.GuideDimensions ?? new GuideCloneDimensions(1, 1);
                _rendered.DocumentTransform = DocumentAffine.Translation(target.X, target.Y) *
                    DocumentAffine.Scale(dimensions.X, dimensions.Y) *
                    DocumentAffine.Translation(-placed.CenterX, -placed.CenterY) * projection;
            }
            _rendered.Name = Name;
            _rendered.IsSelected = IsSelected;
            _rendered.IsVisible = IsVisible;
            _rendered.IsFlattened = IsFlattened;
            return _rendered;
        }
        if (source is IGroupShape)
        {
            if (_rendered == null || _sourceState == null || !LinkedCloneReadScope.Unchanged(_sourceState, state))
            {
                _rendered = CopyProjection(source, Id);
                _sourceState = state;
            }
            // A group has no primitive Rotate/Resize contract. Its native children
            // retain their geometry and local frames; one affine placement owns the copy.
            var center = new Point(source.PositionX, source.PositionY);
            _rendered.DocumentTransform = AffineGeometry.EffectiveTransform(this) *
                DocumentAffine.Translation(Transform.X, Transform.Y) * DocumentAffine.Rotation(Transform.Rotation) *
                DocumentAffine.Scale(Transform.ScaleX, Transform.ScaleY * (Transform.FlipY ? -1 : 1)) *
                DocumentAffine.Translation(-center.X, -center.Y) * AffineGeometry.EffectiveTransform(source);
            _rendered.Name = Name; _rendered.IsSelected = IsSelected; _rendered.IsVisible = IsVisible;
            _rendered.IsFlattened = IsFlattened;
            return _rendered;
        }
        if (_rendered == null || _renderTransform != Transform || _sourceState == null || !LinkedCloneReadScope.Unchanged(_sourceState, state))
        {
            var copy = source.Clone(); copy.DocumentTransform = DocumentAffine.Identity; copy.IsLocked = false; copy.ResetRotationPivot();
            copy.Rotate(-source.RotationDegrees); copy.MoveTo(0, 0);
            if (copy is ILineShape line) line.Length *= Transform.ScaleX;
            else if (copy is ITextShape text)
            {
                text.ScaleX *= Transform.ScaleX; text.ScaleY *= Transform.ScaleY;
            }
            else if (Transform.ScaleX != 1 || Transform.ScaleY != 1)
            {
                if (copy.Type == ShapeType.Circle && Transform.ScaleX != Transform.ScaleY)
                {
                    var ellipse = new GeometryService().CreateShape(ShapeType.Ellipse, new Point(0, 0), copy.Width, copy.Height);
                    VisualStyleMapper.Apply(VisualStyleMapper.ToData(copy.VisualStyle), ellipse.VisualStyle); copy = ellipse;
                }
                copy.Resize(copy.Width * Transform.ScaleX, copy.Height * Transform.ScaleY);
            }
            if (Transform.FlipY) ReflectionGeometry.ReflectInPlace(copy, ReflectionAxis.Horizontal(0));
            copy.Rotate(Transform.Rotation); copy.MoveTo(Transform.X, Transform.Y);
            if (Transform.Pivot is { } pivot) copy.SetRotationPivot(pivot);
            _rendered = WithIdentity(copy, Id); _sourceState = state; _renderTransform = Transform;
        }
        var sourceFrame = DocumentAffine.Translation(source.PositionX, source.PositionY) * DocumentAffine.Rotation(source.RotationDegrees);
        var cloneFrame = DocumentAffine.Translation(Transform.X, Transform.Y) * DocumentAffine.Rotation(Transform.Rotation) *
            DocumentAffine.Scale(Transform.ScaleX, Transform.ScaleY * (Transform.FlipY ? -1 : 1));
        var placement = cloneFrame * sourceFrame.Inverse();
        _rendered.DocumentTransform = AffineGeometry.EffectiveTransform(this) * placement * source.DocumentTransform * placement.Inverse();
        _rendered.Name = Name; _rendered.IsSelected = IsSelected; _rendered.IsVisible = IsVisible;
        // The projection carries the clone's documentary state, including after snapshot
        // restoration or loading an older document. Resolving source geometry cannot set it.
        _rendered.IsFlattened = IsFlattened;
        return _rendered;
    }
    internal static IShape WithIdentity(IShape shape, Guid id)
    {
        if(shape is ImageShape image)return image.WithIdentity(id);
        if (shape is GroupShape group and not DynamicArrayShape) return group.CloneWithIdentity(id);
        var mapper = new DocumentNodeMapper(); var data = mapper.ToData(shape);
        if (data.Shape != null) data.Shape.Id = id;
        else if (data.Path != null) data.Path.Id = id;
        else if (data.Text != null) data.Text.Id = id;
        else if (data.Image != null) data.Image.Geometry.Id = id;
        else if (data.VectorMaster != null) data.VectorMaster.Geometry.Id = id;
        else if (data.Group != null) data.Group.Id = id;
        else throw new InvalidOperationException("Source de clone non matérialisable.");
        var result = mapper.FromData(data);
        if (result is ITextShape target && shape is ITextShape original)
            target.UpdateRenderMetrics(original.Width / original.ScaleX, original.Height / original.ScaleY, original.RenderedFontFamilyName, original.IsFontAvailable, original.RenderBounds.VisualBounds);
        return result;
    }

    private static IShape CopyProjection(IShape source, Guid id) =>
        source is ImageShape or GroupShape and not DynamicArrayShape
            ? WithIdentity(source, id) : WithIdentity(source.Clone(), id);

    public IShape IndependentCopy(bool preserveId = false)
    {
        var copy = CopyProjection(Materialize(), preserveId ? Id : Guid.NewGuid());
        ShapeEditPolicy.UnlockCopy(copy);
        copy.Name = Name; copy.IsVisible = IsVisible; copy.IsLocked = IsLocked; copy.EditingLocks = EditingLocks;
        copy.IsFlattened = IsFlattened; return copy;
    }
    public IShape Clone() => IndependentCopy();
}
