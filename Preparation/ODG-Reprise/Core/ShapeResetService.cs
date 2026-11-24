// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

public enum ShapeResetOperation
{
    Size,
    Rotation,
    Pivot,
    Shape
}

/// <summary>Centralized, atomic reset policy for editable primitives.</summary>
public static class ShapeResetService
{
    public static bool CanResetSize(IShape shape) =>
        shape.Type is ShapeType.Rectangle or ShapeType.Circle or ShapeType.Ellipse or
            ShapeType.Triangle or ShapeType.Diamond or ShapeType.RegularPolygon or ShapeType.Star or ShapeType.Spiral or ShapeType.Path;

    public static bool CanResetRotation(IShape shape) => shape is not ILineShape and not IGroupShape;

    public static void Reset(IShape shape, ShapeResetOperation operation)
    {
        ArgumentNullException.ThrowIfNull(shape);
        var centerX = shape.PositionX;
        var centerY = shape.PositionY;
        var worldCenter = shape is IGroupShape ? new Point(centerX, centerY) : AffineGeometry.ToWorld(shape, new(centerX, centerY));

        switch (operation)
        {
            case ShapeResetOperation.Size:
                ResetSize(shape);
                break;
            case ShapeResetOperation.Rotation:
                ResetRotation(shape);
                break;
            case ShapeResetOperation.Pivot:
                shape.ResetRotationPivot();
                if (shape is GroupShape group) group.AffinePivot = null;
                break;
            case ShapeResetOperation.Shape:
                if (CanResetSize(shape)) ResetSize(shape);
                if (CanResetRotation(shape)) ResetRotation(shape);
                shape.ResetRotationPivot();
                if (shape is GroupShape resetGroup) resetGroup.AffinePivot = null;
                shape.DocumentTransform = DocumentAffine.Identity;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(operation));
        }

        // Every reset operation is position-preserving by contract.
        if (shape is not IGroupShape) shape.MoveTo(centerX, centerY);
        if (operation == ShapeResetOperation.Shape)
        {
            var current = shape is IGroupShape ? new Point(shape.PositionX, shape.PositionY) :
                AffineGeometry.ToWorld(shape, new(shape.PositionX, shape.PositionY));
            AffineGeometry.ApplyWorld(new[] { shape }, DocumentAffine.Translation(worldCenter.X - current.X, worldCenter.Y - current.Y));
        }
    }

    private static void ResetSize(IShape shape)
    {
        if (!CanResetSize(shape))
            throw new NotSupportedException("Cette forme n'a pas de taille initiale réinitialisable.");
        if (shape is ISpiralShape spiral)
        {
            spiral.ResetInitialGeometry();
            return;
        }
        if (shape is ITypedPathShape path)
        {
            var scale = Math.Min(shape.InitialWidth / shape.Width, shape.InitialHeight / shape.Height);
            var corners = path.Nodes.Select(node => (node.Id, node.CornerProfile, node.CornerRadius)).ToArray();
            shape.Resize(shape.InitialWidth, shape.InitialHeight);
            foreach (var corner in corners)
                path.SetCorner(new[] { corner.Id }, corner.CornerProfile, corner.CornerRadius * scale);
            return;
        }
        shape.Resize(shape.InitialWidth, shape.InitialHeight);
    }

    private static void ResetRotation(IShape shape)
    {
        if (!CanResetRotation(shape))
            throw new NotSupportedException("La ligne utilise son angle P1/P2 et n'a pas de reset de rotation général.");
        shape.RotationDegrees = 0;
    }
}
