// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

public enum ObjectZOrder { Back, Lower, Raise, Front }

/// <summary>Document-level guards and history around existing alignment calculations and sibling order.
/// Mixed parents/layers are rejected atomically. The last sibling is painted in front.</summary>
public sealed class ObjectArrangementService
{
    private readonly ShapeAlignmentService _alignment = new();

    private static DocumentNodeLocation? CommonParent(IDocument document, IShape[] shapes)
    {
        if (shapes.Length == 0) return null;
        var locations = shapes.Select(s => DocumentHierarchyLocator.Find(document, s)).ToArray();
        var first = locations[0];
        if (first == null || shapes.Any(ContainsLocked) || locations.Any(l => l == null || l.IsEffectivelyLocked ||
            !ReferenceEquals(l.Layer, first.Layer) || !ReferenceEquals(l.ParentGroup, first.ParentGroup))) return null;
        return first;
    }

    private static bool ContainsLocked(IShape shape) => shape.IsLocked ||
        shape is IGroupShape group && group.Children.Any(ContainsLocked);

    public bool CanArrange(IDocument document, IEnumerable<IShape> selection, ShapeArrangementOperation operation)
    {
        var shapes = selection.Distinct().ToArray();
        return Enum.IsDefined(operation) && shapes.Length >= (ShapeAlignmentService.IsDistribution(operation) ? 3 : 2) &&
            CommonParent(document, shapes) != null;
    }

    public bool Arrange(IDocument document, IEnumerable<IShape> selection, ShapeArrangementOperation operation,
        Action<IReadOnlyList<IShape>>? select = null)
    {
        var shapes = selection.Distinct().ToArray();
        if (!CanArrange(document, shapes, operation)) return false;
        var translations = _alignment.Calculate(shapes, operation);
        if (translations.Any(t => !double.IsFinite(t.DeltaX) || !double.IsFinite(t.DeltaY))) return false;
        if (translations.All(t => t.DeltaX == 0 && t.DeltaY == 0)) return false;
        var before = ShapeStateCapture.CaptureMany(shapes);
        foreach (var t in translations) t.Shape.Translate(t.DeltaX, t.DeltaY);
        var after = ShapeStateCapture.CaptureMany(shapes);
        if (ShapeStateCapture.Equivalent(before, after)) return false;
        document.History.Record(ShapeStateCapture.Command(
            ShapeAlignmentService.IsDistribution(operation) ? "Distribuer les objets" : "Aligner les objets",
            before, after, () => { select?.Invoke(shapes); document.NotifyModified(); }));
        select?.Invoke(shapes);
        document.NotifyModified();
        return true;
    }

    private static IShape[] Siblings(DocumentNodeLocation location) =>
        location.ParentGroup?.Children.ToArray() ?? location.Layer.Shapes.ToArray();

    private static IShape[] Ordered(IShape[] before, IShape[] selected, ObjectZOrder operation)
    {
        var chosen = selected.ToHashSet();
        if (operation == ObjectZOrder.Front) return before.Where(s => !chosen.Contains(s)).Concat(before.Where(chosen.Contains)).ToArray();
        if (operation == ObjectZOrder.Back) return before.Where(chosen.Contains).Concat(before.Where(s => !chosen.Contains(s))).ToArray();
        var after = before.ToArray();
        if (operation == ObjectZOrder.Raise)
        {
            for (var i = after.Length - 2; i >= 0; i--)
                if (chosen.Contains(after[i]) && !chosen.Contains(after[i + 1])) (after[i], after[i + 1]) = (after[i + 1], after[i]);
        }
        else if (operation == ObjectZOrder.Lower)
        {
            for (var i = 1; i < after.Length; i++)
                if (chosen.Contains(after[i]) && !chosen.Contains(after[i - 1])) (after[i], after[i - 1]) = (after[i - 1], after[i]);
        }
        return after;
    }

    public bool CanOrder(IDocument document, IEnumerable<IShape> selection, ObjectZOrder operation)
    {
        var shapes = selection.Distinct().ToArray();
        if (!Enum.IsDefined(operation) || CommonParent(document, shapes) is not { } parent) return false;
        var before = Siblings(parent);
        return !before.SequenceEqual(Ordered(before, shapes, operation));
    }

    public bool Order(IDocument document, IEnumerable<IShape> selection, ObjectZOrder operation,
        Action<IReadOnlyList<IShape>>? select = null)
    {
        var shapes = selection.Distinct().ToArray();
        if (!Enum.IsDefined(operation) || CommonParent(document, shapes) is not { } parent) return false;
        var before = Siblings(parent); var after = Ordered(before, shapes, operation);
        if (before.SequenceEqual(after)) return false;
        void Restore(IShape[] order)
        {
            for (var i = 0; i < order.Length; i++)
            {
                if (parent.ParentGroup is { } group)
                {
                    if (ReferenceEquals(group.Children[i], order[i])) continue;
                    group.RemoveChild(order[i]); group.InsertChild(i, order[i]);
                }
                else
                {
                    var index = parent.Layer.Shapes.IndexOf(order[i]);
                    if (index != i) parent.Layer.Shapes.Move(index, i);
                }
            }
            select?.Invoke(shapes); document.NotifyModified();
        }
        Restore(after);
        document.History.Record(new UndoableAction(operation switch
        {
            ObjectZOrder.Back => "Arrière-plan", ObjectZOrder.Lower => "Descendre d’un niveau",
            ObjectZOrder.Raise => "Monter d’un niveau", _ => "Premier plan"
        }, () => Restore(before), () => Restore(after)));
        return true;
    }
}
