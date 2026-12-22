// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.ViewModels;

public sealed partial class ObjectBrowserViewModel
{
    private const string DecorationFolder = "\0decoration";
    private const string VehicleFolder = "\0vehicle";
    private const string TechnicalFolder = "\0technical";
    private Dictionary<Guid, bool>? _previousVisibility;
    private Guid _folderDocument;

    internal bool CanRestoreVisibility => _previousVisibility != null;

    internal void SetAllVisible(bool enabled) =>
        ChangeVisibility(enabled ? "Tout afficher" : "Tout masquer", _document.Layers, _ => enabled, remember: true);

    internal void InvertVisibility() =>
        ChangeVisibility("Inverser les visibilités", _document.Layers, layer => !layer.IsVisible, remember: true);

    internal void SetTabVisibility(bool visible) =>
        ChangeVisibility(visible ? "Afficher l’onglet actif" : "Masquer l’onglet actif",
            LayersForTab(_document.Layers), _ => visible, remember: true);

    internal void InvertTabVisibility() =>
        ChangeVisibility("Inverser les visibilités de l’onglet actif", LayersForTab(_document.Layers),
            layer => !layer.IsVisible, remember: true);

    internal void ShowLayers(IEnumerable<ILayer> layers) =>
        ChangeVisibility("Afficher les calques", layers, _ => true);

    internal void ToggleGroupVisibility(ObjectBrowserLayerGroup group)
    {
        var show = group.Members.Any(layer => !layer.IsVisible);
        ChangeVisibility(show ? "Afficher le groupe" : "Masquer le groupe", group.Members, _ => show, remember: true);
    }

    internal void ToggleVisibility(IEnumerable<ILayer> layers)
    {
        var selected = layers.ToArray();
        var show = selected.Any(layer => !layer.IsVisible);
        ChangeVisibility(show ? "Afficher les calques" : "Masquer les calques", selected, _ => show);
    }

    internal void IsolateLayers(IEnumerable<ILayer> layers)
    {
        var selected = layers.Select(layer => layer.Id).ToHashSet();
        if (selected.Count == 0) return;
        ChangeVisibility("Isoler la sélection", _document.Layers, layer => selected.Contains(layer.Id), remember: true);
    }

    internal void RestoreVisibility()
    {
        if (_previousVisibility is not { } previous) return;
        ChangeVisibility("Restaurer les visibilités", _document.Layers.Where(layer => previous.ContainsKey(layer.Id)),
            layer => previous[layer.Id], restore: true);
    }

    private void ChangeVisibility(string name, IEnumerable<ILayer> layers, Func<ILayer, bool> desired,
        bool remember = false, bool restore = false)
    {
        var changes = layers.Distinct().Select(layer => (Layer: layer, Before: layer.IsVisible,
            After: desired(layer), Export: layer.ExportVisibility)).Where(change => change.Before != change.After).ToArray();
        if (changes.Length == 0 && !restore) return;
        using var batch = (_document as Document)?.DeferStateChanges();
        var last = _previousVisibility;
        var saved = restore ? null : remember ? _document.Layers.ToDictionary(layer => layer.Id, layer => layer.IsVisible) : last;
        var active = _document.ActiveLayerId;
        Apply(true, saved, active);
        var activeAfter = _document.ActiveLayerId;
        _document.History.Record(new UndoableAction(name, () => Apply(false, last, active), () => Apply(true, saved, activeAfter)) { NotifiesDocument = true });

        void Apply(bool forward, Dictionary<Guid, bool>? snapshot, Guid activeLayer)
        {
            using var refresh = DeferRefresh();
            using var state = (_document as Document)?.DeferStateChanges();
            _previousVisibility = snapshot;
            foreach (var change in changes)
            {
                change.Layer.ExportVisibility = forward ? change.Export ?? change.Before : change.Export;
                change.Layer.IsVisible = forward ? change.After : change.Before;
            }
            RestoreActive(activeLayer);
            if (!ActiveLayerNavigation.IsValidCreationDestination(_document.ActiveLayer))
                ActiveLayerNavigation.TryActivateFirstValid(_document);
        }
    }

    internal void SetTreeExpanded(bool expanded)
    {
        _collapsedLayerGroups.Clear();
        _collapsedGroups.Clear();
        _expandedLayers.Clear();
        var inverted = !HasLiverySections || FullLayerStructure;
        if (expanded != inverted)
            _expandedLayers.UnionWith(_document.Layers.Select(layer => layer.Id));
        if (!expanded)
        {
            _collapsedLayerGroups.UnionWith([DecorationFolder, VehicleFolder, TechnicalFolder]);
            _collapsedLayerGroups.UnionWith(_document.Layers.Select(FolderOf).OfType<string>());
            if (_document is Document document) _collapsedLayerGroups.UnionWith(document.BrowserFolders);
            _collapsedGroups.UnionWith(_document.Layers.SelectMany(layer => layer.Shapes)
                .SelectMany(GroupHierarchy.Nodes).OfType<IGroupShape>().Select(group => group.Id));
        }
        RebuildRows();
    }

    internal string? FolderOf(ILayer layer)
    {
        var folder = layer.BrowserFolder ?? (_document as Document)?.Livery?.Settings(layer).Group;
        return string.IsNullOrEmpty(folder) ? null : folder;
    }

    private const char FolderSeparator = '\u001f';
    private static string? ParentFolder(string path)
    {
        int index = path.LastIndexOf(FolderSeparator);
        return index < 0 ? null : path[..index];
    }
    private static string FolderName(string path) => path[(path.LastIndexOf(FolderSeparator) + 1)..];
    private static bool InFolder(string? path, string folder) => path == folder
        || path?.StartsWith(folder + FolderSeparator, StringComparison.Ordinal) == true;

    private void AddFolders(ILayer[] layers, Document? decoration, int depth)
    {
        var root = BuildLayerTree(layers);
        void Render(LayerTreeItem parent, int level)
        {
            foreach (var child in parent.Children)
            {
                if (child.Layer is { } layer) { AddLayerRows(layer, decoration, level); continue; }
                var path = child.Path!;
                var expanded = Filtering || !_collapsedLayerGroups.Contains(path);
                var linkDocument = _document as Document;
                var linked = linkDocument?.TransformationLinks.Folders.Contains(path) == true;
                Rows.Add(new ObjectBrowserLayerGroup(child.Name, expanded)
                {
                    Key = path, Members = child.Layers().ToArray(), Depth = level, TransformLinked = linked,
                    CanToggleTransformLink = linked || linkDocument != null && TransformLinks.FolderEligible(linkDocument, path)
                });
                if (expanded) Render(child, level + 1);
            }
        }
        Render(root, depth);
    }

    private void AddSystemFolder(string key, string name, ILayer[] members, Action addChildren, int depth = 0)
    {
        var expanded = Filtering || !_collapsedLayerGroups.Contains(key);
        Rows.Add(new ObjectBrowserLayerGroup(name, expanded) { Key = key, IsSystem = true, Members = members, Depth = depth });
        if (expanded) addChildren();
    }

    private bool CanGroup(ILayer layer) => _document is Document document
        && ArtworkLayerRoles.ForLayer(document, layer) == ArtworkLayerRole.Decoration;

    internal void CreateFolder(IEnumerable<ILayer> selection)
    {
        if (_document is not Document document) return;
        var chosen = selection.Where(CanGroup).Distinct().ToArray();
        var parent = chosen.Length > 0 && chosen.All(l => FolderOf(l) == FolderOf(chosen[0])) ? FolderOf(chosen[0]) : null;
        CreateFolderAt(document, parent, chosen);
    }

    internal void GroupSelection(IEnumerable<ILayer> layers, IEnumerable<ObjectBrowserLayerGroup> groups)
    {
        if (_document is not Document document) return;
        var roots = groups.Where(group => !group.IsSystem).DistinctBy(group => group.Key).ToArray();
        roots = roots.Where(group => !roots.Any(other => other.Key != group.Key && InFolder(group.Key, other.Key))).ToArray();
        var chosen = layers.Where(CanGroup).Distinct()
            .Where(layer => !roots.Any(group => InFolder(FolderOf(layer), group.Key))).ToArray();
        if (roots.Length == 0) { CreateFolder(chosen); return; }
        var parents = roots.Select(group => ParentFolder(group.Key)).Concat(chosen.Select(FolderOf)).ToArray();
        string? parent = parents[0];
        while (parent != null && !parents.All(path => InFolder(path, parent))) parent = ParentFolder(parent);
        var known = document.BrowserFolders.Concat(_document.Layers.Select(FolderOf).OfType<string>())
            .Distinct(StringComparer.Ordinal).ToArray();
        int number = 1;
        string Wrap(int n) => (parent == null ? "" : parent + FolderSeparator) + $"Groupe {n}";
        while (known.Contains(Wrap(number), StringComparer.Ordinal)) number++;
        var wrapper = Wrap(number);
        var used = new HashSet<string>(StringComparer.Ordinal);
        var mapping = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var root in roots)
        {
            var name = FolderName(root.Key);
            var candidate = name;
            int suffix = 2;
            while (!used.Add(candidate)) candidate = name + " " + suffix++;
            mapping.Add(root.Key, wrapper + FolderSeparator + candidate);
        }
        string Rewrite(string path)
        {
            foreach (var (old, next) in mapping)
                if (InFolder(path, old)) return next + path[old.Length..];
            return path;
        }
        var folders = known.Select(Rewrite).Append(wrapper).Distinct(StringComparer.Ordinal).ToArray();
        var changes = chosen.ToDictionary(layer => layer, _ => wrapper);
        foreach (var root in roots)
            foreach (var layer in root.Members)
                changes[layer] = Rewrite(FolderOf(layer)!);
        SetFolderMap("Grouper la sélection", changes, folders, wrapper, Rewrite);
    }

    internal void CreateSubFolder(ObjectBrowserLayerGroup group)
    {
        if (_document is Document document && !group.IsSystem) CreateFolderAt(document, group.Key, []);
    }

    private void CreateFolderAt(Document document, string? parent, ILayer[] selected)
    {
        var names = document.BrowserFolders.Concat(_document.Layers.Select(FolderOf).OfType<string>()).ToHashSet(StringComparer.Ordinal);
        int number = 1;
        string PathFor(int n) => (parent == null ? "" : parent + FolderSeparator) + $"Groupe {n}";
        while (names.Contains(PathFor(number))) number++;
        var path = PathFor(number);
        SetFolders("Créer un groupe", selected, path, [..document.BrowserFolders, path]);
    }

    internal void Ungroup(IEnumerable<ILayer> layers)
    {
        if (_document is not Document document) return;
        var changes = layers.Where(layer => CanGroup(layer) && FolderOf(layer) != null)
            .Distinct().ToDictionary(layer => layer, layer => ParentFolder(FolderOf(layer)!) ?? "");
        SetFolderMap("Dégrouper les calques", changes, document.BrowserFolders);
    }

    internal void DeleteFolder(ObjectBrowserLayerGroup group)
    {
        if (_document is not Document document || group.IsSystem) return;
        var old = group.Key;
        var parent = ParentFolder(old);
        string? Shift(string? path)
        {
            if (path == old) return parent;
            if (path?.StartsWith(old + FolderSeparator, StringComparison.Ordinal) == true)
                return (parent == null ? "" : parent + FolderSeparator) + path[(old.Length + 1)..];
            return path;
        }
        var folders = document.BrowserFolders.Where(path => path != old).Select(path => Shift(path)!).ToArray();
        if (folders.Distinct(StringComparer.Ordinal).Count() != folders.Length) return;
        var changes = group.Members.ToDictionary(layer => layer, layer => Shift(FolderOf(layer)) ?? "");
        SetFolderMap("Dissoudre le groupe", changes, folders, rewriteFolder: path=>path==old?null:Shift(path));
    }

    internal void RenameFolder(ObjectBrowserLayerGroup group, string name)
    {
        if (_document is not Document document || group.IsSystem || string.IsNullOrWhiteSpace(name)) return;
        name = name.Trim();
        if (name.Contains(FolderSeparator)) return;
        var parent = ParentFolder(group.Key);
        var target = (parent == null ? "" : parent + FolderSeparator) + name;
        MoveFolder(document, group, target, "Renommer le groupe");
    }

    internal bool CanMoveGroupInto(ObjectBrowserLayerGroup source, ObjectBrowserLayerGroup target)
    {
        if (source.IsSystem || target.Key == source.Key || InFolder(target.Key, source.Key)) return false;
        if (target.IsSystem && target.Key != DecorationFolder) return false;
        var parent = target.IsSystem ? null : target.Key;
        var destination = (parent == null ? "" : parent + FolderSeparator) + FolderName(source.Key);
        return CanMoveFolder(source.Key, destination);
    }

    internal void MoveGroupInto(ObjectBrowserLayerGroup source, ObjectBrowserLayerGroup target)
    {
        if (_document is not Document document || !CanMoveGroupInto(source, target)) return;
        var parent = target.IsSystem ? null : target.Key;
        var destination = (parent == null ? "" : parent + FolderSeparator) + FolderName(source.Key);
        MoveFolder(document, source, destination, "Déplacer le groupe");
    }

    private bool CanMoveFolder(string source, string destination)
    {
        if (source == destination || InFolder(destination, source)) return false;
        if (_document is not Document document) return false;
        var paths = document.BrowserFolders.Concat(_document.Layers.Select(FolderOf).OfType<string>())
            .Distinct(StringComparer.Ordinal).ToArray();
        return !paths.Any(path => InFolder(path, destination) && !InFolder(path, source));
    }

    private void MoveFolder(Document document, ObjectBrowserLayerGroup group, string target, string description)
    {
        var old = group.Key;
        if (!CanMoveFolder(old, target)) return;
        string Rewrite(string path) => path == old ? target : target + path[old.Length..];
        var folders = document.BrowserFolders.Select(path => InFolder(path, old) ? Rewrite(path) : path).ToArray();
        var changes = group.Members.ToDictionary(layer => layer, layer => Rewrite(FolderOf(layer)!));
        SetFolderMap(description, changes, folders, ParentFolder(old) != ParentFolder(target) ? ParentFolder(target) : null,
            path=>InFolder(path,old)?Rewrite(path):path);
    }

    private void SetFolders(string description, IEnumerable<ILayer> layers, string name, string[] folders) =>
        SetFolderMap(description, layers.Distinct().ToDictionary(layer => layer, _ => name), folders,
            name.Length == 0 ? null : name);

    private void SetFolderMap(string description, Dictionary<ILayer, string> assignments, string[] folders, string? compactInto = null, Func<string,string?>? rewriteFolder=null)
    {
        if (_document is not Document document) return;
        var members = assignments.Select(item => (Layer: item.Key, Before: item.Key.BrowserFolder, After: item.Value)).ToArray();
        var before = document.BrowserFolders;
        var beforeSlots = document.BrowserFolderSlots;
        var beforeLinks = document.TransformationLinks;
        var afterLinks = rewriteFolder == null ? beforeLinks : beforeLinks.RewriteFolders(rewriteFolder);
        var afterSlots = beforeSlots.Select(item => (Path: rewriteFolder == null ? item.Key : rewriteFolder(item.Key), item.Value))
            .Where(item => item.Path != null && folders.Contains(item.Path))
            .ToDictionary(item => item.Path!, item => item.Value, StringComparer.Ordinal);
        var project = document.Livery;
        var afterProject = project;
        if (rewriteFolder!=null && project?.FolderCompositions is {} effects)
            afterProject=project with { FolderCompositions=effects.Select(effect=>(effect,path:rewriteFolder(effect.Path)))
                .Where(item=>item.path!=null).Select(item=>item.effect with {Path=item.path!}).ToArray() };
        if (members.All(item => item.Before == item.After) && folders.SequenceEqual(before) && afterProject==project) return;
        var beforeOrder = document.Layers.ToArray();
        var afterOrder = beforeOrder;
        if (compactInto != null && members.Length > 0)
        {
            var selected = members.Select(item => item.Layer).ToHashSet();
            var block = beforeOrder.Where(selected.Contains).ToArray();
            var remaining = beforeOrder.Where(layer => !selected.Contains(layer)).ToList();
            var destination = remaining.Where(layer => InFolder(FolderOf(layer), compactInto)).ToArray();
            int insert = destination.Length > 0 ? destination.Max(layer => remaining.IndexOf(layer)) + 1
                : beforeOrder.TakeWhile(layer => !selected.Contains(layer)).Count();
            remaining.InsertRange(insert, block);
            afterOrder = remaining.ToArray();
        }
        Apply(true);
        document.History.Record(new UndoableAction(description, () => Apply(false), () => Apply(true)));

        void Apply(bool forward)
        {
            using var refresh = DeferRefresh();
            using var state = document.DeferStateChanges();
            document.BrowserFolders = forward ? folders : before;
            document.BrowserFolderSlots = forward ? afterSlots : beforeSlots;
            document.TransformationLinks = forward ? afterLinks : beforeLinks;
            if(afterProject!=project) document.Livery=forward?afterProject:project;
            foreach (var item in members) item.Layer.BrowserFolder = forward ? item.After : item.Before;
            var order = forward ? afterOrder : beforeOrder;
            for (int i = 0; i < order.Length; i++)
                if (document.Layers[i] != order[i]) document.MoveLayer(order[i], i);
            document.NotifyModified();
            RebuildRows();
        }
    }

    internal bool CanMoveIntoFolder(ILayer layer, ObjectBrowserLayerGroup group) =>
        (!group.IsSystem || group.Key == DecorationFolder) && CanGroup(layer) &&
        (FolderOf(layer) ?? "") != (group.IsSystem ? "" : group.Key);

    internal void MoveIntoFolder(ILayer layer, ObjectBrowserLayerGroup group)
    {
        if (_document is Document document && CanMoveIntoFolder(layer, group))
            SetFolders("Déplacer dans l’arborescence", [layer], group.IsSystem ? "" : group.Key, document.BrowserFolders);
    }

    internal bool CanReorder(ILayer source, ILayer target) => source != target && SameSection(source, target)
        && (FolderOf(source) == FolderOf(target) || CanGroup(source) && CanGroup(target));

    private bool SameSection(ILayer first, ILayer second) => !IsVehicleLayer(first) && !IsVehicleLayer(second);

    internal bool CanMoveLayers(ILayer[] selection, bool up) => !PlanLayerMove(selection, up).SequenceEqual(_document.Layers);

    internal void MoveLayers(ILayer[] selection, bool up)
    {
        var before = _document.Layers.ToArray();
        var after = PlanLayerMove(selection, up);
        if (after.SequenceEqual(before)) return;
        Apply(after);
        _document.History.Record(new UndoableAction("Réordonner les calques", () => Apply(before), () => Apply(after)));

        void Apply(ILayer[] order)
        {
            using var refresh = DeferRefresh();
            using var state = (_document as Document)?.DeferStateChanges();
            for (var index = 0; index < order.Length; index++)
                if (_document.Layers[index] != order[index]) _document.MoveLayer(order[index], index);
        }
    }

    internal bool CanReorderLayers(ILayer[] sources, ILayer target) =>
        sources.Length > 0 && !sources.Contains(target) && sources.All(source => CanReorder(source, target));

    internal void ReorderLayers(ILayer[] sources, ILayer target, bool insertAfter)
    {
        if (!CanReorderLayers(sources, target)) return;
        var before = _document.Layers.ToArray();
        var selected = sources.ToHashSet();
        var block = before.Where(selected.Contains).ToArray();
        var remaining = before.Where(layer => !selected.Contains(layer)).ToList();
        var index = remaining.IndexOf(target) + (insertAfter ? 1 : 0);
        remaining.InsertRange(index, block);
        var after = remaining.ToArray();
        var folders = block.Select(layer => layer.BrowserFolder).ToArray();
        var destination = FolderOf(target) ?? "";
        Apply(true);
        _document.History.Record(new UndoableAction("Réordonner les calques", () => Apply(false), () => Apply(true)));

        void Apply(bool forward)
        {
            using var refresh = DeferRefresh();
            using var state = (_document as Document)?.DeferStateChanges();
            for (int i = 0; i < block.Length; i++)
                block[i].BrowserFolder = forward ? destination : folders[i];
            var order = forward ? after : before;
            for (int i = 0; i < order.Length; i++)
                if (_document.Layers[i] != order[i]) _document.MoveLayer(order[i], i);
        }
    }

    internal bool CanMoveLayersIntoFolder(ILayer[] layers, ObjectBrowserLayerGroup group) =>
        layers.Length > 0 && layers.All(layer => CanMoveIntoFolder(layer, group));

    internal void MoveLayersIntoFolder(ILayer[] layers, ObjectBrowserLayerGroup group)
    {
        if (_document is Document document && CanMoveLayersIntoFolder(layers, group))
            SetFolders("Déplacer les calques", layers, group.IsSystem ? "" : group.Key, document.BrowserFolders);
    }

    internal bool CanReorderGroup(ObjectBrowserLayerGroup group, ILayer target) =>
        !group.IsSystem && group.Members.Length > 0 && !group.Members.Contains(target)
        && group.Members.All(layer => SameSection(layer, target));

    internal void ReorderGroup(ObjectBrowserLayerGroup group, ILayer target, bool insertAfter)
    {
        if (!CanReorderGroup(group, target)) return;
        var before = _document.Layers.ToArray();
        var members = group.Members.ToHashSet();
        var block = before.Where(members.Contains).ToArray();
        var remaining = before.Where(layer => !members.Contains(layer)).ToList();
        var targetFolder = FolderOf(target);
        var targetLayers = targetFolder == null ? new[] { target }
            : remaining.Where(layer => InFolder(FolderOf(layer), targetFolder)).ToArray();
        var index = insertAfter ? targetLayers.Max(layer => remaining.IndexOf(layer)) + 1
            : targetLayers.Min(layer => remaining.IndexOf(layer));
        remaining.InsertRange(index, block);
        var after = remaining.ToArray();
        if (before.SequenceEqual(after)) return;
        Apply(after);
        _document.History.Record(new UndoableAction("Réordonner le groupe", () => Apply(before), () => Apply(after)));

        void Apply(ILayer[] order)
        {
            using var refresh = DeferRefresh();
            using var state = (_document as Document)?.DeferStateChanges();
            for (int i = 0; i < order.Length; i++)
                if (_document.Layers[i] != order[i]) _document.MoveLayer(order[i], i);
        }
    }

    private ILayer[] PlanLayerMove(ILayer[] selection, bool up)
    {
        var order = _document.Layers.ToArray();
        if (selection.Length == 0) return order;
        var direction = up ? 1 : -1;
        var selected = selection.ToHashSet();
        var commonFolder = FolderOf(selection[0]);
        while (commonFolder != null && !selection.All(layer => InFolder(FolderOf(layer), commonFolder)))
            commonFolder = ParentFolder(commonFolder);
        if (commonFolder != null && order.Where(layer => InFolder(FolderOf(layer), commonFolder)).All(selected.Contains))
        {
            var indexesInGroup = Enumerable.Range(0, order.Length).Where(i => selected.Contains(order[i])).ToArray();
            if (indexesInGroup.Length == 0) return order;
            int edge = direction > 0 ? indexesInGroup.Max() : indexesInGroup.Min();
            int adjacent = edge + direction;
            if (adjacent < 0 || adjacent >= order.Length || !SameSection(selection[0], order[adjacent])) return order;
            var neighbor = order[adjacent];
            var neighborFolder = FolderOf(neighbor);
            var neighborGroup = neighborFolder == null ? new[] { neighbor }
                : order.Where(l => InFolder(FolderOf(l), neighborFolder) && SameSection(selection[0], l)).ToArray();
            var block = order.Where(selected.Contains).ToArray();
            var remaining = order.Where(l => !selected.Contains(l)).ToList();
            int insert = direction > 0 ? neighborGroup.Max(l => remaining.IndexOf(l)) + 1
                : neighborGroup.Min(l => remaining.IndexOf(l));
            remaining.InsertRange(insert, block);
            return remaining.ToArray();
        }
        var indexes = Enumerable.Range(0, order.Length);
        if (direction > 0) indexes = indexes.Reverse();
        foreach (var i in indexes)
        {
            var layer = order[i];
            if (!selected.Contains(layer)) continue;
            var folder = FolderOf(layer);
            for (var j = i + direction; j >= 0 && j < order.Length; j += direction)
            {
                if (!SameSection(layer, order[j]) || FolderOf(order[j]) != folder) continue;
                if (!selected.Contains(order[j])) (order[i], order[j]) = (order[j], order[i]);
                break;
            }
        }
        return order;
    }

    internal void ReorderLayer(ILayer source, ILayer target, bool insertAfter)
    {
        if (!CanReorder(source, target)) return;
        var before = _document.Layers.IndexOf(source);
        var index = _document.Layers.IndexOf(target);
        var after = index + (insertAfter ? 1 : 0) - (before < index ? 1 : 0);
        var oldFolder = source.BrowserFolder;
        var folder = FolderOf(source) == FolderOf(target) ? oldFolder : FolderOf(target) ?? "";
        if (before == after && oldFolder == folder) return;
        Apply(after, folder);
        _document.History.Record(new UndoableAction("Réordonner un calque", () => Apply(before, oldFolder), () => Apply(after, folder)));

        void Apply(int position, string? group)
        {
            using var refresh = DeferRefresh();
            using var state = (_document as Document)?.DeferStateChanges();
            source.BrowserFolder = group;
            _document.MoveLayer(source, position);
            RebuildRows();
        }
    }

    private void ResetFolderStateForDocument()
    {
        if (_document is not Document document || document.OdlId == _folderDocument) return;
        _folderDocument = document.OdlId;
        _previousVisibility = null;
        _collapsedLayerGroups.Clear();
        _collapsedLayerGroups.Add(TechnicalFolder);
        _collapsedGroups.Clear();
        _expandedLayers.Clear();
    }
}
