// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Locates a node in its immediate document container without assuming that it is a layer root.</summary>
public sealed record DocumentNodeLocation(
    ILayer Layer,
    IGroupShape? ParentGroup,
    int Index,
    IReadOnlyList<IGroupShape> Ancestors)
{
    public bool IsEffectivelyLocked => Layer.IsLocked || Ancestors.Any(group => group.IsLocked);

    public void RemoveAtIndex()
    {
        if (ParentGroup == null) Layer.Shapes.RemoveAt(Index);
        else ParentGroup.RemoveChild(ParentGroup.Children[Index]);
    }

    public void Insert(int index, IShape shape)
    {
        if (ParentGroup == null) Layer.Shapes.Insert(index, shape);
        else ParentGroup.InsertChild(index, shape);
    }
}

public static class DocumentHierarchyLocator
{
    public static DocumentNodeLocation? Find(IDocument document, IShape target)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(target);
        if (DocumentHierarchyReadScope.TryFind(document, target, out var cached)) return cached;
        foreach (var layer in document.Layers)
        {
            for (var index = 0; index < layer.Shapes.Count; index++)
            {
                var root = layer.Shapes[index];
                if (ReferenceEquals(root, target))
                    return new DocumentNodeLocation(layer, null, index, Array.Empty<IGroupShape>());
                if (root is IGroupShape group && FindInGroup(layer, group, target, new[] { group }) is { } nested)
                    return nested;
            }
        }
        return null;
    }

    private static DocumentNodeLocation? FindInGroup(
        ILayer layer,
        IGroupShape parent,
        IShape target,
        IReadOnlyList<IGroupShape> ancestors)
    {
        for (var index = 0; index < parent.Children.Count; index++)
        {
            var child = parent.Children[index];
            if (ReferenceEquals(child, target))
                return new DocumentNodeLocation(layer, parent, index, ancestors);
            if (child is IGroupShape nested)
            {
                var path = ancestors.Concat(new[] { nested }).ToArray();
                if (FindInGroup(layer, nested, target, path) is { } found) return found;
            }
        }
        return null;
    }
}
