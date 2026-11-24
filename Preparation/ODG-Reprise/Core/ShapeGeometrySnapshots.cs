// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

// Internal history data only: neither serialization nor inverse geometry operations.
internal abstract record ShapeParameters;
internal sealed record ShapeTransformState(double Rotation, Point? Pivot, ReflectionState Reflection,
    double InitialWidth, double InitialHeight)
{ public DocumentAffine Affine { get; init; } = DocumentAffine.Identity; }
internal sealed record ShapeGeometrySnapshot(Point[] Points, ShapeTransformState Transform, ShapeParameters? Parameters)
{
    public bool StateEquals(ShapeGeometrySnapshot other) => Transform == other.Transform &&
        Equals(Parameters, other.Parameters) && Points.SequenceEqual(other.Points);
}

internal abstract partial class ShapeBase
{
    internal ShapeTransformState CaptureTransformState() => new(_rotationDegrees, _customRotationPivot,
        Reflection, _initialWidth, _initialHeight) { Affine = DocumentTransform };
    internal bool MatchesTransformState(ShapeTransformState state) =>
        state.Rotation.Equals(_rotationDegrees) && Nullable.Equals(state.Pivot, _customRotationPivot) &&
        state.Reflection == Reflection && state.InitialWidth.Equals(_initialWidth) &&
        state.InitialHeight.Equals(_initialHeight) && state.Affine == DocumentTransform;
    internal void RestoreTransformState(ShapeTransformState state)
    {
        DocumentTransform = state.Affine; _rotationDegrees = state.Rotation; _customRotationPivot = state.Pivot;
        Reflection = state.Reflection; _initialWidth = state.InitialWidth; _initialHeight = state.InitialHeight;
    }
    internal ShapeGeometrySnapshot CaptureGeometrySnapshot() => new(Points.ToArray(), CaptureTransformState(), CaptureParameters());
    internal void RestoreGeometrySnapshot(ShapeGeometrySnapshot state)
    {
        RestoreTransformState(state.Transform);
        RestoreParameters(state.Parameters);
        Points.Clear(); Points.AddRange(state.Points);
    }
    internal virtual ShapeParameters? CaptureParameters() => null;
    internal virtual void RestoreParameters(ShapeParameters? state) { }
}

internal sealed partial class RectangleShape
{
    private sealed record Parameters(double Radius) : ShapeParameters;
    internal override ShapeParameters CaptureParameters() => new Parameters(_cornerRadius);
    internal override void RestoreParameters(ShapeParameters? state) => _cornerRadius = ((Parameters)state!).Radius;
}

internal sealed partial class TriangleShape
{
    private sealed record Parameters(Point Center, double Width, double Height, double Rotation,
        TriangleKind Kind, double Radius) : ShapeParameters;
    internal override ShapeParameters CaptureParameters() => new Parameters(_center, _width, _height, _rotationDegrees, _kind, _cornerRadius);
    internal override void RestoreParameters(ShapeParameters? state)
    {
        var p = (Parameters)state!;
        _center = p.Center; _width = p.Width; _height = p.Height; _rotationDegrees = p.Rotation;
        _kind = p.Kind; _cornerRadius = p.Radius;
    }
}

internal sealed partial class DiamondShape
{
    private sealed record Parameters(Point Center, double Width, double Height, double Rotation, double Radius) : ShapeParameters;
    internal override ShapeParameters CaptureParameters() => new Parameters(_center, _width, _height, _rotation, _cornerRadius);
    internal override void RestoreParameters(ShapeParameters? state)
    {
        var p = (Parameters)state!;
        _center = p.Center; _width = p.Width; _height = p.Height; _rotation = p.Rotation; _cornerRadius = p.Radius;
    }
}

internal sealed partial class RegularPolygonShape
{
    private sealed record Parameters(Point Center, double Width, double Height, double Rotation, int Sides, double Radius) : ShapeParameters;
    internal override ShapeParameters CaptureParameters() => new Parameters(_center, _outerWidth, _outerHeight, _rotationDegrees, _sideCount, _cornerRadius);
    internal override void RestoreParameters(ShapeParameters? state)
    {
        var p = (Parameters)state!;
        _center = p.Center; _outerWidth = p.Width; _outerHeight = p.Height; _rotationDegrees = p.Rotation;
        _sideCount = p.Sides; _cornerRadius = p.Radius;
    }
}

internal sealed partial class StarShape
{
    private sealed record Parameters(Point Center, double Width, double Height, double Rotation, int Count,
        double InnerRatio, double OuterRadius, double InnerRadius) : ShapeParameters;
    internal override ShapeParameters CaptureParameters() => new Parameters(_center, _outerWidth, _outerHeight,
        _rotationDegrees, _pointCount, _innerRadiusRatio, _outerCornerRadius, _innerCornerRadius);
    internal override void RestoreParameters(ShapeParameters? state)
    {
        var p = (Parameters)state!;
        _center = p.Center; _outerWidth = p.Width; _outerHeight = p.Height; _rotationDegrees = p.Rotation;
        _pointCount = p.Count; _innerRadiusRatio = p.InnerRatio; _outerCornerRadius = p.OuterRadius; _innerCornerRadius = p.InnerRadius;
    }
}

internal sealed partial class SpiralShape
{
    private sealed record Parameters(Point Center, double Rotation, double Start, double End, double Turns,
        SpiralDirection Direction, double InitialStart, double InitialEnd, double InitialTurns, SpiralDirection InitialDirection) : ShapeParameters;
    internal override ShapeParameters CaptureParameters() => new Parameters(_center, _rotationDegrees, _startRadius, _endRadius,
        _turns, _direction, _initialStartRadius, _initialEndRadius, _initialTurns, _initialDirection);
    internal override void RestoreParameters(ShapeParameters? state)
    {
        var p = (Parameters)state!;
        _center = p.Center; _rotationDegrees = p.Rotation; _startRadius = p.Start; _endRadius = p.End;
        _turns = p.Turns; _direction = p.Direction; _initialStartRadius = p.InitialStart; _initialEndRadius = p.InitialEnd;
        _initialTurns = p.InitialTurns; _initialDirection = p.InitialDirection;
    }
}

internal sealed partial class EllipseShape
{
    private sealed record Parameters(Point Center, double Width, double Height, double Rotation) : ShapeParameters;
    internal override ShapeParameters CaptureParameters() => new Parameters(_center, _width, _height, _rotationDegrees);
    internal override void RestoreParameters(ShapeParameters? state)
    {
        var p = (Parameters)state!;
        _center = p.Center; _width = p.Width; _height = p.Height; _rotationDegrees = p.Rotation;
    }
}
