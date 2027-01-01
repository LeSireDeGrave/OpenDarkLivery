// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.ViewModels;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private IShape[] LinkedTransformRoots(IEnumerable<IShape> selection) =>
        _viewModel?.Document is Document document ? document.TransformationLinks.Resolve(document, selection) : selection.ToArray();

    private bool HasLinkedCompanions(IReadOnlyList<IShape> selection)
    {
        var resolved = LinkedTransformRoots(selection);
        return !resolved.ToHashSet().SetEquals(TransformLinks.Roots(selection));
    }

    private bool CanTransformLinked(IReadOnlyList<IShape> selection, ShapeEditingLocks operation, bool explain = false)
    {
        if (IsFinalArtworkPreview || _viewModel == null) return false;
        var roots = LinkedTransformRoots(selection);
        bool allowed = ShapeEditPolicy.CanEdit(_viewModel.Document, roots, operation) &&
            (!HasLinkedCompanions(selection) || roots.All(shape => IsArtworkNodeInteractive(shape) &&
                (_viewModel.Document is not Document doc || TransformLinks.CanLinkObject(doc, shape))));
        if (!allowed && explain && HasLinkedCompanions(selection))
            CreationHint("Un élément lié est verrouillé ou protégé. Déverrouillez-le ou dissociez sa chaîne.");
        return allowed;
    }

    private void ApplyLinkedDelta(IShape[] shapes, DocumentAffine delta, string name)
    {
        var before = ShapeStateCapture.CaptureMany(shapes);
        AffineGeometry.ApplyWorld(shapes, delta);
        RecordShapeHistory(name, before, ShapeStateCapture.CaptureMany(shapes), coalesce: false);
        _viewModel?.Document.NotifyModified();
        _shapeProperties?.Refresh();
        UpdateSelectionUI();
        RedrawShapes();
    }

    private static double WorldAngle(IShape shape)
    {
        var matrix = AffineGeometry.EffectiveTransform(shape);
        var angle = shape.RotationDegrees * Math.PI / 180;
        var x = Math.Cos(angle);
        var y = Math.Sin(angle);
        return (Math.Atan2(matrix.B * x + matrix.D * y, matrix.A * x + matrix.C * y) * 180 / Math.PI + 360) % 360;
    }

    private double? LinkedNumericValue(IShape shape, string property)
    {
        if (!HasLinkedCompanions([shape])) return null;
        var bounds = shape.GetWorldBounds();
        return property switch
        {
            nameof(ShapePropertiesViewModel.PositionX) => bounds.CenterX,
            nameof(ShapePropertiesViewModel.PositionY) => bounds.CenterY,
            nameof(ShapePropertiesViewModel.Width) => bounds.Width,
            nameof(ShapePropertiesViewModel.Height) => bounds.Height,
            nameof(ShapePropertiesViewModel.RotationDegrees) or nameof(ShapePropertiesViewModel.Angle) => WorldAngle(shape),
            _ => null
        };
    }

    private bool TryLinkedNumericTransform(IShape shape, string property, double value)
    {
        if (LinkedNumericValue(shape, property) is not double old) return false;
        var operation = property switch
        {
            nameof(ShapePropertiesViewModel.PositionX) or nameof(ShapePropertiesViewModel.PositionY) => ShapeEditingLocks.Position,
            nameof(ShapePropertiesViewModel.RotationDegrees) or nameof(ShapePropertiesViewModel.Angle) => ShapeEditingLocks.Position | ShapeEditingLocks.Rotation,
            _ => ShapeEditingLocks.Position | ShapeEditingLocks.Dimensions
        };
        if (!CanTransformLinked([shape], operation, explain: true)) return true;
        var bounds = shape.GetWorldBounds();
        var pivot = new Point(bounds.CenterX, bounds.CenterY);
        var ratio = old > 0 ? value / old : 1;
        bool uniform = _shapeProperties?.IsAspectRatioLocked == true;
        var delta = property switch
        {
            nameof(ShapePropertiesViewModel.PositionX) => DocumentAffine.Translation(value - old, 0),
            nameof(ShapePropertiesViewModel.PositionY) => DocumentAffine.Translation(0, value - old),
            nameof(ShapePropertiesViewModel.RotationDegrees) or nameof(ShapePropertiesViewModel.Angle) =>
                DocumentAffine.Around(_groupTransformationState.RotationPivot ?? pivot, DocumentAffine.Rotation(value - old)),
            nameof(ShapePropertiesViewModel.Width) => DocumentAffine.Around(pivot, DocumentAffine.Scale(ratio, uniform ? ratio : 1)),
            _ => DocumentAffine.Around(pivot, DocumentAffine.Scale(uniform ? ratio : 1, ratio))
        };
        try { ApplyLinkedDelta(LinkedTransformRoots([shape]), delta, "Transformer les éléments liés"); }
        catch (ArgumentException error) { _shapeProperties?.ReportAffineError(error.Message); }
        return true;
    }

    private void ConfigureTransformLinkProperties()
    {
        if (_shapeProperties == null) return;
        _shapeProperties.LinkedNumericValue = LinkedNumericValue;
        _shapeProperties.LinkedNumericTransform = TryLinkedNumericTransform;
    }
}
