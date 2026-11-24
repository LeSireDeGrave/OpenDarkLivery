// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

public interface IDiamondShape : IRoundedPolygonShape
{
    double CornerRadius { get; set; }
}

internal sealed partial class DiamondShape : ShapeBase, IDiamondShape
{
    private Point _center;
    private double _width, _height, _rotation, _cornerRadius;

    public DiamondShape(Point center, double width, double height, Guid? id = null,
        string? name = null, double rotationDegrees = 0) : base(ShapeType.Diamond, id, name, rotationDegrees)
    {
        ValidateCenter(center.X, center.Y);
        ValidateSize(width, height);
        if (!double.IsFinite(rotationDegrees)) throw new ArgumentOutOfRangeException(nameof(rotationDegrees));
        _center = center; _width = width; _height = height;
        _rotation = Normalize(rotationDegrees);
        RebuildPoints();
        CaptureInitialSizeReference(width, height);
    }

    public override List<Point> Points { get; } = new() { default, default, default, default };
    public override bool IsSelected { get; set; }
    public override object? Tag { get; set; }
    public override double PositionX { get => _center.X; set => MoveTo(value, _center.Y); }
    public override double PositionY { get => _center.Y; set => MoveTo(_center.X, value); }
    public override double Width { get => _width; set => Resize(value, _height); }
    public override double Height { get => _height; set => Resize(_width, value); }
    public double CornerRadius
    {
        get => _cornerRadius;
        set => _cornerRadius = double.IsFinite(value) && value >= 0 ? value : throw new ArgumentOutOfRangeException(nameof(value));
    }
    public RoundedPolygonGeometry RoundedGeometry => RoundedCornerGeometry.Create(Points,
        Enumerable.Repeat(_cornerRadius, 4).ToArray());
    public override double RotationDegrees
    {
        get => _rotation;
        set
        {
            if (!double.IsFinite(value)) throw new ArgumentOutOfRangeException(nameof(value));
            _rotation = Normalize(value); RebuildPoints();
        }
    }
    public override void MoveTo(double x, double y)
    {
        ValidateCenter(x, y); _center = new Point(x, y); RebuildPoints();
    }
    public override void Translate(double x, double y) => MoveTo(_center.X + x, _center.Y + y);
    public override void Resize(double width, double height)
    {
        ValidateSize(width, height); _width = width; _height = height; RebuildPoints();
    }
    public override void Rotate(double degrees) => RotationDegrees = _rotation + degrees;
    public override IShape Clone() => CompleteCanonicalClone(new DiamondShape(_center, _width, _height,
        rotationDegrees: _rotation) { CornerRadius = CornerRadius });

    internal static DiamondShape FromPoints(IReadOnlyList<Point> points, Guid? id = null, string? name = null,
        double rotationDegrees = 0, double? width = null, double? height = null)
    {
        if (points.Count != 4) throw new ArgumentException("Un losange possède quatre sommets.", nameof(points));
        var center = new Point((points[0].X + points[2].X) / 2, (points[0].Y + points[2].Y) / 2);
        return new DiamondShape(center, width ?? points[1].DistanceTo(points[3]),
            height ?? points[0].DistanceTo(points[2]), id, name, rotationDegrees);
    }

    private void RebuildPoints()
    {
        using var paintTransform = GradientGeometry.Track(this);
        var radians = _rotation * Math.PI / 180;
        var cosine = Math.Cos(radians); var sine = Math.Sin(radians);
        var local = new[] { new Point(0, -_height / 2), new Point(_width / 2, 0),
            new Point(0, _height / 2), new Point(-_width / 2, 0) };
        for (var i = 0; i < 4; i++)
            Points[i] = new Point(_center.X + local[i].X * cosine - local[i].Y * sine,
                _center.Y + local[i].X * sine + local[i].Y * cosine);
        ApplyGeneratedReflection(_center);
    }
    private static double Normalize(double degrees)
    {
        var normalized = degrees % 360;
        return normalized < 0 ? normalized + 360 : normalized;
    }
    private static void ValidateCenter(double x, double y)
    {
        if (!double.IsFinite(x) || !double.IsFinite(y) || Math.Abs(x) > GeometryConstants.MaxCoordinate || Math.Abs(y) > GeometryConstants.MaxCoordinate)
            throw new ArgumentOutOfRangeException(nameof(x));
    }
    private static void ValidateSize(double width, double height)
    {
        if (!double.IsFinite(width) || !double.IsFinite(height) || width <= 0 || height <= 0 ||
            width > GeometryConstants.MaxCoordinate * 2 || height > GeometryConstants.MaxCoordinate * 2)
            throw new ArgumentOutOfRangeException(nameof(width));
    }
}
