// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

internal static class BitmapConversionService
{
    internal static IShape[] Roots(IReadOnlyList<IShape> selection) => selection.Distinct()
        .Where(s => !selection.OfType<IGroupShape>().Any(g => !ReferenceEquals(g, s) && GroupHierarchy.Contains(g, s))).ToArray();

    internal static bool CanConvert(IDocument document, IReadOnlyList<IShape> selection) => UnavailableReason(document, selection) == null;

    internal static string? UnavailableReason(IDocument document, IReadOnlyList<IShape> selection)
    {
        using var scope = new DocumentHierarchyReadScope();
        var roots = Roots(selection);
        if (roots.Length == 0 || !roots.SelectMany(GroupHierarchy.RenderLeaves).Any(s => s is not ImageShape))
            return "Sélectionnez au moins un objet vectoriel visible.";
        var locations = roots.Select(s => DocumentHierarchyLocator.Find(document, s)).ToArray();
        if (locations.Any(l => l is null || l.IsEffectivelyLocked || !l.Layer.IsVisible || l.Ancestors.Any(g => !g.IsVisible)))
            return "La sélection contient un objet détaché, masqué ou verrouillé par son calque ou groupe.";
        if (roots.SelectMany(GroupHierarchy.Nodes).Any(s => !ShapeEditPolicy.CanEdit(document, s, ShapeEditingLocks.All) ||
            s is ImageShape { AvailablePixels: null } || LinkedCloneService.HasClones(document, s)))
            return "La sélection contient un verrou, une image indisponible ou une source de clones dépendants. Aucune conversion fidèle n'est possible dans cet état.";
        if (roots.Any(s => !s.IsVisible)) return "La sélection contient un objet masqué.";
        if (locations.Any(l => l!.Ancestors.Any(g => g is DynamicArrayShape || LinkedCloneService.HasClones(document, g))))
            return "La conversion interne d'une répétition ou d'une source de clones ne peut pas préserver ses dépendances. Sélectionnez la répétition entière ou rompez les liens.";
        return null;
    }

    internal sealed record Run(IShape[] Sources, DocumentNodeLocation Location);

    internal static Run[] CreateRuns(IDocument document, IReadOnlyList<IShape> selection)
    {
        if (UnavailableReason(document, selection) is { } reason) throw new InvalidOperationException(reason);
        using var hierarchy = new DocumentHierarchyReadScope();
        var order = document.Layers.SelectMany(l => l.Shapes).SelectMany(GroupHierarchy.Nodes)
            .Select((shape, index) => (shape, index)).ToDictionary(p => p.shape, p => p.index);
        var runs = new List<Run>();
        foreach (var container in Roots(selection).Select(s => (Shape: s, Location: DocumentHierarchyLocator.Find(document, s)!))
            .GroupBy(p => (p.Location.Layer, p.Location.ParentGroup)))
        {
            var consecutive = new List<IShape>();
            DocumentNodeLocation? first = null;
            var previous = -2;
            foreach (var item in container.OrderBy(p => p.Location.Index))
            {
                if (item.Location.Index != previous + 1 && consecutive.Count > 0)
                { runs.Add(new(consecutive.ToArray(), first!)); consecutive.Clear(); }
                if (consecutive.Count == 0) first = item.Location;
                consecutive.Add(item.Shape); previous = item.Location.Index;
            }
            if (consecutive.Count > 0) runs.Add(new(consecutive.ToArray(), first!));
        }
        return runs.OrderBy(r => order[r.Sources[0]]).ToArray();
    }

    internal static ICommand Prepare(IDocument document, IReadOnlyList<IShape> selection, ImageShape image,
        bool keepOriginals, Action<IReadOnlyList<IShape>>? select = null)
        => Prepare(document, selection, new[] { image }, keepOriginals, select);

    internal static ICommand Prepare(IDocument document, IReadOnlyList<IShape> selection, IReadOnlyList<ImageShape> images,
        bool keepOriginals, Action<IReadOnlyList<IShape>>? select = null)
    {
        var runs = CreateRuns(document, selection);
        if (images.Count != runs.Length || images.Distinct().Count() != images.Count || images.Any(i => DocumentHierarchyLocator.Find(document, i) != null))
            throw new ArgumentException("Une image indépendante est nécessaire pour chaque séquence sélectionnée.");
        var roots = runs.SelectMany(r => r.Sources).ToArray();
        var originals = roots.Select(s => (Shape: s, Location: DocumentHierarchyLocator.Find(document, s)!)).ToArray();
        var removedIds = roots.SelectMany(GroupHierarchy.Leaves).Select(s => s.Id).ToHashSet();
        var dependentText = keepOriginals ? Array.Empty<TextShape>() : LinkedCloneService.Leaves(document).OfType<TextShape>()
            .Where(t => !removedIds.Contains(t.Id) && t.PathBinding is { InternalPath: null } binding && removedIds.Contains(binding.SupportId)).ToArray();
        var dependentBefore = dependentText.Select(ShapeStateCapture.Capture).ToArray();
        for (var i = 0; i < runs.Length; i++)
        {
            var parent = runs[i].Location.ParentGroup is { } group ? AffineGeometry.EffectiveTransform(group) : DocumentAffine.Identity;
            images[i].DocumentTransform = parent.Inverse();
        }
        void RestoreOriginals()
        {
            foreach (var image in images) DocumentHierarchyLocator.Find(document, image)?.RemoveAtIndex();
            if (!keepOriginals)
                foreach (var item in originals.OrderBy(p => p.Location.Index))
                    if (DocumentHierarchyLocator.Find(document, item.Shape) == null) item.Location.Insert(item.Location.Index, item.Shape);
            foreach (var state in dependentBefore) state.Restore();
        }
        return new UndoableAction("Convertir en bitmap",
            undo: () =>
            {
                using var update = (document as Document)?.DeferStateChanges();
                RestoreOriginals();
                document.NotifyModified(); select?.Invoke(roots);
            },
            redo: () =>
            {
                // Guard dirty state and document notifications as well as geometry.
                // Every allocation/render/placement check precedes this transaction.
                var update = (document as Document)?.BeginControlledChange();
                try
                {
                    for (var i = runs.Length - 1; i >= 0; i--)
                    {
                        var anchor = DocumentHierarchyLocator.Find(document, runs[i].Sources[^1])
                            ?? throw new InvalidOperationException("Le document a changé depuis la préparation.");
                        anchor.Insert(anchor.Index + 1, images[i]);
                    }
                    foreach (var text in dependentText) TextPathService.Detach(text);
                    if (!keepOriginals)
                        foreach (var source in roots.Reverse()) DocumentHierarchyLocator.Find(document, source)!.RemoveAtIndex();
                    update?.Commit();
                }
                catch
                {
                    RestoreOriginals();
                    throw;
                }
                finally { update?.Dispose(); }
                document.NotifyModified(); select?.Invoke(images.Cast<IShape>().ToArray());
            });
    }
}
