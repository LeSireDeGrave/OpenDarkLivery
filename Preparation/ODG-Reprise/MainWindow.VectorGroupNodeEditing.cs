// SPDX-License-Identifier: GPL-3.0-or-later
using System.Linq;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Viewport;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private GroupShape? _nodeEditingGroup;

    private static bool IsNodeEditableVectorGroup(GroupShape group) => group is not DynamicArrayShape && group.IsVisible &&
        group.Children.Count > 0 && group.Children.All(child => child.IsVisible && (child is ITypedPathShape ||
            child is GroupShape nested && IsNodeEditableVectorGroup(nested)));

    private void BeginVectorGroupNodeEditing(GroupShape group)
    {
        ExitPathEditing();
        EnterGroup(group);
        _nodeEditingGroup = group;
        BeginPathNodeEditing(GroupHierarchy.Leaves(group).OfType<ITypedPathShape>().First());
    }

    // Keep a native editor per active child. No proxy geometry, conversion or
    // hierarchy mutation: normal child history and ancestor transforms apply.
    private void ActivateVectorGroupPathAt(Avalonia.Point pointer)
    {
        if (_nodeEditingGroup == null || _pathNodeEditing == null) return;
        var active = _pathNodeEditing.Path;
        var current = ResolvePathTarget(pointer);
        if (current.NodeId != null || current.Control != null) return;
        var paths = GroupHierarchy.VisibleLeaves(_nodeEditingGroup).OfType<ITypedPathShape>().ToArray();
        var candidates = paths.Where(path => !ReferenceEquals(path, active))
            .Select(path => (Path: path, Target: PathInteractionTargetResolver.Resolve(path, null, CanvasViewport.ViewportState, pointer)))
            .ToArray();
        var next = candidates.FirstOrDefault(hit => hit.Target.NodeId != null);
        if (next.Path == null && current.Segment == null)
            next = candidates.FirstOrDefault(hit => hit.Target.Segment != null);
        if (next.Path == null || !CanEditShape(next.Path, ShapeEditingLocks.Geometry | ShapeEditingLocks.Dimensions | ShapeEditingLocks.Position)) return;
        _pathNodeEditing = null;
        _pathSegmentEditing = null;
        _hoveredPathNodeId = null;
        _hoveredBezierControl = null;
        _pathContextNodeId = null;
        _pathContextSegmentPoint = null;
        ClearPathInsertionPreview();
        EnterGroup(AffineGeometry.Parent(next.Path)!);
        BeginPathNodeEditing(next.Path);
    }
}
