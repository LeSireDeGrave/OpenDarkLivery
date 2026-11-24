// SPDX-License-Identifier: GPL-3.0-or-later
namespace OpenDarkLivery.Candidate.Core;

/// <summary>The native area of an autonomous object, independently of its editing wrapper.
/// Its documentary frame belongs to the object and is applied by the consumer exactly once.</summary>
internal static class ShapeAreaGeometry
{
    internal static ShapeTopology Topology(IShape shape) =>
        ShapeTopologyInspector.GetTopology(shape is VectorMasterShape master ? master.Geometry : shape);

    internal static bool IsEvenOdd(IShape shape) =>
        (shape is VectorMasterShape master ? master.Geometry : shape) is CompoundPathShape { FillRule: PathFillRule.EvenOdd };

    internal static ITypedPathShape NativePath(IShape shape) => shape is VectorMasterShape master
        ? master.Geometry : shape as ITypedPathShape ?? ShapeToPathConverter.Convert(shape, System.Math.PI / 8);
}
