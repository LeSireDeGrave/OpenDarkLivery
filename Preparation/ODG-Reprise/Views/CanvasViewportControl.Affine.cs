// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Viewport;

namespace OpenDarkLivery.Candidate.Views;

public partial class CanvasViewportControl
{
    public bool IsAdvancedTransformMode { get; private set; }
    internal bool PreferDirectObjectMove { get; set; }
    private IShape[] _affineSelection = Array.Empty<IShape>();
    private Point _affinePivot;
    public void SetAdvancedTransformSelection(bool advanced, IReadOnlyList<IShape> selection, Point pivot)
    {
        IsAdvancedTransformMode = advanced; _affineSelection = selection.ToArray(); _affinePivot = pivot;
    }
    public TransformationOverlayLayout CurrentTransformationLayout()
    {
        if (_resizePreviewLayout != null) return _resizePreviewLayout;
        using var geometryReads = new PathGeometryCache.ReadScope();
        if (IsAdvancedTransformMode && _affineSelection.Length > 0)
            return TransformationOverlayLayoutCalculator.CalculateAdvanced(AffineShear.Bounds(_affineSelection), ViewportState,
                new Avalonia.Point(_affinePivot.X, _affinePivot.Y), _affineSelection.Length > 1 || _affineSelection[0] is IGroupShape);
        var layout = _transformationSelection != null
            ? TransformationOverlayLayoutCalculator.Calculate(_transformationSelection, ViewportState)
            : TransformationOverlayLayoutCalculator.CalculateGroup(_boundsForOverlayPass ?? SelectionBounds(_transformationGroup), ViewportState,
                _groupRotationPivot is { } pivot ? new Avalonia.Point(pivot.X, pivot.Y) : null);
        // In the livery workspace, dragging the centre moves the object.
        // The pivot remains available in advanced transform mode.
        return PreferDirectObjectMove
            ? layout with { Handles = layout.Handles.Where(handle => handle.Kind is not
                (TransformationHandleKind.RotationPivot or TransformationHandleKind.GroupRotationPivot)).ToArray() }
            : layout;
    }
}
