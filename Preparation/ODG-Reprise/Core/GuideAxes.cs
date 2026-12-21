// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

internal enum AxisChange { Update, Keep, Freeze, Unlink }

internal static class GuideAxes
{
    internal static WorkspaceGuide? Current(IEnumerable<WorkspaceGuide> guides)
    {
        WorkspaceGuide? single = null;
        int count = 0;
        foreach (var guide in guides)
        {
            if (guide.Symmetry == null) continue;
            if (guide.IsActive) return guide;
            single = guide;
            count++;
        }
        return count == 1 ? single : null;
    }

    internal static string NextName(IEnumerable<WorkspaceGuide> guides)
    {
        var names = guides.Select(g => g.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        int i = 1;
        while (names.Contains($"Axe {i}")) i++;
        return $"Axe {i}";
    }

    internal static void Activate(IEnumerable<WorkspaceGuide> guides, WorkspaceGuide? target)
    {
        foreach (var guide in guides) guide.IsActive = guide == target && guide.Symmetry != null;
    }

    internal static LinkedCloneShape[] References(IDocument doc, WorkspaceGuide[] axes)
    {
        var ids = axes.Select(g => g.Id).ToHashSet();
        return LinkedCloneService.Leaves(doc).OfType<LinkedCloneShape>()
            .Where(c => c.Transform.GuidePlacement?.GuideId is { } id && ids.Contains(id)).ToArray();
    }

    // GuidePlacement holds the actual geometry used to project a clone. Keep
    // retains that snapshot and its ID, Freeze retains only the snapshot.
    internal static void Change(IDocument doc, WorkspaceGuide[] axes, AxisChange policy,
        Action undoGuide, Action redoGuide, string label)
    {
        if (axes.Any(g => g.IsLocked || !doc.Guides.Contains(g))) return;
        var links = References(doc, axes);
        if (policy is AxisChange.Update or AxisChange.Unlink &&
            links.Any(c => !ShapeEditPolicy.CanEdit(doc, c, ShapeEditingLocks.All)))
            throw new InvalidOperationException("Déverrouillez les copies concernées ou conservez leur placement.");
        var changes = links.Select(c => (Clone: c, Before: c.Transform,
            Axis: axes.Single(g => g.Id == c.Transform.GuidePlacement!.GuideId),
            Parent: DocumentHierarchyLocator.Find(doc, c)!,
            Copy: policy == AxisChange.Unlink ? LinkedCloneService.CopyForReplacement(c) : null)).ToArray();
        void Apply(bool forward)
        {
            if (forward) redoGuide(); else undoGuide();
            foreach (var item in changes)
            {
                if (item.Copy != null)
                {
                    if (forward) LinkedCloneService.Replace(item.Parent, item.Clone, item.Copy);
                    else LinkedCloneService.Replace(item.Parent, item.Copy, item.Clone);
                    continue;
                }
                var placement = item.Before.GuidePlacement!;
                item.Clone.Transform = !forward ? item.Before : item.Before with
                {
                    GuidePlacement = policy switch
                    {
                        AxisChange.Update => placement.On(item.Axis),
                        AxisChange.Freeze => placement with { GuideId = null },
                        _ => placement
                    }
                };
            }
            doc.NotifyModified();
        }
        doc.History.Push(new UndoableAction(label, () => Apply(false), () => Apply(true)));
    }
}
