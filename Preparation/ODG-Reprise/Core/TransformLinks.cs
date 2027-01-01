// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

// Ordinary transformation links share a movement set without changing ownership
// of objects. They are independent of clone sources, masks and symmetry.
internal sealed record TransformLinks(Guid[] Objects, Guid[] Layers, string[] Folders)
{
    internal static readonly TransformLinks Empty = new([], [], []);
    internal bool IsEmpty => Objects.Length == 0 && Layers.Length == 0 && Folders.Length == 0;
    internal bool IsValid => Objects != null && Layers != null && Folders != null &&
        Objects.All(id => id != Guid.Empty) && Objects.Distinct().Count() == Objects.Length &&
        Layers.All(id => id != Guid.Empty) && Layers.Distinct().Count() == Layers.Length &&
        Folders.All(path => !string.IsNullOrWhiteSpace(path) && !path.Contains('\0')) &&
        Folders.Distinct(StringComparer.Ordinal).Count() == Folders.Length;

    private static T[] Toggle<T>(T[] values, T value) => values.Contains(value)
        ? values.Where(item => !EqualityComparer<T>.Default.Equals(item, value)).ToArray()
        : values.Append(value).ToArray();
    internal TransformLinks ToggleObject(Guid id) => this with { Objects = Toggle(Objects, id) };
    internal TransformLinks ToggleLayer(Guid id) => this with { Layers = Toggle(Layers, id) };
    internal TransformLinks ToggleFolder(string path) => this with { Folders = Toggle(Folders, path) };
    internal TransformLinks RewriteFolders(Func<string, string?> rewrite) => this with
    {
        Folders = Folders.Select(rewrite).OfType<string>().Distinct(StringComparer.Ordinal).ToArray()
    };

    internal static string? FolderOf(Document document, ILayer layer) =>
        layer.BrowserFolder ?? document.Livery?.Settings(layer).Group;
    private static bool InFolder(string? path, string folder) => path == folder ||
        path?.StartsWith(folder + '\u001f', StringComparison.Ordinal) == true;

    internal static bool LayerEligible(Document document, ILayer layer) =>
        ArtworkLayerRoles.ForLayer(document, layer) == ArtworkLayerRole.Decoration &&
        document.Livery?.IsRasterLayer(layer.Id) != true && document.Livery?.IsStudioChannel(layer.Id) != true;

    internal static bool ShapeEligible(Document document, ILayer layer, IShape shape)
    {
        if (!LayerEligible(document, layer)) return false;
        var project = document.Livery;
        var masks = (project?.LayerSettings ?? []).Select(item => item.Composition?.Mask)
            .Concat((project?.FolderCompositions ?? []).Select(item => item.Effect.Mask)).OfType<Guid>().ToHashSet();
        return GroupHierarchy.Nodes(shape).All(node => !masks.Contains(node.Id) &&
            ArtworkLayerRoles.ForShape(document, layer, node) == ArtworkLayerRole.Decoration);
    }

    internal static bool CanLinkObject(Document document, IShape shape) =>
        DocumentHierarchyLocator.Find(document, shape) is { } location &&
        !location.Ancestors.Any(group => group is DynamicArrayShape) && ShapeEligible(document, location.Layer, shape);

    internal static bool FolderEligible(Document document, string path) =>
        document.Layers.Where(layer => InFolder(FolderOf(document, layer), path)).All(layer => LayerEligible(document, layer));

    internal static IShape[] Roots(IEnumerable<IShape> selection)
    {
        var set = selection.Distinct().ToHashSet();
        return set.Where(shape =>
        {
            for (var parent = AffineGeometry.Parent(shape); parent != null; parent = AffineGeometry.Parent(parent))
                if (set.Contains(parent)) return false;
            return true;
        }).ToArray();
    }

    internal IShape[] Resolve(Document document, IEnumerable<IShape> selection)
    {
        var input = Roots(selection);
        if (input.Length == 0 || IsEmpty) return input;
        var objects = Objects.ToHashSet();
        var layers = Layers.ToHashSet();
        var linked = new List<IShape>();
        foreach (var layer in document.Layers)
        {
            bool linkedLayer = layers.Contains(layer.Id) || Folders.Any(folder => InFolder(FolderOf(document, layer), folder));
            if (!LayerEligible(document, layer))
            {
                // A fixed resource introduced into an already linked group must
                // block its transformation, rather than leave part of the group behind.
                if (linkedLayer) linked.AddRange(layer.Shapes);
                continue;
            }
            if (linkedLayer)
                linked.AddRange(layer.Shapes.Where(shape => ShapeEligible(document, layer, shape)));
            if (objects.Count != 0)
                linked.AddRange(layer.Shapes.SelectMany(GroupHierarchy.Nodes).Where(shape => objects.Contains(shape.Id)
                    && ShapeEligible(document, layer, shape)));
        }
        var roots = Roots(linked);
        bool Intersects(IShape first, IShape second) => first == second ||
            first is IGroupShape firstGroup && GroupHierarchy.Contains(firstGroup, second) ||
            second is IGroupShape secondGroup && GroupHierarchy.Contains(secondGroup, first);
        return input.Any(shape => roots.Any(link => Intersects(shape, link))) ? Roots(input.Concat(roots)) : input;
    }

    internal TransformLinks? ForSave(Document document)
    {
        var shapes = LinkedCloneService.Nodes(document).Select(shape => shape.Id).ToHashSet();
        var layers = document.Layers.Select(layer => layer.Id).ToHashSet();
        var saved = this with
        {
            Objects = Objects.Where(shapes.Contains).ToArray(),
            Layers = Layers.Where(layers.Contains).ToArray(),
            Folders = Folders.Where(path => document.BrowserFolders.Contains(path) ||
                document.Layers.Any(layer => InFolder(FolderOf(document, layer), path))).ToArray()
        };
        return saved.IsEmpty ? null : saved;
    }
}
