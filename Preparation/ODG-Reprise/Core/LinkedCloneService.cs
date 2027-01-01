// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

public enum CloneSourceDeletion { Cancel, DeleteClones, UnlinkClones }

public static class LinkedCloneService
{
    public static IEnumerable<IShape> Leaves(IDocument document) => document.Layers.SelectMany(l => l.Shapes).SelectMany(GroupHierarchy.Leaves);
    internal static IEnumerable<IShape> Nodes(IDocument document) => document.Layers.SelectMany(l => l.Shapes).SelectMany(GroupHierarchy.Nodes);
    internal static bool SupportsSource(IShape source) => source is not LinkedCloneShape &&
        (source is not IGroupShape || source is DynamicArrayShape a && !GroupHierarchy.Nodes(a.Source).Any(s=>s is LinkedCloneShape or DynamicArrayShape) || !GroupHierarchy.Nodes(source).Any(s => s is LinkedCloneShape or DynamicArrayShape));
    public static IReadOnlyList<LinkedCloneShape> ClonesOf(IDocument document, IShape source) => Leaves(document).OfType<LinkedCloneShape>()
        .Where(c => c.SourceId == (source is LinkedCloneShape clone ? clone.SourceId : source.Id)).ToArray();
    public static bool HasClones(IDocument document, IShape source)
    {
        if (DocumentHierarchyReadScope.CloneSources(document) is { } existing)
            return GroupHierarchy.Nodes(source).Any(s => existing.Contains(s is LinkedCloneShape clone ? clone.SourceId : s.Id));
        var sources = GroupHierarchy.Nodes(source)
            .Select(s => s is LinkedCloneShape clone ? clone.SourceId : s.Id).ToHashSet();
        return Leaves(document).OfType<LinkedCloneShape>().Any(clone => sources.Contains(clone.SourceId));
    }
    public static bool CanEdit(IDocument document, IShape shape) => !shape.IsLocked &&
        DocumentHierarchyLocator.Find(document, shape) is { IsEffectivelyLocked: false };

    public static bool CanResetSymmetry(IDocument document, LinkedCloneShape clone) =>
        clone.Transform.GuidePlacement is { } guide && CanEdit(document, clone) &&
        ShapeEditPolicy.CanEdit(document, clone, ShapeEditingLocks.All) &&
        (clone.Transform != new CloneTransform(0, 0) { GuidePlacement = guide } || !clone.DocumentTransform.IsIdentity);

    public static void ResetSymmetry(IDocument document, LinkedCloneShape clone)
    {
        if (!CanResetSymmetry(document, clone)) return;
        var previous = clone.Transform;
        var affine = clone.DocumentTransform;
        var reset = new CloneTransform(0, 0) { GuidePlacement = previous.GuidePlacement };
        void Set(CloneTransform transform, DocumentAffine matrix)
        {
            clone.Transform = transform;
            clone.DocumentTransform = matrix;
            document.NotifyModified();
        }
        document.History.Push(new UndoableAction("Réinitialiser la symétrie",
            () => Set(previous, affine), () => Set(reset, DocumentAffine.Identity)));
    }

    // Changing a leaf source to a group changes its placement contract: leaf
    // rotation is absolute, while a group projects already-positioned children.
    // Preserve the clone's complete world placement during that identity migration.
    internal static void RebaseSourceFrame(IEnumerable<LinkedCloneShape> clones, IShape previous, IShape replacement)
    {
        if (replacement is not IGroupShape || previous is IGroupShape) return;
        foreach (var clone in clones.Where(c=>c.SourceId==replacement.Id))
        {
            var t = clone.Transform;
            if (t.GuidePlacement != null) continue;
            var cloneFrame = DocumentAffine.Translation(t.X,t.Y) * DocumentAffine.Rotation(t.Rotation) *
                DocumentAffine.Scale(t.ScaleX,t.ScaleY*(t.FlipY ? -1 : 1));
            var sourceFrame = DocumentAffine.Translation(previous.PositionX,previous.PositionY) * DocumentAffine.Rotation(previous.RotationDegrees);
            var target = AffineGeometry.EffectiveTransform(clone) * cloneFrame * sourceFrame.Inverse() * previous.DocumentTransform;
            var grouped = cloneFrame * DocumentAffine.Translation(-replacement.PositionX,-replacement.PositionY) *
                AffineGeometry.EffectiveTransform(replacement);
            clone.DocumentTransform = AffineGeometry.ParentTransform(clone).Inverse() * target * grouped.Inverse();
        }
    }
    public static bool CanCreate(IDocument document, IShape source) =>
        (source is LinkedCloneShape clone ? SupportsSource(clone.Source) : SupportsSource(source)) &&
        (source is not IGroupShape group || GroupHierarchy.Leaves(group).Any()) && source.IsVisible &&
        source is not TextShape { PathBinding: not null } &&
        DocumentHierarchyLocator.Find(document, source) is { Layer.IsVisible: true } location &&
        location.Ancestors.All(g => g.IsVisible) && ShapeEditPolicy.CanCopy(document, source);
    public static LinkedCloneShape Create(IDocument document, IShape selected, Action<IReadOnlyList<IShape>>? select = null)
    {
        if (!CanCreate(document, selected)) throw new InvalidOperationException("Sélectionnez une source visible, sans clone ni répétition dans son contenu.");
        var root = selected is LinkedCloneShape linked ? linked.Source : selected;
        if (root is GroupShape group) group.AttachCloneSourceGuard(() => ClonesOf(document,group).Count != 0);
        var transform = selected is LinkedCloneShape existing ? existing.Transform : new CloneTransform(selected.PositionX, selected.PositionY, selected.RotationDegrees);
        var name = "Clone de " + root.Name; if (name.Length > GeometryConstants.MaxShapeNameLength) name = name[..GeometryConstants.MaxShapeNameLength];
        var clone = new LinkedCloneShape(root.Id, id => Nodes(document).FirstOrDefault(s => s.Id == id), transform, name: name)
        {
            // Preserve an existing explicit decision, as duplication does. Creating a link
            // never flattens an unflattened object, nor does this state follow the render cache.
            IsFlattened = selected.IsFlattened
        };
        clone.Translate(10, 10);
        var parent = DocumentHierarchyLocator.Find(document, selected)!; var index = parent.Index + 1;
        var destination = parent.IsEffectivelyLocked ? new CopyDestination(document) : null;
        if (destination != null && selected is not IGroupShape)
            clone.DocumentTransform = AffineGeometry.ParentTransform(selected);
        document.History.Push(new UndoableAction("Créer un clone lié",
            () => { select?.Invoke(new[] { selected }); DocumentHierarchyLocator.Find(document, clone)?.RemoveAtIndex(); destination?.Undo(); document.NotifyModified(); },
            () => { if (destination != null) destination.Add(clone); else parent.Insert(index, clone); select?.Invoke(new[] { clone }); document.NotifyModified(); }));
        return clone;
    }

    internal static void Replace(DocumentNodeLocation parent, IShape old, IShape replacement)
    {
        if (parent.ParentGroup is { } group)
        {
            var index = group.Children.ToList().IndexOf(old); group.RemoveChild(old); group.InsertChild(index, replacement);
        }
        else parent.Layer.Shapes[parent.Layer.Shapes.IndexOf(old)] = replacement;
    }
    public static IShape BreakLink(IDocument document, LinkedCloneShape clone, Action<IReadOnlyList<IShape>>? select = null)
    {
        if (!CanEdit(document, clone)) throw new InvalidOperationException("Le clone est verrouillé.");
        var parent = DocumentHierarchyLocator.Find(document, clone)!; var independent = CopyForReplacement(clone);
        document.History.Push(new UndoableAction("Rompre le lien",
            () => { Replace(parent, independent, clone); select?.Invoke(new[] { clone }); document.NotifyModified(); },
            () => { Replace(parent, clone, independent); select?.Invoke(new[] { independent }); document.NotifyModified(); }));
        return independent;
    }

    internal static IShape CopyForReplacement(LinkedCloneShape clone)
    {
        var copy = clone.IndependentCopy(true);
        if (clone.Transform.GuidePlacement != null)
            copy.DocumentTransform = AffineGeometry.ParentTransform(clone).Inverse() * copy.DocumentTransform;
        return copy;
    }

    public static IReadOnlyList<LinkedCloneShape> ExternalDependents(IDocument document, IEnumerable<IShape> selected)
    {
        var removed = selected.SelectMany(GroupHierarchy.Nodes).ToHashSet(); var ids = removed.Where(s => s is not LinkedCloneShape).Select(s => s.Id).ToHashSet();
        return Leaves(document).OfType<LinkedCloneShape>().Where(c => ids.Contains(c.SourceId) && !removed.Contains(c)).ToArray();
    }

    /// <summary>One structural history entry; dependents are handled before removing their sources.
    /// Undo restores sources before dependent clones and then restores exact sibling ordering.</summary>
    public static bool Delete(IDocument document, IEnumerable<IShape> selected, CloneSourceDeletion choice,
        Action<IReadOnlyList<IShape>>? select = null)
    {
        var requested = selected.Distinct().ToArray(); if (requested.Length == 0 || choice == CloneSourceDeletion.Cancel) return false;
        var dependents = ExternalDependents(document, requested);
        if (requested.Concat<IShape>(dependents).Any(s => !CanEdit(document, s) || GroupHierarchy.Leaves(s).Any(n => !CanEdit(document, n)))) return false;
        var requestedSet = requested.ToHashSet();
        var roots = requested.Where(s => DocumentHierarchyLocator.Find(document, s)!.Ancestors.All(g => !requestedSet.Contains(g))).ToArray();
        var removed = (choice == CloneSourceDeletion.DeleteClones ? dependents.Cast<IShape>() : Array.Empty<IShape>()).Concat(roots).ToArray();
        var locations = removed.Select(s => (Shape: s, Location: DocumentHierarchyLocator.Find(document, s)!)).ToArray();
        var unlinked = choice == CloneSourceDeletion.UnlinkClones ? dependents.Select(c =>
            (Clone: c, Copy: CopyForReplacement(c), Location: DocumentHierarchyLocator.Find(document, c)!)).ToArray() : Array.Empty<(LinkedCloneShape Clone, IShape Copy, DocumentNodeLocation Location)>();
        var retainedSources = Nodes(document).ToArray();
        var textDependents = TextPathService.DetachDeletedSupports(document, removed);
        var parents = locations.Select(l => l.Location).Concat(unlinked.Select(u => u.Location)).GroupBy(l => (l.Layer, l.ParentGroup))
            .Select(g => (Location: g.First(), Order: g.Key.ParentGroup?.Children.ToArray() ?? g.Key.Layer.Shapes.ToArray())).ToArray();
        document.History.Push(new UndoableAction("Supprimer la source et traiter ses clones",
            () =>
            {
                using var resolution = new CloneSourceResolutionScope(retainedSources);
                // Restore complete source containers first. Missing clones are added afterwards.
                foreach (var item in locations.OrderBy(i => i.Shape is LinkedCloneShape ? 1 : 0))
                    item.Location.Insert(item.Location.ParentGroup?.Children.Count ?? item.Location.Layer.Shapes.Count, item.Shape);
                foreach (var item in unlinked) Replace(item.Location, item.Copy, item.Clone);
                foreach (var parent in parents)
                    for (var i = 0; i < parent.Order.Length; i++)
                    {
                        var shape = parent.Order[i];
                        if (parent.Location.ParentGroup is { } group) { if (!ReferenceEquals(group.Children[i], shape)) { group.RemoveChild(shape); group.InsertChild(i, shape); } }
                        else { var index = parent.Location.Layer.Shapes.IndexOf(shape); if (index != i) parent.Location.Layer.Shapes.Move(index, i); }
                    }
                textDependents.Undo();
                select?.Invoke(requested); document.NotifyModified();
            },
            () =>
            {
                using var resolution = new CloneSourceResolutionScope(retainedSources);
                textDependents.Redo();
                select?.Invoke(Array.Empty<IShape>());
                foreach (var item in unlinked) Replace(item.Location, item.Clone, item.Copy);
                foreach (var item in locations) DocumentHierarchyLocator.Find(document, item.Shape)?.RemoveAtIndex();
                document.NotifyModified();
            }));
        return true;
    }
}
