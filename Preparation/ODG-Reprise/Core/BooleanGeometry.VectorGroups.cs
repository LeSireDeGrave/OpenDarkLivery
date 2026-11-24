// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

public static partial class BooleanGeometry
{
    internal static bool IsClosedPathGroup(IShape source) => source is GroupShape group and not DynamicArrayShape &&
        group.IsVisible && group.VisualStyle.StainedGlass == null && group.Children.Count > 0 &&
        group.Children.All(child => child.IsVisible && child.VisualStyle.StainedGlass == null &&
            (child is ITypedPathShape path && path.IsClosed || IsClosedPathGroup(child)));

    private static BooleanGeometryResult CalculateVectorGroups(IShape a, IShape b, BooleanOperation operation,
        Func<ITextShape, System.Collections.Generic.IReadOnlyList<IShape>> textConverter)
    {
        if ((a is IGroupShape && !IsClosedPathGroup(a)) || (b is IGroupShape && !IsClosedPathGroup(b)))
            throw new BooleanGeometryException("Le groupe doit contenir uniquement des chemins fermés compatibles.");
        // The existing single-style Union/XOR contract does not define paint for
        // multicolored compositions. Keep these disabled pending a product rule.
        if (operation is BooleanOperation.Union or BooleanOperation.Xor)
            throw new BooleanGeometryException("Union/XOR sur composition vectorielle : règle de styles à définir.");
        var areaA = VectorGroupOperand(a, textConverter);
        var areaB = VectorGroupOperand(b, textConverter);
        var result = Calculate(areaA, areaB, operation, textConverter);
        if (!result.CanApply || a is not GroupShape group) return result;
        var clipped = ClipVectorGroup(group, areaB, operation, textConverter);
        if (clipped == null) return result with { Shape = null };
        clipped.Name = group.Name + " — booléen";
        return result with { Shape = clipped, PreviewShape = result.Shape };
    }

    private static IShape VectorGroupOperand(IShape source,
        Func<ITextShape, System.Collections.Generic.IReadOnlyList<IShape>> textConverter)
    {
        if (source is not GroupShape group) return source;
        IShape? result = null;
        foreach (var child in GroupHierarchy.Leaves(group))
        {
            var copy = child.Clone();
            copy.DocumentTransform = AffineGeometry.EffectiveTransform(child);
            result = result == null ? copy : Calculate(result, copy, BooleanOperation.Union, textConverter).Shape;
            if (result == null) throw new BooleanGeometryException("Le groupe ne contient aucune aire fermée.");
        }
        return result ?? throw new BooleanGeometryException("Le groupe ne contient aucune aire fermée.");
    }

    private static GroupShape? ClipVectorGroup(GroupShape source, IShape mask, BooleanOperation operation,
        Func<ITextShape, System.Collections.Generic.IReadOnlyList<IShape>> textConverter)
    {
        var result = (GroupShape)source.Clone();
        foreach (var child in result.Children.ToArray()) result.RemoveChild(child);
        foreach (var child in source.Children)
        {
            IShape? clipped;
            if (child is GroupShape nested) clipped = ClipVectorGroup(nested, mask, operation, textConverter);
            else
            {
                var world = child.Clone();
                world.DocumentTransform = AffineGeometry.EffectiveTransform(child);
                var calculation = Calculate(world, mask, operation, textConverter);
                if (operation == BooleanOperation.Difference && calculation.NoEffect ||
                    operation == BooleanOperation.Intersection && Calculate(world, mask, BooleanOperation.Difference, textConverter).IsEmpty)
                {
                    clipped = child.Clone();
                    clipped.Name = child.Name;
                    PathCanonicalState.Restore((ITypedPathShape)clipped, PathCanonicalState.Capture((ITypedPathShape)child));
                } // Exact native nodes/segments, styles and local frame.
                else if (calculation.Shape is ITypedPathShape path)
                {
                    ReflectionGeometry.TransformPath(path, AffineGeometry.EffectiveTransform(child).Inverse().Apply);
                    var rule = path is CompoundPathShape compound ? compound.FillRule : PathFillRule.NonZero;
                    ContourGeometry.CopyStyle(child, path);
                    if (path is CompoundPathShape output) output.FillRule = rule;
                    path.VisualStyle.Shadow = child.VisualStyle.Shadow;
                    path.IsFlattened = child.IsFlattened;
                    path.DocumentTransform = child.DocumentTransform;
                    LightBurnGraphicMetadata.Copy(child, path);
                    clipped = path;
                }
                else clipped = null;
            }
            if (clipped != null) result.AddChild(clipped);
        }
        return result.Children.Count > 0 ? result : null;
    }
}
