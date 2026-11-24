using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core.Persistence;

/// <summary>
/// Convertit les formes métier actuelles vers et depuis le format géométrique v1.
///
/// Le contrat Type + Points convient aux formes vectorielles actuelles. Les futurs
/// objets qui portent d'autres données devront faire évoluer le format. Un TextShape
/// devra notamment persister son contenu, sa police, sa taille, sa graisse/italique,
/// son alignement, son espacement, sa position/transformation et son éventuelle
/// conversion en courbes. ImageShape, GroupShape et les autres objets futurs auront
/// également besoin de données dédiées plutôt que d'être réduits à leurs points.
/// </summary>
public sealed class ShapeDataMapper
{
    public ShapeData ToData(IShape shape)
    {
        if (shape == null)
            throw new ArgumentNullException(nameof(shape));
        if (shape.Id == Guid.Empty)
            throw new ArgumentException("L'identifiant d'une forme ne peut pas être vide.", nameof(shape));
        if (shape.Name == null)
            throw new ArgumentException("Le nom d'une forme ne peut pas être null.", nameof(shape));
        if (shape.Name.Length > GeometryConstants.MaxShapeNameLength)
            throw new ArgumentException("Le nom d'une forme est trop long.", nameof(shape));
        if (shape.Points == null)
            throw new ArgumentException("La forme doit contenir une collection de points.", nameof(shape));

        var data = new ShapeData
        {
            Id = shape.Id,
            Name = shape.Name,
            IsVisible = shape.IsVisible,
            IsLocked = shape.IsLocked,
            RotationDegrees = shape.RotationDegrees,
            Reflection = shape.Reflection.IsIdentity ? null : shape.Reflection,
            Type = shape.Type,
            VisualStyle = VisualStyleMapper.ToData(shape.VisualStyle),
            Points = shape.Points
                .Select(point => ReflectionGeometry.GeneratedPoint(shape, point, new Point(shape.PositionX, shape.PositionY), inverse: true))
                .Select(point => new PointData { X = point.X, Y = point.Y })
                .ToList()
        };
        if (shape.RotationPivotMode == RotationPivotMode.Custom)
        {
            data.RotationPivotMode = RotationPivotMode.Custom;
            data.RotationPivotX = shape.RotationPivotX;
            data.RotationPivotY = shape.RotationPivotY;
        }
        if (ShapeResetService.CanResetSize(shape) && shape is not ISpiralShape)
        {
            data.InitialSizeReference = new InitialSizeReferenceData
            {
                Width = shape.InitialWidth,
                Height = shape.InitialHeight
            };
        }
        if (shape is ILineShape line)
        {
            data.SpecificData = new ShapeSpecificData
            {
                Line = new LineShapeData
                {
                    Width = line.Stroke.Width, Cap = line.Stroke.Cap, DashStyle = line.Stroke.DashStyle,
                    DashPattern = line.Stroke.DashPattern.ToArray(), DashOffset = line.Stroke.DashOffset,
                    StartMarker = line.Stroke.StartMarker, EndMarker = line.Stroke.EndMarker,
                    MarkerSize = line.Stroke.MarkerSize
                }
            };
        }
        else if (shape is IRectangleShape rectangle)
        {
            data.SpecificData = new ShapeSpecificData
            {
                Rectangle = new RectangleShapeData { CornerRadius = rectangle.CornerRadius }
            };
        }
        else if (shape is IDiamondShape diamond)
        {
            data.SpecificData = new ShapeSpecificData
            {
                Diamond = new DiamondShapeData { Width = diamond.Width, Height = diamond.Height, CornerRadius = diamond.CornerRadius }
            };
        }
        else if (shape is ITriangleShape triangle)
        {
            data.SpecificData = new ShapeSpecificData
            {
                Triangle = new TriangleShapeData { Kind = triangle.Kind, CornerRadius = triangle.CornerRadius }
            };
        }
        else if (shape is IRegularPolygonShape regularPolygon)
        {
            data.SpecificData = new ShapeSpecificData
            {
                RegularPolygon = new RegularPolygonShapeData
                {
                    SideCount = regularPolygon.SideCount,
                    OuterWidth = regularPolygon.OuterWidth,
                    OuterHeight = regularPolygon.OuterHeight
                    , CornerRadius = regularPolygon.CornerRadius
                }
            };
        }
        else if (shape is IStarShape star)
        {
            data.SpecificData = new ShapeSpecificData
            {
                Star = new StarShapeData
                {
                    PointCount = star.PointCount,
                    InnerRadiusRatio = star.InnerRadiusRatio,
                    OuterWidth = star.OuterWidth,
                    OuterHeight = star.OuterHeight
                    , OuterCornerRadius = star.OuterCornerRadius
                    , InnerCornerRadius = star.InnerCornerRadius
                }
            };
        }
        else if (shape is ISpiralShape spiral)
        {
            data.InitialSpiralReference = new InitialSpiralReferenceData
            {
                StartRadius = spiral.InitialStartRadius,
                EndRadius = spiral.InitialEndRadius,
                Turns = spiral.InitialTurns,
                Direction = spiral.InitialDirection
            };
            data.SpecificData = new ShapeSpecificData
            {
                Spiral = new SpiralShapeData
                {
                    StartRadius = spiral.StartRadius,
                    EndRadius = spiral.EndRadius,
                    Turns = spiral.Turns,
                    Direction = spiral.Direction
                }
            };
        }
        return data;
    }

    public IShape FromData(ShapeData data) =>
        FromData(data, allowMissingId: false, allowMissingName: false);

    internal IShape FromData(ShapeData data, bool allowMissingId, bool allowMissingName)
    {
        if (data == null)
            throw new ArgumentNullException(nameof(data));
        if (data.Points == null)
            throw new ArgumentException("La collection de points est obligatoire.", nameof(data));
        if (!Enum.IsDefined(data.Type))
            throw new ArgumentOutOfRangeException(nameof(data), data.Type, "Le type de forme est inconnu.");
        if (data.Id == Guid.Empty)
            throw new ArgumentException("L'identifiant d'une forme ne peut pas être vide.", nameof(data));
        if (!data.Id.HasValue && !allowMissingId)
            throw new ArgumentException("L'identifiant d'une forme est obligatoire.", nameof(data));
        if (data.Name == null && !allowMissingName)
            throw new ArgumentException("Le nom d'une forme est obligatoire.", nameof(data));
        if (data.Name != null && data.Name.Length > GeometryConstants.MaxShapeNameLength)
            throw new ArgumentException("Le nom d'une forme est trop long.", nameof(data));
        if (!double.IsFinite(data.RotationDegrees))
            throw new ArgumentException("La rotation d'une forme doit être finie.", nameof(data));

        var minimumPointCount = GetMinimumPointCount(data.Type);
        if (data.Points.Count < minimumPointCount)
        {
            throw new ArgumentException(
                $"Le type {data.Type} nécessite au moins {minimumPointCount} points.",
                nameof(data));
        }

        var points = new List<Point>(data.Points.Count);
        foreach (var point in data.Points)
        {
            if (point == null)
                throw new ArgumentException("Un point ne peut pas être null.", nameof(data));
            if (!double.IsFinite(point.X) || !double.IsFinite(point.Y))
                throw new ArgumentException("Toutes les coordonnées doivent être finies.", nameof(data));

            points.Add(new Point(point.X, point.Y));
        }

        var id = data.Id ?? Guid.NewGuid();
        var shape = CreateShape(
            data.Type, points, id, data.Name, data.RotationDegrees, data.SpecificData);
        VisualStyleMapper.Apply(data.VisualStyle, shape.VisualStyle);
        if (shape is IRectangleShape rectangle) rectangle.CornerRadius = data.SpecificData?.Rectangle?.CornerRadius ?? 0;
        if (shape is IDiamondShape diamond) diamond.CornerRadius = data.SpecificData?.Diamond?.CornerRadius ?? 0;
        if (shape is ITriangleShape triangle) triangle.CornerRadius = data.SpecificData?.Triangle?.CornerRadius ?? 0;
        if (shape is IRegularPolygonShape polygon) polygon.CornerRadius = data.SpecificData?.RegularPolygon?.CornerRadius ?? 0;
        if (shape is IStarShape star)
        {
            star.OuterCornerRadius = data.SpecificData?.Star?.OuterCornerRadius ?? 0;
            star.InnerCornerRadius = data.SpecificData?.Star?.InnerCornerRadius ?? 0;
        }
        // Keep the serialized v1-v6 point payload byte-for-byte stable while
        // parametric shapes retain their reconstructed canonical parameters.
        shape.Points.Clear();
        shape.Points.AddRange(points);
        shape.IsSelected = false;
        shape.IsVisible = data.IsVisible;
        shape.IsLocked = data.IsLocked;
        shape.Tag = null;
        if (data.RotationPivotMode == RotationPivotMode.Custom)
            shape.SetRotationPivot(new Point(data.RotationPivotX!.Value, data.RotationPivotY!.Value));
        if (shape is ShapeBase shapeBase)
        {
            if (data.InitialSizeReference is { } initialSize)
                shapeBase.RestoreInitialSizeReference(initialSize.Width, initialSize.Height);
            else if (ShapeResetService.CanResetSize(shape) && shape is not ISpiralShape)
                shapeBase.RestoreInitialSizeReference(shape.Width, shape.Height);
        }
        if (shape is SpiralShape spiralShape)
        {
            var initial = data.InitialSpiralReference;
            spiralShape.RestoreInitialGeometryReference(
                initial?.StartRadius ?? spiralShape.StartRadius,
                initial?.EndRadius ?? spiralShape.EndRadius,
                initial?.Turns ?? spiralShape.Turns,
                initial?.Direction ?? spiralShape.Direction);
        }
        if (data.Reflection is { } reflection && shape is ShapeBase reflected)
        {
            if (!ReflectionGeometry.IsParametric(shape)) throw new ArgumentException("Orientation paramétrique incompatible avec ce type.");
            reflected.SetReflection(reflection);
            var center = new Point(shape.PositionX, shape.PositionY);
            for (var i = 0; i < shape.Points.Count; i++) shape.Points[i] = ReflectionGeometry.GeneratedPoint(shape, shape.Points[i], center);
        }
        return shape;
    }

    private static int GetMinimumPointCount(ShapeType type) => type switch
    {
        ShapeType.Line => 2,
        ShapeType.Rectangle => 4,
        ShapeType.Diamond => 4,
        ShapeType.Circle => 4,
        ShapeType.Ellipse => 4,
        ShapeType.Polygon => 3,
        ShapeType.Polyline => 2,
        ShapeType.Bezier => 4,
        ShapeType.Arc => 3,
        ShapeType.Custom => 2,
        ShapeType.Triangle => 3,
        ShapeType.RegularPolygon => 3,
        ShapeType.Star => 6,
        ShapeType.Spiral => 2,
        _ => throw new NotSupportedException($"Le type {type} n'est pas pris en charge.")
    };

    private static IShape CreateShape(
        ShapeType type,
        IReadOnlyList<Point> points,
        Guid id,
        string? name,
        double rotationDegrees,
        ShapeSpecificData? specificData) => type switch
    {
        ShapeType.Line => CreateLine(points, id, name, rotationDegrees, specificData),
        ShapeType.Rectangle => new RectangleShape(new Point(0, 0), 1, 1, id, name, rotationDegrees),
        ShapeType.Diamond => DiamondShape.FromPoints(points, id, name, rotationDegrees,
            specificData?.Diamond?.Width, specificData?.Diamond?.Height),
        ShapeType.Circle => EllipseShape.FromPoints(ShapeType.Circle, points, id, name, rotationDegrees),
        ShapeType.Ellipse => EllipseShape.FromPoints(ShapeType.Ellipse, points, id, name, rotationDegrees),
        ShapeType.Polygon => new PolygonShape(points.ToArray(), id, name, rotationDegrees),
        ShapeType.Polyline => new PolylineShape(points.ToArray(), id, name, rotationDegrees),
        ShapeType.Bezier => new BezierShape(points.ToArray(), id, name, rotationDegrees),
        ShapeType.Arc => new ArcShape(points[0], points[2], points[1], id, name, rotationDegrees),
        ShapeType.Custom => new CustomShape(points.ToArray(), id, name, rotationDegrees),
        ShapeType.Triangle => TriangleShape.FromPoints(
            points,
            specificData?.Triangle?.Kind
                ?? throw new ArgumentException("TriangleKind est obligatoire en v6.", nameof(specificData)),
            id,
            name,
            rotationDegrees),
        ShapeType.RegularPolygon => CreateRegularPolygon(
            points, id, name, rotationDegrees, specificData),
        ShapeType.Star => CreateStar(points, id, name, rotationDegrees, specificData),
        ShapeType.Spiral => CreateSpiral(points, id, name, rotationDegrees, specificData),
        _ => throw new NotSupportedException($"Le type {type} n'est pas pris en charge.")
    };

    private static IShape CreateLine(IReadOnlyList<Point> points, Guid id, string? name,
        double rotationDegrees, ShapeSpecificData? specificData)
    {
        var line = new LineShape(points[0], points[1], id, name, rotationDegrees);
        var stroke = specificData?.Line;
        if (stroke == null) return line;
        line.Stroke.Width = stroke.Width;
        line.Stroke.Cap = stroke.Cap;
        line.Stroke.DashStyle = stroke.DashStyle;
        if (stroke.DashPattern.Length > 0) line.Stroke.DashPattern = stroke.DashPattern;
        line.Stroke.DashOffset = stroke.DashOffset;
        line.Stroke.StartMarker = stroke.StartMarker;
        line.Stroke.EndMarker = stroke.EndMarker;
        line.Stroke.MarkerSize = stroke.MarkerSize;
        line.Stroke.Validate();
        return line;
    }

    private static IShape CreateRegularPolygon(
        IReadOnlyList<Point> points,
        Guid id,
        string? name,
        double rotationDegrees,
        ShapeSpecificData? specificData)
    {
        var polygonData = specificData?.RegularPolygon
            ?? throw new ArgumentException("SideCount est obligatoire en v6.", nameof(specificData));
        if (polygonData.SideCount != points.Count)
            throw new ArgumentException("SideCount doit correspondre au nombre de sommets.", nameof(specificData));
        var dimensionsMissing = polygonData.OuterWidth == 0 && polygonData.OuterHeight == 0;
        if (dimensionsMissing)
            return RegularPolygonShape.FromPoints(points, id, name, rotationDegrees);
        return new RegularPolygonShape(
            new Point(points.Average(point => point.X), points.Average(point => point.Y)),
            polygonData.OuterWidth, polygonData.OuterHeight, polygonData.SideCount,
            id, name, rotationDegrees);
    }

    private static IShape CreateStar(
        IReadOnlyList<Point> points,
        Guid id,
        string? name,
        double rotationDegrees,
        ShapeSpecificData? specificData)
    {
        var starData = specificData?.Star
            ?? throw new ArgumentException("PointCount et InnerRadiusRatio sont obligatoires en v6.", nameof(specificData));
        if (points.Count != 2 * starData.PointCount)
            throw new ArgumentException("Le nombre de sommets doit valoir deux fois PointCount.", nameof(specificData));
        return StarShape.FromPoints(
            points, starData.PointCount, starData.InnerRadiusRatio,
            starData.OuterWidth, starData.OuterHeight, id, name, rotationDegrees);
    }

    private static IShape CreateSpiral(
        IReadOnlyList<Point> points,
        Guid id,
        string? name,
        double rotationDegrees,
        ShapeSpecificData? specificData)
    {
        var spiralData = specificData?.Spiral
            ?? throw new ArgumentException("Les paramètres Spiral sont obligatoires en v6.", nameof(specificData));
        var expectedPoints = SpiralShape.CalculateSegmentCount(spiralData.EndRadius, spiralData.Turns) + 1;
        if (points.Count != expectedPoints)
            throw new ArgumentException("Le nombre de points ne correspond pas à la tessellation Spiral.", nameof(specificData));
        return SpiralShape.FromPoints(
            points,
            spiralData.StartRadius,
            spiralData.EndRadius,
            spiralData.Turns,
            spiralData.Direction,
            id,
            name,
            rotationDegrees);
    }
}
