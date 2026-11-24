// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>One synchronous permission query. Never held across a document mutation or an await.</summary>
internal sealed class DocumentHierarchyReadScope : IDisposable
{
    [ThreadStatic] private static DocumentHierarchyReadScope? _current;
    internal static bool IsActive => _current != null;
    private readonly DocumentHierarchyReadScope? _previous;
    private readonly Dictionary<IDocument, Dictionary<IShape, DocumentNodeLocation>> _documents;
    private readonly Dictionary<IDocument, HashSet<Guid>> _cloneSources;

    internal DocumentHierarchyReadScope()
    {
        _previous = _current;
        _documents = _previous?._documents ?? new();
        _cloneSources = _previous?._cloneSources ?? new();
        _current = this;
    }

    internal static bool TryFind(IDocument document, IShape shape, out DocumentNodeLocation? location)
    {
        location = null;
        if (_current == null) return false;
        if (!_current._documents.TryGetValue(document, out var nodes))
        {
            using var performance = InteractionPerformance.Measure("Hierarchy.BuildIndex");
            nodes = new Dictionary<IShape, DocumentNodeLocation>(ReferenceEqualityComparer.Instance);
            foreach (var layer in document.Layers)
                Visit(layer, null, layer.Shapes, Array.Empty<IGroupShape>());
            _current._documents.Add(document, nodes);

            void Visit(ILayer layer, IGroupShape? parent, IEnumerable<IShape> children, IGroupShape[] ancestors)
            {
                var index = 0;
                foreach (var child in children)
                {
                    nodes.TryAdd(child, new DocumentNodeLocation(layer, parent, index++, ancestors));
                    if (child is IGroupShape group)
                        Visit(layer, group, group.Children, ancestors.Append(group).ToArray());
                }
            }
        }
        nodes.TryGetValue(shape, out location);
        return true;
    }

    public void Dispose() => _current = _previous;

    internal static HashSet<Guid>? CloneSources(IDocument document)
    {
        if (_current == null) return null;
        if (!_current._cloneSources.TryGetValue(document, out var sources))
        {
            sources = LinkedCloneService.Leaves(document).OfType<LinkedCloneShape>().Select(clone => clone.SourceId).ToHashSet();
            _current._cloneSources.Add(document, sources);
        }
        return sources;
    }
}
