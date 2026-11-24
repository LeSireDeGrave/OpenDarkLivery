// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Viewport;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private IReadOnlySet<Guid> MovingPathNodeIds(PathNodeEditingInteraction editing) =>
        ReferenceEquals(editing.Path,_compositePathEditing?.Path)
            ? _compositePathEditing!.MovingNodeIds(editing.SelectedNodeIds)
            : editing.SelectedNodeIds;

    private bool TryRefreshEditedPathChange()
    {
        if (!_finishingPropertyUpdate || _pathNodeEditing is not { } editing ||
            _propertyUpdatedShapes.Count != 1 || !_propertyUpdatedShapes.Contains(PathEditOwner(editing.Path))) return false;
        RefreshEditedPathVisual();
        PublishPointerIndex();
        return true;
    }

    private void RefreshEditedPathVisual()
    {
        RefreshSeparateHereCommand();
        if (_compositePathEditing != null)
        {
            try { _compositePathEditing.Synchronize(); }
            catch (Exception error) when(error is InvalidOperationException or ArgumentException)
            {
                _shapeProperties?.ReportAffineError(error.Message);
                ExitPathEditing();
            }
        }
        using var timing = InteractionPerformance.Measure("PathEditing.RefreshLocal");
        if (_nodeEditingGroup != null || _pathNodeEditing?.Path is not (PathShape or CompoundPathShape) ||
            _pathNodeEditing.Path is not { } path || !_pathVisuals.TryGetValue(path, out var previous) ||
            path.VisualStyle.StainedGlass != null || (_viewModel != null &&
            (LinkedCloneService.HasClones(_viewModel.Document,path) || _viewModel.GetAllShapes().OfType<ITextShape>()
                .Any(text => text.PathBinding is { InternalPath: null } binding && binding.SupportId == path.Id))))
        { RedrawShapes(); return; }
        var control = RetainedShapeControl(path);
        if (control != null && !ReferenceEquals(control, previous.Control))
        {
            var index = DrawingCanvas.Children.IndexOf(previous.Control);
            if (index >= 0) DrawingCanvas.Children[index] = control;
            _pointerVisuals[path] = control;
            ApplyPreviewVisualState(control, path);
        }
        _shapeProperties?.SetPathNodeSelection(path, _pathNodeEditing.SelectedNodeIds);
        if (_groupEditPath.Count > 0) DrawActiveGroupIndicator();
        RefreshPathInteractionVisuals();
    }

    private void UpdatePathDragReferences(Point pointer, double tolerance)
    {
        if (_pathNodeEditing is not { } editing) return;
        var owner=PathEditOwner(editing.Path);
        var movingNodeIds=MovingPathNodeIds(editing);
        using var timing = InteractionPerformance.Measure("PathEditing.SnapCandidates");
        var candidate = editing.DragCandidate(pointer);
        var vertical = new ShapeBounds(candidate.X - tolerance, double.NegativeInfinity,
            candidate.X + tolerance, double.PositiveInfinity);
        var horizontal = new ShapeBounds(double.NegativeInfinity, candidate.Y - tolerance,
            double.PositiveInfinity, candidate.Y + tolerance);
        // Axis strips retain long-distance horizontal/vertical alignments.
        // The index was published with the drawing; the active path is excluded.
        var candidates = _pathReferenceLeaves.Query(vertical).Concat(_pathReferenceLeaves.Query(horizontal))
            .Select(e => e.Shape).Distinct().Where(s => s != owner).OfType<ITypedPathShape>();
        var bounds = _pathReferenceRoots.Query(vertical).Concat(_pathReferenceRoots.Query(horizontal))
            .DistinctBy(e => e.Shape).Where(e => e.Shape != owner &&
                (e.Shape is not IGroupShape group || !GroupHierarchy.Contains(group, owner)))
            .Select(e => (e.Bounds,e.Shape.Id));
        var anchors = candidates.SelectMany(ShapeSnapAnchorProvider.GetAnchors)
            .Where(a => Math.Abs(a.Position.X - candidate.X) <= tolerance || Math.Abs(a.Position.Y - candidate.Y) <= tolerance);
        editing.SetLocalGuideReferences(SmartGuideService.ReferenceAlignmentLines(bounds,anchors),candidate,tolerance,owner.Id,movingNodeIds);
    }
}
