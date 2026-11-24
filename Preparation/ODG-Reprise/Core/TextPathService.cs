// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

public static class TextPathService
{
    public static bool CanPlace(IDocument document, IReadOnlyList<IShape> selection)
    {
        if (selection.Count != 2 || selection.OfType<TextShape>().Count() != 1) return false;
        var text = selection.OfType<TextShape>().Single();
        var support = selection.Single(s => !ReferenceEquals(s, text));
        if (!CanEdit(document, text) || !TextPathGeometry.CanUse(support) ||
            text.PathBinding?.SupportId == support.Id || HasLineBreak(text.Content) ||
            DocumentHierarchyLocator.Find(document, support) == null ||
            LinkedCloneService.HasClones(document, text)) return false;
        return TextPathGeometry.TryCreate(support, out _);
    }
    public static bool CanRemove(IDocument document, IReadOnlyList<IShape> selection) =>
        selection is [TextShape { PathBinding: { InternalPath: null } } text] && CanEdit(document, text) &&
        text.TryResolvePathGeometry(out _);
    private static bool CanEdit(IDocument document, IShape text) => ShapeEditPolicy.CanEdit(document, text, ShapeEditingLocks.Geometry | ShapeEditingLocks.Dimensions | ShapeEditingLocks.Position) &&
        DocumentHierarchyLocator.Find(document, text) is { IsEffectivelyLocked: false };
    public static bool HasLineBreak(string content) => content.Contains('\r') || content.Contains('\n');

    public static void Place(IDocument document, IReadOnlyList<IShape> selection, Action<IReadOnlyList<IShape>>? select = null)
    {
        if (!CanPlace(document, selection)) throw new InvalidOperationException("Select one single-line text and one compatible support.");
        var text = selection.OfType<TextShape>().Single();
        var support = selection.Single(s => !ReferenceEquals(s, text));
        var before = ShapeStateCapture.Capture(text);
        text.AttachPathDocument(document);
        text.PathBinding = new(support.Id);
        Commit(document, "Texte sur chemin", text, before, select, selection);
    }
    public static void Remove(IDocument document, IReadOnlyList<IShape> selection, Action<IReadOnlyList<IShape>>? select = null)
    {
        if (!CanRemove(document, selection)) return;
        var text = (TextShape)selection[0]; var before = ShapeStateCapture.Capture(text);
        Detach(text);
        Commit(document, "Retirer du chemin", text, before, select);
    }
    public static void Change(IDocument document, ITextShape text, Func<TextPathBinding, TextPathBinding> change,
        string historyName, Action<IReadOnlyList<IShape>>? select = null, bool coalesce = false)
    {
        if (text is not TextShape native || native.PathBinding is not { } binding || !CanEdit(document, native)) return;
        var next = change(binding);
        if (next == binding) return;
        var before = ShapeStateCapture.Capture(native); native.PathBinding = next;
        Commit(document, historyName, native, before, select, coalesce: coalesce);
    }
    private static void Commit(IDocument document, string name, TextShape text, IShapeStateSnapshot before,
        Action<IReadOnlyList<IShape>>? select, IReadOnlyList<IShape>? selectionBefore = null, bool coalesce = false)
    {
        var after = ShapeStateCapture.Capture(text);
        document.History.Record(ShapeStateCapture.Command(name, new[] { before }, new[] { after }, document.NotifyModified,
            coalesce ? $"text-path:{text.Id}:{name}" : null, select, selectionBefore ?? new IShape[] { text }, new IShape[] { text }));
        select?.Invoke(new IShape[] { text }); document.NotifyModified();
    }
    internal static void Detach(TextShape text)
    {
        if (text.PathBinding is not { InternalPath: null } binding) return;
        if (!text.TryResolvePathGeometry(out var geometry))
            throw new InvalidOperationException("The support geometry must be available before detaching text.");
        var visual = text.PathVisualState;
        text.PathBinding = binding with { SupportId = Guid.Empty, InternalPath = geometry.Capture(text) };
        text.PathVisualState = visual;
    }

    internal sealed record DependentStates(IReadOnlyList<IShapeStateSnapshot> Before, IReadOnlyList<IShapeStateSnapshot> After)
    {
        public void Undo() { foreach (var state in Before) state.Restore(); }
        public void Redo() { foreach (var state in After) state.Restore(); }
    }
    internal static DependentStates DetachDeletedSupports(IDocument document, IEnumerable<IShape> removed)
    {
        var leaves = removed.SelectMany(GroupHierarchy.Leaves).ToArray(); var ids = leaves.Select(s => s.Id).ToHashSet();
        var texts = LinkedCloneService.Leaves(document).OfType<TextShape>()
            .Where(t => t.PathBinding is { } b && ids.Contains(b.SupportId) && !ids.Contains(t.Id)).ToArray();
        var before = texts.Select(ShapeStateCapture.Capture).ToArray();
        foreach (var text in texts) Detach(text);
        return new(before, texts.Select(ShapeStateCapture.Capture).ToArray());
    }
    internal static void RemapCopies(IEnumerable<(IShape Source, IShape Copy)> pairs)
    {
        var map = new Dictionary<Guid, IShape>();
        void Add(IShape source, IShape copy)
        {
            map[source.Id] = copy;
            if (source is IGroupShape a && copy is IGroupShape b)
                foreach (var pair in a.Children.Zip(b.Children)) Add(pair.First, pair.Second);
        }
        foreach (var pair in pairs) Add(pair.Source, pair.Copy);
        foreach (var copy in map.Values.OfType<TextShape>())
            if (copy.PathBinding is { } binding && map.TryGetValue(binding.SupportId, out var support))
                copy.PathBinding = binding with { SupportId = support.Id };
    }
}
