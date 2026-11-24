// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using OpenDarkLivery.Candidate.Core;
using PathControl = Avalonia.Controls.Shapes.Path;

namespace OpenDarkLivery.Candidate.Views;

/// <summary>Transient drawing placement only; native geometry and history remain owned by the interaction.</summary>
internal sealed class RetainedAffinePreview : IDisposable
{
    private readonly Canvas _canvas;
    private readonly MatrixTransform _world = new(Matrix.Identity);
    private readonly MatrixTransform _inverse = new(Matrix.Identity);
    private readonly List<(Control Control, ITransform? Transform, RelativePoint Origin)> _placements = new();
    private readonly List<(PathControl Control, Geometry? Data, IBrush? Fill)> _paths = new();
    private ITransform? _canvasOriginal;
    private TransformGroup? _canvasTransform;

    internal RetainedAffinePreview(Canvas canvas, IReadOnlyList<Control> controls)
    {
        _canvas = canvas;
        var filled = new List<Control>();
        foreach (var control in controls)
        {
            var shape = (IShape)control.Tag!;
            if (shape.VisualStyle.Stroke.IsEnabled && control is PathControl path && path.Data is { } data)
            {
                // Transform the retained centerline, not its pen. A control/canvas
                // scale alone would change native stroke widths and dash lengths.
                var matrix = AffineGeometry.EffectiveTransform(shape);
                var geometryTransform = new TransformGroup();
                geometryTransform.Children.Add(new MatrixTransform(ToMatrix(matrix)));
                geometryTransform.Children.Add(_world);
                geometryTransform.Children.Add(new MatrixTransform(ToMatrix(matrix.Inverse())));
                _paths.Add((path, data, path.Fill));
                var geometry = new GeometryGroup { Transform = geometryTransform,
                    FillRule = data is GeometryGroup g ? g.FillRule : data is PathGeometry p ? p.FillRule : FillRule.NonZero };
                geometry.Children.Add(data); path.Data = geometry;
                if (shape.VisualStyle.FillGradient is { } paint)
                    path.Fill = GradientBrushFactory.CreateTransformed(paint, geometryTransform);
            }
            else filled.Add(control);
        }
        // Same smaller-side strategy as 006B. No reparenting, raster, Z changes
        // or per-leaf update in the ordinary filled-vector case.
        var moving = filled.ToHashSet();
        var stationary = canvas.Children.Where(c => !moving.Contains(c)).ToArray();
        if (stationary.Length < filled.Count)
        {
            _canvasOriginal = canvas.RenderTransform;
            _canvasTransform = new TransformGroup();
            _canvasTransform.Children.Add(_world);
            _canvasTransform.Children.Add(new MatrixTransform(_canvasOriginal?.Value ?? Matrix.Identity));
            canvas.RenderTransform = _canvasTransform;
            foreach (var c in stationary) Append(c, _inverse);
        }
        else foreach (var c in filled) Append(c, _world);
    }

    private void Append(Control control, Transform transform)
    {
        _placements.Add((control, control.RenderTransform, control.RenderTransformOrigin));
        DocumentAffineRendering.AppendWorldTransform(control, transform);
    }

    internal void Update(DocumentAffine delta)
    {
        _world.Matrix = ToMatrix(delta);
        if (_canvasTransform != null) _inverse.Matrix = ToMatrix(delta.Inverse());
        InteractionPerformance.Count("ResizePreview.RetainedFrames");
    }

    internal void RefreshViewport()
    {
        if (_canvasTransform == null || ReferenceEquals(_canvas.RenderTransform, _canvasTransform)) return;
        _canvasOriginal = _canvas.RenderTransform;
        _canvasTransform.Children[1] = new MatrixTransform(_canvasOriginal?.Value ?? Matrix.Identity);
        _canvas.RenderTransform = _canvasTransform;
    }

    public void Dispose()
    {
        foreach (var p in _placements) { p.Control.RenderTransform = p.Transform; p.Control.RenderTransformOrigin = p.Origin; }
        foreach (var p in _paths) { p.Control.Data = p.Data; p.Control.Fill = p.Fill; }
        if (_canvasTransform != null && ReferenceEquals(_canvas.RenderTransform, _canvasTransform)) _canvas.RenderTransform = _canvasOriginal;
        _placements.Clear(); _paths.Clear(); _canvasTransform = null;
    }

    private static Matrix ToMatrix(DocumentAffine m) => new(m.A, m.B, m.C, m.D, m.E, m.F);
}
