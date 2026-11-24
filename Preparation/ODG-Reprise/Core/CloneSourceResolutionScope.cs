// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Keeps sources resolvable during synchronous remove/insert notifications only.
/// Outside a structural transaction a missing GUID remains an error.</summary>
internal sealed class CloneSourceResolutionScope : IDisposable
{
    [ThreadStatic] private static CloneSourceResolutionScope? _current;
    private readonly CloneSourceResolutionScope? _previous;
    private readonly Dictionary<Guid, IShape> _sources;
    public CloneSourceResolutionScope(IEnumerable<IShape> roots)
    {
        _sources = roots.SelectMany(GroupHierarchy.Nodes).Where(s => s is not LinkedCloneShape)
            .DistinctBy(s => s.Id).ToDictionary(s => s.Id);
        _previous = _current; _current = this;
    }
    public static IShape? Find(Guid id)
    {
        for (var scope = _current; scope != null; scope = scope._previous)
            if (scope._sources.TryGetValue(id, out var source)) return source;
        return null;
    }
    public void Dispose() => _current = _previous;
}
