// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Globalization;
using System.Linq;
using OpenDarkLivery.Candidate.Core;
using Point = OpenDarkLivery.Candidate.Core.Point;

namespace OpenDarkLivery.Candidate.Viewport;

public enum MeasurementAxis { Free, Horizontal, Vertical }
public readonly record struct PointMeasurement(PointSnap Start, PointSnap End)
{
    public double DeltaX => End.Position.X - Start.Position.X;
    public double DeltaY => End.Position.Y - Start.Position.Y;
    public double Distance => Math.Sqrt(DeltaX * DeltaX + DeltaY * DeltaY);
    // ODG world Y increases downwards, consistently with existing rotation/line angles.
    public double Angle => Distance == 0 ? 0 : (Math.Atan2(DeltaY, DeltaX) * 180 / Math.PI + 360) % 360;
    public string Compact(CultureInfo culture) => Distance.ToString("N2", culture) + " mm";
    public string Details(CultureInfo culture) => $"Distance : {Compact(culture)}\nΔX : {DeltaX.ToString("N2", culture)} mm\nΔY : {DeltaY.ToString("N2", culture)} mm\nAngle : {Angle.ToString("N2", culture)}°";
}

/// <summary>Viewport-only two-click interaction. No document or history reference; future documentary
/// dimensions must explicitly consume the immutable value, never persist this session.</summary>
public sealed class MeasurementSession
{
    public bool IsActive { get; private set; }
    public PointSnap? Start { get; private set; }
    public PointSnap? Hover { get; private set; }
    public PointMeasurement? LastCompleted { get; private set; }
    public PointMeasurement? Preview => Start is { } start && Hover is { } end ? new(start, end) : null;
    public MeasurementAxis Axis { get; private set; }
    public void Activate() { Clear(); IsActive = true; }
    public void Clear() { IsActive = false; Start = null; Hover = null; LastCompleted = null; Axis = MeasurementAxis.Free; }
    public void Click()
    {
        if (!IsActive || Hover is not { } point) return;
        if (Start is not { } start) { Start = point; Axis = MeasurementAxis.Free; }
        else { LastCompleted = new(start, point); Start = null; Axis = MeasurementAxis.Free; }
    }
    public void Move(Point raw, double pixelsPerMm, bool shift, bool autoAlign,
        Func<Point, Func<Point, bool>?, PointSnap> snap)
    {
        if (!IsActive) return;
        if (!double.IsFinite(pixelsPerMm) || pixelsPerMm <= 0) throw new ArgumentOutOfRangeException(nameof(pixelsPerMm));
        Axis = MeasurementAxis.Free;
        if (Start is not { } start) { Hover = snap(raw, null); return; }
        var dx = raw.X - start.Position.X; var dy = raw.Y - start.Position.Y;
        if (shift) Axis = Math.Abs(dx) >= Math.Abs(dy) ? MeasurementAxis.Horizontal : MeasurementAxis.Vertical;
        else if (autoAlign)
        {
            var guides = AlignmentGuideDetector.Detect(raw, new[] { new AlignmentAnchor(Guid.Empty, start.Position) }, pixelsPerMm);
            if (guides.Count > 0) Axis = guides.OrderBy(g => g.Line.Axis == SmartGuideAxis.Horizontal ? Math.Abs(dy) : Math.Abs(dx)).First().Line.Axis
                == SmartGuideAxis.Horizontal ? MeasurementAxis.Horizontal : MeasurementAxis.Vertical;
        }
        var constrained = Axis switch { MeasurementAxis.Horizontal => new Point(raw.X, start.Position.Y),
            MeasurementAxis.Vertical => new Point(start.Position.X, raw.Y), _ => raw };
        bool Compatible(Point p) => Axis == MeasurementAxis.Free ||
            (Axis == MeasurementAxis.Horizontal ? Math.Abs(p.Y - start.Position.Y) : Math.Abs(p.X - start.Position.X)) <= 1e-9;
        var hit = snap(constrained, Compatible);
        Hover = Axis switch { MeasurementAxis.Horizontal => hit with { Position = new(hit.Position.X, start.Position.Y) },
            MeasurementAxis.Vertical => hit with { Position = new(start.Position.X, hit.Position.Y) }, _ => hit };
    }
}
