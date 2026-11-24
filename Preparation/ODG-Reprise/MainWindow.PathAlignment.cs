// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Viewport;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private bool _pathAlignmentPointerInside;
    private bool _pathNodeSmartGuidesOwned;

    private void CancelPathEditingGesture()
    {
        if (_pathNodeEditing?.IsDragging != true && _pathSegmentEditing?.IsDragging != true) return;
        RestoreAndCancelInteractionHistory();
        _pathNodeEditing?.EndDrag(); _pathSegmentEditing?.EndControlDrag();
        var nodePointer = _pathNodePointer; var controlPointer = _bezierControlPointer;
        _pathNodePointer = null; _bezierControlPointer = null;
        _pathNodeDragChanged = false; _bezierControlDragChanged = false;
        CanvasViewport.SetTransformationFeedback(null);
        CanvasViewport.SetSnapFeedback(null); CanvasViewport.SetSmartGuideFeedback(null);
        nodePointer?.Capture(null); controlPointer?.Capture(null);
        RefreshEditedPathVisual();
    }

    private void RefreshPathNodeSmartGuideFeedback()
    {
        if (_pathNodeEditing == null && !_pathNodeSmartGuidesOwned) return;
        var feedback = PathNodeSmartGuides.Calculate(_smartGuideService, _pathNodeEditing,
            CanvasViewport.ViewportState.EffectivePixelsPerMillimeter,
            _areSmartGuidesEnabled && _pathNodeDragChanged && _pathAlignmentPointerInside && !_measurement.IsActive);
        CanvasViewport.SetSmartGuideFeedback(feedback, emphasize: true, pathEditing: _pathNodeEditing);
        _pathNodeSmartGuidesOwned = _pathNodeEditing != null;
    }

    private void DrawPathAlignmentGuides()
    {
        if (!_editingPreferences.EditingGuides.ShowAlignment) return;
        if (!_pathAlignmentPointerInside) return;
        var scale = CanvasViewport.ViewportState.EffectivePixelsPerMillimeter;
        IReadOnlyList<AlignmentGuideMatch> matches = Array.Empty<AlignmentGuideMatch>();
        if (_pathCreation?.PreviewPoint is { } creationPoint)
            matches = AlignmentGuideDetector.Detect(creationPoint,
                _pathCreation.Nodes.Select(n => new AlignmentAnchor(n.Id, n.Position)), scale);
        else if (_pathExtension?.PreviewPoint is { } extensionPoint)
            matches = AlignmentGuideDetector.Detect(extensionPoint,
                _pathExtension.Path.Nodes.Select(n => new AlignmentAnchor(n.Id, AffineGeometry.ToWorld(_pathExtension.Path, n.Position))), scale);
        var brush = ResolveBrush("WarningBrush", Brushes.Orange);
        foreach (var match in matches)
        {
            var reference = match.Reference.Position; var candidate = match.Candidate; var pad = 18 / scale;
            var vertical = match.Line.Axis == SmartGuideAxis.Vertical;
            _pathInteractionVisuals.Add(new Line
            {
                StartPoint = vertical ? new(reference.X, Math.Min(reference.Y, candidate.Y) - pad) : new(Math.Min(reference.X, candidate.X) - pad, reference.Y),
                EndPoint = vertical ? new(reference.X, Math.Max(reference.Y, candidate.Y) + pad) : new(Math.Max(reference.X, candidate.X) + pad, reference.Y),
                Stroke = brush, StrokeThickness = 1 / scale, Opacity = .8,
                StrokeDashArray = new Avalonia.Collections.AvaloniaList<double> { 4, 3 }, IsHitTestVisible = false
            });
        }
        foreach (var reference in matches.Select(m => m.Reference).Distinct())
        {
            var ring = new Ellipse { Width = 12 / scale, Height = 12 / scale, Stroke = brush,
                StrokeThickness = 1.5 / scale, Opacity = .75, IsHitTestVisible = false };
            Canvas.SetLeft(ring, reference.Position.X - 6 / scale); Canvas.SetTop(ring, reference.Position.Y - 6 / scale);
            _pathInteractionVisuals.Add(ring);
        }
    }
}
