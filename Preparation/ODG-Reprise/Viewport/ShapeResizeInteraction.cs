// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Linq;
using OpenDarkLivery.Candidate.Core;
using WorldPoint = OpenDarkLivery.Candidate.Core.Point;

namespace OpenDarkLivery.Candidate.Viewport;

public sealed class ShapeResizeInteraction : ITransformationDragInteraction
{
    public const double MinimumDimensionMm = 0.1;
    private const double RelativeRoundoff = 64 * 2.220446049250313e-16;

    private readonly IShape _shape;
    private readonly CloneTransform? _initialCloneTransform;
    private readonly double _visualRotation;
    private readonly LocalBounds _initialBounds;
    private readonly double _centerFractionX;
    private readonly double _centerFractionY;
    private readonly bool _isIsotropic;
    private readonly bool _preserveCornerAspectRatio;
    private readonly double? _initialTextFontSize;
    private readonly double _initialTextScaleX;
    private readonly double _initialTextScaleY;
    private readonly string? _initialRenderedFontFamily;
    private readonly bool _initialFontAvailable;
    private readonly TextRenderBounds? _initialTextBounds;
    private readonly Action<ITextShape>? _measureText;
    private readonly RotationPivotMode _initialPivotMode;
    private readonly WorldPoint _initialPivot;
    private readonly (Guid Id, double Radius, CornerProfile Profile)[] _initialPathCornerRadii;
    private readonly IShapeStateSnapshot? _initialPathState;
    private readonly WorldPoint[] _initialPathPoints;
    private readonly ShapeBounds _initialPathDomain;

    private ShapeResizeInteraction(
        IShape shape,
        TransformationHandleKind handle,
        WorldPoint pointerWorld,
        bool preserveCornerAspectRatio,
        Action<ITextShape>? measureText)
    {
        _shape = shape;
        _initialCloneTransform = (shape as LinkedCloneShape)?.Transform;
        ShapeId = shape.Id;
        HandleKind = handle;
        InitialPointerWorld = pointerWorld;
        InitialCenter = new WorldPoint(shape.PositionX, shape.PositionY);
        InitialWidth = shape.Width;
        InitialHeight = shape.Height;
        InitialRotationDegrees = shape.RotationDegrees;
        _visualRotation = shape is LinkedCloneShape { IsGuideClone: true } ? 0 : ReflectionGeometry.VisualRotation(shape);
        _initialBounds = CalculateLocalBounds(shape, InitialCenter, _visualRotation);
        _centerFractionX = _initialBounds.Width == 0 ? .5 : -_initialBounds.MinX / _initialBounds.Width;
        _centerFractionY = _initialBounds.Height == 0 ? .5 : -_initialBounds.MinY / _initialBounds.Height;
        var nativePath = GroupResizeInteraction.NativePath(shape);
        _initialPathState = nativePath != null ? ShapeStateCapture.Capture(shape) : null;
        _initialPathPoints = nativePath == null ? Array.Empty<WorldPoint>() : nativePath.Nodes.Select(n => n.Position)
            .Concat(nativePath.Segments.OfType<PathCubicBezierSegment>().SelectMany(c => new[] { c.Control1, c.Control2 })).ToArray();
        if (_initialPathPoints.Length > 0) _initialPathDomain = new(_initialPathPoints.Min(p => p.X), _initialPathPoints.Min(p => p.Y),
            _initialPathPoints.Max(p => p.X), _initialPathPoints.Max(p => p.Y));
        _isIsotropic = shape is ShapeBase { Type: ShapeType.Circle } or ITriangleShape { Kind: TriangleKind.Equilateral };
        _preserveCornerAspectRatio = preserveCornerAspectRatio &&
            shape.Type is ShapeType.Rectangle or ShapeType.Circle or ShapeType.Ellipse or ShapeType.Text or
                ShapeType.Triangle or ShapeType.Diamond or ShapeType.RegularPolygon or ShapeType.Star or ShapeType.Path or ShapeType.VectorMaster or ShapeType.Image;
        _initialTextFontSize = shape is ITextShape text ? text.FontSize : null;
        _initialTextScaleX = (shape as ITextShape)?.ScaleX ?? 1;
        _initialTextScaleY = (shape as ITextShape)?.ScaleY ?? 1;
        _initialRenderedFontFamily = (shape as ITextShape)?.RenderedFontFamilyName;
        _initialFontAvailable = (shape as ITextShape)?.IsFontAvailable ?? true;
        _initialTextBounds = (shape as ITextShape)?.RenderBounds;
        _measureText = measureText;
        _initialPivotMode = shape.RotationPivotMode;
        _initialPivot = new WorldPoint(shape.RotationPivotX, shape.RotationPivotY);
        _initialPathCornerRadii = nativePath is { } path
            ? path.Nodes.Select(node => (node.Id, node.CornerRadius, node.CornerProfile)).ToArray()
            : Array.Empty<(Guid, double, CornerProfile)>();
    }

    public Guid ShapeId { get; }
    public IShape Shape => _shape;
    public TransformationHandleKind HandleKind { get; }
    public WorldPoint InitialPointerWorld { get; }
    public WorldPoint InitialCenter { get; }
    public double InitialWidth { get; }
    public double InitialHeight { get; }
    public double InitialRotationDegrees { get; }
    public bool HasChanged => _initialPathState != null ? !_initialPathState.StateEquals(ShapeStateCapture.Capture(_shape)) :
        _shape is ITextShape text && _initialTextFontSize.HasValue
        ? Math.Abs(text.FontSize - _initialTextFontSize.Value) > GeometryConstants.Tolerance ||
          Math.Abs(text.ScaleX - _initialTextScaleX) > GeometryConstants.Tolerance ||
          Math.Abs(text.ScaleY - _initialTextScaleY) > GeometryConstants.Tolerance
        : _shape.Width != InitialWidth || _shape.Height != InitialHeight;

    public static bool CanResize(IShape shape, TransformationHandleKind handle) =>
        shape is LinkedCloneShape && (shape.Width <= GeometryConstants.Tolerance || shape.Height <= GeometryConstants.Tolerance) ? false :
        shape is ITextShape or LinkedCloneShape ? IsResizeHandle(handle) :
        shape.Type is ShapeType.Rectangle or ShapeType.Circle or ShapeType.Ellipse or ShapeType.Triangle or ShapeType.Diamond or
            ShapeType.RegularPolygon or ShapeType.Star or ShapeType.Path or ShapeType.VectorMaster or ShapeType.Image && IsResizeHandle(handle);

    public static ShapeResizeInteraction Begin(
        IShape shape,
        TransformationHandleKind handle,
        WorldPoint pointerWorld,
        bool preserveCornerAspectRatio = true,
        Action<ITextShape>? measureText = null)
    {
        ArgumentNullException.ThrowIfNull(shape);
        if (!CanResize(shape, handle))
            throw new NotSupportedException("Cette forme ou cette poignée n'est pas redimensionnable dans 4I.8B.");
        return new ShapeResizeInteraction(shape, handle, pointerWorld, preserveCornerAspectRatio,measureText);
    }

    public bool PreservePosition { get; set; }
    public void Apply(WorldPoint currentPointerWorld)
    {
        if (!ShapeEditPolicy.CanEdit(null, _shape, ShapeEditingLocks.Dimensions)) return;
        ApplyCore(currentPointerWorld);
        if (PreservePosition || (_shape.EditingLocks & ShapeEditingLocks.Position) != 0)
            _shape.MoveTo(InitialCenter.X, InitialCenter.Y);
    }
    private void ApplyCore(WorldPoint currentPointerWorld)
    {
        if (_shape.Id != ShapeId)
            throw new InvalidOperationException("La forme active ne correspond plus au drag initial.");
        var initialPointerLocal = WorldToInitialLocal(InitialPointerWorld);
        var currentPointerLocal = WorldToInitialLocal(currentPointerWorld);
        var initialHandleLocal = HandlePoint(_initialBounds, HandleKind);
        var localPointer = new WorldPoint(
            initialHandleLocal.X + currentPointerLocal.X - initialPointerLocal.X,
            initialHandleLocal.Y + currentPointerLocal.Y - initialPointerLocal.Y);
        if (GroupResizeInteraction.NativePath(_shape) is { } path)
        {
            ApplyPath(path, localPointer, currentPointerWorld);
            return;
        }
        var target = _isIsotropic || (_shape is ITextShape && (IsCornerHandle(HandleKind) || _preserveCornerAspectRatio)) ||
            (_preserveCornerAspectRatio && IsCornerHandle(HandleKind))
            ? CalculateIsotropicBounds(localPointer)
            : CalculateFreeBounds(localPointer);
        if (_shape is ITextShape text)
        {
            ApplyText(text, target);
            return;
        }
        var scaleX = target.Width / _initialBounds.Width;
        var scaleY = target.Height / _initialBounds.Height;
        var width = InitialWidth * scaleX;
        var height = InitialHeight * scaleY;
        if (_isIsotropic || (_preserveCornerAspectRatio && IsCornerHandle(HandleKind)))
        {
            var scale = scaleX;
            width = InitialWidth * scale;
            height = InitialHeight * scale;
        }

        if (_shape is LinkedCloneShape clone && _initialCloneTransform is { } initial && !clone.IsLocked)
        {
            clone.Transform = initial;
            if (clone.IsGuideClone)
            {
                var previous = initial.GuideDimensions ?? new GuideCloneDimensions(1, 1);
                clone.Resize(InitialWidth * Math.Clamp(scaleX, .001 / previous.X, 1000 / previous.X),
                    InitialHeight * Math.Clamp(scaleY, .001 / previous.Y, 1000 / previous.Y));
            }
            else clone.Transform = initial with { ScaleX = Math.Clamp(initial.ScaleX * scaleX, .001, 1000), ScaleY = Math.Clamp(initial.ScaleY * scaleY, .001, 1000) };
        }
        else _shape.Resize(width, height);
        var canonicalLocal = new WorldPoint(
            target.MinX + target.Width * _centerFractionX,
            target.MinY + target.Height * _centerFractionY);
        var canonicalWorld = InitialLocalToWorld(canonicalLocal);
        _shape.MoveTo(canonicalWorld.X, canonicalWorld.Y);
        ApplyPathCornerRadiusPolicy(scaleX, scaleY);
    }

    public void Cancel()
    {
        if (_initialPathState != null) { _initialPathState.Restore(); return; }
        if (_shape is LinkedCloneShape clone && _initialCloneTransform is { } initial) { clone.Transform = initial; return; }
        if (_shape is not ITextShape text || !_initialTextFontSize.HasValue)
            return;
        text.FontSize = _initialTextFontSize.Value;
        text.ScaleX = _initialTextScaleX; text.ScaleY = _initialTextScaleY;
        text.UpdateRenderMetrics(InitialWidth / _initialTextScaleX, InitialHeight / _initialTextScaleY,
            _initialRenderedFontFamily ?? text.RenderedFontFamilyName, _initialFontAvailable,_initialTextBounds?.VisualBounds);
        text.RotationDegrees = InitialRotationDegrees;
        text.MoveTo(InitialCenter.X, InitialCenter.Y);
        if (_initialPivotMode == RotationPivotMode.Custom)
            text.SetRotationPivot(_initialPivot);
        else
            text.ResetRotationPivot();
    }

    internal DocumentAffine PreviewPath(WorldPoint currentPointerWorld)
    {
        var initialLocal = WorldToInitialLocal(InitialPointerWorld);
        var currentLocal = WorldToInitialLocal(currentPointerWorld);
        var handle = HandlePoint(_initialBounds, HandleKind);
        return CalculatePathProjection(new(handle.X + currentLocal.X - initialLocal.X,
            handle.Y + currentLocal.Y - initialLocal.Y), currentPointerWorld).Delta;
    }

    private void ApplyPath(ITypedPathShape path, WorldPoint pointer, WorldPoint worldPointer)
    {
        _initialPathState!.Restore();
        var projection = CalculatePathProjection(pointer, worldPointer);
        if (projection.Delta.IsIdentity) return;
        ReflectionGeometry.TransformPath(path, projection.Delta.Apply);
        ApplyPathCornerRadiusPolicy(projection.ScaleX, projection.ScaleY);
    }

    private (DocumentAffine Delta, double ScaleX, double ScaleY) CalculatePathProjection(WorldPoint pointer, WorldPoint worldPointer)
    {
        // Every sample comes from the initial canonical geometry, including after
        // crossing the anchor. No width/height request is sent to ShapeBase.Resize.
        if (worldPointer.Equals(InitialPointerWorld)) return (DocumentAffine.Identity, 1, 1);
        var anchor = HandlePoint(_initialBounds, Opposite(HandleKind));
        var handle = HandlePoint(_initialBounds, HandleKind);
        var span = Math.Max(_initialBounds.Width, _initialBounds.Height);
        // Rotation back into the initial frame can leave a few ULPs on a zero
        // axis. Treat those as inactive without flattening any canonical points.
        var roundoff = RelativeRoundoff * Math.Max(1, span);
        var activeX = _initialBounds.Width > roundoff && (AffectsWest(HandleKind) || AffectsEast(HandleKind));
        var activeY = _initialBounds.Height > roundoff && (AffectsNorth(HandleKind) || AffectsSouth(HandleKind));
        if (!activeX && !activeY) return (DocumentAffine.Identity, 1, 1); // This handle has no extent to scale.
        var sx = 1d; var sy = 1d;
        static double NonCollapsing(double scale, double extent)
        {
            var minimum = Math.Min(1, MinimumDimensionMm / extent);
            return Math.CopySign(Math.Max(Math.Abs(scale), minimum), scale == 0 ? 1 : scale);
        }
        if (_preserveCornerAspectRatio && IsCornerHandle(HandleKind))
        {
            // Normalize by the useful span, never by the shortest (possibly
            // zero or almost zero) side of a 1D bounding rectangle.
            var dx = activeX ? (handle.X - anchor.X) / span : 0;
            var dy = activeY ? (handle.Y - anchor.Y) / span : 0;
            var scale = (((pointer.X - anchor.X) / span) * dx + ((pointer.Y - anchor.Y) / span) * dy) /
                (dx * dx + dy * dy);
            sx = sy = NonCollapsing(scale, span);
        }
        else
        {
            if (activeX) sx = NonCollapsing((pointer.X - anchor.X) / (handle.X - anchor.X), _initialBounds.Width);
            if (activeY) sy = NonCollapsing((pointer.Y - anchor.Y) / (handle.Y - anchor.Y), _initialBounds.Height);
        }

        // Bound the affine displacement by the document's coordinate domain.
        // This also accounts for Bezier controls, which can exceed node bounds.
        var points = _initialPathPoints;
        WorldPoint Transform(WorldPoint point)
        {
            var local = WorldToInitialLocal(point);
            return InitialLocalToWorld(new WorldPoint(anchor.X + (local.X - anchor.X) * sx,
                anchor.Y + (local.Y - anchor.Y) * sy));
        }
        var fraction = 1d;
        // Most gestures are far inside the coordinate domain. Validate the
        // cached envelope first; only a boundary gesture needs exact point scans.
        var domainCorners = new[] { new WorldPoint(_initialPathDomain.MinX, _initialPathDomain.MinY),
            new WorldPoint(_initialPathDomain.MaxX, _initialPathDomain.MinY),
            new WorldPoint(_initialPathDomain.MaxX, _initialPathDomain.MaxY),
            new WorldPoint(_initialPathDomain.MinX, _initialPathDomain.MaxY) };
        var inside = domainCorners.Select(Transform).All(p => Math.Abs(p.X) <= GeometryConstants.MaxCoordinate && Math.Abs(p.Y) <= GeometryConstants.MaxCoordinate);
        foreach (var point in inside ? Array.Empty<WorldPoint>() : points)
        {
            var target = Transform(point);
            fraction = Math.Min(fraction, CoordinateFraction(point.X, target.X));
            fraction = Math.Min(fraction, CoordinateFraction(point.Y, target.Y));
        }
        // Leave room for rounding when reconstructing a point on the domain
        // boundary; otherwise the final matrix can overshoot by one ULP.
        if (fraction < 1) fraction *= 1 - RelativeRoundoff;
        sx = 1 + (sx - 1) * fraction;
        sy = 1 + (sy - 1) * fraction;
        // Retain the existing cardinal components exactly. Math.Cos(90°)
        // would introduce a nonzero width into a canonical vertical path.
        var (cosine, sine) = RotationComponents(_visualRotation);
        var frame = new DocumentAffine(cosine, sine, -sine, cosine, InitialCenter.X, InitialCenter.Y);
        var delta = frame * DocumentAffine.Around(anchor, DocumentAffine.Scale(sx, sy)) * frame.Inverse();
        return (delta, Math.Abs(sx), Math.Abs(sy));
    }

    private static double CoordinateFraction(double initial, double target)
    {
        var limit = GeometryConstants.MaxCoordinate;
        return target > limit ? (limit - initial) / (target - initial) :
            target < -limit ? (-limit - initial) / (target - initial) : 1;
    }

    private void ApplyText(ITextShape text, LocalBounds requestedTarget)
    {
        var initialFontSize = _initialTextFontSize!.Value;
        var factorX = requestedTarget.Width / _initialBounds.Width;
        var factorY = requestedTarget.Height / _initialBounds.Height;
        if (!double.IsFinite(factorX) || !double.IsFinite(factorY))
            throw new InvalidOperationException("Le facteur de redimensionnement du texte est invalide.");
        if (IsCornerHandle(HandleKind) || _preserveCornerAspectRatio)
        {
            var uniform = Math.Clamp(factorX, TextShape.MinFontSize / initialFontSize,
                TextShape.MaxFontSize / initialFontSize);
            factorX = uniform; factorY = uniform;
            text.FontSize = Math.Clamp(initialFontSize * uniform, TextShape.MinFontSize, TextShape.MaxFontSize);
            text.ScaleX = _initialTextScaleX; text.ScaleY = _initialTextScaleY;
        }
        else
        {
            factorX = Math.Clamp(factorX, TextShape.MinScale / _initialTextScaleX, TextShape.MaxScale / _initialTextScaleX);
            factorY = Math.Clamp(factorY, TextShape.MinScale / _initialTextScaleY, TextShape.MaxScale / _initialTextScaleY);
            text.FontSize = initialFontSize;
            text.ScaleX = _initialTextScaleX * factorX;
            text.ScaleY = _initialTextScaleY * factorY;
        }
        var opposite = HandlePoint(_initialBounds, Opposite(HandleKind));
        var width = InitialWidth * factorX;
        var height = InitialHeight * factorY;
        var localFactorX=width/text.ScaleX/(_initialTextBounds!.LayoutBounds.Width);
        var localFactorY=height/text.ScaleY/(_initialTextBounds.LayoutBounds.Height);
        var visual=_initialTextBounds.VisualBounds;
        text.UpdateRenderMetrics(width / text.ScaleX, height / text.ScaleY,
            _initialRenderedFontFamily ?? text.RenderedFontFamilyName, _initialFontAvailable,
            visual is { } v ? new ShapeBounds(v.MinX*localFactorX,v.MinY*localFactorY,v.MaxX*localFactorX,v.MaxY*localFactorY) : null);
        _measureText?.Invoke(text);
        // The visual rectangle is asymmetric around the documentary layout centre.
        // Anchor its actual opposite handle after shaping, without changing that pivot contract.
        var actualBounds=CalculateLocalBounds(text,new WorldPoint(text.PositionX,text.PositionY),_visualRotation);
        var actualOpposite=HandlePoint(actualBounds,Opposite(HandleKind));
        var canonicalLocal = new WorldPoint(opposite.X-actualOpposite.X,opposite.Y-actualOpposite.Y);
        var canonicalWorld = InitialLocalToWorld(canonicalLocal);
        text.MoveTo(canonicalWorld.X, canonicalWorld.Y);
    }

    private static LocalBounds BoundsFromAnchor(WorldPoint opposite, double width, double height, TransformationHandleKind handle) => handle switch
    {
        TransformationHandleKind.NorthWest => new LocalBounds(opposite.X - width, opposite.Y - height, opposite.X, opposite.Y),
        TransformationHandleKind.North => new LocalBounds(opposite.X - width / 2, opposite.Y - height, opposite.X + width / 2, opposite.Y),
        TransformationHandleKind.NorthEast => new LocalBounds(opposite.X, opposite.Y - height, opposite.X + width, opposite.Y),
        TransformationHandleKind.East => new LocalBounds(opposite.X, opposite.Y - height / 2, opposite.X + width, opposite.Y + height / 2),
        TransformationHandleKind.SouthEast => new LocalBounds(opposite.X, opposite.Y, opposite.X + width, opposite.Y + height),
        TransformationHandleKind.South => new LocalBounds(opposite.X - width / 2, opposite.Y, opposite.X + width / 2, opposite.Y + height),
        TransformationHandleKind.SouthWest => new LocalBounds(opposite.X - width, opposite.Y, opposite.X, opposite.Y + height),
        TransformationHandleKind.West => new LocalBounds(opposite.X - width, opposite.Y - height / 2, opposite.X, opposite.Y + height / 2),
        _ => throw new NotSupportedException()
    };

    private void ApplyPathCornerRadiusPolicy(double scaleX, double scaleY)
    {
        if (GroupResizeInteraction.NativePath(_shape) is not { } path || _initialPathCornerRadii.Length == 0)
            return;

        // Locked corner handles are isotropic and scale circular radii exactly.
        // A side handle is anisotropic: retaining a circular arc rules out separate
        // X/Y radii, so use the smaller axis factor. This preserves circularity and
        // prevents a radius from outrunning the shorter adjacent geometry.
        var radiusScale = _preserveCornerAspectRatio && IsCornerHandle(HandleKind)
            ? scaleX
            : Math.Min(scaleX, scaleY);
        foreach (var corners in _initialPathCornerRadii.GroupBy(c => (c.Profile, Radius: c.Radius * radiusScale)))
            path.SetCorner(corners.Select(c => c.Id), corners.Key.Profile, corners.Key.Radius);
    }

    private LocalBounds CalculateFreeBounds(WorldPoint pointer)
    {
        var minX = _initialBounds.MinX;
        var minY = _initialBounds.MinY;
        var maxX = _initialBounds.MaxX;
        var maxY = _initialBounds.MaxY;
        if (AffectsWest(HandleKind))
            minX = Math.Min(pointer.X, maxX - MinimumDimensionMm);
        if (AffectsEast(HandleKind))
            maxX = Math.Max(pointer.X, minX + MinimumDimensionMm);
        if (AffectsNorth(HandleKind))
            minY = Math.Min(pointer.Y, maxY - MinimumDimensionMm);
        if (AffectsSouth(HandleKind))
            maxY = Math.Max(pointer.Y, minY + MinimumDimensionMm);
        return new LocalBounds(minX, minY, maxX, maxY);
    }

    private LocalBounds CalculateIsotropicBounds(WorldPoint pointer)
    {
        var handle = HandlePoint(_initialBounds, HandleKind);
        var opposite = HandlePoint(_initialBounds, Opposite(HandleKind));
        var directionX = handle.X - opposite.X;
        var directionY = handle.Y - opposite.Y;
        var denominator = directionX * directionX + directionY * directionY;
        var scale = ((pointer.X - opposite.X) * directionX +
                     (pointer.Y - opposite.Y) * directionY) / denominator;
        var minimumScale = _initialTextFontSize.HasValue
            ? TextShape.MinFontSize / _initialTextFontSize.Value
            : MinimumDimensionMm / Math.Min(_initialBounds.Width, _initialBounds.Height);
        scale = Math.Max(scale, minimumScale);
        var width = _initialBounds.Width * scale;
        var height = _initialBounds.Height * scale;

        return HandleKind switch
        {
            TransformationHandleKind.East => new LocalBounds(opposite.X, opposite.Y - height / 2, opposite.X + width, opposite.Y + height / 2),
            TransformationHandleKind.West => new LocalBounds(opposite.X - width, opposite.Y - height / 2, opposite.X, opposite.Y + height / 2),
            TransformationHandleKind.North => new LocalBounds(opposite.X - width / 2, opposite.Y - height, opposite.X + width / 2, opposite.Y),
            TransformationHandleKind.South => new LocalBounds(opposite.X - width / 2, opposite.Y, opposite.X + width / 2, opposite.Y + height),
            TransformationHandleKind.NorthWest => new LocalBounds(opposite.X - width, opposite.Y - height, opposite.X, opposite.Y),
            TransformationHandleKind.NorthEast => new LocalBounds(opposite.X, opposite.Y - height, opposite.X + width, opposite.Y),
            TransformationHandleKind.SouthEast => new LocalBounds(opposite.X, opposite.Y, opposite.X + width, opposite.Y + height),
            TransformationHandleKind.SouthWest => new LocalBounds(opposite.X - width, opposite.Y, opposite.X, opposite.Y + height),
            _ => throw new NotSupportedException()
        };
    }

    private WorldPoint WorldToInitialLocal(WorldPoint world)
    {
        var (cosine, sine) = RotationComponents(_visualRotation);
        var x = world.X - InitialCenter.X;
        var y = world.Y - InitialCenter.Y;
        return new WorldPoint(x * cosine + y * sine, -x * sine + y * cosine);
    }

    private WorldPoint InitialLocalToWorld(WorldPoint local)
    {
        var (cosine, sine) = RotationComponents(_visualRotation);
        return new WorldPoint(
            InitialCenter.X + local.X * cosine - local.Y * sine,
            InitialCenter.Y + local.X * sine + local.Y * cosine);
    }

    private static LocalBounds CalculateLocalBounds(IShape shape, WorldPoint center, double rotation)
    {
        if (shape is LinkedCloneShape { IsGuideClone: true })
        {
            var bounds = shape.GetWorldBounds();
            return new LocalBounds(bounds.MinX - center.X, bounds.MinY - center.Y,
                bounds.MaxX - center.X, bounds.MaxY - center.Y);
        }

        if (shape is IStarShape star)
        {
            return new LocalBounds(
                -star.OuterWidth / 2,
                -star.OuterHeight / 2,
                star.OuterWidth / 2,
                star.OuterHeight / 2);
        }
        if (shape.Type is ShapeType.Circle or ShapeType.Ellipse || shape is IRegularPolygonShape)
            return new LocalBounds(-shape.Width / 2, -shape.Height / 2, shape.Width / 2, shape.Height / 2);

        var (cosine, sine) = RotationComponents(rotation);
        if (GroupResizeInteraction.NativePath(shape) is { } path)
        {
            var matrix = new DocumentAffine(cosine, -sine, sine, cosine, 0, 0);
            var bounds = AffineGeometry.PathBounds(path, matrix); var origin = matrix.Apply(center);
            return new(bounds.MinX - origin.X, bounds.MinY - origin.Y, bounds.MaxX - origin.X, bounds.MaxY - origin.Y);
        }
        var local = TextRenderBounds.SelectionPoints(shape).Select(point =>
        {
            var x = point.X - center.X;
            var y = point.Y - center.Y;
            return new WorldPoint(x * cosine + y * sine, -x * sine + y * cosine);
        }).ToArray();
        return new LocalBounds(
            local.Min(point => point.X),
            local.Min(point => point.Y),
            local.Max(point => point.X),
            local.Max(point => point.Y));
    }

    private static (double Cosine, double Sine) RotationComponents(double degrees)
    {
        // Keep cardinal 1D geometry exactly horizontal/vertical across frames.
        var normalized = (degrees % 360 + 360) % 360;
        return normalized switch
        {
            0 => (1, 0), 90 => (0, 1), 180 => (-1, 0), 270 => (0, -1),
            _ => (Math.Cos(degrees * Math.PI / 180), Math.Sin(degrees * Math.PI / 180))
        };
    }

    private static bool IsResizeHandle(TransformationHandleKind handle) =>
        handle is >= TransformationHandleKind.NorthWest and <= TransformationHandleKind.West;
    private static bool IsCornerHandle(TransformationHandleKind handle) =>
        handle is TransformationHandleKind.NorthWest or TransformationHandleKind.NorthEast or
            TransformationHandleKind.SouthEast or TransformationHandleKind.SouthWest;
    private static bool AffectsWest(TransformationHandleKind handle) =>
        handle is TransformationHandleKind.NorthWest or TransformationHandleKind.West or TransformationHandleKind.SouthWest;
    private static bool AffectsEast(TransformationHandleKind handle) =>
        handle is TransformationHandleKind.NorthEast or TransformationHandleKind.East or TransformationHandleKind.SouthEast;
    private static bool AffectsNorth(TransformationHandleKind handle) =>
        handle is TransformationHandleKind.NorthWest or TransformationHandleKind.North or TransformationHandleKind.NorthEast;
    private static bool AffectsSouth(TransformationHandleKind handle) =>
        handle is TransformationHandleKind.SouthWest or TransformationHandleKind.South or TransformationHandleKind.SouthEast;

    private static TransformationHandleKind Opposite(TransformationHandleKind handle) => handle switch
    {
        TransformationHandleKind.NorthWest => TransformationHandleKind.SouthEast,
        TransformationHandleKind.North => TransformationHandleKind.South,
        TransformationHandleKind.NorthEast => TransformationHandleKind.SouthWest,
        TransformationHandleKind.East => TransformationHandleKind.West,
        TransformationHandleKind.SouthEast => TransformationHandleKind.NorthWest,
        TransformationHandleKind.South => TransformationHandleKind.North,
        TransformationHandleKind.SouthWest => TransformationHandleKind.NorthEast,
        TransformationHandleKind.West => TransformationHandleKind.East,
        _ => throw new NotSupportedException()
    };

    private static WorldPoint HandlePoint(LocalBounds bounds, TransformationHandleKind handle) => handle switch
    {
        TransformationHandleKind.NorthWest => new WorldPoint(bounds.MinX, bounds.MinY),
        TransformationHandleKind.North => new WorldPoint(bounds.CenterX, bounds.MinY),
        TransformationHandleKind.NorthEast => new WorldPoint(bounds.MaxX, bounds.MinY),
        TransformationHandleKind.East => new WorldPoint(bounds.MaxX, bounds.CenterY),
        TransformationHandleKind.SouthEast => new WorldPoint(bounds.MaxX, bounds.MaxY),
        TransformationHandleKind.South => new WorldPoint(bounds.CenterX, bounds.MaxY),
        TransformationHandleKind.SouthWest => new WorldPoint(bounds.MinX, bounds.MaxY),
        TransformationHandleKind.West => new WorldPoint(bounds.MinX, bounds.CenterY),
        _ => throw new NotSupportedException()
    };

    private readonly record struct LocalBounds(double MinX, double MinY, double MaxX, double MaxY)
    {
        public double Width => MaxX - MinX;
        public double Height => MaxY - MinY;
        public double CenterX => (MinX + MaxX) / 2;
        public double CenterY => (MinY + MaxY) / 2;
    }
}
