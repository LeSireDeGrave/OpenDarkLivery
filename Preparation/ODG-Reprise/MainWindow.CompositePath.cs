// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using Avalonia.Controls;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.ViewModels;
using OpenDarkLivery.Candidate.Viewport;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private CompositePathEditing? _compositePathEditing;
    private UiCommand? _compositeTopologyGuard;
    private bool CanChangePathTopology => _compositePathEditing == null;
    private bool CanInsertPathNodes => _pathNodeEditing != null && CanEditShape(PathEditOwner(_pathNodeEditing.Path),ShapeEditingLocks.Geometry | ShapeEditingLocks.Dimensions | ShapeEditingLocks.Position);
    private bool CanDeletePathNodes => !_nodeDeletionPending && _pathNodeEditing != null && (CanChangePathTopology || _compositePathEditing!.CanRemoveNodes(_pathNodeEditing.SelectedNodeIds));
    private IShape PathEditOwner(IShape shape) => ReferenceEquals(shape,_compositePathEditing?.Path) ? _compositePathEditing!.Master : shape;

    private bool HasEditableSegmentContext()
    {
        if (!EditingCommandContext() || _pathNodeEditing == null || _pathSegmentEditing == null) return false;
        var owner = PathEditOwner(_pathNodeEditing.Path);
        return _selectionService.GetSelectedShapes() is [var selected] && ReferenceEquals(selected, owner) &&
            DocumentHierarchyLocator.Find(_viewModel!.Document, owner) != null && !IsFinalizedVectorComposition(owner) &&
            CanEditShape(owner, ShapeEditingLocks.Geometry | ShapeEditingLocks.Dimensions | ShapeEditingLocks.Position);
    }

    private bool CanConvertPathSegment(PathSegmentKind sourceKind) =>
        CanChangePathTopology && HasEditableSegmentContext() && _pathSegmentEditing!.SelectedSegment?.Kind == sourceKind;

    private bool CanInsertNodeOnSelectedPathSegment()
    {
        if (!CanInsertPathNodes || !HasEditableSegmentContext() ||
            _pathSegmentEditing!.SelectedSegmentId is not { } segmentId || _pathContextSegmentPoint is not { } point ||
            !AffineGeometry.EffectiveTransform(_pathNodeEditing!.Path).TryInverse(out _)) return false;
        var target = ResolvePathTarget(CanvasViewport.ViewportState.WorldToScreen(new Avalonia.Point(point.X, point.Y)));
        return target.CanInsert && target.Segment!.Id == segmentId;
    }

    private void BeginCompositePathEditing(VectorMasterShape master)
    {
        if (!CanEditShape(master,ShapeEditingLocks.All) || !CompositePathEditing.TryCreate(master,out var session)) return;
        ExitPathEditing();
        _compositePathEditing=session;
        _pathNodeEditing=new PathNodeEditingInteraction(session!.Path,_editingPreferences.LineAngularConstraint);
        _pathSegmentEditing=new PathSegmentEditingInteraction(session.Path,_editingPreferences.LineAngularConstraint);
        _selectionService.Select(master); _selectedShapes=new(){master};
        UpdatePathNodeContextMode(); CanvasViewport.SetTransformationSelection(Array.Empty<IShape>(),null);
        RefreshEditedPathVisual(); UpdateShellContext();
    }

    private void RefreshCompositePathCommands()
    {
        foreach (var id in new[] { "path.segment.cubic", "path.segment.line", "path.node.insert" })
            (UiCommands.FindCommand(id) as UiCommand)?.RaiseCanExecuteChanged();
        // A closed context menu is detached: keep its explicit state current too.
        foreach (var name in new[] { "ConvertPathSegmentToBezierContextMenuItem", "ConvertPathSegmentToLineContextMenuItem", "InsertPathNodeContextMenuItem" })
        {
            var item = CanvasViewport.FindControl<MenuItem>(name)!;
            item.IsEnabled = item.Command?.CanExecute(null) == true;
        }
        if (_compositePathEditing == null && _compositeTopologyGuard == null) return;
        _compositeTopologyGuard ??= new UiCommand(()=>{},()=>CanChangePathTopology);
        foreach(var name in new[]{"TogglePathClosedContextMenuItem","RoundPathCornerContextMenuItem"})
        {
            var item=CanvasViewport.FindControl<MenuItem>(name)!;
            if (_compositePathEditing != null)
            {
                item.Command = _compositeTopologyGuard;
                item.IsEnabled=item.Command.CanExecute(null);
                if(name=="RoundPathCornerContextMenuItem") item.IsVisible=true;
            }
            else if(ReferenceEquals(item.Command,_compositeTopologyGuard)) { item.Command=null; item.IsEnabled=true; }
        }
        (UiCommands.DeleteSelection as UiCommand)?.RaiseCanExecuteChanged();
    }
}
