// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

[Flags]
public enum ShapeEditingLocks
{
    None = 0, Position = 1, Dimensions = 2, Rotation = 4, Pivot = 8, Geometry = 16,
    All = Position | Dimensions | Rotation | Pivot | Geometry
}

/// <summary>Editing permissions, shared by commands, properties and pointer interactions.
/// Geometry setters remain available to history and persistence.</summary>
public static class ShapeEditPolicy
{
    public static ShapeEditingLocks EffectiveLocks(IDocument? document, IShape shape)
    {
        var locks = shape.EditingLocks;
        if (shape.IsLocked) return ShapeEditingLocks.All;
        if (document != null && DocumentHierarchyLocator.Find(document, shape) is { } location)
        {
            if (location.IsEffectivelyLocked) return ShapeEditingLocks.All;
            foreach (var ancestor in location.Ancestors) locks |= ancestor.EditingLocks;
        }
        return locks;
    }

    public static bool IsGloballyLocked(IDocument? document, IShape shape) => shape.IsLocked ||
        document != null && DocumentHierarchyLocator.Find(document, shape)?.IsEffectivelyLocked == true;

    public static bool CanEdit(IDocument? document, IShape shape, ShapeEditingLocks operation)
    {
        using var read = document == null || DocumentHierarchyReadScope.IsActive ? null : new DocumentHierarchyReadScope();
        if (IsGloballyLocked(document, shape) || (EffectiveLocks(document, shape) & operation) != 0) return false;
        return shape is not IGroupShape group || group.Children.All(child => CanEdit(document, child, operation));
    }

    public static bool CanEdit(IDocument? document, IEnumerable<IShape> shapes, ShapeEditingLocks operation)
    {
        using var read = document == null || DocumentHierarchyReadScope.IsActive ? null : new DocumentHierarchyReadScope();
        var selected = shapes.Distinct().ToArray();
        return selected.Length > 0 && selected.All(shape => CanEdit(document, shape, operation));
    }

    public static bool? State(IEnumerable<IShape> shapes, ShapeEditingLocks part = ShapeEditingLocks.None)
    {
        var values = shapes.Select(shape => part == ShapeEditingLocks.None ? shape.IsLocked : (shape.EditingLocks & part) == part).Distinct().ToArray();
        return values.Length == 1 ? values[0] : null;
    }
}

/// <summary>The Navigator padlock and selection actions mutate the same IsLocked state.
/// A batch, including objects on different layers, is one history entry.</summary>
public sealed class ShapeLockService(IDocument document, Action? changed = null)
{
    public bool Set(IEnumerable<IShape> selection, bool locked, ShapeEditingLocks part = ShapeEditingLocks.None)
    {
        if ((part & ~ShapeEditingLocks.All) != 0) throw new ArgumentOutOfRangeException(nameof(part));
        var shapes = selection.Distinct().Where(shape => DocumentHierarchyLocator.Find(document, shape) != null).ToArray();
        var before = shapes.Select(shape => (Shape: shape, Global: shape.IsLocked, Partial: shape.EditingLocks)).ToArray();
        foreach (var shape in shapes)
        {
            if (part == ShapeEditingLocks.None) shape.IsLocked = locked;
            else if (!ShapeEditPolicy.IsGloballyLocked(document, shape))
                shape.EditingLocks = locked ? shape.EditingLocks | part : shape.EditingLocks & ~part;
        }
        var after = shapes.Select(shape => (Shape: shape, Global: shape.IsLocked, Partial: shape.EditingLocks)).ToArray();
        if (before.SequenceEqual(after)) return false;
        void Restore((IShape Shape, bool Global, ShapeEditingLocks Partial)[] states)
        {
            foreach (var state in states) { state.Shape.IsLocked = state.Global; state.Shape.EditingLocks = state.Partial; }
            document.NotifyModified(); changed?.Invoke();
        }
        document.History.Record(new UndoableAction(locked ? "Verrouiller la sélection" : "Déverrouiller la sélection",
            () => Restore(before), () => Restore(after)));
        document.NotifyModified(); changed?.Invoke(); return true;
    }
}
