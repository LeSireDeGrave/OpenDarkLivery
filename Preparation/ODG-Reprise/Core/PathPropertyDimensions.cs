// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Calibration of the editable path's local dimension frame, in user millimetres.
/// It does not participate in geometry, bounds, rendering or document transforms.</summary>
public sealed record PathDimensionCalibration(double WidthScale, double HeightScale);

public static class PathPropertyDimensions
{
    private static ShapeBounds LocalBounds(ITypedPathShape path)
    {
        return AffineGeometry.PathBounds(path, DocumentAffine.Rotation(-path.RotationDegrees));
    }

    internal static void Preserve(IShape source, PathShape target)
    {
        // Text outlining has its own one-to-many glyph/layout contract. A glyph
        // must not inherit the dimensions of the complete text selection.
        if (source is ITextShape || !ReflectionGeometry.IsParametric(source)) return;
        var bounds = LocalBounds(target);
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        target.DimensionCalibration = new(source.Width / bounds.Width, source.Height / bounds.Height);
    }

    public static double Width(IShape shape) => shape is PathShape { DimensionCalibration: { } frame } path
        ? LocalBounds(path).Width * frame.WidthScale : shape.Width;
    public static double Height(IShape shape) => shape is PathShape { DimensionCalibration: { } frame } path
        ? LocalBounds(path).Height * frame.HeightScale : shape.Height;

    public static void Resize(IShape shape, double width, double height)
    {
        if (shape is not PathShape { DimensionCalibration: not null } path) { shape.Resize(width, height); return; }
        if (!double.IsFinite(width) || !double.IsFinite(height) || width <= 0 || height <= 0 ||
            width > GeometryConstants.MaxCoordinate * 2 || height > GeometryConstants.MaxCoordinate * 2)
            throw new ArgumentOutOfRangeException(nameof(width));
        var bounds = LocalBounds(path); var sx = width / Width(path); var sy = height / Height(path);
        var angle = path.RotationDegrees;
        Point Transform(Point point)
        {
            var p = ReflectionGeometry.RotateVector(point, -angle);
            return ReflectionGeometry.RotateVector(new(bounds.CenterX + (p.X - bounds.CenterX) * sx,
                bounds.CenterY + (p.Y - bounds.CenterY) * sy), angle);
        }
        // Validate every canonical point before changing any geometry or paint,
        // using the same coordinate domain as the existing Path resize contract.
        foreach (var point in path.Nodes.Select(n=>n.Position).Concat(path.Segments.OfType<PathCubicBezierSegment>()
            .SelectMany(s=>new[]{s.Control1,s.Control2})))
        {
            var target=Transform(point);
            if (!double.IsFinite(target.X) || !double.IsFinite(target.Y) ||
                Math.Abs(target.X)>GeometryConstants.MaxCoordinate || Math.Abs(target.Y)>GeometryConstants.MaxCoordinate)
                throw new ArgumentOutOfRangeException(nameof(width),"Le resize dépasse le domaine des coordonnées du document.");
        }
        ReflectionGeometry.TransformPath(path, Transform);
    }
}
