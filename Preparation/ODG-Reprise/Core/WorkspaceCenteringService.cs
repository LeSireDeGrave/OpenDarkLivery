// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>
/// Centers shapes in a physical workspace using their transformed world bounds.
/// The workspace source is deliberately supplied by the caller so a future active
/// machine profile can replace the current generic machine workspace.
/// </summary>
public sealed class WorkspaceCenteringService
{
    public IReadOnlyList<ShapeTranslation> Calculate(
        IEnumerable<IShape> shapes,
        GraphicsWorkspaceBounds workspace)
    {
        ArgumentNullException.ThrowIfNull(shapes);
        ArgumentNullException.ThrowIfNull(workspace);
        var targetX = workspace.WidthMm / 2;
        var targetY = workspace.HeightMm / 2;

        return shapes
            .Select(shape => shape ?? throw new ArgumentException(
                "La sélection ne peut pas contenir de forme nulle.", nameof(shapes)))
            .Distinct()
            .Select(shape =>
            {
                var bounds = shape.GetWorldBounds();
                return new ShapeTranslation(shape,
                    targetX - bounds.CenterX,
                    targetY - bounds.CenterY);
            })
            .ToArray();
    }

    public bool Apply(IEnumerable<IShape> shapes, GraphicsWorkspaceBounds workspace)
    {
        var moved = false;
        foreach (var translation in Calculate(shapes, workspace))
        {
            if (Math.Abs(translation.DeltaX) <= GeometryConstants.Tolerance &&
                Math.Abs(translation.DeltaY) <= GeometryConstants.Tolerance)
                continue;
            translation.Shape.Translate(translation.DeltaX, translation.DeltaY);
            moved = true;
        }
        return moved;
    }
}
