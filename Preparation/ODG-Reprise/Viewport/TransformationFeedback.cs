// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Globalization;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Viewport;

public enum TransformationFeedbackKind { Rotation, Resize, Segment, PathStatus, Radius, Scale, ControlPoint, Angle, Shear }

public readonly record struct TransformationFeedback(
    TransformationFeedbackKind Kind,
    Point AnchorWorld,
    double PrimaryValue,
    double SecondaryValue = 0,
    bool IsSnapped = false,
    Point? ReferenceWorld = null,
    Point? TargetWorld = null,
    double SnapStepDegrees = 0,
    bool ShowLength = false,
    string? Detail = null)
{
    public bool IsAngular => Kind is TransformationFeedbackKind.Angle or TransformationFeedbackKind.Rotation or TransformationFeedbackKind.Segment;
    public static TransformationFeedback Angle(Point anchor, Point target, double angle, bool snapped, double step = 0)
    {
        var length = anchor.DistanceTo(target);
        var radians = angle * Math.PI / 180;
        var ray = new Point(anchor.X + length * Math.Cos(radians), anchor.Y + length * Math.Sin(radians));
        return new(TransformationFeedbackKind.Angle, target, RotationSnap.SignedAngle(angle), length, snapped, anchor, ray, step);
    }
    public static TransformationFeedback Direction(Point anchor, Point target, bool snapped, double step = 0) =>
        Angle(anchor, target, Math.Atan2(target.Y - anchor.Y, target.X - anchor.X) * 180 / Math.PI, snapped, step)
            with { ShowLength = true, TargetWorld = target };
    public static TransformationFeedback Rotation(Point anchor, double angle, bool snapped) =>
        new(TransformationFeedbackKind.Rotation, anchor, Normalize(angle), 0, snapped);

    public static TransformationFeedback RotationDelta(Point anchor, double delta, bool snapped) =>
        new(TransformationFeedbackKind.Rotation, anchor, delta, 0, snapped);

    public static TransformationFeedback Resize(Point anchor, double width, double height) =>
        new(TransformationFeedbackKind.Resize, anchor, width, height);

    public static TransformationFeedback Segment(Point anchor, double length, double angle) =>
        new(TransformationFeedbackKind.Segment, anchor, length, angle);

    public static TransformationFeedback ClosePath(Point anchor) =>
        new(TransformationFeedbackKind.PathStatus, anchor, 0);
    public static TransformationFeedback Radius(Point anchor, double radius) =>
        new(TransformationFeedbackKind.Radius, anchor, radius, (double)CornerProfile.Rounded);
    public static TransformationFeedback Corner(Point anchor, CornerProfile profile, double radius) =>
        new(TransformationFeedbackKind.Radius, anchor, radius, (double)profile);
    public static TransformationFeedback Scale(Point anchor, double factor) =>
        new(TransformationFeedbackKind.Scale, anchor, factor);
    public static TransformationFeedback ControlPoint(Point point) =>
        new(TransformationFeedbackKind.ControlPoint, point, point.X, point.Y);

    public string Text => Format(CultureInfo.CurrentCulture) + (string.IsNullOrEmpty(Detail) ? "" : "\n" + Detail);

    public string Format(CultureInfo culture) => Kind == TransformationFeedbackKind.Shear
        ? $"Inclinaison {(SecondaryValue == 0 ? "X" : "Y")} : {PrimaryValue.ToString("+0.0;-0.0;0.0", culture)}°"
        : Kind == TransformationFeedbackKind.Angle
        ? $"{PrimaryValue.ToString("+0.0;-0.0;0.0", culture)}°" +
            (ShowLength ? $" · {SecondaryValue.ToString("0.0", culture)} mm" : "") + (IsSnapped ? " · snap" : "")
        : Kind == TransformationFeedbackKind.Rotation
        ? IsSnapped
            ? $"↻ {PrimaryValue.ToString("0.#", culture)}° · pas 15°"
            : $"↻ {PrimaryValue.ToString("0.#", culture)}°"
        : Kind == TransformationFeedbackKind.Resize
            ? $"{PrimaryValue.ToString("0.0", culture)} × " +
              $"{SecondaryValue.ToString("0.0", culture)} mm"
            : Kind == TransformationFeedbackKind.Segment
                ? $"{PrimaryValue.ToString("0.0", culture)} mm   " +
                  $"{SecondaryValue.ToString("0.0", culture)}°"
                : Kind == TransformationFeedbackKind.PathStatus ? "Fermer le tracé"
                : Kind == TransformationFeedbackKind.Radius
                    ? ((CornerProfile)(int)SecondaryValue) switch
                    {
                        CornerProfile.Sharp => "Angle vif",
                        CornerProfile.InvertedRounded => $"Creux : {PrimaryValue.ToString("0.00", culture)} mm",
                        _ => $"Arrondi : {PrimaryValue.ToString("0.00", culture)} mm"
                    }
                    : Kind == TransformationFeedbackKind.ControlPoint
                        ? $"X : {PrimaryValue.ToString("0.000", culture)} mm   " +
                          $"Y : {SecondaryValue.ToString("0.000", culture)} mm"
                        : $"Échelle : {(PrimaryValue * 100).ToString("0", culture)} %";

    private static double Normalize(double angle)
    {
        var normalized = angle % 360;
        return normalized < 0 ? normalized + 360 : normalized;
    }
}

public static class RotationSnap
{
    public const double StepDegrees = 15;

    public static double SignedAngle(double angle)
    {
        var value = ShortestDelta(0, angle);
        return value == -180 ? 180 : value == 0 ? 0 : value;
    }

    // A tolerance in degrees is invariant under zoom, DPI and radius. No world
    // distance is involved. Explicit Shift retains the existing forced increment.
    public static (double Angle, bool Snapped) Resolve(double angle, bool shift, LineAngularConstraintPreferences preferences)
    {
        if (!preferences.IsEnabled) return (angle, false);
        var step = shift ? preferences.ShiftIncrementDegrees : preferences.IncrementDegrees;
        var nearest = SnapAngle(SignedAngle(angle), step);
        var delta = ShortestDelta(angle, nearest);
        return shift || Math.Abs(delta) <= preferences.CardinalToleranceDegrees
            ? (angle + delta, true) : (angle, false);
    }

    public static double SnapAngle(double angle, double step = StepDegrees)
    {
        if (!double.IsFinite(angle) || !double.IsFinite(step) || step <= 0)
            throw new ArgumentOutOfRangeException(nameof(step));
        return Math.Round(angle / step, MidpointRounding.AwayFromZero) * step;
    }

    public static double ShortestDelta(double fromDegrees, double toDegrees)
    {
        var delta = (toDegrees - fromDegrees) % 360;
        if (delta > 180) delta -= 360;
        if (delta < -180) delta += 360;
        return delta;
    }
}

public sealed class TransformationFeedbackState
{
    public TransformationFeedback? Current { get; private set; }
    public void Update(TransformationFeedback feedback) => Current = feedback;
    public void Clear() => Current = null;
}

public static class TransformationFeedbackLayout
{
    public static Avalonia.Point ScreenAnchor(TransformationFeedback feedback, ViewportState viewport) =>
        viewport.WorldToScreen(new Avalonia.Point(feedback.AnchorWorld.X, feedback.AnchorWorld.Y));
}
