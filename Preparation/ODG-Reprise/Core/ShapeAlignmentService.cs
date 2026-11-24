// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

public enum ShapeArrangementOperation
{
    AlignLeft,
    AlignHorizontalCenter,
    AlignRight,
    AlignTop,
    AlignVerticalCenter,
    AlignBottom,
    DistributeHorizontalCenters,
    DistributeVerticalCenters,
    DistributeHorizontalSpacing,
    DistributeVerticalSpacing
}

public readonly record struct ShapeTranslation(IShape Shape, double DeltaX, double DeltaY);

/// <summary>
/// Calculates world-space translations from an immutable snapshot of shape bounds.
/// It has no dependency on selection order, viewport zoom, pan, or UI controls.
/// </summary>
public sealed class ShapeAlignmentService
{
    public IReadOnlyList<ShapeTranslation> Calculate(
        IEnumerable<IShape> shapes,
        ShapeArrangementOperation operation)
    {
        ArgumentNullException.ThrowIfNull(shapes);
        var snapshots = shapes
            .Select(shape => shape ?? throw new ArgumentException(
                "La sélection ne peut pas contenir de forme nulle.", nameof(shapes)))
            .Distinct()
            .Select(shape => new Snapshot(shape, shape.GetWorldBounds()))
            .ToArray();

        var minimumCount = IsDistribution(operation) ? 3 : 2;
        if (snapshots.Length < minimumCount)
            return Array.Empty<ShapeTranslation>();

        return operation switch
        {
            ShapeArrangementOperation.AlignLeft => AlignX(snapshots, snapshots.Min(item => item.Bounds.MinX), Edge.Minimum),
            ShapeArrangementOperation.AlignHorizontalCenter => AlignX(snapshots,
                (snapshots.Min(item => item.Bounds.MinX) + snapshots.Max(item => item.Bounds.MaxX)) / 2, Edge.Center),
            ShapeArrangementOperation.AlignRight => AlignX(snapshots, snapshots.Max(item => item.Bounds.MaxX), Edge.Maximum),
            ShapeArrangementOperation.AlignTop => AlignY(snapshots, snapshots.Min(item => item.Bounds.MinY), Edge.Minimum),
            ShapeArrangementOperation.AlignVerticalCenter => AlignY(snapshots,
                (snapshots.Min(item => item.Bounds.MinY) + snapshots.Max(item => item.Bounds.MaxY)) / 2, Edge.Center),
            ShapeArrangementOperation.AlignBottom => AlignY(snapshots, snapshots.Max(item => item.Bounds.MaxY), Edge.Maximum),
            ShapeArrangementOperation.DistributeHorizontalCenters => DistributeCenters(snapshots, horizontal: true),
            ShapeArrangementOperation.DistributeVerticalCenters => DistributeCenters(snapshots, horizontal: false),
            ShapeArrangementOperation.DistributeHorizontalSpacing => DistributeSpacing(snapshots, horizontal: true),
            ShapeArrangementOperation.DistributeVerticalSpacing => DistributeSpacing(snapshots, horizontal: false),
            _ => throw new ArgumentOutOfRangeException(nameof(operation))
        };
    }

    public bool Apply(IEnumerable<IShape> shapes, ShapeArrangementOperation operation)
    {
        var translations = Calculate(shapes, operation);
        foreach (var translation in translations)
            translation.Shape.Translate(translation.DeltaX, translation.DeltaY);
        return translations.Count > 0;
    }

    public static bool IsDistribution(ShapeArrangementOperation operation) => operation is
        ShapeArrangementOperation.DistributeHorizontalCenters or
        ShapeArrangementOperation.DistributeVerticalCenters or
        ShapeArrangementOperation.DistributeHorizontalSpacing or
        ShapeArrangementOperation.DistributeVerticalSpacing;

    private static IReadOnlyList<ShapeTranslation> AlignX(Snapshot[] items, double target, Edge edge) =>
        items.Select(item => new ShapeTranslation(item.Shape, target - Coordinate(item.Bounds, edge, true), 0)).ToArray();

    private static IReadOnlyList<ShapeTranslation> AlignY(Snapshot[] items, double target, Edge edge) =>
        items.Select(item => new ShapeTranslation(item.Shape, 0, target - Coordinate(item.Bounds, edge, false))).ToArray();

    private static IReadOnlyList<ShapeTranslation> DistributeCenters(Snapshot[] items, bool horizontal)
    {
        var ordered = Order(items, horizontal);
        var first = Center(ordered[0].Bounds, horizontal);
        var interval = (Center(ordered[^1].Bounds, horizontal) - first) / (ordered.Length - 1);
        return ordered.Select((item, index) => Translation(
            item.Shape,
            horizontal,
            first + interval * index - Center(item.Bounds, horizontal))).ToArray();
    }

    private static IReadOnlyList<ShapeTranslation> DistributeSpacing(Snapshot[] items, bool horizontal)
    {
        var ordered = Order(items, horizontal);
        var firstEdge = Minimum(ordered[0].Bounds, horizontal);
        var lastEdge = Maximum(ordered[^1].Bounds, horizontal);
        var occupied = ordered.Sum(item => Size(item.Bounds, horizontal));
        var gap = (lastEdge - firstEdge - occupied) / (ordered.Length - 1);
        var cursor = firstEdge;
        var result = new ShapeTranslation[ordered.Length];
        for (var index = 0; index < ordered.Length; index++)
        {
            var item = ordered[index];
            var delta = index == 0 || index == ordered.Length - 1
                ? 0
                : cursor - Minimum(item.Bounds, horizontal);
            result[index] = Translation(item.Shape, horizontal, delta);
            cursor += Size(item.Bounds, horizontal) + gap;
        }
        return result;
    }

    private static Snapshot[] Order(Snapshot[] items, bool horizontal) => items
        .OrderBy(item => Center(item.Bounds, horizontal))
        .ThenBy(item => item.Shape.Id)
        .ToArray();

    private static ShapeTranslation Translation(IShape shape, bool horizontal, double delta) =>
        horizontal ? new ShapeTranslation(shape, delta, 0) : new ShapeTranslation(shape, 0, delta);

    private static double Coordinate(ShapeBounds bounds, Edge edge, bool horizontal) => edge switch
    {
        Edge.Minimum => Minimum(bounds, horizontal),
        Edge.Center => Center(bounds, horizontal),
        Edge.Maximum => Maximum(bounds, horizontal),
        _ => throw new ArgumentOutOfRangeException(nameof(edge))
    };

    private static double Minimum(ShapeBounds bounds, bool horizontal) => horizontal ? bounds.MinX : bounds.MinY;
    private static double Maximum(ShapeBounds bounds, bool horizontal) => horizontal ? bounds.MaxX : bounds.MaxY;
    private static double Center(ShapeBounds bounds, bool horizontal) => horizontal ? bounds.CenterX : bounds.CenterY;
    private static double Size(ShapeBounds bounds, bool horizontal) => horizontal ? bounds.Width : bounds.Height;

    private readonly record struct Snapshot(IShape Shape, ShapeBounds Bounds);
    private enum Edge { Minimum, Center, Maximum }
}
