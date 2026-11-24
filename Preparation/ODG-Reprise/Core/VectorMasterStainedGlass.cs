// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

internal static class VectorMasterStainedGlass
{
    internal static VectorMasterShape Materialize(IShape source)
    {
        var fill = source.VisualStyle.StainedGlass ?? throw new InvalidOperationException("Aucun Vitrail à matérialiser.");
        if (!source.VisualStyle.FillEnabled) throw new NotSupportedException("Réactivez le remplissage Vitrail avant de l'aplatir.");
        StainedGlassGeometry.ValidatePartition(fill);
        var result = Build(source, fill);
        // Already-editable Segment/Path and Bezier results keep their exact existing
        // representation. Only a polygonal outline rejected by the editor needs
        // native faces instead of the float-clipped regional boundaries.
        if (source is not VectorMasterShape && fill.Outline.Count==1 &&
            fill.Boundaries.Any(b=>!b.IsClosed && b.Nodes.Count>2 && b.Segments.All(s=>s.Kind==PathSegmentKind.Line)) &&
            !CompositePathEditing.CanEdit(result))
            return Build(source, StainedGlassGeometry.CalculatePolylineMaterialization(source, fill));
        if ((source is IRegularPolygonShape || source.Type == ShapeType.Polygon ||
            source is ITypedPathShape polygon && polygon.IsClosed && polygon.Segments.All(s => s is PathLineSegment) && ContourGeometry.Contours(polygon).Count()==1) &&
            fill.Outline.Count == 1 && fill.Outline.All(p=>p.Segments.All(s=>s.Kind==PathSegmentKind.Line)) &&
            !CompositePathEditing.CanEdit(result))
            return Build(source, StainedGlassGeometry.CalculatePolygonMaterialization(source, fill));
        return result;
    }

    private static VectorMasterShape Build(IShape source, StainedGlassFill fill)
    {
        var geometry = new CompoundPathShape(fill.Outline.Select(p => p.ToPath()), source.Name,
            source.RotationDegrees, preserveContourIds: false) { FillRule = PathFillRule.NonZero };
        ContourGeometry.CopyStyle(source, geometry);
        geometry.VisualStyle.StainedGlass = null;
        geometry.VisualStyle.Shadow = source.VisualStyle.Shadow;
        geometry.DocumentTransform = source.DocumentTransform;
        geometry.IsVisible = source.IsVisible; geometry.IsLocked = source.IsLocked;
        geometry.EditingLocks = source.EditingLocks;
        if (source.RotationPivotMode == RotationPivotMode.Custom)
            geometry.SetRotationPivot(new Point(source.RotationPivotX, source.RotationPivotY));
        var regions = fill.Regions.Select(region =>
        {
            var path = new CompoundPathShape(region.Contours.Select(c => c.ToPath()), preserveContourIds: false)
                { FillRule = PathFillRule.NonZero };
            path.VisualStyle.FillEnabled = true; path.VisualStyle.FillColor = region.Color;
            path.VisualStyle.Stroke.IsEnabled = false;
            return (ITypedPathShape)path;
        }).ToArray();
        return new VectorMasterShape(geometry, regions);
    }
}
