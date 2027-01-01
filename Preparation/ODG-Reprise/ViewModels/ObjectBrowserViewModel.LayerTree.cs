// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.ViewModels;

public sealed partial class ObjectBrowserViewModel
{
    // Layer order is the composition order. The tree groups contiguous blocks of
    // layers; only empty folders need an independent saved insertion position.
    private sealed class LayerTreeItem(string name, ILayer? layer, string? originalPath)
    {
        internal string Name = name;
        internal ILayer? Layer { get; } = layer;
        internal string? OriginalPath { get; } = originalPath;
        internal LayerTreeItem? Parent;
        internal List<LayerTreeItem> Children { get; } = [];
        internal string? Path => Parent == null ? null : Parent.Path is { } parent
            ? parent + FolderSeparator + Name : Name;
        internal IEnumerable<LayerTreeItem> Descendants() => Children.SelectMany(child => new[] { child }.Concat(child.Descendants()));
        internal IEnumerable<ILayer> Layers() => Layer == null ? Children.SelectMany(child => child.Layers()) : [Layer];
    }

    internal IReadOnlyDictionary<string, string>? RestoringFolderPaths { get; private set; }
    internal (Guid[] Layers, string[] Folders)? RestoringMovedLayerSelection { get; private set; }

    private LayerTreeItem BuildLayerTree(IEnumerable<ILayer> frontFirst)
    {
        var root = new LayerTreeItem("", null, null);
        var folders = new Dictionary<string, LayerTreeItem>(StringComparer.Ordinal);
        LayerTreeItem Folder(string? path)
        {
            if (string.IsNullOrEmpty(path)) return root;
            if (folders.TryGetValue(path, out var existing)) return existing;
            var parent = Folder(ParentFolder(path));
            var item = new LayerTreeItem(FolderName(path), null, path) { Parent = parent };
            folders.Add(path, item);
            parent.Children.Add(item);
            return item;
        }
        foreach (var layer in frontFirst)
        {
            var parent = Folder(FolderOf(layer));
            parent.Children.Add(new(layer.Name, layer, null) { Parent = parent });
        }
        if (_document is Document document)
        {
            foreach (var path in document.BrowserFolders) Folder(path);
            foreach (var parent in folders.Values.Prepend(root))
            {
                var placed = parent.Children.Where(child => child.Layer == null && !child.Layers().Any() &&
                    document.BrowserFolderSlots.ContainsKey(child.OriginalPath!))
                    .OrderBy(child => document.BrowserFolderSlots[child.OriginalPath!]).ToArray();
                foreach (var child in placed) parent.Children.Remove(child);
                foreach (var child in placed)
                    parent.Children.Insert(Math.Min(document.BrowserFolderSlots[child.OriginalPath!], parent.Children.Count), child);
            }
        }
        return root;
    }

    private sealed record LayerTreeMove(ILayer[] Order, Dictionary<ILayer, string?> Folders,
        string[] Paths, Dictionary<string, int> Slots, Dictionary<string, string> Rewrites);

    private string? PlanLayerDrop(object[] selection, object destination, TreeDropPosition position, out LayerTreeMove? plan)
    {
        plan = null;
        if (_document is not Document document) return "Ce document ne prend pas en charge les groupes de calques.";
        var root = BuildLayerTree(_document.Layers.Reverse().Where(layer => !IsVehicleLayer(layer)));
        var nodes = root.Descendants().ToArray();
        LayerTreeItem? Match(object row) => row switch
        {
            ObjectBrowserLayerRowViewModel layer => nodes.FirstOrDefault(node => node.Layer == layer.Layer),
            ObjectBrowserLayerGroup { IsSystem: false } group => nodes.FirstOrDefault(node => node.OriginalPath == group.Key),
            ObjectBrowserLayerGroup { Key: DecorationFolder } => root,
            _ => null
        };
        var matches = selection.Select(Match).ToArray();
        if (matches.Any(node => node == null || node == root)) return "Une ressource technique ou une rubrique fixe ne peut pas être déplacée.";
        var selected = matches.OfType<LayerTreeItem>().ToHashSet();
        var moving = nodes.Where(selected.Contains).Where(node =>
        {
            for (var parent = node.Parent; parent != null; parent = parent.Parent)
                if (selected.Contains(parent)) return false;
            return true;
        }).ToArray();
        if (moving.Length == 0) return "Aucun calque ou groupe modifiable à déplacer.";
        if (moving.SelectMany(node => node.Layers()).Any(layer => layer.IsLocked))
            return "Un des calques déplacés est verrouillé.";
        var target = Match(destination);
        if (target == null) return "Cette destination est une ressource technique.";
        if (moving.Contains(target)) return "Cette destination fait partie de la sélection.";
        var parent = position == TreeDropPosition.Inside || target == root ? target : target.Parent;
        if (parent == null || parent.Layer != null) return "Déposez un calque dans un groupe, ou au-dessus ou en dessous d'un calque.";
        for (var ancestor = parent; ancestor != null; ancestor = ancestor.Parent)
            if (moving.Contains(ancestor)) return "Un groupe ne peut pas être déplacé dans lui-même.";
        if (parent != root && moving.SelectMany(node => node.Layers()).Any(layer => !CanGroup(layer)))
            return "La peinture de base doit rester à la racine de l'atelier.";

        foreach (var node in moving) node.Parent!.Children.Remove(node);
        int index = target == root && position == TreeDropPosition.Below ? parent.Children.Count :
            position == TreeDropPosition.Inside || target == root ? 0 :
            parent.Children.IndexOf(target) + (position == TreeDropPosition.Below ? 1 : 0);
        var names = parent.Children.Where(node => node.Layer == null).Select(node => node.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var node in moving)
        {
            if (node.Layer == null && !names.Add(node.Name))
            {
                var name = node.Name;
                int suffix = 2;
                do node.Name = name + " " + suffix++; while (!names.Add(node.Name));
            }
            node.Parent = parent;
            parent.Children.Insert(index++, node);
        }
        var newNodes = root.Descendants().ToArray();
        var assignments = newNodes.Where(node => node.Layer != null)
            .ToDictionary(node => node.Layer!, node => node.Parent!.Path);
        var personalOrder = root.Layers().Reverse().GetEnumerator();
        var order = _document.Layers.Select(layer =>
        {
            if (IsVehicleLayer(layer)) return layer;
            personalOrder.MoveNext();
            return personalOrder.Current;
        }).ToArray();
        var folders = newNodes.Where(node => node.Layer == null).ToArray();
        var paths = folders.Select(node => node.Path!).ToArray();
        var rewrites = folders.ToDictionary(node => node.OriginalPath!, node => node.Path!, StringComparer.Ordinal);
        var slots = folders.Where(node => !node.Layers().Any() &&
                node.Parent!.Children.Skip(node.Parent.Children.IndexOf(node) + 1).Any(sibling => sibling.Layers().Any()))
            .ToDictionary(node => node.Path!, node => node.Parent!.Children.IndexOf(node), StringComparer.Ordinal);
        plan = new(order, assignments, paths, slots, rewrites);
        return null;
    }

    internal string? LayerDropRefusal(object[] selection, object target, TreeDropPosition position) =>
        PlanLayerDrop(selection, target, position, out _);

    internal bool MoveLayerTree(object[] selection, object target, TreeDropPosition position)
    {
        if (PlanLayerDrop(selection, target, position, out var plan) != null || plan == null ||
            _document is not Document document) return false;
        var beforeOrder = document.Layers.ToArray();
        var beforeFolders = plan.Folders.Keys.ToDictionary(layer => layer, layer => layer.BrowserFolder);
        var beforePaths = document.BrowserFolders;
        var beforeSlots = document.BrowserFolderSlots;
        if (beforeOrder.SequenceEqual(plan.Order) && plan.Folders.All(item => FolderOf(item.Key) == item.Value) &&
            beforePaths.ToHashSet(StringComparer.Ordinal).SetEquals(plan.Paths) &&
            beforeSlots.Count == plan.Slots.Count && beforeSlots.All(item => plan.Slots.GetValueOrDefault(item.Key, -1) == item.Value))
            return false;
        var beforeProject = document.Livery;
        var beforeLinks = document.TransformationLinks;
        var afterLinks = beforeLinks.RewriteFolders(path => plan.Rewrites.GetValueOrDefault(path, path));
        var afterProject = beforeProject;
        if (beforeProject?.FolderCompositions is { } effects)
            afterProject = beforeProject with { FolderCompositions = effects.Select(effect =>
                plan.Rewrites.TryGetValue(effect.Path, out var path) ? effect with { Path = path } : effect).ToArray() };
        var inverse = plan.Rewrites.ToDictionary(item => item.Value, item => item.Key, StringComparer.Ordinal);
        var selectedLayers = selection.OfType<ObjectBrowserLayerRowViewModel>().Select(row => row.Layer.Id).ToArray();
        var selectedFolders = selection.OfType<ObjectBrowserLayerGroup>().Where(row => !row.IsSystem).Select(row => row.Key).ToArray();
        Apply(true);
        document.History.Record(new UndoableAction("Déplacer dans l'arborescence", () => Apply(false), () => Apply(true)));
        return true;

        void Apply(bool forward)
        {
            RestoringFolderPaths = forward ? plan.Rewrites : inverse;
            RestoringMovedLayerSelection = (selectedLayers, selectedFolders
                .Select(path => forward ? plan.Rewrites.GetValueOrDefault(path, path) : path).ToArray());
            try
            {
                using var refresh = DeferRefresh();
                using var state = document.DeferStateChanges();
                document.BrowserFolders = forward ? plan.Paths : beforePaths;
                document.BrowserFolderSlots = forward ? plan.Slots : beforeSlots;
                document.TransformationLinks = forward ? afterLinks : beforeLinks;
                document.Livery = forward ? afterProject : beforeProject;
                var collapsed = _collapsedLayerGroups.Select(path => RestoringFolderPaths.GetValueOrDefault(path, path)).ToArray();
                _collapsedLayerGroups.Clear();
                _collapsedLayerGroups.UnionWith(collapsed);
                foreach (var (layer, folder) in plan.Folders)
                {
                    if (forward && FolderOf(layer) == folder) continue;
                    layer.BrowserFolder = forward ? folder ?? "" : beforeFolders[layer];
                }
                var order = forward ? plan.Order : beforeOrder;
                for (int i = 0; i < order.Length; i++)
                    if (document.Layers[i] != order[i]) document.MoveLayer(order[i], i);
                if (forward && target is ObjectBrowserLayerGroup group && position == TreeDropPosition.Inside)
                    _collapsedLayerGroups.Remove(group.Key);
                document.NotifyModified();
                RebuildRows();
            }
            finally { RestoringFolderPaths = null; RestoringMovedLayerSelection = null; }
        }
    }
}
