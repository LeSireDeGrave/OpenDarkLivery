// SPDX-License-Identifier: GPL-3.0-or-later
using System.Linq;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private static Point TransformationPointer(IShape shape, Point world) =>
        shape is DynamicArrayShape or LinkedCloneShape { IsGuideClone: true } ? world : AffineGeometry.ToNative(shape, world);

    // Foundation entry point for commands and the future shear gesture. No new UI handles.
    internal void ApplyDocumentAffine(DocumentAffine delta)
    {
        if(_viewModel==null || !CanTransformLinked(_selectionService.GetSelectedShapes(),ShapeEditingLocks.Geometry|ShapeEditingLocks.Dimensions|ShapeEditingLocks.Position, explain:true))return;
        var selection=LinkedTransformRoots(_selectionService.GetSelectedShapes());if(selection.Length==0)return;
        var before=ShapeStateCapture.CaptureMany(selection);
        AffineGeometry.ApplyWorld(selection,delta);
        var after=ShapeStateCapture.CaptureMany(selection);
        if(ShapeStateCapture.Equivalent(before,after))return;
        RecordShapeHistory("Transformation affine", before, after, coalesce: false);
        _viewModel.Document.NotifyModified();_shapeProperties?.Refresh();UpdateSelectionUI();RedrawShapes();
    }
}
