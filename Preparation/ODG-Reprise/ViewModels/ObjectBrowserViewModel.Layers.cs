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
        var last = _previousVisibility;
        var saved = restore ? null : remember ? _document.Layers.ToDictionary(layer => layer.Id, layer => layer.IsVisible) : last;
        var active = _document.ActiveLayerId;
        Apply(true, saved, active);
        var activeAfter = _document.ActiveLayerId;
        _document.History.Record(new UndoableAction(name, () => Apply(false, last, active), () => Apply(true, saved, activeAfter)));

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
            RebuildRows();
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

    private void AddFolders(ILayer[] layers, Document? decoration, int depth)
    {
        var folders = layers.Where(layer => FolderOf(layer) != null)
            .ToLookup(layer => FolderOf(layer)!, StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var layer in layers)
        {
            var folder = FolderOf(layer);
            if (folder == null) AddLayerRows(layer, decoration, depth);
            else if (seen.Add(folder)) AddFolder(folder, folders[folder].ToArray());
        }
        if (_document is Document document)
            foreach (var folder in document.BrowserFolders.Where(seen.Add)) AddFolder(folder, []);

        void AddFolder(string name, ILayer[] members)
        {
            var expanded = !_collapsedLayerGroups.Contains(name);
            Rows.Add(new ObjectBrowserLayerGroup(name, expanded) { Members = members, Depth = depth });
            if (expanded)
                foreach (var member in members) AddLayerRows(member, decoration, depth + 1);
        }
    }

    private void AddSystemFolder(string key, string name, ILayer[] members, Action addChildren, int depth = 0)
    {
        var expanded = !_collapsedLayerGroups.Contains(key);
        Rows.Add(new ObjectBrowserLayerGroup(name, expanded) { Key = key, IsSystem = true, Members = members, Depth = depth });
        if (expanded) addChildren();
    }

    private bool CanGroup(ILayer layer) => _document is Document document
        && ArtworkLayerRoles.ForLayer(document, layer) == ArtworkLayerRole.Decoration;

    internal void CreateFolder(IEnumerable<ILayer> selection)
    {
        if (_document is not Document document) return;
        var names = document.BrowserFolders.Concat(_document.Layers.Select(FolderOf).OfType<string>()).ToHashSet();
        var number = 1;
        while (names.Contains($"Groupe {number}")) number++;
        var name = $"Groupe {number}";
        SetFolders("Créer un groupe", selection.Where(CanGroup), name, [..document.BrowserFolders, name]);
    }

    internal void Ungroup(IEnumerable<ILayer> layers)
    {
        if (_document is Document document)
            SetFolders("Dégrouper les calques", layers.Where(layer => CanGroup(layer) && FolderOf(layer) != null),
                "", document.BrowserFolders);
    }

    internal void DeleteFolder(ObjectBrowserLayerGroup group)
    {
        if (_document is Document document && !group.IsSystem)
            SetFolders("Dissoudre le groupe", group.Members, "", document.BrowserFolders.Where(name => name != group.Name).ToArray());
    }

    internal void RenameFolder(ObjectBrowserLayerGroup group, string name)
    {
        if (_document is not Document document || group.IsSystem || string.IsNullOrWhiteSpace(name)) return;
        name = name.Trim();
        if (name == group.Name || document.BrowserFolders.Contains(name) || _document.Layers.Any(layer => FolderOf(layer) == name)) return;
        var folders = document.BrowserFolders.Select(folder => folder == group.Name ? name : folder).ToArray();
        SetFolders("Renommer le groupe", group.Members, name, folders);
    }

    private void SetFolders(string description, IEnumerable<ILayer> layers, string name, string[] folders)
    {
        if (_document is not Document document) return;
        var members = layers.Distinct().Select(layer => (Layer: layer, Folder: layer.BrowserFolder)).ToArray();
        var before = document.BrowserFolders;
        if (members.Length == 0 && folders.SequenceEqual(before)) return;
        Apply(true);
        document.History.Record(new UndoableAction(description, () => Apply(false), () => Apply(true)));

        void Apply(bool forward)
        {
            using var refresh = DeferRefresh();
            using var state = document.DeferStateChanges();
            document.BrowserFolders = forward ? folders : before;
            foreach (var (layer, folder) in members) layer.BrowserFolder = forward ? name : folder;
            document.NotifyModified();
            RebuildRows();
        }
    }

    internal bool CanMoveIntoFolder(ILayer layer, ObjectBrowserLayerGroup group) =>
        (!group.IsSystem || group.Key == DecorationFolder) && CanGroup(layer) &&
        (FolderOf(layer) ?? "") != (group.IsSystem ? "" : group.Name);

    internal void MoveIntoFolder(ILayer layer, ObjectBrowserLayerGroup group)
    {
        if (_document is Document document && CanMoveIntoFolder(layer, group))
            SetFolders("Déplacer dans l’arborescence", [layer], group.IsSystem ? "" : group.Name, document.BrowserFolders);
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

    private ILayer[] PlanLayerMove(ILayer[] selection, bool up)
    {
        var order = _document.Layers.ToArray();
        if (selection.Length == 0) return order;
        var direction = up == (_document is Document { LayeredSource: not null }) ? 1 : -1;
        var selected = selection.ToHashSet();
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
