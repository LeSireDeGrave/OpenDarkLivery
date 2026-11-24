// SPDX-License-Identifier: GPL-3.0-or-later
using System.Linq;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private bool CanEnterSelectedGroup() => EditingCommandContext() && _pathNodeEditing==null &&
        _selectionService.GetSelectedShapes() is [IGroupShape group] && !IsEffectivelyLocked(group) && !IsFinalizedVectorComposition(group);
    private void EnterSelectedGroup()
    {
        if(CanEnterSelectedGroup())EnterGroup((IGroupShape)_selectionService.GetSelectedShapes()[0]);
    }
    private bool CanExitSelectedGroup() => EditingCommandContext() && _pathNodeEditing==null && _groupEditPath.Count>0;
    // One identity for canvas and browser gestures. Structural ancestors do
    // not absorb the nearest ordinary group containing the clicked object.
    private IShape ResolveGroupSelectionTarget(IShape shape)
    {
        TrimGroupEditPathToDocument();
        var active=_groupEditPath.LastOrDefault();
        if(shape is IGroupShape)return shape;
        var parent=AffineGeometry.Parent(shape);
        return parent!=null&&parent!=active?parent:shape;
    }

    private void MatchGroupEditContextToSelection()
    {
        TrimGroupEditPathToDocument();
        var selected=_selectionService.GetSelectedShapes();
        // Selecting a group itself is not entering it. Explicit history/source
        // selections outside the current context must also leave that context.
        while(_groupEditPath.Count>0&&selected.Any(shape=>!GroupHierarchy.Contains(_groupEditPath[^1],shape)))
            _groupEditPath.RemoveAt(_groupEditPath.Count-1);
    }
}
