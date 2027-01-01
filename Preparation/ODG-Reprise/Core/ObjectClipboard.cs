// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>ODG object clipboard, shared by keyboard, menu and local commands.
/// Immutable detached geometry survives changes to or replacement of the source document.</summary>
public sealed class ObjectClipboard
{
    private IShape[] _content = Array.Empty<IShape>();
    public bool HasContent => _content.Length > 0;
    public void Copy(IDocument document, IEnumerable<IShape> selection)
    {
        var content = Capture(document, selection);
        if (content.Length > 0) _content = content;
    }
    internal static IEnumerable<IShape> Nodes(IShape shape)
    {
        yield return shape;
        if (shape is IGroupShape group)
            foreach (var child in group.Children.SelectMany(Nodes)) yield return child;
    }
    internal static IShape[] Capture(IDocument document, IEnumerable<IShape> selection)
    {
        using var reads = new DocumentHierarchyReadScope();
        var selected = selection.ToHashSet();
        return document.Layers.SelectMany(l => l.Shapes).SelectMany(Nodes)
            .Where(s => selected.Contains(s) && DocumentHierarchyLocator.Find(document, s) is { } location &&
                location.Ancestors.All(g => !selected.Contains(g)))
            .Select(s => { var copy = DetachedCopy(s); copy.DocumentTransform = AffineGeometry.ParentTransform(s) * copy.DocumentTransform; return copy; }).ToArray();
    }
    internal static IShape DetachedCopy(IShape source)
    {
        var copy = source is LinkedCloneShape clone ? clone.IndependentCopy(false) : source.Clone();
        if (source is LinkedCloneShape) copy.DocumentTransform = AffineGeometry.ParentTransform(source).Inverse() * copy.DocumentTransform;
        NormalizeDetached(source, copy);
        return copy;
    }
    // Clone already duplicates a group's whole tree. Normalize that one copy;
    // recursively cloning the original children again duplicates every subtree
    // once per ancestor (quadratic for a chain of nested groups).
    private static void NormalizeDetached(IShape source, IShape copy)
    {
        if (copy is IGroupShape group && source is IGroupShape original)
        {
            for (var i = 0; i < original.Children.Count; i++)
            {
                var child = original.Children[i];
                // A group's Clone remaps support IDs, while the text resolver
                // still belongs to the original document. Detach external
                // text against its original resolver, just like a root text.
                if (child is LinkedCloneShape or TextShape { PathBinding.InternalPath: null })
                {
                    group.RemoveChild(group.Children[i]);
                    group.InsertChild(i, DetachedCopy(child));
                }
                else NormalizeDetached(child, group.Children[i]);
            }
        }
        if (copy is TextShape { PathBinding.InternalPath: null } text) TextPathService.Detach(text);
        copy.IsSelected = false; copy.Tag = null;
        copy.IsLocked = false; copy.EditingLocks = ShapeEditingLocks.None;
    }
    public IReadOnlyList<IShape> Paste(IDocument document, Action<IReadOnlyList<IShape>>? select = null)
    {
        var layer = document.ActiveLayer;
        if (!HasContent) return Array.Empty<IShape>();
        if (!ActiveLayerNavigation.IsValidCreationDestination(document, layer))
            return ClipboardContent.InsertPrepared(document, _content.Select(DetachedCopy).ToArray(), DocumentAffine.Identity, [], select ?? (_ => { }), "Coller");
        var copies = _content.Select(s => s.Clone()).ToArray();
        var destination=document as Document;
        var before=destination?.GlobalColors;
        var after=destination==null?null:LinkedInks.Import(destination,copies);
        var index = layer.Shapes.Count;
        document.History.Push(new UndoableAction("Coller",
            () => { if(destination!=null)destination.GlobalColors=before!; foreach (var copy in copies) layer.Shapes.Remove(copy); select?.Invoke(Array.Empty<IShape>()); document.NotifyModified(); },
            () => { if(destination!=null)destination.GlobalColors=after!; for (var i = 0; i < copies.Length; i++) layer.Shapes.Insert(Math.Min(index + i, layer.Shapes.Count), copies[i]); select?.Invoke(copies); document.NotifyModified(); }));
        return copies;
    }
}
