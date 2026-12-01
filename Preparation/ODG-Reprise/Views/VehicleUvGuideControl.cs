// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate.Views;

internal sealed class VehicleUvGuideControl : Control, IDisposable
{
    private Bitmap? _bitmap;
    private IReadOnlyList<VehicleUvPoint> _points = [];
    private double _zoom = 1;
    private Vector _offset;
    private Point? _pan;
    internal event Action<VehicleUvPoint, double>? Picked;

    internal void Present(Bitmap image, IReadOnlyList<VehicleUvPoint> points)
    {
        _bitmap?.Dispose();
        _bitmap = image;
        _points = points;
        InvalidateVisual();
    }

    internal void Mark(IReadOnlyList<VehicleUvPoint> points)
    {
        _points = points;
        InvalidateVisual();
    }

    internal void Frame()
    {
        _zoom = 1;
        _offset = default;
        InvalidateVisual();
    }

    private Rect Display
    {
        get
        {
            if (_bitmap == null) return default;
            var size = _bitmap.Size;
            var scale = Math.Min(Bounds.Width / size.Width, Bounds.Height / size.Height) * _zoom;
            var width = scale * size.Width;
            var height = scale * size.Height;
            return new((Bounds.Width - width) / 2 + _offset.X, (Bounds.Height - height) / 2 + _offset.Y, width, height);
        }
    }

    public override void Render(DrawingContext context)
    {
        var viewport = new Rect(Bounds.Size);
        using var clip = context.PushClip(viewport);
        context.FillRectangle(Brushes.DimGray, viewport);
        if (_bitmap == null) return;
        var display = Display;
        context.DrawImage(_bitmap, new Rect(_bitmap.Size), display);
        for (var index = 0; index < _points.Count; index++)
        {
            var point = _points[index];
            var center = new Point(display.X + point.X * display.Width, display.Y + point.Y * display.Height);
            context.DrawEllipse(Brushes.Black, new Pen(index < 3 ? Brushes.Gold : Brushes.Cyan, 2), center, 5, 5);
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        var position = e.GetPosition(this);
        var buttons = e.GetCurrentPoint(this).Properties;
        if (buttons.IsRightButtonPressed)
        {
            _pan = position;
            e.Pointer.Capture(this);
            e.Handled = true;
        }
        else if (buttons.IsLeftButtonPressed && Display is { Width: > 0, Height: > 0 } display && display.Contains(position))
        {
            Picked?.Invoke(new((position.X - display.X) / display.Width, (position.Y - display.Y) / display.Height),
                10 / Math.Min(display.Width, display.Height));
            e.Handled = true;
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (_pan is not { } last) return;
        var position = e.GetPosition(this);
        _offset += position - last;
        _pan = position;
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (_pan == null) return;
        _pan = null;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) => _pan = null;

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        if (_bitmap == null) return;
        var position = e.GetPosition(this);
        var before = Display;
        var zoom = _zoom * Math.Pow(1.2, e.Delta.Y);
        if (zoom < 1) { Frame(); e.Handled = true; return; }
        // Stop when one source pixel is already larger than the viewport.
        if (before.Width / _bitmap.PixelSize.Width < Bounds.Width || zoom <= _zoom)
        {
            _zoom = zoom;
            var after = Display;
            var mapped = new Point(after.X + (position.X - before.X) * after.Width / before.Width,
                after.Y + (position.Y - before.Y) * after.Height / before.Height);
            _offset += position - mapped;
            InvalidateVisual();
        }
        e.Handled = true;
    }

    public void Dispose()
    {
        _bitmap?.Dispose();
        _bitmap = null;
    }
}
