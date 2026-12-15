// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Shares clone reads for one synchronous render, before the next edit.</summary>
internal sealed class LinkedCloneReadScope : IDisposable
{
    [ThreadStatic] private static LinkedCloneReadScope? _current;
    private readonly LinkedCloneReadScope? _previous = _current;
    private readonly Dictionary<IShape, IShapeStateSnapshot> _states = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<IShape, ShapeBounds> _bounds = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LinkedCloneShape, IShape> _projections = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<IShape, bool> _supported = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<IShapeStateSnapshot, bool> _unchanged = new(ReferenceEqualityComparer.Instance);

    internal static bool Supports(IShape source)
    {
        if (_current == null) return LinkedCloneService.SupportsSource(source);
        if (!_current._supported.TryGetValue(source, out var valid))
            _current._supported.Add(source, valid = LinkedCloneService.SupportsSource(source));
        return valid;
    }

    internal static bool Unchanged(IShapeStateSnapshot previous, IShapeStateSnapshot current)
    {
        if (_current == null || !ReferenceEquals(previous.Shape, current.Shape))
            return previous.StateEquals(current);
        // SourceState captures exactly one current state per source in this scope.
        if (!_current._unchanged.TryGetValue(previous, out var equal))
            _current._unchanged.Add(previous, equal = previous.StateEquals(current));
        return equal;
    }

    internal LinkedCloneReadScope() => _current = this;

    internal static IShapeStateSnapshot SourceState(IShape source)
    {
        if (_current == null) return ShapeStateCapture.Capture(source);
        if (!_current._states.TryGetValue(source, out var state))
            _current._states.Add(source, state = ShapeStateCapture.Capture(source));
        return state;
    }

    internal static IShape? FindProjection(LinkedCloneShape clone) => _current?._projections.GetValueOrDefault(clone);

    internal static ShapeBounds SourceBounds(IShape source)
    {
        if (_current == null) return source.GetWorldBounds();
        if (!_current._bounds.TryGetValue(source, out var bounds))
            _current._bounds.Add(source, bounds = source.GetWorldBounds());
        return bounds;
    }

    internal static void RecordProjection(LinkedCloneShape clone, IShape projection) =>
        _current?._projections.TryAdd(clone, projection);

    public void Dispose() => _current = _previous;
}
