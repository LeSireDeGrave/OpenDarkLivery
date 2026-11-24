// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;

namespace OpenDarkLivery.Candidate.Core;

public enum ShapeGeometryKind
{
    Other,
    Line,
    Circle,
    Ellipse,
    ClosedPolygon,
    OpenPath
}

public sealed record ShapeDescriptor(
    ShapeType Type,
    string DisplayName,
    string DefaultNamePrefix,
    ShapeGeometryKind GeometryKind,
    Func<Point, IShape>? CreateDefault)
{
    public bool IsUiCreatable => CreateDefault != null;
}

public static class ShapeCatalog
{
    private static readonly IReadOnlyDictionary<ShapeType, ShapeDescriptor> Descriptors =
        new Dictionary<ShapeType, ShapeDescriptor>
        {
            [ShapeType.Line] = new(
                ShapeType.Line, "Ligne", "Ligne", ShapeGeometryKind.Line,
                center => new LineShape(
                    new Point(center.X - 50, center.Y),
                    new Point(center.X + 50, center.Y))),
            [ShapeType.Rectangle] = new(
                ShapeType.Rectangle, "Rectangle", "Rectangle", ShapeGeometryKind.ClosedPolygon,
                center => new RectangleShape(center, 80, 60)),
            [ShapeType.Circle] = new(
                ShapeType.Circle, "Cercle", "Cercle", ShapeGeometryKind.Ellipse,
                center => new EllipseShape(ShapeType.Circle, center, 60, 60)),
            [ShapeType.Ellipse] = new(
                ShapeType.Ellipse, "Ellipse", "Ellipse", ShapeGeometryKind.Ellipse,
                center => new EllipseShape(ShapeType.Ellipse, center, 80, 60)),
            [ShapeType.Polygon] = new(
                ShapeType.Polygon, "Polygone", "Polygone", ShapeGeometryKind.ClosedPolygon, null),
            [ShapeType.Triangle] = new(
                ShapeType.Triangle, "Triangle", "Triangle", ShapeGeometryKind.ClosedPolygon,
                center => new TriangleShape(center, 80, 60, TriangleKind.Equilateral)),
            [ShapeType.Diamond] = new(
                ShapeType.Diamond, "Losange", "Losange", ShapeGeometryKind.ClosedPolygon,
                center => new DiamondShape(center, 80, 60)),
            [ShapeType.Bezier] = new(
                ShapeType.Bezier, "Bézier", "Bézier", ShapeGeometryKind.Other, null),
            [ShapeType.Polyline] = new(
                ShapeType.Polyline, "Polyligne", "Polyligne", ShapeGeometryKind.OpenPath, null),
            [ShapeType.Arc] = new(
                ShapeType.Arc, "Arc", "Arc", ShapeGeometryKind.Other, null),
            [ShapeType.Custom] = new(
                ShapeType.Custom, "Forme", "Forme", ShapeGeometryKind.Other, null),
            [ShapeType.RegularPolygon] = new(
                ShapeType.RegularPolygon, "Polygone régulier", "Polygone régulier",
                ShapeGeometryKind.ClosedPolygon,
                center => new RegularPolygonShape(center, 80, 6)),
            [ShapeType.Star] = new(
                ShapeType.Star, "Étoile", "Étoile", ShapeGeometryKind.ClosedPolygon,
                center => new StarShape(center, 80, 80, 5, 0.5)),
            [ShapeType.Spiral] = new(
                ShapeType.Spiral, "Spirale", "Spirale", ShapeGeometryKind.OpenPath,
                center => new SpiralShape(center)),
            [ShapeType.Path] = new(ShapeType.Path, "Chemin", "Chemin", ShapeGeometryKind.OpenPath, null),
            [ShapeType.Group] = new(
                ShapeType.Group, "Groupe", "Groupe", ShapeGeometryKind.Other, null),
            [ShapeType.Image] = new(ShapeType.Image, "Image", "Image", ShapeGeometryKind.ClosedPolygon, null),
            [ShapeType.VectorMaster] = new(ShapeType.VectorMaster, "Forme vectorielle", "Forme vectorielle", ShapeGeometryKind.Other, null),
            [ShapeType.Text] = new(
                ShapeType.Text, "Texte", "Texte", ShapeGeometryKind.ClosedPolygon,
                center => new TextShape(center))
        };

    public static IReadOnlyCollection<ShapeDescriptor> All =>
        (IReadOnlyCollection<ShapeDescriptor>)Descriptors.Values;

    public static ShapeDescriptor Get(ShapeType type) =>
        Descriptors.TryGetValue(type, out var descriptor)
            ? descriptor
            : throw new ArgumentOutOfRangeException(nameof(type), type, "Type de forme non décrit.");

    public static IShape CreateDefault(ShapeType type, Point center)
    {
        var descriptor = Get(type);
        return descriptor.CreateDefault?.Invoke(center)
            ?? throw new NotSupportedException($"{descriptor.DisplayName} n'est pas créable depuis la palette.");
    }
}
