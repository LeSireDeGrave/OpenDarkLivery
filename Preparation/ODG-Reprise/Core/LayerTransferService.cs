// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Single mutation contract for moving root document nodes between layers.</summary>
public sealed class LayerTransferService
{
    public bool CanMove(IDocument document, IShape shape, ILayer target)
    {
        var location = DocumentHierarchyLocator.Find(document, shape);
        if (document is Document { Livery: { } project }
            && (project.IsRasterLayer(target.Id) || location != null && project.IsRasterLayer(location.Layer.Id))) return false;
        return location is { ParentGroup: null } && document.Layers.Contains(target) &&
               !shape.IsLocked && !location.IsEffectivelyLocked && !target.IsLocked && !ReferenceEquals(location.Layer, target);
    }

    public bool Move(IDocument document, IShape shape, ILayer target)
    {
        ArgumentNullException.ThrowIfNull(document); ArgumentNullException.ThrowIfNull(shape); ArgumentNullException.ThrowIfNull(target);
        if (!CanMove(document, shape, target)) return false;
        using var resolution = new CloneSourceResolutionScope(LinkedCloneService.Leaves(document));
        var location = DocumentHierarchyLocator.Find(document, shape)!;
        location.RemoveAtIndex(); target.AddShape(shape); document.NotifyModified(); return true;
    }

    public bool MoveAdjacent(IDocument document, IShape shape, int direction)
    {
        if (direction is not (-1 or 1)) throw new ArgumentOutOfRangeException(nameof(direction));
        var location = DocumentHierarchyLocator.Find(document, shape);
        if (location is not { ParentGroup: null }) return false;
        var index = document.Layers.IndexOf(location.Layer);
        var targetIndex = index + direction;
        return targetIndex >= 0 && targetIndex < document.Layers.Count && Move(document, shape, document.Layers[targetIndex]);
    }
}
