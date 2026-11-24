// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using Avalonia;
using OpenDarkLivery.Candidate.Core;
using ScreenPoint = Avalonia.Point;

namespace OpenDarkLivery.Candidate.Viewport;

public enum TransformationHandleKind
{
    None,
    NorthWest,
    North,
    NorthEast,
    East,
    SouthEast,
    South,
    SouthWest,
    West,
    Rotation,
    RotationPivot,
    GroupRotationPivot,
    LineStart,
    LineEnd,
    SpiralStartRadius,
    SpiralEndRadius,
    RotateNorthWest, RotateNorthEast, RotateSouthEast, RotateSouthWest,
    ShearNorth, ShearSouth, ShearWest, ShearEast,
    ArrayColumns, ArrayRows, ArrayGapX, ArrayGapY,
    RepeatCentre, RepeatRadius, RepeatAngle, RepeatStart
}

public readonly record struct TransformationHandleLayout(
    TransformationHandleKind Kind,
    ScreenPoint Center,
    Rect HitBounds);

public sealed record TransformationOverlayLayout(
    Rect? Frame,
    ScreenPoint? RotationConnectorStart,
    ScreenPoint? RotationConnectorEnd,
    IReadOnlyList<TransformationHandleLayout> Handles,
    IReadOnlyList<ScreenPoint>? FrameCorners = null)
{
    public const double HandleSizeScreenPx = 10;
    public const double RotationOffsetScreenPx = 25;

    public TransformationHandleKind HitTestHandle(ScreenPoint screenPoint)
    {
        if (!double.IsFinite(screenPoint.X) || !double.IsFinite(screenPoint.Y))
            throw new ArgumentOutOfRangeException(nameof(screenPoint));

        foreach (var handle in Handles)
        {
            if (handle.Kind is TransformationHandleKind.RotationPivot or TransformationHandleKind.GroupRotationPivot &&
                handle.HitBounds.Contains(screenPoint))
                return handle.Kind;
        }
        // Rotation precedes resize handles in the unlikely event of overlap.
        foreach (var handle in Handles)
        {
            if (handle.Kind == TransformationHandleKind.Rotation && handle.HitBounds.Contains(screenPoint))
                return handle.Kind;
        }
        foreach (var handle in Handles)
        {
            if (handle.Kind != TransformationHandleKind.Rotation && handle.HitBounds.Contains(screenPoint))
                return handle.Kind;
        }
        return TransformationHandleKind.None;
    }
}

public static class TransformationOverlayLayoutCalculator
{
    public static TransformationOverlayLayout CalculateAdvanced(ShapeBounds bounds, ViewportState viewport, ScreenPoint pivot, bool group)
    {
        var layout = CalculateGroup(bounds, viewport, pivot);
        var handles = new List<TransformationHandleLayout>();
        foreach (var h in layout.Handles)
        {
            if (h.Kind == TransformationHandleKind.Rotation) continue;
            var kind = h.Kind switch
            {
                TransformationHandleKind.NorthWest => TransformationHandleKind.RotateNorthWest,
                TransformationHandleKind.NorthEast => TransformationHandleKind.RotateNorthEast,
                TransformationHandleKind.SouthEast => TransformationHandleKind.RotateSouthEast,
                TransformationHandleKind.SouthWest => TransformationHandleKind.RotateSouthWest,
                TransformationHandleKind.North => TransformationHandleKind.ShearNorth,
                TransformationHandleKind.South => TransformationHandleKind.ShearSouth,
                TransformationHandleKind.West => TransformationHandleKind.ShearWest,
                TransformationHandleKind.East => TransformationHandleKind.ShearEast,
                _ => group ? TransformationHandleKind.GroupRotationPivot : TransformationHandleKind.RotationPivot
            };
            handles.Add(h with { Kind = kind });
        }
        return layout with { Handles = handles, RotationConnectorStart = null, RotationConnectorEnd = null };
    }
    public static TransformationOverlayLayout CalculateGroup(ShapeBounds bounds, ViewportState viewport, ScreenPoint? rotationPivot = null)
    {
        using var performance = OpenDarkLivery.Candidate.Core.InteractionPerformance.Measure("TransformationOverlayLayout.CalculateGroup");
        ArgumentNullException.ThrowIfNull(viewport);
        var topLeft = viewport.WorldToScreen(new ScreenPoint(bounds.MinX, bounds.MinY));
        var bottomRight = viewport.WorldToScreen(new ScreenPoint(bounds.MaxX, bounds.MaxY));
        var frame = new Rect(Math.Min(topLeft.X, bottomRight.X), Math.Min(topLeft.Y, bottomRight.Y),
            Math.Abs(bottomRight.X - topLeft.X), Math.Abs(bottomRight.Y - topLeft.Y));
        var middleX = frame.X + frame.Width / 2;
        var middleY = frame.Y + frame.Height / 2;
        var rotationCenter = new ScreenPoint(middleX, frame.Top - TransformationOverlayLayout.RotationOffsetScreenPx);
        var pivotCenter = viewport.WorldToScreen(rotationPivot ?? new ScreenPoint(bounds.CenterX, bounds.CenterY));
        return new TransformationOverlayLayout(frame, new ScreenPoint(middleX, frame.Top), rotationCenter, new[]
        {
            CreateHandle(TransformationHandleKind.GroupRotationPivot, pivotCenter),
            CreateHandle(TransformationHandleKind.Rotation, rotationCenter),
            CreateHandle(TransformationHandleKind.NorthWest, frame.TopLeft),
            CreateHandle(TransformationHandleKind.North, new ScreenPoint(middleX, frame.Top)),
            CreateHandle(TransformationHandleKind.NorthEast, frame.TopRight),
            CreateHandle(TransformationHandleKind.East, new ScreenPoint(frame.Right, middleY)),
            CreateHandle(TransformationHandleKind.SouthEast, frame.BottomRight),
            CreateHandle(TransformationHandleKind.South, new ScreenPoint(middleX, frame.Bottom)),
            CreateHandle(TransformationHandleKind.SouthWest, frame.BottomLeft),
            CreateHandle(TransformationHandleKind.West, new ScreenPoint(frame.Left, middleY))
        });
    }

    public static TransformationOverlayLayout Calculate(IShape shape, ViewportState viewport)
    {
        if (shape is DynamicArrayShape array) return DynamicArrayDragInteraction.Layout(array, viewport);
        // Master bounds already include the complete document transform.
        if (shape is VectorMasterShape) return CalculateAxisAlignedBounds(shape, viewport);
        var layout = CalculateNative(shape, viewport);
        var matrix = AffineGeometry.EffectiveTransform(shape);
        if (matrix.IsIdentity) return layout;
        ScreenPoint Project(ScreenPoint screen) { var p=viewport.ScreenToWorld(screen); var w=matrix.Apply(new(p.X,p.Y)); return viewport.WorldToScreen(new(w.X,w.Y)); }
        return ProjectLayout(layout, Project);
    }

    internal static TransformationOverlayLayout ProjectLayout(TransformationOverlayLayout layout, Func<ScreenPoint, ScreenPoint> project)
    {
        var handles=new List<TransformationHandleLayout>();
        foreach(var h in layout.Handles)handles.Add(CreateHandle(h.Kind,project(h.Center)));
        var nativeCorners=layout.FrameCorners ?? (layout.Frame is { } nativeFrame?new[]{nativeFrame.TopLeft,nativeFrame.TopRight,nativeFrame.BottomRight,nativeFrame.BottomLeft}:null);
        var corners=nativeCorners==null?null:System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Select(nativeCorners,project));
        Rect? frame=null;
        if(corners is { Length: >0 })
        {
            double left=double.PositiveInfinity,top=left,right=double.NegativeInfinity,bottom=right;
            foreach(var c in corners){left=Math.Min(left,c.X);top=Math.Min(top,c.Y);right=Math.Max(right,c.X);bottom=Math.Max(bottom,c.Y);}
            frame=new Rect(left,top,right-left,bottom-top);
        }
        ScreenPoint? start=layout.RotationConnectorStart is { } s?project(s):null;
        ScreenPoint? end=layout.RotationConnectorEnd is { } e?project(e):null;
        if(start is { } a && end is { } b && ScreenPoint.Distance(b,a)>1e-12)
        {
            end=a+(b-a)/ScreenPoint.Distance(b,a)*TransformationOverlayLayout.RotationOffsetScreenPx;
            var index=handles.FindIndex(h=>h.Kind==TransformationHandleKind.Rotation);
            if(index>=0)handles[index]=CreateHandle(TransformationHandleKind.Rotation,end.Value);
        }
        return layout with { Frame=frame, FrameCorners=corners, Handles=handles,
            RotationConnectorStart=start,RotationConnectorEnd=end };
    }
    private static TransformationOverlayLayout CalculateNative(IShape shape, ViewportState viewport)
    {
        ArgumentNullException.ThrowIfNull(shape);
        ArgumentNullException.ThrowIfNull(viewport);

        if (shape is ILineShape)
            return CalculateLine(shape, viewport);

        if (shape is ISpiralShape)
            return CalculateSpiral(shape, viewport);

        if (shape.Type is ShapeType.Rectangle or ShapeType.Circle or ShapeType.Ellipse or
            ShapeType.Triangle or ShapeType.Diamond or ShapeType.RegularPolygon or ShapeType.Star or ShapeType.Path or ShapeType.Text or ShapeType.Image)
            return CalculateOriented(shape, viewport);

        return CalculateAxisAlignedBounds(shape, viewport);
    }

    private static TransformationOverlayLayout CalculateAxisAlignedBounds(IShape shape, ViewportState viewport)
    {
        var bounds = shape.GetWorldBounds();
        var topLeft = viewport.WorldToScreen(new ScreenPoint(bounds.MinX, bounds.MinY));
        var bottomRight = viewport.WorldToScreen(new ScreenPoint(bounds.MaxX, bounds.MaxY));
        var frame = new Rect(
            Math.Min(topLeft.X, bottomRight.X),
            Math.Min(topLeft.Y, bottomRight.Y),
            Math.Abs(bottomRight.X - topLeft.X),
            Math.Abs(bottomRight.Y - topLeft.Y));
        var middleX = frame.X + frame.Width / 2;
        var middleY = frame.Y + frame.Height / 2;
        var rotationCenter = new ScreenPoint(middleX, frame.Top - TransformationOverlayLayout.RotationOffsetScreenPx);
        var handles = new List<TransformationHandleLayout>(9)
        {
            CreateHandle(TransformationHandleKind.Rotation, rotationCenter),
            CreateHandle(TransformationHandleKind.NorthWest, frame.TopLeft),
            CreateHandle(TransformationHandleKind.North, new ScreenPoint(middleX, frame.Top)),
            CreateHandle(TransformationHandleKind.NorthEast, frame.TopRight),
            CreateHandle(TransformationHandleKind.East, new ScreenPoint(frame.Right, middleY)),
            CreateHandle(TransformationHandleKind.SouthEast, frame.BottomRight),
            CreateHandle(TransformationHandleKind.South, new ScreenPoint(middleX, frame.Bottom)),
            CreateHandle(TransformationHandleKind.SouthWest, frame.BottomLeft),
            CreateHandle(TransformationHandleKind.West, new ScreenPoint(frame.Left, middleY))
        };
        return new TransformationOverlayLayout(
            frame,
            new ScreenPoint(middleX, frame.Top),
            rotationCenter,
            handles);
    }

    private static TransformationOverlayLayout CalculateSpiral(IShape shape, ViewportState viewport)
    {
        var boundsLayout = CalculateOriented(shape, viewport);
        var pivot = boundsLayout.Handles[0];
        var rotation = boundsLayout.Handles[1];
        var startRadius = CreateHandle(TransformationHandleKind.SpiralStartRadius, viewport.WorldToScreen(
            new ScreenPoint(shape.Points[0].X, shape.Points[0].Y)));
        var endRadius = CreateHandle(TransformationHandleKind.SpiralEndRadius, viewport.WorldToScreen(
            new ScreenPoint(shape.Points[^1].X, shape.Points[^1].Y)));

        // Keep the rotation affordance clear of the two spiral-specific radius
        // handles. This affects only screen overlay placement.
        if (Overlaps(rotation, startRadius) || Overlaps(rotation, endRadius))
        {
            var center = viewport.WorldToScreen(new ScreenPoint(shape.PositionX, shape.PositionY));
            var dx = rotation.Center.X - center.X;
            var dy = rotation.Center.Y - center.Y;
            var length = Math.Sqrt(dx * dx + dy * dy);
            var displaced = new ScreenPoint(
                rotation.Center.X + dx / length * 20,
                rotation.Center.Y + dy / length * 20);
            rotation = CreateHandle(TransformationHandleKind.Rotation, displaced);
        }

        return boundsLayout with
        {
            RotationConnectorEnd = rotation.Center,
            Handles = new[] { pivot, rotation, startRadius, endRadius }
        };
    }

    private static bool Overlaps(TransformationHandleLayout first, TransformationHandleLayout second) =>
        first.HitBounds.Intersects(second.HitBounds.Inflate(4));

    private static TransformationOverlayLayout CalculateOriented(IShape shape, ViewportState viewport)
    {
        var center = new ScreenPoint(shape.PositionX, shape.PositionY);
        var radians = ReflectionGeometry.VisualRotation(shape) * Math.PI / 180;
        var cosine = Math.Cos(radians);
        var sine = Math.Sin(radians);
        var localPoints = new List<ScreenPoint>(shape.Points.Count);
        if (shape is IStarShape star)
        {
            localPoints.Add(new ScreenPoint(-star.OuterWidth / 2, -star.OuterHeight / 2));
            localPoints.Add(new ScreenPoint(star.OuterWidth / 2, star.OuterHeight / 2));
        }
        else if (shape.Type is ShapeType.Circle or ShapeType.Ellipse || shape is IRegularPolygonShape)
        {
            localPoints.Add(new ScreenPoint(-shape.Width / 2, -shape.Height / 2));
            localPoints.Add(new ScreenPoint(shape.Width / 2, shape.Height / 2));
        }
        else if (shape is ITypedPathShape path)
        {
            var matrix = new DocumentAffine(cosine, -sine, sine, cosine, 0, 0);
            var bounds = AffineGeometry.PathBounds(path, matrix);
            var origin = matrix.Apply(new(center.X, center.Y));
            localPoints.Add(new(bounds.MinX - origin.X, bounds.MinY - origin.Y));
            localPoints.Add(new(bounds.MaxX - origin.X, bounds.MaxY - origin.Y));
        }
        else
        {
            foreach (var point in TextRenderBounds.SelectionPoints(shape))
            {
                var x = point.X - center.X;
                var y = point.Y - center.Y;
                localPoints.Add(new ScreenPoint(x * cosine + y * sine, -x * sine + y * cosine));
            }
        }
        var minX = double.PositiveInfinity;
        var minY = double.PositiveInfinity;
        var maxX = double.NegativeInfinity;
        var maxY = double.NegativeInfinity;
        foreach (var point in localPoints)
        {
            minX = Math.Min(minX, point.X);
            minY = Math.Min(minY, point.Y);
            maxX = Math.Max(maxX, point.X);
            maxY = Math.Max(maxY, point.Y);
        }
        var localCorners = new[]
        {
            new ScreenPoint(minX, minY),
            new ScreenPoint(maxX, minY),
            new ScreenPoint(maxX, maxY),
            new ScreenPoint(minX, maxY)
        };
        var corners = new ScreenPoint[4];
        for (var index = 0; index < corners.Length; index++)
        {
            var local = localCorners[index];
            var world = new ScreenPoint(
                center.X + local.X * cosine - local.Y * sine,
                center.Y + local.X * sine + local.Y * cosine);
            corners[index] = viewport.WorldToScreen(world);
        }
        var north = Midpoint(corners[0], corners[1]);
        var east = Midpoint(corners[1], corners[2]);
        var south = Midpoint(corners[2], corners[3]);
        var west = Midpoint(corners[3], corners[0]);
        var screenCenter = Midpoint(north, south);
        var outwardX = north.X - screenCenter.X;
        var outwardY = north.Y - screenCenter.Y;
        var outwardLength = Math.Sqrt(outwardX * outwardX + outwardY * outwardY);
        // A horizontal/zero-height Path has coincident north and south edges.
        // Use its oriented local north instead of normalizing the zero vector.
        if (!double.IsFinite(outwardLength) || outwardLength <= GeometryConstants.Tolerance)
        {
            outwardX = sine;
            outwardY = -cosine;
            outwardLength = 1;
        }
        var rotationCenter = new ScreenPoint(
            north.X + outwardX / outwardLength * TransformationOverlayLayout.RotationOffsetScreenPx,
            north.Y + outwardY / outwardLength * TransformationOverlayLayout.RotationOffsetScreenPx);
        var frame = BoundingRect(corners);
        var handles = new[]
        {
            CreateHandle(TransformationHandleKind.RotationPivot, viewport.WorldToScreen(
                new ScreenPoint(shape.RotationPivotX, shape.RotationPivotY))),
            CreateHandle(TransformationHandleKind.Rotation, rotationCenter),
            CreateHandle(TransformationHandleKind.NorthWest, corners[0]),
            CreateHandle(TransformationHandleKind.North, north),
            CreateHandle(TransformationHandleKind.NorthEast, corners[1]),
            CreateHandle(TransformationHandleKind.East, east),
            CreateHandle(TransformationHandleKind.SouthEast, corners[2]),
            CreateHandle(TransformationHandleKind.South, south),
            CreateHandle(TransformationHandleKind.SouthWest, corners[3]),
            CreateHandle(TransformationHandleKind.West, west)
        };
        if (shape is ITextShape)
            handles = new[] { handles[0], handles[1], handles[2], handles[3], handles[4], handles[5], handles[6], handles[7], handles[8], handles[9] };
        return new TransformationOverlayLayout(frame, north, rotationCenter, handles, corners);
    }

    private static TransformationOverlayLayout CalculateLine(IShape shape, ViewportState viewport)
    {
        if (shape.Points.Count < 2)
            return new TransformationOverlayLayout(null, null, null, Array.Empty<TransformationHandleLayout>());
        return new TransformationOverlayLayout(
            null,
            null,
            null,
            new[]
            {
                CreateHandle(TransformationHandleKind.LineStart, viewport.WorldToScreen(
                    new ScreenPoint(shape.Points[0].X, shape.Points[0].Y))),
                CreateHandle(TransformationHandleKind.LineEnd, viewport.WorldToScreen(
                    new ScreenPoint(shape.Points[1].X, shape.Points[1].Y)))
            });
    }

    private static TransformationHandleLayout CreateHandle(TransformationHandleKind kind, ScreenPoint center)
    {
        var halfSize = TransformationOverlayLayout.HandleSizeScreenPx / 2;
        return new TransformationHandleLayout(
            kind,
            center,
            new Rect(
                center.X - halfSize,
                center.Y - halfSize,
                TransformationOverlayLayout.HandleSizeScreenPx,
                TransformationOverlayLayout.HandleSizeScreenPx));
    }

    private static ScreenPoint Midpoint(ScreenPoint first, ScreenPoint second) =>
        new((first.X + second.X) / 2, (first.Y + second.Y) / 2);

    private static Rect BoundingRect(IReadOnlyList<ScreenPoint> points)
    {
        var minX = double.PositiveInfinity;
        var minY = double.PositiveInfinity;
        var maxX = double.NegativeInfinity;
        var maxY = double.NegativeInfinity;
        foreach (var point in points)
        {
            minX = Math.Min(minX, point.X);
            minY = Math.Min(minY, point.Y);
            maxX = Math.Max(maxX, point.X);
            maxY = Math.Max(maxY, point.Y);
        }
        return new Rect(minX, minY, maxX - minX, maxY - minY);
    }
}

public static class TransformationOverlayModePolicy
{
    public static bool ShowGlobalHandles(bool isPathNodeEditing) => !isPathNodeEditing;
}
