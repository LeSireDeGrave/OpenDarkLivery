// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Viewport;

/// <summary>A gesture always projects its initial matrices through ApplyWorld.
/// Native geometry, children, paint and text never become gesture working data.</summary>
public sealed class AffineHandleInteraction
{
    private readonly IShape[] _shapes;
    private readonly DocumentAffine[] _initial;
    private readonly CloneTransform? _initialGuideClone;
    public TransformationHandleKind Handle { get; }
    public Point Pivot { get; }
    public Point Start { get; }
    public Point HandlePoint { get; }
    public bool Horizontal => Handle is TransformationHandleKind.ShearNorth or TransformationHandleKind.ShearSouth;
    public bool IsShear => IsShearHandle(Handle);
    public bool HasChanged => _initialGuideClone != null
        ? ((LinkedCloneShape)_shapes[0]).Transform != _initialGuideClone
        : _shapes.Where((s, i) => s.DocumentTransform != _initial[i]).Any();
    public double AppliedDegrees { get; private set; }
    public Point Actual { get; private set; }
    public bool IsSnapped { get; private set; }
    public bool IsZeroSnapped { get; private set; }
    public Point? ZeroPoint { get; }
    private readonly DocumentAffine? _zeroDelta;
    public static bool IsShearHandle(TransformationHandleKind h) => h is TransformationHandleKind.ShearNorth or
        TransformationHandleKind.ShearSouth or TransformationHandleKind.ShearWest or TransformationHandleKind.ShearEast;
    public static bool IsRotationHandle(TransformationHandleKind h) => h is TransformationHandleKind.RotateNorthWest or
        TransformationHandleKind.RotateNorthEast or TransformationHandleKind.RotateSouthEast or TransformationHandleKind.RotateSouthWest;

    public AffineHandleInteraction(IReadOnlyList<IShape> shapes, TransformationHandleKind handle, Point pointer, Point handlePoint, Point pivot)
    {
        _shapes = shapes.ToArray(); _initial = _shapes.Select(s => s.DocumentTransform).ToArray();
        if (IsRotationHandle(handle) && _shapes is [LinkedCloneShape { IsGuideClone: true } clone])
            _initialGuideClone = clone.Transform;
        Handle = handle; Start = pointer; HandlePoint = handlePoint; Pivot = pivot; Actual = handlePoint;
        if (IsShear && Math.Abs(Horizontal ? handlePoint.Y - pivot.Y : handlePoint.X - pivot.X) < 1e-9)
            throw new ArgumentException("La poignée est sur l'axe du pivot ; déplacez le pivot ou utilisez la poignée opposée.");
        if (IsShear)
        {
            var matrices = _shapes.Select(AffineGeometry.EffectiveTransform).ToArray();
            var ratios = matrices.Select(m => Horizontal ? m.C / m.D : m.B / m.A).ToArray();
            if (ratios.All(r => double.IsFinite(r) && Math.Abs(r - ratios[0]) < 1e-12) &&
                Math.Abs(Math.Atan(ratios[0]) * 180 / Math.PI) <= AffineShear.MaximumDegrees)
            {
                _zeroDelta = AffineShear.ToAngle(matrices[0], Horizontal, 0, pivot);
                ZeroPoint = _zeroDelta.Value.Apply(handlePoint);
            }
        }
    }
    public Point Candidate(Point pointer) => Horizontal
        ? new(HandlePoint.X + pointer.X - Start.X, HandlePoint.Y)
        : new(HandlePoint.X, HandlePoint.Y + pointer.Y - Start.Y);

    public void Apply(Point pointer, bool shift, LineAngularConstraintPreferences angles, Func<Point, PointSnap>? resolve = null)
    {
        DocumentAffine delta;
        IsZeroSnapped = false;
        if (IsShear)
        {
            var candidate = Candidate(pointer); var snap = resolve?.Invoke(candidate) ?? new PointSnap(candidate);
            var factor = Horizontal ? (snap.Position.X - HandlePoint.X) / (HandlePoint.Y - Pivot.Y)
                : (snap.Position.Y - HandlePoint.Y) / (HandlePoint.X - Pivot.X);
            var angle = Math.Atan(factor) * 180 / Math.PI;
            var angular = RotationSnap.Resolve(angle, shift, angles);
            // A positional contact wins unless Shift explicitly requests angular increments.
            if (snap.Kind == PointSnapKind.None || shift) angle = angular.Angle;
            AppliedDegrees = Math.Clamp(angle, -AffineShear.MaximumDegrees, AffineShear.MaximumDegrees);
            IsSnapped = snap.Kind != PointSnapKind.None || angular.Snapped;
            delta = AffineShear.Delta(Horizontal, Math.Tan(AppliedDegrees * Math.PI / 180), Pivot);
            if (snap.Kind != PointSnapKind.None && ZeroPoint is { } zero && snap.Position.Equals(zero))
            {
                // Use the exact matrix ratio, without an atan/tan round trip.
                delta = _zeroDelta!.Value;
                IsZeroSnapped = IsSnapped = true;
                AppliedDegrees = 0;
            }
        }
        else
        {
            var startAngle = Math.Atan2(Start.Y - Pivot.Y, Start.X - Pivot.X) * 180 / Math.PI;
            var angle = Math.Atan2(pointer.Y - Pivot.Y, pointer.X - Pivot.X) * 180 / Math.PI;
            var resolved = RotationSnap.Resolve(RotationSnap.ShortestDelta(startAngle, angle), shift, angles);
            AppliedDegrees = resolved.Angle; IsSnapped = resolved.Snapped;
            delta = DocumentAffine.Around(Pivot, DocumentAffine.Rotation(AppliedDegrees));
        }
        if (_initialGuideClone != null)
        {
            var clone = (LinkedCloneShape)_shapes[0];
            var previousClone = clone.Transform;
            try
            {
                clone.Transform = _initialGuideClone;
                RotationGeometry.RotateAround(clone, Pivot, AppliedDegrees);
                Actual = delta.Apply(HandlePoint);
            }
            catch (ArgumentException) { clone.Transform = previousClone; throw; }
            return;
        }
        var previous = _shapes.Select(s => s.DocumentTransform).ToArray();
        try
        {
            for (var i = 0; i < _shapes.Length; i++) _shapes[i].DocumentTransform = _initial[i];
            AffineGeometry.ApplyWorld(_shapes, delta);
            Actual = delta.Apply(HandlePoint);
        }
        catch (ArgumentException)
        {
            for (var i = 0; i < _shapes.Length; i++) _shapes[i].DocumentTransform = previous[i];
            throw;
        }
    }
}
