// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Read-only broad phase for a published drawing. Queries never inspect vertices.</summary>
internal sealed class ShapeBoundsIndex
{
    internal sealed record Entry(IShape Shape, IShape Root, ShapeBounds Bounds, int Order);
    private readonly BoundsIndex<Entry> _index;
    internal ShapeBoundsIndex(IEnumerable<Entry> entries) => _index = new(entries, entry => entry.Bounds);
    internal IReadOnlyList<Entry> Query(ShapeBounds area) => _index.Query(area);
    internal static ShapeBounds Union(ShapeBounds a, ShapeBounds b) => new(
        Math.Min(a.MinX, b.MinX), Math.Min(a.MinY, b.MinY), Math.Max(a.MaxX, b.MaxX), Math.Max(a.MaxY, b.MaxY));
    internal static ShapeBounds Expand(ShapeBounds b, double margin) => new(b.MinX-margin,b.MinY-margin,b.MaxX+margin,b.MaxY+margin);
}

// The same broad phase serves drawing objects and local path editing targets.
internal sealed class BoundsIndex<T>
{
    private sealed record Node(ShapeBounds Bounds, Node? Left, Node? Right, T[]? Entries);
    private readonly Node? _root;
    private readonly Func<T, ShapeBounds> _bounds;
    internal BoundsIndex(IEnumerable<T> entries, Func<T, ShapeBounds> bounds)
    {
        using var timing = InteractionPerformance.Measure("SpatialIndex.Build");
        _bounds = bounds;
        var items = entries.ToArray();
        _root = Build(items, 0, items.Length);
    }
    private Node? Build(T[] items, int start, int count)
    {
        if (count == 0) return null;
        var bounds = _bounds(items[start]);
        for (var i = start + 1; i < start + count; i++) bounds = ShapeBoundsIndex.Union(bounds, _bounds(items[i]));
        if (count <= 8) return new(bounds, null, null, items.AsSpan(start, count).ToArray());
        var horizontal = bounds.Width >= bounds.Height;
        Array.Sort(items, start, count, Comparer<T>.Create((a, b) => horizontal
            ? _bounds(a).CenterX.CompareTo(_bounds(b).CenterX) : _bounds(a).CenterY.CompareTo(_bounds(b).CenterY)));
        var half = count / 2;
        return new(bounds, Build(items, start, half), Build(items, start + half, count - half), null);
    }
    internal IReadOnlyList<T> Query(ShapeBounds area)
    {
        using var timing = InteractionPerformance.Measure("SpatialIndex.Query");
        var result = new List<T>();
        Visit(_root);
        InteractionPerformance.Count("SpatialIndex.Candidates", result.Count);
        return result;
        void Visit(Node? node)
        {
            if (node == null) return;
            InteractionPerformance.Count("SpatialIndex.NodesVisited");
            if (!Intersects(node.Bounds, area)) return;
            if (node.Entries is { } entries)
            {
                foreach (var entry in entries)
                {
                    InteractionPerformance.Count("SpatialIndex.BoundsTested");
                    if (Intersects(_bounds(entry), area)) result.Add(entry);
                }
            }
            else { Visit(node.Left); Visit(node.Right); }
        }
    }
    private static bool Intersects(ShapeBounds a, ShapeBounds b) =>
        a.MinX <= b.MaxX && a.MaxX >= b.MinX && a.MinY <= b.MaxY && a.MaxY >= b.MinY;
}
