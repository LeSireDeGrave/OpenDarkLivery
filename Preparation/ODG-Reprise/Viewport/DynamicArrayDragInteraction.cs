// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using OpenDarkLivery.Candidate.Core;
using WorldPoint = OpenDarkLivery.Candidate.Core.Point;

namespace OpenDarkLivery.Candidate.Viewport;

/// <summary>Array parameters use the existing gesture/history lifecycle and common affine engine.</summary>
internal sealed class DynamicArrayDragInteraction : ITransformationDragInteraction
{
    private readonly DynamicArrayShape _array;
    private readonly DynamicArrayParameters _initial;
    private readonly DocumentAffine _matrix, _inverse;
    private readonly WorldPoint _start;
    private readonly TransformationHandleKind _handle;
    private readonly ShapeBounds _bounds;
    private readonly bool _aspect;
    private readonly AffineHandleInteraction? _rotation;
    private double? _lastAngle;
    private double _angleDelta;
    public IShape Shape => _array;
    public bool HasChanged => _initial != _array.Parameters || _matrix != _array.DocumentTransform;
    internal DynamicArrayDragInteraction(DynamicArrayShape array, TransformationHandleKind handle, WorldPoint start, bool aspect)
    {
        _array = array; _handle = handle; _start = start; _aspect = aspect;
        _initial = array.Parameters; _matrix = array.DocumentTransform; _inverse = AffineGeometry.EffectiveTransform(array).Inverse();
        _bounds = array.GetWorldBounds();
        if (handle == TransformationHandleKind.Rotation)
            _rotation = new(new[] { (IShape)array }, TransformationHandleKind.RotateNorthEast, start, start,
                AffineShear.Pivot(new[] { (IShape)array }, null));
    }
    public void Apply(WorldPoint pointer)
    {
        if (_rotation != null) { _rotation.Apply(pointer, false, new(), p => new(p)); return; }
        if (GroupResizeInteraction.IsResizeHandle(_handle))
        {
            var target = GroupResizeInteraction.CalculateTarget(_bounds, _handle, _start, pointer, _aspect);
            var anchor = GroupResizeInteraction.OppositeAnchor(_bounds, _handle);
            var delta = DocumentAffine.Around(anchor, DocumentAffine.Scale(target.Width / _bounds.Width, target.Height / _bounds.Height));
            var previous = _array.DocumentTransform;
            try { _array.DocumentTransform = _matrix; AffineGeometry.ApplyWorld(new[] { (IShape)_array }, delta); }
            catch { _array.DocumentTransform = previous; throw; }
            return;
        }
        var local = _inverse.Apply(pointer); var start = _inverse.Apply(_start);
        var dx = local.X - start.X; var dy = local.Y - start.Y;
        if (_initial.Mode == DynamicRepeatMode.Circular)
        {
            var centre = new WorldPoint(_initial.CentreX!.Value,_initial.CentreY!.Value);
            var candidateCircle = _initial;
            if (_handle == TransformationHandleKind.RepeatCentre) candidateCircle = _initial with { CentreX = centre.X + dx, CentreY = centre.Y + dy };
            else if (_handle == TransformationHandleKind.RepeatRadius) candidateCircle = _initial with { Radius = Math.Max(0,_initial.Radius + centre.DistanceTo(local)-centre.DistanceTo(start)) };
            else if (_handle is TransformationHandleKind.RepeatAngle or TransformationHandleKind.RepeatStart)
            {
                var angle = Math.Atan2(local.Y-centre.Y,local.X-centre.X)*180/Math.PI;
                _lastAngle ??= Math.Atan2(start.Y-centre.Y,start.X-centre.X)*180/Math.PI;
                _angleDelta += RotationSnap.ShortestDelta(_lastAngle.Value,angle); _lastAngle = angle;
                candidateCircle = _handle == TransformationHandleKind.RepeatStart
                    ? _initial with { StartAngle = _initial.StartAngle + _angleDelta }
                    : _initial with { TotalAngle = Math.Clamp(_initial.TotalAngle + (_initial.Clockwise ? 1 : -1)*_angleDelta,.001,360) };
            }
            _array.SetParameters(candidateCircle); return;
        }
        var candidate = _handle switch
        {
            TransformationHandleKind.ArrayColumns => _initial with { Columns = Count(_initial.Columns, dx, _array.StepX) },
            TransformationHandleKind.ArrayRows => _initial with { Rows = Count(_initial.Rows, dy, _array.StepY) },
            TransformationHandleKind.ArrayGapX => _initial with { GapX = Math.Max(0, _initial.GapX + dx) },
            TransformationHandleKind.ArrayGapY => _initial with { GapY = Math.Max(0, _initial.GapY + dy) },
            _ => _initial
        };
        _array.SetParameters(candidate);
    }
    private static int Count(int initial, double delta, double step) => (int)Math.Clamp(Math.Round(initial + delta / Math.Max(.1, step)), 1, int.MaxValue);
    internal static TransformationOverlayLayout Layout(DynamicArrayShape array, ViewportState viewport)
    {
        var b = array.GetWorldBounds();
        var layout = TransformationOverlayLayoutCalculator.CalculateGroup(b, viewport);
        // Parameter handles are outside the resize frame; screen separation remains usable at every zoom.
        var frame = layout.Frame!.Value;
        var handles = layout.Handles.Where(h => h.Kind != TransformationHandleKind.GroupRotationPivot).ToList();
        void Add(TransformationHandleKind kind, Avalonia.Point center) => handles.Add(new(kind, center,
            new Rect(center.X - 6, center.Y - 6, 12, 12)));
        if (array.Parameters.Mode == DynamicRepeatMode.Circular)
        {
            Avalonia.Point Project(WorldPoint p) { var world = AffineGeometry.ToWorld(array,p); return viewport.WorldToScreen(new(world.X,world.Y)); }
            var centre = Project(array.CircleCentre); var radius = Project(array.CirclePosition(0));
            Add(TransformationHandleKind.RepeatCentre,centre);
            var radial = radius-centre; var radialLength = Math.Sqrt(radial.X*radial.X+radial.Y*radial.Y);
            var direction = radialLength > 0 ? radial/radialLength : new Vector(1,0);
            var source = array.SourceBounds;
            var sourceCentre = Project(new(source.CenterX,source.CenterY));
            var pad = new[] { new WorldPoint(source.MinX,source.MinY),new(source.MaxX,source.MinY),
                new(source.MaxX,source.MaxY),new(source.MinX,source.MaxY) }
                .Select(p => { var v = Project(p)-sourceCentre; return Math.Sqrt(v.X*v.X+v.Y*v.Y); }).Max() + 12;
            Add(TransformationHandleKind.RepeatRadius,radius + direction*pad);
            if (array.Parameters.Radius > 0) Add(TransformationHandleKind.RepeatStart,radius + direction*(pad+22));
            if (array.Parameters.InstanceCount > 1 && array.Parameters.Radius > 0)
            {
                var endAngle = (array.Parameters.StartAngle%360 + (array.Parameters.Clockwise ? 1 : -1)*array.Parameters.TotalAngle)*Math.PI/180;
                var end = Project(new(array.CircleCentre.X+array.Parameters.Radius*Math.Cos(endAngle),array.CircleCentre.Y+array.Parameters.Radius*Math.Sin(endAngle)));
                var v = end-centre; var length = Math.Sqrt(v.X*v.X+v.Y*v.Y);
                Add(TransformationHandleKind.RepeatAngle,end + (length > 0 ? v/length*(pad+44) : new Vector(pad+44,0)));
            }
            return layout with { Handles = handles };
        }
        Add(TransformationHandleKind.ArrayColumns, new(frame.Right + 22, frame.Center.Y));
        Add(TransformationHandleKind.ArrayRows, new(frame.Center.X, frame.Bottom + 22));
        Add(TransformationHandleKind.ArrayGapX, new(frame.Right + 22, frame.Center.Y - 24));
        Add(TransformationHandleKind.ArrayGapY, new(frame.Center.X - 24, frame.Bottom + 22));
        return layout with { Handles = handles };
    }
}
