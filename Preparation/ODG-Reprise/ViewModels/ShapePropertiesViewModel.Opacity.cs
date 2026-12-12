// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate.ViewModels;

public sealed partial class ShapePropertiesViewModel
{
    internal double? ReadOpacity(bool shadow) =>
        CommonValue<double>(shape => shadow ? SupportsShadow(shape) ? shape.VisualStyle.Shadow.Opacity : null : shape.VisualStyle.Opacity);

    internal bool CanEditOpacity(bool shadow) => _selectionService.GetSelectedShapes().Any(shape => Eligible(shape, shadow));

    private bool Eligible(IShape shape, bool shadow) => shape is not IGroupShape and not LinkedCloneShape
        && !_isEffectivelyLocked(shape) && (!shadow || SupportsShadow(shape));

    internal OpacityControl.Edit? BeginOpacityEdit(bool shadow)
    {
        var shapes = _selectionService.GetSelectedShapes().Where(shape => Eligible(shape, shadow)).ToArray();
        if (shapes.Length == 0) return null;
        var before = ShapeStateCapture.CaptureMany(shapes);
        var kind = shadow ? PropertyUpdateKind.Geometry : PropertyUpdateKind.Paint;

        return new(value =>
        {
            using var update = _beginUpdate?.Invoke(kind);
            foreach (var shape in shapes)
            {
                if (shadow) shape.VisualStyle.Shadow = shape.VisualStyle.Shadow with { Opacity = value };
                else shape.VisualStyle.Opacity = value;
                _shapeChanged?.Invoke(shape);
            }
        }, cancel =>
        {
            if (cancel)
            {
                using var update = _beginUpdate?.Invoke(kind);
                foreach (var snapshot in before)
                {
                    snapshot.Restore();
                    _shapeChanged?.Invoke(snapshot.Shape);
                }
            }
            else
            {
                var after = ShapeStateCapture.CaptureMany(shapes);
                if (!ShapeStateCapture.Equivalent(before, after))
                    _recordHistory?.Invoke(shadow ? "Opacité de l’ombre" : "Opacité de l’objet", before, after);
            }
            RaisePropertyChanged(shadow ? nameof(ShadowOpacity) : nameof(StyleOpacity));
        });
    }
}
