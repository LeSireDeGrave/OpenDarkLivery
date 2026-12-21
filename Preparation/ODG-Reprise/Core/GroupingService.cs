// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

public sealed class GroupingService
{
    public bool CanGroup(ILayer layer, IEnumerable<IShape> selected)
    {
        if (layer == null || selected == null || layer.IsLocked) return false;
        var items = selected.Distinct().ToArray();
        if (items.Length < 2 || items.Any(s => !CanEdit(layer, s))) return false;
        try { _ = FindCommonContainer(layer, items); return true; }
        catch (InvalidOperationException) { return false; }
    }

    public GroupShape Group(ILayer layer, IEnumerable<IShape> selected, string? name = null)
    {
        using var timing = InteractionPerformance.Measure("Grouping.Group");
        ArgumentNullException.ThrowIfNull(layer);
        var items = selected?.Distinct().ToArray() ?? throw new ArgumentNullException(nameof(selected));
        if (items.Length < 2) throw new InvalidOperationException("Au moins deux éléments sont requis.");
        if (layer.IsLocked) throw new InvalidOperationException("Le calque est verrouillé.");
        if (items.Any(s => !CanEdit(layer, s))) throw new InvalidOperationException("Un objet ou son groupe est verrouillé.");
        using var resolution = new CloneSourceResolutionScope(layer.Shapes);
        var container = FindCommonContainer(layer, items);
        var indices = container.Select((shape, index) => (shape, index)).ToDictionary(item => item.shape, item => item.index);
        var indexed = items.Select(item => (Item: item, Index: indices.GetValueOrDefault(item, -1))).ToArray();
        if (indexed.Any(entry => entry.Index < 0)) throw new InvalidOperationException("Les éléments doivent être frères dans un même calque.");
        var ordered = indexed.OrderBy(entry => entry.Index).Select(entry => entry.Item).ToArray();
        var insertionIndex = indexed.Min(entry => entry.Index);
        if (ordered.Any(shape => GroupHierarchy.Depth(shape) + 1 > IGroupShape.MaxNestingDepth))
            throw new InvalidOperationException($"La profondeur maximale est {IGroupShape.MaxNestingDepth}.");
        foreach (var entry in indexed.OrderByDescending(entry => entry.Index)) container.RemoveAt(entry.Index);
        GroupShape group;
        using (var creation = InteractionPerformance.Measure("Grouping.CreateGroup"))
            group = new GroupShape(ordered, name: name);
        container.Insert(insertionIndex, group);
        return group;
    }

    public IReadOnlyList<IShape> Ungroup(ILayer layer, IGroupShape group)
    {
        using var timing = InteractionPerformance.Measure("Grouping.Ungroup");
        ArgumentNullException.ThrowIfNull(layer);
        ArgumentNullException.ThrowIfNull(group);
        if (group is DynamicArrayShape || AffineGeometry.Parent(group) is DynamicArrayShape)
            throw new InvalidOperationException("Convert the array explicitly before ungrouping its source.");
        if (!CanEdit(layer, group, ShapeEditingLocks.All)) throw new InvalidOperationException("Le groupe est verrouillé.");
        var container = FindContainer(layer, group) ?? throw new InvalidOperationException("Le groupe n'appartient pas au calque.");
        var index = container.IndexOf(group);
        using var resolution = new CloneSourceResolutionScope(layer.Shapes);
        var children = group.Children.ToArray();
        InteractionPerformance.Count("Grouping.Children", children.Length);
        container.RemoveAt(index);
        for (var childIndex = 0; childIndex < children.Length; childIndex++)
        {
            group.RemoveChild(children[childIndex]);
            children[childIndex].DocumentTransform = group.DocumentTransform * children[childIndex].DocumentTransform;
            container.Insert(index + childIndex, children[childIndex]);
        }
        return children;
    }

    public IShape ResolveTopLevel(ILayer layer, IShape shape)
    {
        foreach (var root in layer.Shapes)
            if (ReferenceEquals(root, shape) || root is IGroupShape group && GroupHierarchy.Contains(group, shape)) return root;
        return shape;
    }

    public ILayer? FindLayer(IDocument document, IShape shape) => document.Layers.FirstOrDefault(layer =>
        layer.Shapes.Any(root => ReferenceEquals(root, shape) || root is IGroupShape group && GroupHierarchy.Contains(group, shape)));

    private static IList<IShape> FindCommonContainer(ILayer layer, IShape[] items)
    {
        var remaining = items.ToHashSet();
        IList<IShape>? common = null;
        Visit(layer.Shapes);
        if (remaining.Count != 0 || common == null)
            throw new InvalidOperationException("Le groupement exige des éléments frères appartenant au même calque.");
        return common;

        void Visit(IList<IShape> container)
        {
            foreach (var shape in container)
            {
                if (remaining.Remove(shape))
                {
                    if (common != null && !ReferenceEquals(Owner(common), Owner(container)))
                        throw new InvalidOperationException("Le groupement exige des éléments frères appartenant au même calque.");
                    common = container;
                }
                if (shape is IGroupShape group && remaining.Count > 0) Visit(new GroupChildList(group));
            }
        }
    }

    public bool Delete(ILayer layer, IShape shape)
    {
        if (!CanEdit(layer, shape)) return false;
        var container = FindContainer(layer, shape);
        return container != null && container.Remove(shape);
    }

    private static bool CanEdit(ILayer layer, IShape shape, ShapeEditingLocks operation = ShapeEditingLocks.None)
    {
        if (layer.IsLocked || !ShapeEditPolicy.CanEdit(null, shape, operation)) return false;
        for (var parent = AffineGeometry.Parent(shape); parent != null; parent = AffineGeometry.Parent(parent))
            if (parent.IsLocked || (parent.EditingLocks & operation) != 0) return false;
        return true;
    }

    public IShape Duplicate(ILayer layer, IShape source, double offsetX = 10, double offsetY = 10)
    {
        var container = FindContainer(layer, source) ?? throw new InvalidOperationException("L'élément n'appartient pas au calque.");
        var duplicate = ShapeEditPolicy.UnlockCopy(source.Clone());
        duplicate.IsSelected = false;
        duplicate.Tag = null;
        duplicate.Translate(offsetX, offsetY);
        container.Insert(container.IndexOf(source) + 1, duplicate);
        return duplicate;
    }

    private static object Owner(IList<IShape> container) => container is GroupChildList children ? children.Owner : container;

    private static IList<IShape>? FindContainer(ILayer layer, IShape target)
    {
        if (layer.Shapes.Contains(target)) return layer.Shapes;
        foreach (var root in layer.Shapes.OfType<IGroupShape>())
        {
            var found = FindContainer(root, target);
            if (found != null) return found;
        }
        return null;
    }

    private static IList<IShape>? FindContainer(IGroupShape group, IShape target)
    {
        if (group.Children.Contains(target)) return new GroupChildList(group);
        foreach (var child in group.Children.OfType<IGroupShape>())
        {
            var found = FindContainer(child, target);
            if (found != null) return found;
        }
        return null;
    }

    private sealed class GroupChildList : IList<IShape>
    {
        private readonly IGroupShape _group;
        public GroupChildList(IGroupShape group) => _group = group;
        public IGroupShape Owner => _group;
        public IShape this[int index] { get => _group.Children[index]; set => throw new NotSupportedException(); }
        public int Count => _group.Children.Count; public bool IsReadOnly => false;
        public int IndexOf(IShape item) => _group.Children.ToList().IndexOf(item);
        public void Insert(int index, IShape item) => _group.InsertChild(index, item);
        public void RemoveAt(int index) => _group.RemoveChild(_group.Children[index]);
        public void Add(IShape item) => _group.AddChild(item); public void Clear() { foreach (var child in _group.Children.ToArray()) _group.RemoveChild(child); }
        public bool Contains(IShape item) => _group.Children.Contains(item); public void CopyTo(IShape[] array, int arrayIndex) => _group.Children.ToArray().CopyTo(array, arrayIndex);
        public bool Remove(IShape item) => _group.RemoveChild(item); public IEnumerator<IShape> GetEnumerator() => _group.Children.GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
