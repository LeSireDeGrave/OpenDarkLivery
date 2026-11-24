// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Transient local-mm measurements, never document geometry or persistence.
/// Layout stays centred on PositionX/Y. Visual bounds may extend outside layout.
/// No ink: the typographic rectangle remains available for editing and handles,
/// but is never documentary hit geometry.</summary>
public sealed record TextRenderBounds(ShapeBounds LayoutBounds, ShapeBounds? VisualBounds)
{
    public ShapeBounds SelectionBounds => VisualBounds ?? LayoutBounds;

    public static IReadOnlyList<Point> SelectionPoints(IShape shape)
    {
        if(shape is ImageShape image)return image.SelectionPoints;
        if (shape is TextShape { PathBinding: not null, PathVisualState: { } path })
            return new[] { new Point(path.Bounds.MinX,path.Bounds.MinY), new Point(path.Bounds.MaxX,path.Bounds.MinY),
                new Point(path.Bounds.MaxX,path.Bounds.MaxY), new Point(path.Bounds.MinX,path.Bounds.MaxY) };
        if(shape is not ITextShape text || text.RenderBounds.VisualBounds is null) return shape.Points;
        var bounds=text.RenderBounds.SelectionBounds;
        return new[]{new Point(bounds.MinX,bounds.MinY),new Point(bounds.MaxX,bounds.MinY),
            new Point(bounds.MaxX,bounds.MaxY),new Point(bounds.MinX,bounds.MaxY)}
            .Select(p=>LocalToWorld(text,p)).ToArray();
    }

    public static Point LocalToWorld(ITextShape text,Point local)
    {
        var layout=text.RenderBounds.LayoutBounds;
        var offset=new Point((local.X-layout.CenterX)*text.ScaleX,
            (local.Y-layout.CenterY)*text.ScaleY*(text.Reflection.FlipY?-1:1));
        var rotated=ReflectionGeometry.RotateVector(offset,ReflectionGeometry.VisualRotation(text));
        return new Point(text.PositionX+rotated.X,text.PositionY+rotated.Y);
    }
}
