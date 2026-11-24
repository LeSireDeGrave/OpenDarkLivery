// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Views;

/// <summary>A detached canonical source; every frame is rebuilt from it, never from a preceding mirror.</summary>
internal sealed class SymmetryPreviewSource
{
    private readonly ITypedPathShape _canonical;
    public SymmetryPreviewSource(ITypedPathShape half) => _canonical = (ITypedPathShape)ContourGeometry.PathCopy(half);
    public SymmetryPreviewFrame At(ReflectionAxis axis)
    {
        var source = (ITypedPathShape)ContourGeometry.PathCopy(_canonical);
        ITypedPathShape? mirror = null;
        try
        {
            var points = source.Nodes.Select(n => n.Position).Concat(source.Segments.OfType<PathCubicBezierSegment>().SelectMany(c => new[] { c.Control1, c.Control2 }));
            if (points.Select(axis.Reflect).All(p => double.IsFinite(p.X) && double.IsFinite(p.Y) &&
                Math.Abs(p.X) <= GeometryConstants.MaxCoordinate && Math.Abs(p.Y) <= GeometryConstants.MaxCoordinate))
                mirror = (ITypedPathShape)ReflectionGeometry.ReflectedCopy(_canonical, axis);
        }
        catch (Exception e) when (e is ContourToolException or ArgumentException or InvalidOperationException) { }
        return new(source, mirror);
    }
}

// Contains only source topology and its reflection. Joins belong exclusively to the validated closure result.
internal sealed record SymmetryPreviewFrame(ITypedPathShape Source, ITypedPathShape? Mirror);
