// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Viewport;
using WPoint = OpenDarkLivery.Candidate.Core.Point;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private PointSnap? _glassPrecision;
    private SmartGuideResult _glassPrecisionGuides = SmartGuideResult.Empty;
    private string? _glassPrecisionLabel;
    private Guid? GlassMovingBoundary => _glassNodes?.IsDragging == true || _glassHandles?.IsDragging == true ? _glassBoundary : null;

    private IReadOnlyList<SmartGuideLine> GlassReferenceLines(StainedGlassFill fill)
    {
        var bounds = ShapeMoveSmartGuides.ReferenceBounds(_viewModel!.Document, Array.Empty<IShape>());
        var nodes = fill.Outline.Concat(fill.Boundaries.Where(b => b.Id != GlassMovingBoundary))
            .SelectMany(c => c.Nodes).Select(n => n.Position)
            .Concat(_viewModel!.Document.Layers.Where(l=>l.IsVisible).SelectMany(l=>l.Shapes)
                .Where(s=>s.IsVisible).SelectMany(ShapeSnapAnchorProvider.GetAnchors).Select(a=>a.Position))
            .Concat(_glassDraft?.Nodes.Where(n => _glassNodes?.SelectedNodeIds.Contains(n.Id) != true)
                .Select(n => n.Position) ?? Array.Empty<WPoint>())
            .Concat(_glassCreation?.Points ?? Array.Empty<WPoint>());
        var lines = _glassNodes == null ? SmartGuideService.BoundsAlignmentLines(bounds)
            : PathNodeSmartGuides.ReferenceLines(_viewModel.Document, _glassNodes);
        return lines.Concat(SmartGuideService.BoundsAlignmentLines(nodes.Select(p => new ShapeBounds(p.X,p.Y,p.X,p.Y))))
            .Distinct().ToArray();
    }

    private PointSnap ResolveGlassPoint(WPoint candidate)
    {
        _glassPrecisionGuides = SmartGuideResult.Empty;
        _glassPrecisionLabel = null;
        var result = new PointSnap(candidate);
        if (_isSnapEnabled && GlassShape()?.VisualStyle.StainedGlass is { } fill && _viewModel != null)
        {
            fill = GlassWorldFill(GlassShape()!);
            var viewport = CanvasViewport.ViewportState;
            var scale = viewport.EffectivePixelsPerMillimeter;
            // Use the canonical glass contour, including its exact cubic segments.
            var contours = fill.Outline.Concat(fill.Boundaries.Where(b => b.Id != GlassMovingBoundary))
                .Select(c => (IShape)c.ToPath()).ToArray();
            IEnumerable<WorkspaceGuide> guides = CanvasViewport.AreGuidesVisible ? _viewModel.Document.Guides : Array.Empty<WorkspaceGuide>();
            result = _shapeSnapService.FindPoint(candidate, contours, guides, scale);
            if (result.Kind == PointSnapKind.Contour)
            {
                // An alignment may slide a contact along its contour, but must never
                // pull it off the geometry. Both queries belong to the shared services.
                var smart = _smartGuideService.CalculatePointSnap(result.Position,
                    _areSmartGuidesEnabled ? GlassReferenceLines(fill) : Array.Empty<SmartGuideLine>(),
                    PathNodeSmartGuides.ToleranceScreenPixels / scale, guides);
                var aligned = new WPoint(result.Position.X + (smart.SuggestedCorrectionX ?? 0),
                    result.Position.Y + (smart.SuggestedCorrectionY ?? 0));
                var contact = _shapeSnapService.FindPoint(aligned, contours, Array.Empty<WorkspaceGuide>(), scale);
                if (contact.Kind != PointSnapKind.None && contact.Position.DistanceTo(aligned) <= GeometryConstants.Tolerance &&
                    candidate.DistanceTo(contact.Position) <= ShapeSnapService.PointTolerancePixels / scale)
                    result = contact;
            }
            if (result.Kind is PointSnapKind.None or PointSnapKind.Guide or PointSnapKind.Intersection)
            {
                var smart = _smartGuideService.CalculatePointSnap(candidate,
                    _areSmartGuidesEnabled ? GlassReferenceLines(fill) : Array.Empty<SmartGuideLine>(),
                    PathNodeSmartGuides.ToleranceScreenPixels / scale, guides);
                if (smart.SuggestedCorrectionX.HasValue || smart.SuggestedCorrectionY.HasValue)
                {
                    if (result.Kind == PointSnapKind.None) _glassPrecisionLabel = "Smart Guide";
                    result = new(new(candidate.X + (smart.SuggestedCorrectionX ?? 0),
                        candidate.Y + (smart.SuggestedCorrectionY ?? 0)),
                        result.Kind == PointSnapKind.None ? PointSnapKind.Guide : result.Kind);
                }
                else if (_measurementGrid)
                {
                    var grid = GridScaleCalculator.Calculate(CanvasViewport.InteractionSurface.Bounds.Width, scale, viewport.ScreenOrigin.X);
                    result = _shapeSnapService.FindPoint(candidate, Array.Empty<IShape>(), Array.Empty<WorkspaceGuide>(), scale,
                        gridStepMm: grid.ShowsMinorLines ? grid.MinorStep : grid.MajorStep);
                }
            }
            if (_areSmartGuidesEnabled)
            {
                var feedback = _smartGuideService.CalculatePointSnap(result.Position, GlassReferenceLines(fill),
                    PathNodeSmartGuides.ToleranceScreenPixels / scale);
                _glassPrecisionGuides = feedback with { Lines = feedback.Lines.Where(l => l.DistanceTo(result.Position) <= GeometryConstants.Tolerance).ToArray() };
            }
        }
        _glassPrecision = result;
        _glassGuide = result.Kind == PointSnapKind.None ? null : result.Position;
        return result;
    }

    private void ShowGlassPrecision(WPoint actual, TransformationFeedback? direction = null)
    {
        if (_glassPainting) return;
        var snap = _glassPrecision is { } resolved && resolved.Position.DistanceTo(actual) <= GeometryConstants.Tolerance
            ? resolved : new PointSnap(actual);
        var label = snap.Kind == PointSnapKind.None ? "Libre" : "Snap : " + (_glassPrecisionLabel ?? snap.Label);
        var detail = label;
        if (direction is { } value)
        {
            var showAngles = _editingPreferences.EditingGuides.ShowAngles;
            var showLength = _editingPreferences.EditingGuides.ShowDistances;
            if (showAngles || showLength)
                detail += " · " + (showAngles ? (value with {ShowLength=showLength}).Text : $"{value.SecondaryValue:0.0} mm");
        }
        CanvasViewport.SetTransformationFeedback(TransformationFeedback.ControlPoint(actual) with { Detail = detail });
        CanvasViewport.SetSnapFeedback(snap.Kind == PointSnapKind.None ? null : new ShapeSnapResult(
            new SnapAxisResult(0,actual.X,SnapTargetType.ObjectAnchor) { ReferenceAnchor = snap.ReferenceAnchor },
            new SnapAxisResult(0,actual.Y,SnapTargetType.ObjectAnchor) { ReferenceAnchor = snap.ReferenceAnchor }));
        CanvasViewport.SetSmartGuideFeedback(snap.Kind == PointSnapKind.None ? null : _glassPrecisionGuides);
    }

    private void ClearGlassPrecision()
    {
        if (_glassPrecision == null && _glassGuide == null) return;
        _glassPrecision = null; _glassPrecisionLabel = null; _glassPrecisionGuides = SmartGuideResult.Empty; _glassGuide = null;
        CanvasViewport.SetSnapFeedback(null); CanvasViewport.SetSmartGuideFeedback(null); CanvasViewport.SetTransformationFeedback(null);
    }
}
