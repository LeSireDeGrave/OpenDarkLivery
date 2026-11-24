using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace OpenDarkLivery.Candidate.Core;

public enum ShapeType
{
    Line,
    Rectangle,
    Circle,
    Ellipse,
    Polygon,
    Triangle,
    Bezier,
    Polyline,
    Arc,
    Custom,
    RegularPolygon,
    Star,
    Spiral,
    Path,
    Group,
    Text,
    Diamond,
    Image,
    VectorMaster
}

public enum TriangleKind
{
    Equilateral,
    Isosceles,
    Right
}

public enum SpiralDirection
{
    Clockwise,
    CounterClockwise
}

public enum RotationPivotMode
{
    Center,
    Custom
}

public enum BooleanOperation
{
    Union,
    Difference,
    Intersection,
    Xor
}

public enum OffsetType
{
    Inside,
    Outside,
    Both
}

public static class GeometryConstants
{
    public const double Tolerance = 0.001;
    public const double MaxCoordinate = 10000.0;
    public const int MaxPoints = 100000;
    public const int MaxShapeNameLength = 512;
}

public readonly struct Point
{
    /// <summary>Coordonnée horizontale du modèle, exprimée en millimètres.</summary>
    public double X { get; }
    /// <summary>Coordonnée verticale du modèle, exprimée en millimètres.</summary>
    public double Y { get; }

    public Point(double x, double y)
    {
        X = x;
        Y = y;
    }

    public double DistanceTo(Point other) =>
        System.Math.Sqrt((X - other.X) * (X - other.X) + (Y - other.Y) * (Y - other.Y));

    public override string ToString() => $"({X:F3}, {Y:F3})";
}

/// <summary>Bounding box axis-alignée d'une forme dans le repère monde, en millimètres.</summary>
public readonly record struct ShapeBounds(double MinX, double MinY, double MaxX, double MaxY)
{
    public double Width => MaxX - MinX;
    public double Height => MaxY - MinY;
    public double CenterX => (MinX + MaxX) / 2;
    public double CenterY => (MinY + MaxY) / 2;
}

public interface IGeometryService
{
    IShape CreateShape(ShapeType type, params Point[] points);
    IShape CreateShape(ShapeType type, Point center, double width, double height);
    IShape CreateShape(ShapeType type, Point start, Point end);
    IShape CreateBezier(Point p0, Point p1, Point p2, Point p3);
    IShape BooleanOperation(IShape shape1, IShape shape2, BooleanOperation op);
    IShape Offset(IShape shape, double distance, OffsetType type);
    IShape Fillet(IShape shape, double radius);
    void AddNode(IPath path, Point position);
    void RemoveNode(IPath path, int index);
    void MoveNode(IPath path, int index, Point newPosition);
    bool IsValid(IShape shape);
    bool IsClosed(IPath path);
    double Area(IShape shape);
}

public interface IShape
{
    DocumentAffine DocumentTransform { get => AffineGeometry.GetTransform(this); set => AffineGeometry.SetTransform(this, value); }
    ReflectionState Reflection => default;
    Guid Id { get; }
    ShapeVisualStyle VisualStyle => ShapeVisualStyle.ForLegacyShape(this, Type);
    string Name { get; set; }
    bool IsVisible { get => true; set { } }
    bool IsLocked { get => false; set { } }
    ShapeEditingLocks EditingLocks { get => ShapeEditingLocks.None; set { } }
    /// <summary>True only after explicit flattening; geometry type does not imply this state.</summary>
    bool IsFlattened { get => false; set { } }
    double PositionX { get; set; }
    double PositionY { get; set; }
    double Width { get; set; }
    double Height { get; set; }
    double RotationDegrees { get; set; }
    RotationPivotMode RotationPivotMode => RotationPivotMode.Center;
    double RotationPivotX => PositionX;
    double RotationPivotY => PositionY;
    double InitialWidth => Width;
    double InitialHeight => Height;
    void SetRotationPivot(Point pivot) => throw new NotSupportedException();
    void ResetRotationPivot() { }
    ShapeBounds GetWorldBounds();
    ShapeType Type { get; }
    List<Point> Points { get; }
    bool IsSelected { get; set; } // AJOUT POUR LA SELECTION
    object? Tag { get; set; }
    void MoveTo(double x, double y);
    void Translate(double deltaX, double deltaY);
    void Resize(double width, double height);
    void Rotate(double deltaDegrees);
    /// <summary>
    /// Crée un nouvel objet métier avec une nouvelle identité, même lorsque sa
    /// géométrie et son état transitoire sont copiés depuis la forme source.
    /// </summary>
    IShape Clone();
}

public interface IGroupShape : IShape
{
    const int MaxNestingDepth = 32;
    IReadOnlyList<IShape> Children { get; }
    void AddChild(IShape child);
    void InsertChild(int index, IShape child);
    bool RemoveChild(IShape child);
}

public interface ILineShape : IShape
{
    const double MinLength = 0.1;
    double Length { get; set; }
    double AngleDegrees { get; set; }
    StrokeStyle Stroke { get; }
    void SetStartPoint(Point point);
    void SetEndPoint(Point point);
}

public interface ITriangleShape : IShape
{
    TriangleKind Kind { get; set; }
    bool IsHeightEditable { get; }
    double CornerRadius { get; set; }
}

public interface IRegularPolygonShape : IShape
{
    const int MinSideCount = 3;
    const int MaxSideCount = 128;
    int SideCount { get; set; }
    double Diameter { get; set; }
    double OuterWidth { get; set; }
    double OuterHeight { get; set; }
    double CornerRadius { get; set; }
}

public interface IStarShape : IShape
{
    const int MinPointCount = 3;
    const int MaxPointCount = 128;
    int PointCount { get; set; }
    double OuterWidth { get; set; }
    double OuterHeight { get; set; }
    double InnerRadiusRatio { get; set; }
    double OuterCornerRadius { get; set; }
    double InnerCornerRadius { get; set; }
}

public interface IRectangleShape : IShape
{
    double CornerRadius { get; set; }
}

public interface IRoundedPolygonShape : IShape
{
    RoundedPolygonGeometry RoundedGeometry { get; }
}

public interface ISpiralShape : IShape
{
    const double MinTurns = 0.01;
    const double MaxTurns = 100;
    const double MaxRadius = 1000;
    const double MaxChordError = 0.1;
    const double MaxAngularStepDegrees = 5;
    double StartRadius { get; set; }
    double EndRadius { get; set; }
    double Turns { get; set; }
    SpiralDirection Direction { get; set; }
    double InitialStartRadius { get; }
    double InitialEndRadius { get; }
    double InitialTurns { get; }
    SpiralDirection InitialDirection { get; }
    void ResetInitialGeometry();
}

/// <summary>
/// État commun d'identité et de nommage des formes. Le nom décrit l'objet ; un
/// futur TextShape utilisera le même contrat (par exemple « Texte 1 »), tandis
/// que son contenu textuel restera une propriété distincte.
/// </summary>
internal abstract partial class ShapeBase : IShape
{
    public ReflectionState Reflection { get; private set; }
    internal void SetReflection(ReflectionState state) { state.Validate(); Reflection = state; }
    protected void ApplyGeneratedReflection(Point center)
    {
        if (Reflection.IsIdentity) return;
        for (var i = 0; i < Points.Count; i++) Points[i] = ReflectionGeometry.GeneratedPoint(this, Points[i], center);
    }
    private static readonly long[] NameCounters = new long[Enum.GetValues<ShapeType>().Length];
    private string _name;
    private double _rotationDegrees;
    private Point? _customRotationPivot;
    private double _initialWidth;
    private double _initialHeight;
    private ShapeVisualStyle _visualStyle;

    protected ShapeBase(
        ShapeType type,
        Guid? id = null,
        string? name = null,
        double rotationDegrees = 0)
    {
        Type = type;
        Id = id ?? Guid.NewGuid();
        _name = string.IsNullOrWhiteSpace(name) ? CreateAutomaticName(type) : ValidateName(name);
        _rotationDegrees = NormalizeRotation(ValidateFinite(rotationDegrees, nameof(rotationDegrees)));
        _visualStyle = ShapeVisualStyle.HistoricalDefault(type);
    }

    public Guid Id { get; }
    public DocumentAffine DocumentTransform { get => AffineGeometry.GetTransform(this); set => AffineGeometry.SetTransform(this, value); }
    public ShapeVisualStyle VisualStyle => _visualStyle;
    public bool IsVisible { get; set; } = true;
    public bool IsLocked { get; set; }
    public ShapeEditingLocks EditingLocks { get; set; }
    public bool IsFlattened { get; set; }
    public string Name
    {
        get => _name;
        set
        {
            if (value == null)
                throw new ArgumentNullException(nameof(value));
            _name = string.IsNullOrWhiteSpace(value)
                ? CreateAutomaticName(Type)
                : ValidateName(value);
        }
    }

    public ShapeType Type { get; }
    public RotationPivotMode RotationPivotMode => _customRotationPivot.HasValue
        ? RotationPivotMode.Custom : RotationPivotMode.Center;
    public double RotationPivotX => _customRotationPivot?.X ?? PositionX;
    public double RotationPivotY => _customRotationPivot?.Y ?? PositionY;
    public void SetRotationPivot(Point pivot)
    {
        ValidateCoordinate(pivot.X, nameof(pivot));
        ValidateCoordinate(pivot.Y, nameof(pivot));
        _customRotationPivot = pivot;
    }
    public void ResetRotationPivot() => _customRotationPivot = null;
    public double InitialWidth => _initialWidth > 0 ? _initialWidth : Width;
    public double InitialHeight => _initialHeight > 0 ? _initialHeight : Height;

    protected void CaptureInitialSizeReference(double width, double height)
    {
        _initialWidth = width;
        _initialHeight = height;
    }

    internal void RestoreInitialSizeReference(double width, double height) =>
        CaptureInitialSizeReference(width, height);

    public virtual double PositionX
    {
        get => GetBounds().CenterX;
        set => MoveTo(value, PositionY);
    }
    public virtual double PositionY
    {
        get => GetBounds().CenterY;
        set => MoveTo(PositionX, value);
    }
    public virtual double Width
    {
        get => GetBounds().Width;
        set => Resize(value, Height);
    }
    public virtual double Height
    {
        get => GetBounds().Height;
        set => Resize(Width, value);
    }
    public virtual double RotationDegrees
    {
        get => _rotationDegrees;
        set => Rotate(ValidateFinite(value, nameof(value)) - _rotationDegrees);
    }
    public abstract List<Point> Points { get; }
    public abstract bool IsSelected { get; set; }
    public abstract object? Tag { get; set; }
    public abstract IShape Clone();

    public virtual ShapeBounds GetWorldBounds() => AffineGeometry.WorldBounds(this, GetNativeBounds());
    internal virtual ShapeBounds GetNativeBounds()
    {
        if (Points.Count == 0)
            return default;
        return new ShapeBounds(
            Points.Min(point => point.X),
            Points.Min(point => point.Y),
            Points.Max(point => point.X),
            Points.Max(point => point.Y));
    }

    public virtual void MoveTo(double x, double y)
    {
        ValidateCoordinate(x, nameof(x));
        ValidateCoordinate(y, nameof(y));
        Translate(x - PositionX, y - PositionY);
    }

    public virtual void Translate(double deltaX, double deltaY)
    {
        ValidateFinite(deltaX, nameof(deltaX));
        ValidateFinite(deltaY, nameof(deltaY));
        TransformPoints(point => new Point(point.X + deltaX, point.Y + deltaY));
    }

    public virtual void Resize(double width, double height)
    {
        ValidateDimension(width, nameof(width));
        ValidateDimension(height, nameof(height));
        var bounds = GetBounds();
        if (bounds.Width == 0 && width != 0)
            throw new InvalidOperationException("Une largeur nulle ne peut pas être agrandie sans géométrie de référence.");
        if (bounds.Height == 0 && height != 0)
            throw new InvalidOperationException("Une hauteur nulle ne peut pas être agrandie sans géométrie de référence.");

        var scaleX = bounds.Width == 0 ? 1 : width / bounds.Width;
        var scaleY = bounds.Height == 0 ? 1 : height / bounds.Height;
        TransformPoints(point => new Point(
            bounds.CenterX + (point.X - bounds.CenterX) * scaleX,
            bounds.CenterY + (point.Y - bounds.CenterY) * scaleY));
    }

    public virtual void Rotate(double deltaDegrees)
    {
        ValidateFinite(deltaDegrees, nameof(deltaDegrees));
        var bounds = GetBounds();
        var radians = deltaDegrees * Math.PI / 180.0;
        var cosine = Math.Cos(radians);
        var sine = Math.Sin(radians);
        TransformPoints(point =>
        {
            var relativeX = point.X - bounds.CenterX;
            var relativeY = point.Y - bounds.CenterY;
            return new Point(
                bounds.CenterX + relativeX * cosine - relativeY * sine,
                bounds.CenterY + relativeX * sine + relativeY * cosine);
        });
        _rotationDegrees = NormalizeRotation(_rotationDegrees + deltaDegrees);
    }

    protected IShape CompleteClone(ShapeBase clone)
    {
        LightBurnGraphicMetadata.Copy(this, clone);
        ExperimentalVectorizationMetadata.Copy(this, clone);
        clone.Points.Clear();
        clone.Points.AddRange(Points);
        clone._rotationDegrees = _rotationDegrees;
        clone.DocumentTransform = DocumentTransform;
        clone.Reflection = Reflection;
        clone._customRotationPivot = _customRotationPivot;
        clone._initialWidth = _initialWidth;
        clone._initialHeight = _initialHeight;
        clone._visualStyle = _visualStyle.Clone();
        clone.IsVisible = IsVisible;
        clone.IsLocked = IsLocked;
        clone.EditingLocks = EditingLocks;
        clone.IsFlattened = IsFlattened;
        clone.IsSelected = IsSelected;
        clone.Tag = Tag;
        return clone;
    }

    protected T CompleteCanonicalClone<T>(T clone) where T : ShapeBase
    {
        LightBurnGraphicMetadata.Copy(this, clone);
        ExperimentalVectorizationMetadata.Copy(this, clone);
        clone.DocumentTransform = DocumentTransform;
        clone.Reflection = Reflection;
        if (!Reflection.IsIdentity) clone.MoveTo(clone.PositionX, clone.PositionY);
        clone._customRotationPivot = _customRotationPivot;
        clone._initialWidth = _initialWidth;
        clone._initialHeight = _initialHeight;
        clone._visualStyle = _visualStyle.Clone();
        clone.IsVisible = IsVisible;
        clone.IsLocked = IsLocked;
        clone.EditingLocks = EditingLocks;
        clone.IsFlattened = IsFlattened;
        clone.IsSelected = IsSelected;
        clone.Tag = Tag;
        return clone;
    }

    private (double CenterX, double CenterY, double Width, double Height) GetBounds()
    {
        if (Points.Count == 0)
            return (0, 0, 0, 0);
        var minX = Points.Min(point => point.X);
        var maxX = Points.Max(point => point.X);
        var minY = Points.Min(point => point.Y);
        var maxY = Points.Max(point => point.Y);
        return ((minX + maxX) / 2, (minY + maxY) / 2, maxX - minX, maxY - minY);
    }

    private void TransformPoints(Func<Point, Point> transform)
    {
        var transformed = Points.Select(transform).ToArray();
        foreach (var point in transformed)
        {
            ValidateCoordinate(point.X, "X");
            ValidateCoordinate(point.Y, "Y");
        }
        VisualStyle.FillGradient = VisualStyle.FillGradient?.Transform(transform);
        VisualStyle.StainedGlass = VisualStyle.StainedGlass?.Transform(transform);
        for (var index = 0; index < transformed.Length; index++)
            Points[index] = transformed[index];
    }

    private static double ValidateFinite(double value, string parameterName)
    {
        if (!double.IsFinite(value))
            throw new ArgumentOutOfRangeException(parameterName, "La valeur doit être finie.");
        return value;
    }

    private static void ValidateCoordinate(double value, string parameterName)
    {
        ValidateFinite(value, parameterName);
        if (Math.Abs(value) > GeometryConstants.MaxCoordinate)
            throw new ArgumentOutOfRangeException(parameterName, "La coordonnée dépasse la limite géométrique.");
    }

    private static void ValidateDimension(double value, string parameterName)
    {
        ValidateFinite(value, parameterName);
        if (value < 0 || value > GeometryConstants.MaxCoordinate * 2)
            throw new ArgumentOutOfRangeException(parameterName, "La dimension est hors limites.");
    }

    private static double NormalizeRotation(double degrees)
    {
        var normalized = degrees % 360;
        return normalized < 0 ? normalized + 360 : normalized;
    }

    private static string ValidateName(string name)
    {
        if (name == null)
            throw new ArgumentNullException(nameof(name));
        if (name.Length > GeometryConstants.MaxShapeNameLength)
        {
            throw new ArgumentException(
                $"Le nom dépasse {GeometryConstants.MaxShapeNameLength} caractères.",
                nameof(name));
        }

        return name;
    }

    private static string CreateAutomaticName(ShapeType type)
    {
        var number = Interlocked.Increment(ref NameCounters[(int)type]);
        var prefix = ShapeCatalog.Get(type).DefaultNamePrefix;
        return $"{prefix} {number}";
    }
}

public interface IPath : IShape
{
    bool IsClosed { get; }
    void ClosePath();
    void Simplify(double tolerance = GeometryConstants.Tolerance);
    List<Point> GetNodes();
}

public sealed class GeometryService : IGeometryService
{
    private readonly double _tolerance;
    private readonly Func<ITextShape, IReadOnlyList<IShape>>? _booleanTextConverter;

    public GeometryService(double tolerance = GeometryConstants.Tolerance,
        Func<ITextShape, IReadOnlyList<IShape>>? booleanTextConverter = null)
    {
        _tolerance = tolerance;
        _booleanTextConverter = booleanTextConverter;
    }

    public IShape CreateShape(ShapeType type, params Point[] points)
    {
        ValidatePoints(points);
        return type switch
        {
            ShapeType.Line => new LineShape(points[0], points[1]),
            ShapeType.Rectangle => CreateRectangle(points[0], points[1]),
            ShapeType.Circle => CreateCircle(points[0], points[1]),
            ShapeType.Triangle => TriangleShape.FromPoints(points, TriangleKind.Equilateral),
            ShapeType.Diamond => DiamondShape.FromPoints(points),
            ShapeType.Polygon => new PolygonShape(points),
            ShapeType.RegularPolygon => RegularPolygonShape.FromPoints(points),
            ShapeType.Bezier => new BezierShape(points),
            ShapeType.Polyline => new PolylineShape(points),
            ShapeType.Arc => new ArcShape(points[0], points[1], points[2]),
            ShapeType.Path => new PathShape(points),
            _ => new CustomShape(points)
        };
    }

    public IShape CreateShape(ShapeType type, Point center, double width, double height)
    {
        return type switch
        {
            ShapeType.Rectangle => new RectangleShape(center, width, height),
            ShapeType.Ellipse => new EllipseShape(ShapeType.Ellipse, center, width, height),
            ShapeType.Circle => new EllipseShape(ShapeType.Circle, center, width, height),
            ShapeType.Triangle => new TriangleShape(center, width, height, TriangleKind.Equilateral),
            ShapeType.Diamond => new DiamondShape(center, width, height),
            ShapeType.RegularPolygon => new RegularPolygonShape(center, width, height, 6),
            ShapeType.Star => new StarShape(center, width, height),
            ShapeType.Spiral => new SpiralShape(center, 0, Math.Min(width, height) / 2),
            _ => throw new System.NotSupportedException($"Shape type {type} not supported")
        };
    }

    public IShape CreateShape(ShapeType type, Point start, Point end)
    {
        return type switch
        {
            ShapeType.Line => new LineShape(start, end),
            ShapeType.Arc => new ArcShape(start, end, new Point((start.X + end.X) / 2, (start.Y + end.Y) / 2 - 10)),
            _ => throw new System.NotSupportedException($"Shape type {type} not supported")
        };
    }

    public IShape CreateBezier(Point p0, Point p1, Point p2, Point p3) =>
        new BezierShape(new[] { p0, p1, p2, p3 });

    public IShape BooleanOperation(IShape shape1, IShape shape2, BooleanOperation op)
    {
        return BooleanGeometry.Calculate(shape1, shape2, op, _booleanTextConverter ??
            (_ => throw new BooleanGeometryException("La conversion vectorielle du texte doit être fournie au service géométrique."))).Shape
            ?? throw new BooleanGeometryException("Résultat vide : aucune aire ne sera conservée.");
    }

    public IShape Offset(IShape shape, double distance, OffsetType type)
    {
        // Legacy directional API takes a magnitude. The preview API takes one
        // signed distance; keep the translation explicit at this boundary.
        if (!double.IsFinite(distance) || distance < 0)
            throw new ArgumentOutOfRangeException(nameof(distance), "Cette API directionnelle attend une distance positive.");
        if (type is not (OffsetType.Inside or OffsetType.Outside))
            throw new NotSupportedException("Choisissez un seul côté : intérieur ou extérieur.");
        return OffsetGeometry.Calculate(shape, new(type == OffsetType.Inside ? -distance : distance),
            _booleanTextConverter ?? (_ => throw new ContourToolException("La conversion vectorielle du texte doit être fournie au service géométrique."))).Shape
            ?? throw new ContourToolException("Résultat vide : aucune aire ne sera conservée.");
    }

    public IShape Fillet(IShape shape, double radius)
    {
        if (radius < 0)
            throw new System.ArgumentException("Radius must be positive", nameof(radius));
        throw new System.NotImplementedException("Fillet operation");
    }

    public void AddNode(IPath path, Point position)
    {
        throw new System.NotImplementedException("Add node");
    }

    public void RemoveNode(IPath path, int index)
    {
        ValidateIndex(path, index);
        throw new System.NotImplementedException("Remove node");
    }

    public void MoveNode(IPath path, int index, Point newPosition)
    {
        ValidateIndex(path, index);
        throw new System.NotImplementedException("Move node");
    }

    public bool IsValid(IShape shape)
    {
        if (shape == null || shape.Points == null || shape.Points.Count < 2)
            return false;
        
        foreach (var p in shape.Points)
        {
            if (double.IsNaN(p.X) || double.IsNaN(p.Y) ||
                double.IsInfinity(p.X) || double.IsInfinity(p.Y))
                return false;
            if (System.Math.Abs(p.X) > GeometryConstants.MaxCoordinate ||
                System.Math.Abs(p.Y) > GeometryConstants.MaxCoordinate)
                return false;
        }
        return true;
    }

    public bool IsClosed(IPath path) => path.IsClosed;

    public double Area(IShape shape)
    {
        throw new System.NotImplementedException("Area calculation");
    }

    private void ValidatePoints(Point[] points)
    {
        if (points == null || points.Length < 2)
            throw new System.ArgumentException("At least 2 points required");
        if (points.Length > GeometryConstants.MaxPoints)
            throw new System.ArgumentException($"Exceeds maximum points ({GeometryConstants.MaxPoints})");
        foreach (var p in points)
        {
            if (double.IsNaN(p.X) || double.IsNaN(p.Y) ||
                double.IsInfinity(p.X) || double.IsInfinity(p.Y))
                throw new System.ArgumentException("Point contains NaN or Infinity");
        }
    }

    private void ValidateIndex(IPath path, int index)
    {
        if (path == null || path.Points == null)
            throw new System.ArgumentNullException(nameof(path));
        if (index < 0 || index >= path.Points.Count)
            throw new System.ArgumentOutOfRangeException(nameof(index));
    }

    private RectangleShape CreateRectangle(Point p1, Point p2)
    {
        var minX = System.Math.Min(p1.X, p2.X);
        var minY = System.Math.Min(p1.Y, p2.Y);
        var maxX = System.Math.Max(p1.X, p2.X);
        var maxY = System.Math.Max(p1.Y, p2.Y);
        return new RectangleShape(
            new Point((minX + maxX) / 2, (minY + maxY) / 2),
            maxX - minX,
            maxY - minY
        );
    }

    private EllipseShape CreateCircle(Point center, Point onCircle)
    {
        var radius = center.DistanceTo(onCircle);
        return new EllipseShape(ShapeType.Circle, center, radius * 2, radius * 2);
    }
}

internal sealed class LineShape : ShapeBase, ILineShape
{
    public override List<Point> Points { get; }
    public override bool IsSelected { get; set; } // AJOUT
    public override object? Tag { get; set; }

    public LineShape(Point start, Point end, Guid? id = null, string? name = null, double rotationDegrees = 0)
        : base(ShapeType.Line, id, name, rotationDegrees)
    {
        Points = new List<Point> { start, end };
    }

    public StrokeStyle Stroke => VisualStyle.Stroke;

    public double Length
    {
        get => Points[0].DistanceTo(Points[1]);
        set
        {
            ValidatePositiveDimension(value, nameof(value));
            var center = Center;
            var radians = AngleDegrees * Math.PI / 180;
            var half = value / 2;
            var offsetX = Math.Cos(radians) * half;
            var offsetY = Math.Sin(radians) * half;
            Points[0] = new Point(center.X - offsetX, center.Y - offsetY);
            Points[1] = new Point(center.X + offsetX, center.Y + offsetY);
        }
    }

    public double AngleDegrees
    {
        get
        {
            var angle = Math.Atan2(
                Points[1].Y - Points[0].Y,
                Points[1].X - Points[0].X) * 180 / Math.PI;
            return angle < 0 ? angle + 360 : angle;
        }
        set
        {
            if (!double.IsFinite(value))
                throw new ArgumentOutOfRangeException(nameof(value));
            var length = Length;
            var center = Center;
            var radians = value * Math.PI / 180;
            var offsetX = Math.Cos(radians) * length / 2;
            var offsetY = Math.Sin(radians) * length / 2;
            Points[0] = new Point(center.X - offsetX, center.Y - offsetY);
            Points[1] = new Point(center.X + offsetX, center.Y + offsetY);
        }
    }

    public override double RotationDegrees
    {
        get => AngleDegrees;
        set => AngleDegrees = value;
    }

    public void SetStartPoint(Point point)
    {
        ValidateEndpoint(point, Points[1]);
        Points[0] = point;
    }

    public void SetEndPoint(Point point)
    {
        ValidateEndpoint(point, Points[0]);
        Points[1] = point;
    }

    /// <summary>For a line these values describe its world projection and are not editable.</summary>
    public override double Width
    {
        get => GetNativeBounds().Width;
        set => throw new NotSupportedException("La largeur n'est pas une dimension éditable d'une ligne.");
    }

    public override double Height
    {
        get => GetNativeBounds().Height;
        set => throw new NotSupportedException("La hauteur n'est pas une dimension éditable d'une ligne.");
    }

    public override void Resize(double width, double height) =>
        throw new NotSupportedException("Utilisez Length pour redimensionner une ligne.");

    private Point Center => new(
        (Points[0].X + Points[1].X) / 2,
        (Points[0].Y + Points[1].Y) / 2);

    private static void ValidatePositiveDimension(double value, string parameterName)
    {
        if (!double.IsFinite(value) || value < ILineShape.MinLength || value > GeometryConstants.MaxCoordinate * 2)
            throw new ArgumentOutOfRangeException(parameterName, "La longueur doit être strictement positive.");
    }

    private static void ValidateEndpoint(Point point, Point opposite)
    {
        if (!double.IsFinite(point.X) || !double.IsFinite(point.Y) ||
            Math.Abs(point.X) > GeometryConstants.MaxCoordinate ||
            Math.Abs(point.Y) > GeometryConstants.MaxCoordinate)
            throw new ArgumentOutOfRangeException(nameof(point), "La coordonnée est hors limites.");
        if (point.DistanceTo(opposite) < ILineShape.MinLength)
            throw new ArgumentOutOfRangeException(nameof(point), "La ligne doit conserver une longueur minimale de 0,1 mm.");
    }

    internal override ShapeBounds GetNativeBounds() => StrokeGeometry.Bounds(this);

    public override IShape Clone()
        => CompleteClone(new LineShape(Points[0], Points[1]));
}

internal sealed partial class RectangleShape : ShapeBase, IRectangleShape, IRoundedPolygonShape
{
    private double _cornerRadius;
    public override List<Point> Points { get; }
    public override bool IsSelected { get; set; } // AJOUT
    public override object? Tag { get; set; }
    public double CornerRadius { get => _cornerRadius; set => _cornerRadius = ValidateRadius(value); }
    public RoundedPolygonGeometry RoundedGeometry => RoundedCornerGeometry.Create(Points,
        Enumerable.Repeat(_cornerRadius, Points.Count).ToArray());

    public RectangleShape(Point center, double width, double height, Guid? id = null, string? name = null, double rotationDegrees = 0)
        : base(ShapeType.Rectangle, id, name, rotationDegrees)
    {
        var halfW = width / 2;
        var halfH = height / 2;
        Points = new List<Point>
        {
            new(center.X - halfW, center.Y - halfH),
            new(center.X + halfW, center.Y - halfH),
            new(center.X + halfW, center.Y + halfH),
            new(center.X - halfW, center.Y + halfH)
        };
        CaptureInitialSizeReference(width, height);
    }

    public override double Width
    {
        get => Points[0].DistanceTo(Points[1]);
        set => Resize(value, Height);
    }

    public override double Height
    {
        get => Points[1].DistanceTo(Points[2]);
        set => Resize(Width, value);
    }

    public override void Resize(double width, double height)
    {
        using var paintTransform = GradientGeometry.Track(this);
        ValidatePositiveDimensions(width, height, "Un rectangle doit conserver des dimensions strictement positives.");
        var center = new Point(PositionX, PositionY);
        var radians = RotationDegrees * Math.PI / 180;
        var widthX = Math.Cos(radians) * width / 2;
        var widthY = Math.Sin(radians) * width / 2;
        var heightX = -Math.Sin(radians) * height / 2;
        var heightY = Math.Cos(radians) * height / 2;
        Points[0] = new Point(center.X - widthX - heightX, center.Y - widthY - heightY);
        Points[1] = new Point(center.X + widthX - heightX, center.Y + widthY - heightY);
        Points[2] = new Point(center.X + widthX + heightX, center.Y + widthY + heightY);
        Points[3] = new Point(center.X - widthX + heightX, center.Y - widthY + heightY);
        ApplyGeneratedReflection(center);
    }

    private static void ValidatePositiveDimensions(double width, double height, string message)
    {
        if (!double.IsFinite(width) || !double.IsFinite(height) ||
            width <= 0 || height <= 0 ||
            width > GeometryConstants.MaxCoordinate * 2 ||
            height > GeometryConstants.MaxCoordinate * 2)
            throw new ArgumentOutOfRangeException(nameof(width), message);
    }

    private static double ValidateRadius(double value) => !double.IsFinite(value) || value < 0
        ? throw new ArgumentOutOfRangeException(nameof(value)) : value;

    public override IShape Clone()
    {
        var clone = new RectangleShape(Points[0], 1, 1) { CornerRadius = CornerRadius };
        return CompleteClone(clone);
    }
}

internal sealed class CircleShape : ShapeBase
{
    public override List<Point> Points { get; }
    public override bool IsSelected { get; set; } // AJOUT
    public override object? Tag { get; set; }

    public CircleShape(Point center, double radius, Guid? id = null, string? name = null, double rotationDegrees = 0)
        : base(ShapeType.Circle, id, name, rotationDegrees)
    {
        Points = new List<Point>
        {
            new(center.X - radius, center.Y),
            new(center.X + radius, center.Y),
            new(center.X, center.Y - radius),
            new(center.X, center.Y + radius)
        };
    }

    public override double Width
    {
        get => Points[0].DistanceTo(Points[1]);
        set => Resize(value, value);
    }

    public override double Height
    {
        get => Width;
        set => Resize(value, value);
    }

    public override void Resize(double width, double height)
    {
        using var paintTransform = GradientGeometry.Track(this);
        if (!double.IsFinite(width) || !double.IsFinite(height))
            throw new ArgumentOutOfRangeException(nameof(width), "Les dimensions doivent être finies.");
        if (Math.Abs(width - height) > GeometryConstants.Tolerance)
            throw new ArgumentException("Un cercle doit conserver des dimensions identiques.");
        if (width <= 0 || width > GeometryConstants.MaxCoordinate * 2)
            throw new ArgumentOutOfRangeException(nameof(width), "Le diamètre doit être strictement positif.");

        var center = new Point(PositionX, PositionY);
        var radius = width / 2;
        var radians = RotationDegrees * Math.PI / 180;
        var cosine = Math.Cos(radians);
        var sine = Math.Sin(radians);
        var cardinalPoints = new[]
        {
            new Point(-radius, 0), new Point(radius, 0),
            new Point(0, -radius), new Point(0, radius)
        };
        for (var index = 0; index < cardinalPoints.Length; index++)
        {
            var point = cardinalPoints[index];
            Points[index] = new Point(
                center.X + point.X * cosine - point.Y * sine,
                center.Y + point.X * sine + point.Y * cosine);
        }
        ApplyGeneratedReflection(center);
    }

    public override IShape Clone() => CompleteClone(new CircleShape(Points[0], Points[1].X - Points[0].X));
}

internal sealed class PolygonShape : ShapeBase
{
    public override List<Point> Points { get; }
    public override bool IsSelected { get; set; } // AJOUT
    public override object? Tag { get; set; }

    public PolygonShape(Point[] points, Guid? id = null, string? name = null, double rotationDegrees = 0)
        : base(ShapeType.Polygon, id, name, rotationDegrees)
    {
        Points = new List<Point>(points);
    }

    public override IShape Clone() => CompleteClone(new PolygonShape(Points.ToArray()));
}

internal sealed partial class RegularPolygonShape : ShapeBase, IRegularPolygonShape, IRoundedPolygonShape
{
    private Point _center;
    private double _outerWidth;
    private double _outerHeight;
    private double _rotationDegrees;
    private int _sideCount;
    private double _cornerRadius;

    public RegularPolygonShape(
        Point center,
        double diameter,
        int sideCount = 6,
        Guid? id = null,
        string? name = null,
        double rotationDegrees = 0)
        : this(center, diameter, diameter, sideCount, id, name, rotationDegrees)
    {
    }

    public RegularPolygonShape(Point center, double outerWidth, double outerHeight,
        int sideCount = 6, Guid? id = null, string? name = null, double rotationDegrees = 0)
        : base(ShapeType.RegularPolygon, id, name, rotationDegrees)
    {
        ValidateDiameter(outerWidth);
        ValidateDiameter(outerHeight);
        ValidateSideCount(sideCount);
        _center = center;
        _outerWidth = outerWidth;
        _outerHeight = outerHeight;
        _sideCount = sideCount;
        _rotationDegrees = Normalize(rotationDegrees);
        Points = Enumerable.Repeat(default(Point), sideCount).ToList();
        RebuildPoints();
        CaptureInitialSizeReference(outerWidth, outerHeight);
    }

    public override List<Point> Points { get; }
    public override bool IsSelected { get; set; }
    public override object? Tag { get; set; }
    public double CornerRadius { get => _cornerRadius; set => _cornerRadius = ValidateRadius(value); }
    public RoundedPolygonGeometry RoundedGeometry => RoundedCornerGeometry.Create(Points,
        Enumerable.Repeat(_cornerRadius, Points.Count).ToArray());

    public int SideCount
    {
        get => _sideCount;
        set
        {
            ValidateSideCount(value);
            if (_sideCount == value)
                return;
            _sideCount = value;
            ResizePointCollection();
            RebuildPoints();
        }
    }

    public double Diameter
    {
        get => Math.Max(_outerWidth, _outerHeight);
        set
        {
            ValidateDiameter(value);
            _outerWidth = value;
            _outerHeight = value;
            RebuildPoints();
        }
    }

    public double OuterWidth { get => _outerWidth; set { ValidateDiameter(value); _outerWidth = value; RebuildPoints(); } }
    public double OuterHeight { get => _outerHeight; set { ValidateDiameter(value); _outerHeight = value; RebuildPoints(); } }

    public override double PositionX { get => _center.X; set => MoveTo(value, _center.Y); }
    public override double PositionY { get => _center.Y; set => MoveTo(_center.X, value); }
    public override double Width { get => OuterWidth; set => OuterWidth = value; }
    public override double Height { get => OuterHeight; set => OuterHeight = value; }
    public override double RotationDegrees
    {
        get => _rotationDegrees;
        set
        {
            if (!double.IsFinite(value))
                throw new ArgumentOutOfRangeException(nameof(value));
            _rotationDegrees = Normalize(value);
            RebuildPoints();
        }
    }

    public override void MoveTo(double x, double y)
    {
        ValidateCoordinate(x, nameof(x));
        ValidateCoordinate(y, nameof(y));
        _center = new Point(x, y);
        RebuildPoints();
    }

    public override void Translate(double deltaX, double deltaY) =>
        MoveTo(_center.X + deltaX, _center.Y + deltaY);

    public override void Resize(double width, double height)
    {
        ValidateDiameter(width);
        ValidateDiameter(height);
        _outerWidth = width;
        _outerHeight = height;
        RebuildPoints();
    }

    public override void Rotate(double deltaDegrees)
    {
        if (!double.IsFinite(deltaDegrees))
            throw new ArgumentOutOfRangeException(nameof(deltaDegrees));
        RotationDegrees = _rotationDegrees + deltaDegrees;
    }

    public override IShape Clone() => CompleteCanonicalClone(new RegularPolygonShape(
        _center, _outerWidth, _outerHeight, _sideCount, rotationDegrees: _rotationDegrees)
        { CornerRadius = CornerRadius });

    internal static RegularPolygonShape FromPoints(
        IReadOnlyList<Point> points,
        Guid? id = null,
        string? name = null,
        double rotationDegrees = 0)
    {
        if (points == null || points.Count < IRegularPolygonShape.MinSideCount ||
            points.Count > IRegularPolygonShape.MaxSideCount)
            throw new ArgumentException("Nombre de sommets invalide.", nameof(points));
        var center = new Point(points.Average(point => point.X), points.Average(point => point.Y));
        var diameter = 2 * points.Average(point => point.DistanceTo(center));
        return new RegularPolygonShape(center, diameter, points.Count, id, name, rotationDegrees);
    }

    private void RebuildPoints()
    {
        using var paintTransform = GradientGeometry.Track(this);
        var rotationRadians = _rotationDegrees * Math.PI / 180;
        for (var index = 0; index < _sideCount; index++)
        {
            var angle = -Math.PI / 2 + rotationRadians + index * 2 * Math.PI / _sideCount;
            var point = new Point(
                _center.X + _outerWidth / 2 * Math.Cos(angle),
                _center.Y + _outerHeight / 2 * Math.Sin(angle));
            ValidateCoordinate(point.X, "X");
            ValidateCoordinate(point.Y, "Y");
            Points[index] = point;
        }
        ApplyGeneratedReflection(_center);
    }

    private void ResizePointCollection()
    {
        while (Points.Count < _sideCount)
            Points.Add(default);
        if (Points.Count > _sideCount)
            Points.RemoveRange(_sideCount, Points.Count - _sideCount);
    }

    private static void ValidateSideCount(int sideCount)
    {
        if (sideCount < IRegularPolygonShape.MinSideCount ||
            sideCount > IRegularPolygonShape.MaxSideCount)
            throw new ArgumentOutOfRangeException(nameof(sideCount), "Le nombre de côtés doit être compris entre 3 et 128.");
    }

    private static void ValidateDiameter(double diameter)
    {
        if (!double.IsFinite(diameter) || diameter <= 0 || diameter > GeometryConstants.MaxCoordinate * 2)
            throw new ArgumentOutOfRangeException(nameof(diameter), "Le diamètre doit être strictement positif.");
    }
    private static double ValidateRadius(double value) => !double.IsFinite(value) || value < 0
        ? throw new ArgumentOutOfRangeException(nameof(value)) : value;

    private static void ValidateCoordinate(double value, string name)
    {
        if (!double.IsFinite(value) || Math.Abs(value) > GeometryConstants.MaxCoordinate)
            throw new ArgumentOutOfRangeException(name, "La coordonnée est hors limites.");
    }

    private static double Normalize(double degrees)
    {
        var normalized = degrees % 360;
        return normalized < 0 ? normalized + 360 : normalized;
    }
}

internal sealed partial class SpiralShape : ShapeBase, ISpiralShape
{
    private Point _center;
    private double _startRadius;
    private double _endRadius;
    private double _turns;
    private SpiralDirection _direction;
    private double _rotationDegrees;
    private double _initialStartRadius;
    private double _initialEndRadius;
    private double _initialTurns;
    private SpiralDirection _initialDirection;

    public SpiralShape(
        Point center,
        double startRadius = 0,
        double endRadius = 40,
        double turns = 3,
        SpiralDirection direction = SpiralDirection.CounterClockwise,
        Guid? id = null,
        string? name = null,
        double rotationDegrees = 0)
        : base(ShapeType.Spiral, id, name, rotationDegrees)
    {
        ValidateParameters(startRadius, endRadius, turns, direction);
        _center = center;
        _startRadius = startRadius;
        _endRadius = endRadius;
        _turns = turns;
        _direction = direction;
        _rotationDegrees = Normalize(rotationDegrees);
        RestoreInitialGeometryReference(startRadius, endRadius, turns, direction);
        Points = new List<Point>();
        RebuildPoints();
    }

    public override List<Point> Points { get; }
    public override bool IsSelected { get; set; }
    public override object? Tag { get; set; }

    public double StartRadius
    {
        get => _startRadius;
        set
        {
            ValidateParameters(value, _endRadius, _turns, _direction);
            _startRadius = value;
            RebuildPoints();
        }
    }

    public double EndRadius
    {
        get => _endRadius;
        set
        {
            ValidateParameters(_startRadius, value, _turns, _direction);
            _endRadius = value;
            RebuildPoints();
        }
    }

    public double Turns
    {
        get => _turns;
        set
        {
            ValidateParameters(_startRadius, _endRadius, value, _direction);
            _turns = value;
            RebuildPoints();
        }
    }

    public SpiralDirection Direction
    {
        get => _direction;
        set
        {
            ValidateParameters(_startRadius, _endRadius, _turns, value);
            _direction = value;
            RebuildPoints();
        }
    }

    public double InitialStartRadius => _initialStartRadius;
    public double InitialEndRadius => _initialEndRadius;
    public double InitialTurns => _initialTurns;
    public SpiralDirection InitialDirection => _initialDirection;

    public void ResetInitialGeometry()
    {
        _startRadius = _initialStartRadius;
        _endRadius = _initialEndRadius;
        _turns = _initialTurns;
        _direction = _initialDirection;
        RebuildPoints();
    }

    internal void RestoreInitialGeometryReference(
        double startRadius, double endRadius, double turns, SpiralDirection direction)
    {
        ValidateParameters(startRadius, endRadius, turns, direction);
        _initialStartRadius = startRadius;
        _initialEndRadius = endRadius;
        _initialTurns = turns;
        _initialDirection = direction;
    }

    public override double PositionX { get => _center.X; set => MoveTo(value, _center.Y); }
    public override double PositionY { get => _center.Y; set => MoveTo(_center.X, value); }
    public override double Width { get => 2 * _endRadius; set => EndRadius = value / 2; }
    public override double Height { get => 2 * _endRadius; set => EndRadius = value / 2; }
    public override double RotationDegrees
    {
        get => _rotationDegrees;
        set
        {
            if (!double.IsFinite(value))
                throw new ArgumentOutOfRangeException(nameof(value));
            _rotationDegrees = Normalize(value);
            RebuildPoints();
        }
    }

    public override void MoveTo(double x, double y)
    {
        ValidateCoordinate(x, nameof(x));
        ValidateCoordinate(y, nameof(y));
        _center = new Point(x, y);
        RebuildPoints();
    }

    public override void Translate(double deltaX, double deltaY) =>
        MoveTo(_center.X + deltaX, _center.Y + deltaY);

    public override void Resize(double width, double height)
    {
        if (!double.IsFinite(width) || !double.IsFinite(height) ||
            Math.Abs(width - height) > GeometryConstants.Tolerance)
            throw new ArgumentException("Une spirale doit conserver une taille radiale unique.");
        EndRadius = width / 2;
    }

    public override void Rotate(double deltaDegrees)
    {
        if (!double.IsFinite(deltaDegrees))
            throw new ArgumentOutOfRangeException(nameof(deltaDegrees));
        RotationDegrees = _rotationDegrees + deltaDegrees;
    }

    public override IShape Clone()
    {
        var clone = new SpiralShape(
            _center, _startRadius, _endRadius, _turns, _direction,
            rotationDegrees: _rotationDegrees);
        clone.RestoreInitialGeometryReference(
            _initialStartRadius, _initialEndRadius, _initialTurns, _initialDirection);
        return CompleteCanonicalClone(clone);
    }

    internal static SpiralShape FromPoints(
        IReadOnlyList<Point> points,
        double startRadius,
        double endRadius,
        double turns,
        SpiralDirection direction,
        Guid? id = null,
        string? name = null,
        double rotationDegrees = 0)
    {
        if (points == null || points.Count < 2)
            throw new ArgumentException("Une spirale doit contenir au moins deux points.", nameof(points));
        var radians = rotationDegrees * Math.PI / 180;
        var center = new Point(
            points[0].X - startRadius * Math.Cos(radians),
            points[0].Y - startRadius * Math.Sin(radians));
        return new SpiralShape(
            center, startRadius, endRadius, turns, direction, id, name, rotationDegrees);
    }

    internal static int CalculateSegmentCount(double endRadius, double turns)
    {
        var maxAngularStep = ISpiralShape.MaxAngularStepDegrees * Math.PI / 180;
        if (endRadius > ISpiralShape.MaxChordError)
        {
            var chordErrorStep = 2 * Math.Acos(1 - ISpiralShape.MaxChordError / endRadius);
            maxAngularStep = Math.Min(maxAngularStep, chordErrorStep);
        }
        return Math.Max(1, (int)Math.Ceiling(2 * Math.PI * turns / maxAngularStep));
    }

    private void RebuildPoints()
    {
        using var paintTransform = GradientGeometry.Track(this);
        var segmentCount = CalculateSegmentCount(_endRadius, _turns);
        var totalAngle = 2 * Math.PI * _turns;
        var directionSign = _direction == SpiralDirection.Clockwise ? 1 : -1;
        var rotationRadians = _rotationDegrees * Math.PI / 180;
        Points.Clear();
        Points.Capacity = Math.Max(Points.Capacity, segmentCount + 1);
        for (var index = 0; index <= segmentCount; index++)
        {
            var progress = (double)index / segmentCount;
            var radius = _startRadius + (_endRadius - _startRadius) * progress;
            var angle = rotationRadians + directionSign * totalAngle * progress;
            var point = new Point(
                _center.X + radius * Math.Cos(angle),
                _center.Y + radius * Math.Sin(angle));
            ValidateCoordinate(point.X, "X");
            ValidateCoordinate(point.Y, "Y");
            Points.Add(point);
        }
        ApplyGeneratedReflection(_center);
    }

    private static void ValidateParameters(
        double startRadius,
        double endRadius,
        double turns,
        SpiralDirection direction)
    {
        if (!double.IsFinite(startRadius) || startRadius < 0 || startRadius >= endRadius)
            throw new ArgumentOutOfRangeException(nameof(startRadius), "Le rayon initial doit être positif ou nul et inférieur au rayon final.");
        if (!double.IsFinite(endRadius) || endRadius <= 0 || endRadius > ISpiralShape.MaxRadius)
            throw new ArgumentOutOfRangeException(nameof(endRadius), "Le rayon final doit être strictement positif et limité à 1000 mm.");
        if (!double.IsFinite(turns) || turns < ISpiralShape.MinTurns || turns > ISpiralShape.MaxTurns)
            throw new ArgumentOutOfRangeException(nameof(turns), "Le nombre de tours doit être compris entre 0,01 et 100.");
        if (!Enum.IsDefined(direction))
            throw new ArgumentOutOfRangeException(nameof(direction));
    }

    private static void ValidateCoordinate(double value, string name)
    {
        if (!double.IsFinite(value) || Math.Abs(value) > GeometryConstants.MaxCoordinate)
            throw new ArgumentOutOfRangeException(name, "La coordonnée est hors limites.");
    }

    private static double Normalize(double degrees)
    {
        var normalized = degrees % 360;
        return normalized < 0 ? normalized + 360 : normalized;
    }
}

internal sealed partial class StarShape : ShapeBase, IStarShape, IRoundedPolygonShape
{
    private Point _center;
    private double _outerWidth;
    private double _outerHeight;
    private int _pointCount;
    private double _innerRadiusRatio;
    private double _rotationDegrees;
    private double _outerCornerRadius;
    private double _innerCornerRadius;

    public StarShape(
        Point center,
        double outerWidth,
        double outerHeight,
        int pointCount = 5,
        double innerRadiusRatio = 0.5,
        Guid? id = null,
        string? name = null,
        double rotationDegrees = 0)
        : base(ShapeType.Star, id, name, rotationDegrees)
    {
        ValidateCoordinate(center.X, nameof(center));
        ValidateCoordinate(center.Y, nameof(center));
        ValidateDimension(outerWidth, nameof(outerWidth));
        ValidateDimension(outerHeight, nameof(outerHeight));
        ValidatePointCount(pointCount);
        ValidateInnerRadiusRatio(innerRadiusRatio);
        _center = center;
        _outerWidth = outerWidth;
        _outerHeight = outerHeight;
        _pointCount = pointCount;
        _innerRadiusRatio = innerRadiusRatio;
        _rotationDegrees = Normalize(rotationDegrees);
        Points = Enumerable.Repeat(default(Point), 2 * pointCount).ToList();
        RebuildPoints();
        CaptureInitialSizeReference(outerWidth, outerHeight);
    }

    public override List<Point> Points { get; }
    public override bool IsSelected { get; set; }
    public override object? Tag { get; set; }
    public double OuterCornerRadius { get => _outerCornerRadius; set => _outerCornerRadius = ValidateRadius(value); }
    public double InnerCornerRadius { get => _innerCornerRadius; set => _innerCornerRadius = ValidateRadius(value); }
    public RoundedPolygonGeometry RoundedGeometry => RoundedCornerGeometry.Create(Points,
        Points.Select((_, index) => index % 2 == 0 ? _outerCornerRadius : _innerCornerRadius).ToArray());

    public int PointCount
    {
        get => _pointCount;
        set
        {
            ValidatePointCount(value);
            if (_pointCount == value)
                return;
            _pointCount = value;
            ResizePointCollection();
            RebuildPoints();
        }
    }

    public double OuterWidth
    {
        get => _outerWidth;
        set
        {
            ValidateDimension(value, nameof(value));
            _outerWidth = value;
            RebuildPoints();
        }
    }

    public double OuterHeight
    {
        get => _outerHeight;
        set
        {
            ValidateDimension(value, nameof(value));
            _outerHeight = value;
            RebuildPoints();
        }
    }

    public double InnerRadiusRatio
    {
        get => _innerRadiusRatio;
        set
        {
            ValidateInnerRadiusRatio(value);
            _innerRadiusRatio = value;
            RebuildPoints();
        }
    }

    public override double PositionX { get => _center.X; set => MoveTo(value, _center.Y); }
    public override double PositionY { get => _center.Y; set => MoveTo(_center.X, value); }
    public override double Width { get => OuterWidth; set => OuterWidth = value; }
    public override double Height { get => OuterHeight; set => OuterHeight = value; }
    public override double RotationDegrees
    {
        get => _rotationDegrees;
        set
        {
            if (!double.IsFinite(value))
                throw new ArgumentOutOfRangeException(nameof(value));
            _rotationDegrees = Normalize(value);
            RebuildPoints();
        }
    }

    public override void MoveTo(double x, double y)
    {
        ValidateCoordinate(x, nameof(x));
        ValidateCoordinate(y, nameof(y));
        _center = new Point(x, y);
        RebuildPoints();
    }

    public override void Translate(double deltaX, double deltaY) =>
        MoveTo(_center.X + deltaX, _center.Y + deltaY);

    public override void Resize(double width, double height)
    {
        ValidateDimension(width, nameof(width));
        ValidateDimension(height, nameof(height));
        _outerWidth = width;
        _outerHeight = height;
        RebuildPoints();
    }

    public override void Rotate(double deltaDegrees)
    {
        if (!double.IsFinite(deltaDegrees))
            throw new ArgumentOutOfRangeException(nameof(deltaDegrees));
        RotationDegrees = _rotationDegrees + deltaDegrees;
    }

    public override IShape Clone() => CompleteCanonicalClone(new StarShape(
        _center, _outerWidth, _outerHeight, _pointCount, _innerRadiusRatio,
        rotationDegrees: _rotationDegrees)
        { OuterCornerRadius = OuterCornerRadius, InnerCornerRadius = InnerCornerRadius }
    );

    internal static StarShape FromPoints(
        IReadOnlyList<Point> points,
        int pointCount,
        double innerRadiusRatio,
        double outerWidth,
        double outerHeight,
        Guid? id = null,
        string? name = null,
        double rotationDegrees = 0)
    {
        ValidatePointCount(pointCount);
        if (points == null || points.Count != 2 * pointCount)
            throw new ArgumentException("Le nombre de sommets doit valoir deux fois le nombre de branches.", nameof(points));
        var outerPoints = points.Where((_, index) => index % 2 == 0).ToArray();
        var center = new Point(outerPoints.Average(point => point.X), outerPoints.Average(point => point.Y));
        if (outerWidth == 0 && outerHeight == 0)
        {
            var legacyDiameter = 2 * outerPoints.Average(point => point.DistanceTo(center));
            outerWidth = legacyDiameter;
            outerHeight = legacyDiameter;
        }
        return new StarShape(
            center, outerWidth, outerHeight, pointCount, innerRadiusRatio, id, name, rotationDegrees);
    }

    private void RebuildPoints()
    {
        using var paintTransform = GradientGeometry.Track(this);
        var outerRadiusX = _outerWidth / 2;
        var outerRadiusY = _outerHeight / 2;
        var rotationRadians = _rotationDegrees * Math.PI / 180;
        for (var index = 0; index < Points.Count; index++)
        {
            var radiusRatio = index % 2 == 0 ? 1 : _innerRadiusRatio;
            var angle = -Math.PI / 2 + index * Math.PI / _pointCount;
            var localX = outerRadiusX * radiusRatio * Math.Cos(angle);
            var localY = outerRadiusY * radiusRatio * Math.Sin(angle);
            var point = new Point(
                _center.X + localX * Math.Cos(rotationRadians) - localY * Math.Sin(rotationRadians),
                _center.Y + localX * Math.Sin(rotationRadians) + localY * Math.Cos(rotationRadians));
            ValidateCoordinate(point.X, "X");
            ValidateCoordinate(point.Y, "Y");
            Points[index] = point;
        }
        ApplyGeneratedReflection(_center);
    }

    private void ResizePointCollection()
    {
        var expected = 2 * _pointCount;
        while (Points.Count < expected)
            Points.Add(default);
        if (Points.Count > expected)
            Points.RemoveRange(expected, Points.Count - expected);
    }

    private static void ValidatePointCount(int pointCount)
    {
        if (pointCount < IStarShape.MinPointCount || pointCount > IStarShape.MaxPointCount)
            throw new ArgumentOutOfRangeException(nameof(pointCount), "Le nombre de branches doit être compris entre 3 et 128.");
    }

    private static void ValidateInnerRadiusRatio(double ratio)
    {
        if (!double.IsFinite(ratio) || ratio <= 0 || ratio >= 1)
            throw new ArgumentOutOfRangeException(nameof(ratio), "Le ratio intérieur doit être strictement compris entre 0 et 1.");
    }

    private static void ValidateDimension(double dimension, string name)
    {
        if (!double.IsFinite(dimension) || dimension <= 0 || dimension > GeometryConstants.MaxCoordinate * 2)
            throw new ArgumentOutOfRangeException(name, "La dimension extérieure doit être strictement positive.");
    }
    private static double ValidateRadius(double value) => !double.IsFinite(value) || value < 0
        ? throw new ArgumentOutOfRangeException(nameof(value)) : value;

    private static void ValidateCoordinate(double value, string name)
    {
        if (!double.IsFinite(value) || Math.Abs(value) > GeometryConstants.MaxCoordinate)
            throw new ArgumentOutOfRangeException(name, "La coordonnée est hors limites.");
    }

    private static double Normalize(double degrees)
    {
        var normalized = degrees % 360;
        return normalized < 0 ? normalized + 360 : normalized;
    }
}

internal sealed partial class TriangleShape : ShapeBase, ITriangleShape, IRoundedPolygonShape
{
    private Point _center;
    private double _width;
    private double _height;
    private double _rotationDegrees;
    private TriangleKind _kind;
    private double _cornerRadius;

    public TriangleShape(
        Point center,
        double width,
        double height,
        TriangleKind kind = TriangleKind.Equilateral,
        Guid? id = null,
        string? name = null,
        double rotationDegrees = 0)
        : base(ShapeType.Triangle, id, name, rotationDegrees)
    {
        ValidateKind(kind);
        ValidateDimension(width, nameof(width));
        ValidateDimension(height, nameof(height));
        _center = center;
        _width = width;
        _kind = kind;
        _height = kind == TriangleKind.Equilateral ? EquilateralHeight(width) : height;
        _rotationDegrees = Normalize(rotationDegrees);
        Points = new List<Point>(3) { default, default, default };
        RebuildPoints();
        CaptureInitialSizeReference(_width, _height);
    }

    public override List<Point> Points { get; }
    public override bool IsSelected { get; set; }
    public override object? Tag { get; set; }
    public double CornerRadius { get => _cornerRadius; set => _cornerRadius = ValidateRadius(value); }
    public RoundedPolygonGeometry RoundedGeometry => RoundedCornerGeometry.Create(Points,
        Enumerable.Repeat(_cornerRadius, Points.Count).ToArray());

    public TriangleKind Kind
    {
        get => _kind;
        set
        {
            ValidateKind(value);
            if (_kind == value)
                return;
            _kind = value;
            if (_kind == TriangleKind.Equilateral)
                _height = EquilateralHeight(_width);
            RebuildPoints();
        }
    }

    public bool IsHeightEditable => Kind != TriangleKind.Equilateral;
    public override double PositionX { get => _center.X; set => MoveTo(value, _center.Y); }
    public override double PositionY { get => _center.Y; set => MoveTo(_center.X, value); }
    public override double Width { get => _width; set => Resize(value, _height); }
    public override double Height
    {
        get => _height;
        set
        {
            if (!IsHeightEditable)
                throw new InvalidOperationException("La hauteur d'un triangle equilateral est derivee de sa largeur.");
            Resize(_width, value);
        }
    }

    public override double RotationDegrees
    {
        get => _rotationDegrees;
        set
        {
            if (!double.IsFinite(value))
                throw new ArgumentOutOfRangeException(nameof(value));
            _rotationDegrees = Normalize(value);
            RebuildPoints();
        }
    }

    public override void MoveTo(double x, double y)
    {
        ValidateCoordinate(x, nameof(x));
        ValidateCoordinate(y, nameof(y));
        _center = new Point(x, y);
        RebuildPoints();
    }

    public override void Translate(double deltaX, double deltaY) =>
        MoveTo(_center.X + deltaX, _center.Y + deltaY);

    public override void Resize(double width, double height)
    {
        ValidateDimension(width, nameof(width));
        ValidateDimension(height, nameof(height));
        _width = width;
        _height = Kind == TriangleKind.Equilateral ? EquilateralHeight(width) : height;
        RebuildPoints();
    }

    public override void Rotate(double deltaDegrees)
    {
        if (!double.IsFinite(deltaDegrees))
            throw new ArgumentOutOfRangeException(nameof(deltaDegrees));
        RotationDegrees = _rotationDegrees + deltaDegrees;
    }

    public override IShape Clone() => CompleteCanonicalClone(new TriangleShape(
        _center, _width, _height, _kind, rotationDegrees: _rotationDegrees) { CornerRadius = CornerRadius }
    );

    internal static TriangleShape FromPoints(
        IReadOnlyList<Point> points,
        TriangleKind kind,
        Guid? id = null,
        string? name = null,
        double rotationDegrees = 0)
    {
        if (points == null || points.Count != 3)
            throw new ArgumentException("Un triangle doit contenir exactement trois sommets.", nameof(points));
        var center = new Point(points.Average(point => point.X), points.Average(point => point.Y));
        var local = points.Select(point => Rotate(point, center, -rotationDegrees)).ToArray();
        var width = local.Max(point => point.X) - local.Min(point => point.X);
        var height = local.Max(point => point.Y) - local.Min(point => point.Y);
        return new TriangleShape(center, width, height, kind, id, name, rotationDegrees);
    }

    private void RebuildPoints()
    {
        using var paintTransform = GradientGeometry.Track(this);
        var local = Kind == TriangleKind.Right
            ? new[]
            {
                new Point(-_width / 3, -2 * _height / 3),
                new Point(-_width / 3, _height / 3),
                new Point(2 * _width / 3, _height / 3)
            }
            : new[]
            {
                new Point(0, -2 * _height / 3),
                new Point(_width / 2, _height / 3),
                new Point(-_width / 2, _height / 3)
            };

        for (var index = 0; index < 3; index++)
        {
            var point = Rotate(
                new Point(_center.X + local[index].X, _center.Y + local[index].Y),
                _center,
                _rotationDegrees);
            ValidateCoordinate(point.X, "X");
            ValidateCoordinate(point.Y, "Y");
            Points[index] = point;
        }
        ApplyGeneratedReflection(_center);
    }

    private static Point Rotate(Point point, Point center, double degrees)
    {
        var radians = degrees * Math.PI / 180;
        var cosine = Math.Cos(radians);
        var sine = Math.Sin(radians);
        var x = point.X - center.X;
        var y = point.Y - center.Y;
        return new Point(center.X + x * cosine - y * sine, center.Y + x * sine + y * cosine);
    }

    private static double EquilateralHeight(double width) => width * Math.Sqrt(3) / 2;

    private static void ValidateDimension(double value, string name)
    {
        if (!double.IsFinite(value) || value <= 0 || value > GeometryConstants.MaxCoordinate * 2)
            throw new ArgumentOutOfRangeException(name, "La dimension doit etre strictement positive.");
    }
    private static double ValidateRadius(double value) => !double.IsFinite(value) || value < 0
        ? throw new ArgumentOutOfRangeException(nameof(value)) : value;

    private static void ValidateCoordinate(double value, string name)
    {
        if (!double.IsFinite(value) || Math.Abs(value) > GeometryConstants.MaxCoordinate)
            throw new ArgumentOutOfRangeException(name, "La coordonnee est hors limites.");
    }

    private static void ValidateKind(TriangleKind kind)
    {
        if (!Enum.IsDefined(kind))
            throw new ArgumentOutOfRangeException(nameof(kind));
    }

    private static double Normalize(double degrees)
    {
        var normalized = degrees % 360;
        return normalized < 0 ? normalized + 360 : normalized;
    }
}

internal sealed class BezierShape : ShapeBase
{
    public override List<Point> Points { get; }
    public override bool IsSelected { get; set; } // AJOUT
    public override object? Tag { get; set; }

    public BezierShape(Point[] points, Guid? id = null, string? name = null, double rotationDegrees = 0)
        : base(ShapeType.Bezier, id, name, rotationDegrees)
    {
        Points = new List<Point>(points);
    }

    public override IShape Clone() => CompleteClone(new BezierShape(Points.ToArray()));
}

internal sealed class PolylineShape : ShapeBase
{
    public override List<Point> Points { get; }
    public override bool IsSelected { get; set; } // AJOUT
    public override object? Tag { get; set; }

    public PolylineShape(Point[] points, Guid? id = null, string? name = null, double rotationDegrees = 0)
        : base(ShapeType.Polyline, id, name, rotationDegrees)
    {
        Points = new List<Point>(points);
    }

    public override IShape Clone() => CompleteClone(new PolylineShape(Points.ToArray()));
}

internal sealed class ArcShape : ShapeBase
{
    public override List<Point> Points { get; }
    public override bool IsSelected { get; set; } // AJOUT
    public override object? Tag { get; set; }

    public ArcShape(Point start, Point end, Point control, Guid? id = null, string? name = null, double rotationDegrees = 0)
        : base(ShapeType.Arc, id, name, rotationDegrees)
    {
        Points = new List<Point> { start, control, end };
    }

    public override IShape Clone() => CompleteClone(new ArcShape(Points[0], Points[2], Points[1]));
}

internal sealed partial class EllipseShape : ShapeBase
{
    private Point _center;
    private double _width;
    private double _height;
    private double _rotationDegrees;

    public override List<Point> Points { get; }
    public override bool IsSelected { get; set; }
    public override object? Tag { get; set; }

    public EllipseShape(ShapeType type, Point center, double width, double height,
        Guid? id = null, string? name = null, double rotationDegrees = 0)
        : base(type, id, name, rotationDegrees)
    {
        if (type is not ShapeType.Circle and not ShapeType.Ellipse)
            throw new ArgumentOutOfRangeException(nameof(type));
        ValidateDimensions(width, height);
        _center = center;
        _width = width;
        _height = height;
        _rotationDegrees = Normalize(rotationDegrees);
        Points = new List<Point> { default, default, default, default };
        RebuildPoints();
        CaptureInitialSizeReference(width, height);
    }

    public override double PositionX { get => _center.X; set => MoveTo(value, _center.Y); }
    public override double PositionY { get => _center.Y; set => MoveTo(_center.X, value); }
    public override double Width { get => _width; set => Resize(value, _height); }
    public override double Height { get => _height; set => Resize(_width, value); }
    public override double RotationDegrees
    {
        get => _rotationDegrees;
        set
        {
            if (!double.IsFinite(value)) throw new ArgumentOutOfRangeException(nameof(value));
            _rotationDegrees = Normalize(value);
            RebuildPoints();
        }
    }

    public override void MoveTo(double x, double y)
    {
        if (!double.IsFinite(x) || !double.IsFinite(y)) throw new ArgumentOutOfRangeException(nameof(x));
        _center = new Point(x, y);
        RebuildPoints();
    }

    public override void Translate(double deltaX, double deltaY) => MoveTo(_center.X + deltaX, _center.Y + deltaY);

    public override void Resize(double width, double height)
    {
        ValidateDimensions(width, height);
        _width = width;
        _height = height;
        RebuildPoints();
    }

    public override void Rotate(double deltaDegrees) => RotationDegrees = _rotationDegrees + deltaDegrees;

    public override IShape Clone() => CompleteCanonicalClone(new EllipseShape(
        Type, _center, _width, _height, rotationDegrees: _rotationDegrees));

    internal static EllipseShape FromPoints(ShapeType type, IReadOnlyList<Point> points,
        Guid? id = null, string? name = null, double rotationDegrees = 0)
    {
        if (points.Count < 4) throw new ArgumentException("Four cardinal points are required.", nameof(points));
        var center = new Point((points[0].X + points[1].X) / 2, (points[0].Y + points[1].Y) / 2);
        return new EllipseShape(type, center, points[0].DistanceTo(points[1]),
            points[2].DistanceTo(points[3]), id, name, rotationDegrees);
    }

    private void RebuildPoints()
    {
        using var paintTransform = GradientGeometry.Track(this);
        var radians = _rotationDegrees * Math.PI / 180;
        var cosine = Math.Cos(radians);
        var sine = Math.Sin(radians);
        var local = new[] { new Point(-_width / 2, 0), new Point(_width / 2, 0),
            new Point(0, -_height / 2), new Point(0, _height / 2) };
        for (var i = 0; i < 4; i++)
            Points[i] = new Point(_center.X + local[i].X * cosine - local[i].Y * sine,
                _center.Y + local[i].X * sine + local[i].Y * cosine);
        ApplyGeneratedReflection(_center);
    }

    private static void ValidateDimensions(double width, double height)
    {
        if (!double.IsFinite(width) || !double.IsFinite(height) || width <= 0 || height <= 0 ||
            width > GeometryConstants.MaxCoordinate * 2 || height > GeometryConstants.MaxCoordinate * 2)
            throw new ArgumentOutOfRangeException(nameof(width));
    }

    private static double Normalize(double degrees)
    {
        var normalized = degrees % 360;
        return normalized < 0 ? normalized + 360 : normalized;
    }
}

internal sealed class CustomShape : ShapeBase
{
    public override List<Point> Points { get; }
    public override bool IsSelected { get; set; } // AJOUT
    public override object? Tag { get; set; }

    public CustomShape(Point[] points, Guid? id = null, string? name = null, double rotationDegrees = 0)
        : base(ShapeType.Custom, id, name, rotationDegrees)
    {
        Points = new List<Point>(points);
    }

    public override IShape Clone() => CompleteClone(new CustomShape(Points.ToArray()));
}
