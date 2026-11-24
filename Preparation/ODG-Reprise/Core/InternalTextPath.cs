// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json.Serialization;

namespace OpenDarkLivery.Candidate.Core;

public enum TextPathSegmentKind { Line, Cubic, EllipticArc }

// Positional records round-trip coordinates without mutable geometry or document IDs.
public readonly record struct TextPathCoordinate(double X, double Y)
{
    public static implicit operator Point(TextPathCoordinate p) => new(p.X, p.Y);
    public static implicit operator TextPathCoordinate(Point p) => new(p.X, p.Y);
    [JsonIgnore] public bool IsFinite => double.IsFinite(X) && double.IsFinite(Y);
}

/// <summary>Line endpoints; cubic endpoints/controls; or ellipse centre and axis
/// vectors with an angular interval. All coordinates are documentary millimetres.</summary>
public sealed record TextPathSegment(TextPathSegmentKind Kind, TextPathCoordinate A,
    TextPathCoordinate B, TextPathCoordinate C = default, TextPathCoordinate D = default,
    double StartAngle = 0, double SweepAngle = 0)
{
    [JsonIgnore] public bool IsValid => Enum.IsDefined(Kind) && A.IsFinite && B.IsFinite && C.IsFinite && D.IsFinite &&
        double.IsFinite(StartAngle) && double.IsFinite(SweepAngle);

    internal Point At(double t) => Kind switch
    {
        TextPathSegmentKind.Line => TextPathGeometry.Add(A, TextPathGeometry.Mul(TextPathGeometry.Sub(B, A), t)),
        TextPathSegmentKind.Cubic => CubicBezierGeometry.Evaluate(A, B, C, D, t),
        _ => TextPathGeometry.Add(A, TextPathGeometry.Add(TextPathGeometry.Mul(B, Math.Cos(StartAngle + SweepAngle * t)),
            TextPathGeometry.Mul(C, Math.Sin(StartAngle + SweepAngle * t))))
    };
    internal Point Derivative(double t) => Kind switch
    {
        TextPathSegmentKind.Line => TextPathGeometry.Sub(B, A),
        TextPathSegmentKind.Cubic => TextPathGeometry.Mul(TextPathGeometry.Add(TextPathGeometry.Add(
            TextPathGeometry.Mul(TextPathGeometry.Sub(B, A), (1 - t) * (1 - t)),
            TextPathGeometry.Mul(TextPathGeometry.Sub(C, B), 2 * t * (1 - t))),
            TextPathGeometry.Mul(TextPathGeometry.Sub(D, C), t * t)), 3),
        _ => TextPathGeometry.Mul(TextPathGeometry.Add(TextPathGeometry.Mul(B, -Math.Sin(StartAngle + SweepAngle * t)),
            TextPathGeometry.Mul(C, Math.Cos(StartAngle + SweepAngle * t))), SweepAngle)
    };

    internal TextPathSegment Transform(DocumentAffine matrix)
    {
        Point Vector(Point p)=>new(matrix.A*p.X+matrix.C*p.Y,matrix.B*p.X+matrix.D*p.Y);
        return Kind==TextPathSegmentKind.EllipticArc
            ? this with { A=matrix.Apply(A),B=Vector(B),C=Vector(C) }
            : this with { A=matrix.Apply(A),B=matrix.Apply(B),C=matrix.Apply(C),D=matrix.Apply(D) };
    }
    internal TextPathSegment Transform(Point origin, Point position, double angle)
    {
        Point Vector(Point p) => ReflectionGeometry.RotateVector(p, angle);
        Point Position(Point p) => TextPathGeometry.Add(position, Vector(TextPathGeometry.Sub(p, origin)));
        return Kind == TextPathSegmentKind.EllipticArc
            ? this with { A = Position(A), B = Vector(B), C = Vector(C) }
            : this with { A = Position(A), B = Position(B), C = Position(C), D = Position(D) };
    }
}

/// <summary>Autonomous, immutable contour captured before removing an external
/// support. There is no document identity or external reference in this state.
/// The reference frame lets the detached text move/rotate without changing the
/// captured contour when its content or typographic metrics change.</summary>
public sealed record InternalTextPath(ImmutableArray<TextPathSegment> Segments, bool IsClosed,
    TextPathCoordinate Origin, double RotationDegrees)
{
    [JsonIgnore] public bool IsValid => !Segments.IsDefaultOrEmpty && Segments.Length <= GeometryConstants.MaxPoints &&
        Segments.All(s => s is { IsValid: true }) && Origin.IsFinite && double.IsFinite(RotationDegrees);

    public InternalTextPath DeepCopy() => this with { Segments = Segments.Select(s => s with { }).ToImmutableArray() };
    public bool Equals(InternalTextPath? other) => other != null && IsClosed == other.IsClosed &&
        Origin == other.Origin && RotationDegrees == other.RotationDegrees &&
        !Segments.IsDefault && !other.Segments.IsDefault && Segments.SequenceEqual(other.Segments);
    public override int GetHashCode()
    {
        var hash = new HashCode(); hash.Add(IsClosed); hash.Add(Origin); hash.Add(RotationDegrees);
        if (!Segments.IsDefault) foreach (var segment in Segments) hash.Add(segment);
        return hash.ToHashCode();
    }
    internal TextPathGeometry Resolve(ITextShape text) => TextPathGeometry.FromSegments(
        text.PositionX == Origin.X && text.PositionY == Origin.Y && text.RotationDegrees == RotationDegrees
            ? Segments : Segments.Select(s => s.Transform(Origin, new Point(text.PositionX, text.PositionY),
                text.RotationDegrees - RotationDegrees)), IsClosed);
}
