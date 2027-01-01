// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.ViewModels;

internal enum TreeDropPosition { Above, Inside, Below }
internal enum ObjectStackMove { Raise, Lower, Front, Back }

public sealed partial class ObjectBrowserViewModel
{
    private sealed record ObjectMove(IShape Shape, DocumentNodeLocation Before, DocumentNodeLocation After,
        DocumentAffine BeforeTransform, DocumentAffine AfterTransform);

    private string? ObjectTransferRefusal(IShape shape, DocumentNodeLocation location)
    {
        if (location.IsEffectivelyLocked || GroupHierarchy.Nodes(shape).Any(node => node.IsLocked))
            return "L'objet ou son conteneur est verrouillé.";
        if (location.Ancestors.Any(group => group is DynamicArrayShape))
            return "Déplacez la répétition entière pour conserver sa source paramétrique.";
        if (_document is Document document &&
            (document.Livery?.IsRasterLayer(location.Layer.Id) == true ||
             GroupHierarchy.Nodes(shape).Any(node => ArtworkLayerRoles.ForShape(document, location.Layer, node) != ArtworkLayerRole.Decoration)))
            return "Cette ressource est protégée ou appartient à un calque de peinture.";
        return null;
    }

    private string? ObjectDestinationRefusal(ILayer layer)
    {
        if (!_document.Layers.Contains(layer)) return "Le calque est absent.";
        if (layer.IsLocked) return "Le calque de destination est verrouillé.";
        if (_document is Document document &&
            (ArtworkLayerRoles.ForLayer(document, layer) != ArtworkLayerRole.Decoration ||
             document.Livery?.IsRasterLayer(layer.Id) == true || document.Livery?.Settings(layer).Composition?.Graphics?.Adjustment==true))
            return "Ce calque est réservé à la peinture ou aux ressources techniques.";
        return null;
    }

    private IShape[] OrderedObjectRoots(IEnumerable<IShape> selection)
    {
        var selected = selection.ToHashSet();
        return LinkedCloneService.Nodes(_document).Where(selected.Contains)
            .Where(shape => DocumentHierarchyLocator.Find(_document, shape) is { } location &&
                !location.Ancestors.Any(selected.Contains)).ToArray();
    }

    private static IReadOnlyList<IShape> ChildrenOf(DocumentNodeLocation location) =>
        location.ParentGroup?.Children ?? (IReadOnlyList<IShape>)location.Layer.Shapes;

    private string? PlanObjectDrop(IShape[] selection, object destination, TreeDropPosition position, out ObjectMove[] moves)
    {
        moves = [];
        using var read = new DocumentHierarchyReadScope();
        var objects = OrderedObjectRoots(selection);
        if (objects.Length == 0) return "Aucun objet à déplacer.";
        DocumentNodeLocation target;
        if (destination is ObjectBrowserLayerRowViewModel layerRow)
        {
            if (position != TreeDropPosition.Inside) return "Déposez les objets dans le calque.";
            target = new(layerRow.Layer, null, layerRow.Layer.Shapes.Count, []);
        }
        else if (destination is ObjectBrowserShapeRowViewModel shapeRow &&
            DocumentHierarchyLocator.Find(_document, shapeRow.Shape) is { } location)
        {
            if (objects.Contains(shapeRow.Shape)) return "Cette destination fait partie de la sélection.";
            if (position == TreeDropPosition.Inside)
            {
                if (shapeRow.Shape is not IGroupShape group || group is DynamicArrayShape)
                    return "Cette destination ne peut pas contenir d'objets.";
                target = new(location.Layer, group, group.Children.Count, location.Ancestors.Append(group).ToArray());
            }
            else target = location with { Index = location.Index + (position == TreeDropPosition.Above ? 1 : 0) };
        }
        else return "Choisissez un calque ou un objet de destination.";

        if (ObjectDestinationRefusal(target.Layer) is { } refused) return refused;
        if (target.IsEffectivelyLocked) return "Le groupe de destination est verrouillé.";
        if (target.Ancestors.Any(group => group is DynamicArrayShape))
            return "Une répétition paramétrique conserve sa propre source.";
        if (target.Ancestors.Any(objects.Contains)) return "Un groupe ne peut pas être déplacé dans lui-même.";
        if (_document is Document document && target.Ancestors.Any(group =>
            ArtworkLayerRoles.ForShape(document, target.Layer, group) != ArtworkLayerRole.Decoration))
            return "Le groupe de destination est une ressource protégée.";

        var sources = objects.Select(shape => DocumentHierarchyLocator.Find(_document, shape)!).ToArray();
        var insert = target.Index - sources.Count(source => source.Layer == target.Layer &&
            source.ParentGroup == target.ParentGroup && source.Index < target.Index);
        var targetMatrix = target.ParentGroup == null ? DocumentAffine.Identity : AffineGeometry.EffectiveTransform(target.ParentGroup);
        if (!targetMatrix.TryInverse(out var inverse)) return "La transformation du groupe est singulière.";
        var planned = new List<ObjectMove>();
        for (int i = 0; i < objects.Length; i++)
        {
            var shape = objects[i];
            var source = sources[i];
            if (ObjectTransferRefusal(shape, source) is { } reason) return reason;
            if (target.Ancestors.Count + GroupHierarchy.Depth(shape) > IGroupShape.MaxNestingDepth)
                return "La profondeur maximale des groupes serait dépassée.";
            if (target.Ancestors.Any(group => LinkedCloneService.ClonesOf(_document, group).Count > 0) &&
                !LinkedCloneService.SupportsSource(shape))
                return "Cette insertion invaliderait une source de symétrie dynamique.";
            var transform = source.ParentGroup == target.ParentGroup ? shape.DocumentTransform :
                inverse * AffineGeometry.EffectiveTransform(shape);
            try { transform.Validate(); }
            catch (ArgumentException) { return "La transformation locale ne peut pas être conservée."; }
            planned.Add(new(shape, source, target with { Index = insert + i }, shape.DocumentTransform, transform));
        }
        moves = planned.ToArray();
        return null;
    }

    internal string? ObjectDropRefusal(IShape[] selection, object destination, TreeDropPosition position) =>
        PlanObjectDrop(selection, destination, position, out _);

    internal bool MoveObjects(IShape[] selection, object destination, TreeDropPosition position)
    {
        if (PlanObjectDrop(selection, destination, position, out var moves) != null) return false;
        return CommitObjectMoves(moves);
    }

    internal bool MoveObjectsToLayer(IShape[] selection, ILayer layer) =>
        MoveObjects(selection, new ObjectBrowserLayerRowViewModel(layer, _document, this), TreeDropPosition.Inside);

    internal string? MoveObjectsToLayerRefusal(IShape[] selection, ILayer layer) =>
        ObjectDropRefusal(selection, new ObjectBrowserLayerRowViewModel(layer, _document, this), TreeDropPosition.Inside);

    internal bool MoveObjectsInStack(IShape[] selection, ObjectStackMove operation, bool checkOnly = false)
    {
        ObjectMove[] moves;
        using (var read = new DocumentHierarchyReadScope())
        {
            var objects = OrderedObjectRoots(selection);
            if (objects.Length == 0) return false;
            var locations = objects.ToDictionary(shape => shape, shape => DocumentHierarchyLocator.Find(_document, shape)!);
            if (locations.Any(item => ObjectTransferRefusal(item.Key, item.Value) != null)) return false;
            var selected = objects.ToHashSet();
            var planned = new List<ObjectMove>();
            foreach (var container in locations.GroupBy(item => (item.Value.Layer, item.Value.ParentGroup)))
            {
                var before = ChildrenOf(container.First().Value).ToArray();
                var after = before.ToArray();
                if (operation is ObjectStackMove.Front or ObjectStackMove.Back)
                    after = operation == ObjectStackMove.Front
                        ? before.Where(shape => !selected.Contains(shape)).Concat(before.Where(selected.Contains)).ToArray()
                        : before.Where(selected.Contains).Concat(before.Where(shape => !selected.Contains(shape))).ToArray();
                else
                {
                    int direction = operation == ObjectStackMove.Raise ? 1 : -1;
                    var indexes = Enumerable.Range(0, after.Length);
                    if (direction > 0) indexes = indexes.Reverse();
                    foreach (var index in indexes)
                    {
                        int next = index + direction;
                        if (next >= 0 && next < after.Length && selected.Contains(after[index]) && !selected.Contains(after[next]))
                            (after[index], after[next]) = (after[next], after[index]);
                    }
                }
                foreach (var (shape, location) in container)
                    planned.Add(new(shape, location, location with { Index = Array.IndexOf(after, shape) },
                        shape.DocumentTransform, shape.DocumentTransform));
            }
            moves = planned.ToArray();
        }
        return moves.Any(MoveChanged) && (checkOnly || CommitObjectMoves(moves));
    }

    private static bool MoveChanged(ObjectMove move) => move.Before.Layer != move.After.Layer ||
        move.Before.ParentGroup != move.After.ParentGroup || move.Before.Index != move.After.Index;

    private bool CommitObjectMoves(ObjectMove[] moves)
    {
        if (!moves.Any(MoveChanged)) return false;
        var activeBefore = _document.ActiveLayerId;
        var activeAfter = moves.Select(move => move.After.Layer).Distinct().Count() == 1 &&
            ActiveLayerNavigation.IsValidCreationDestination(_document, moves[0].After.Layer)
            ? moves[0].After.Layer.Id : activeBefore;
        var selectionBefore = _selectionService.GetSelectedShapes().ToArray();
        var selectionAfter = moves.Select(move => move.Shape).ToArray();
        Apply(true);
        _document.History.Record(new UndoableAction("Déplacer les objets", () => Apply(false), () => Apply(true)));
        return true;

        void Apply(bool forward)
        {
            using var refresh = DeferRefresh();
            using var state = (_document as Document)?.DeferStateChanges();
            using var resolution = new CloneSourceResolutionScope(LinkedCloneService.Nodes(_document));
            var departing = moves.Select(move => forward ? move.Before : move.After);
            foreach (var location in departing.OrderByDescending(location => location.Index)) location.RemoveAtIndex();
            foreach (var move in moves.OrderBy(move => (forward ? move.After : move.Before).Index))
            {
                var location = forward ? move.After : move.Before;
                move.Shape.DocumentTransform = forward ? move.AfterTransform : move.BeforeTransform;
                location.Insert(location.Index, move.Shape);
                SetLayerExpanded(location.Layer);
                foreach (var ancestor in location.Ancestors) _collapsedGroups.Remove(ancestor.Id);
                for (var folder = FolderOf(location.Layer); folder != null; folder = ParentFolder(folder))
                    _collapsedLayerGroups.Remove(folder);
            }
            RestoreActive(forward ? activeAfter : activeBefore);
            _selectionService.ReplaceSelection(forward ? selectionAfter : selectionBefore);
            _document.NotifyModified();
            RebuildRows();
        }
    }
}
