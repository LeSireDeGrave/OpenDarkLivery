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
        if(_viewModel==null || !CanEditSelection(ShapeEditingLocks.Geometry|ShapeEditingLocks.Dimensions|ShapeEditingLocks.Position))return;
        var selection=_selectionService.GetSelectedShapes().ToArray();if(selection.Length==0)return;
        var before=ShapeStateCapture.CaptureMany(selection);
        AffineGeometry.ApplyWorld(selection,delta);
        var after=ShapeStateCapture.CaptureMany(selection);
        if(ShapeStateCapture.Equivalent(before,after))return;
        _viewModel.Document.History.Record(ShapeStateCapture.Command("Transformation affine",before,after,select:SelectHistoryShapes));
        _viewModel.Document.NotifyModified();_shapeProperties?.Refresh();UpdateSelectionUI();RedrawShapes();
    }
}
