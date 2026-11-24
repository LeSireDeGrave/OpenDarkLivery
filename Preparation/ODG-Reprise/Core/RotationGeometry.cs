// SPDX-License-Identifier: GPL-3.0-or-later
namespace OpenDarkLivery.Candidate.Core;

internal static class RotationGeometry
{
    internal static Point RotatePoint(Point point, Point pivot, double degrees)
    {
        var offset = ReflectionGeometry.RotateVector(new Point(point.X - pivot.X, point.Y - pivot.Y), degrees);
        return new Point(pivot.X + offset.X, pivot.Y + offset.Y);
    }

    // Apply the original center's orbital displacement, not MoveTo: the new
    // axis-aligned bounds center of an asymmetric path is not that rotated center.
    internal static void RotateAround(IShape shape, Point pivot, double degrees)
    {
        if (degrees == 0) return;
        var center = new Point(shape.PositionX, shape.PositionY);
        var target = RotatePoint(center, pivot, degrees);
        var custom = shape.RotationPivotMode == RotationPivotMode.Custom;
        var originalPivot = new Point(shape.RotationPivotX, shape.RotationPivotY);
        shape.ResetRotationPivot();
        try
        {
            shape.Rotate(degrees);
            shape.Translate(target.X - center.X, target.Y - center.Y);
        }
        finally
        {
            if (custom) shape.SetRotationPivot(originalPivot);
        }
    }
}
