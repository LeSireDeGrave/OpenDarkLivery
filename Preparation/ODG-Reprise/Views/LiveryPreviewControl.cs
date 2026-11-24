// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using Point = Avalonia.Point;
using Vector = Avalonia.Vector;

namespace OpenDarkLivery.Candidate.Views;

internal sealed class LiveryPreviewControl(LiveryObjMesh mesh, LiveryZone[] zones) : Control, IDisposable
{
    private LiveryCamera _camera = new(.65f, -.21f, 3.1f, Vector2.Zero);
    private LiveryPreviewMode _mode;
    private byte[]? _texture;
    private int _textureWidth, _textureHeight;
    private Vector4? _selection;
    private volatile bool _disposed;
    private bool _running, _queued;
    private CancellationTokenSource? _render;
    private WriteableBitmap? _bitmap;
    private LiveryFrame? _frame;
    private Point? _pressed;
    private Point _last;
    private bool _pan, _moved;
    internal event Action<Vector2, string, int>? Picked;
    internal event Action<string>? RenderError;

    internal void SetTexture(byte[] texture, int width, int height)
    {
        _texture = texture;
        _textureWidth = width;
        _textureHeight = height;
        QueueRender();
    }

    internal void ClearTexture()
    {
        _texture = null;
        QueueRender();
    }

    internal void SetMode(LiveryPreviewMode mode) { _mode = mode; QueueRender(); }
    internal void SetSelection(Vector4? bounds)
    {
        if (_selection == bounds) return;
        _selection = bounds;
        QueueRender();
    }
    internal void SetView(float yaw, float pitch)
    {
        _camera = new(yaw, pitch, 3.1f, Vector2.Zero);
        QueueRender();
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        QueueRender(finalSize);
        return finalSize;
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var destination = new Rect(Bounds.Size);
        context.FillRectangle(Brushes.DarkSlateGray, destination);
        if (_bitmap != null) context.DrawImage(_bitmap, destination);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        var pointer = e.GetCurrentPoint(this);
        if (!pointer.Properties.IsLeftButtonPressed && !pointer.Properties.IsRightButtonPressed) return;
        _pressed = _last = pointer.Position;
        _moved = false;
        _pan = pointer.Properties.IsRightButtonPressed;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (_pressed is not { } start) return;
        var at = e.GetPosition(this);
        if (!_moved && Math.Max(Math.Abs(at.X - start.X), Math.Abs(at.Y - start.Y)) < 3) return;
        _moved = true;
        var delta = at - _last;
        _last = at;
        _camera = _pan
            ? _camera with { Pan = Vector2.Clamp(_camera.Pan + new Vector2((float)(delta.X / Math.Max(1, Bounds.Width)),
                (float)(delta.Y / Math.Max(1, Bounds.Height))), new(-2), new(2)) }
            : _camera with { Yaw = MathF.IEEERemainder(_camera.Yaw + (float)delta.X * .009f, MathF.Tau),
                Pitch = Math.Clamp(_camera.Pitch + (float)delta.Y * .009f, -1.57f, 1.57f) };
        QueueRender();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (_pressed == null) return;
        if (!_pan && !_moved && _frame is { } frame && Bounds.Width > 0 && Bounds.Height > 0)
        {
            var point = e.GetPosition(this);
            var x = (int)(point.X * frame.Width / Bounds.Width);
            var y = (int)(point.Y * frame.Height / Bounds.Height);
            if (x >= 0 && y >= 0 && x < frame.Width && y < frame.Height)
            {
                var at = y * frame.Width + x;
                var face = frame.FaceIndices[at];
                if (face >= 0) Picked?.Invoke(frame.Uvs[at], mesh.Faces[face].Surface, mesh.Islands[face]);
            }
        }
        _pressed = null;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) => _pressed = null;

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        _camera = _camera with { Distance = Math.Clamp(_camera.Distance * MathF.Pow(.88f, (float)e.Delta.Y), 1.25f, 15f) };
        QueueRender();
        e.Handled = true;
    }

    private async void QueueRender(Size? newSize = null)
    {
        if (_disposed) return;
        var size = newSize ?? Bounds.Size;
        if (size.Width < 2 || size.Height < 2) return;
        if (_running)
        {
            _queued = true;
            _render?.Cancel();
            return;
        }
        _running = true;
        try
        {
            do
            {
                _queued = false;
                if (_disposed) break;
                var scale = Math.Min(1, 800 / Math.Max(size.Width, size.Height));
                var width = Math.Max(2, (int)(size.Width * scale));
                var height = Math.Max(2, (int)(size.Height * scale));
                var camera = _camera;
                var mode = _mode;
                var texture = _texture;
                var tw = _textureWidth;
                var th = _textureHeight;
                var selection = _selection;
                using var render = new CancellationTokenSource();
                _render = render;
                try
                {
                    var frame = await Task.Run(() => LiveryPreviewRenderer.Render(mesh, texture, tw, th, zones,
                        camera, mode, width, height, render.Token, selection));
                    if (!_disposed && !render.IsCancellationRequested) Present(frame);
                }
                catch (OperationCanceledException) when (render.IsCancellationRequested) { }
                catch (Exception ex) { if (!_disposed) RenderError?.Invoke(ex.Message); }
                finally { _render = null; }
                size = Bounds.Size;
            } while (_queued && size.Width >= 2 && size.Height >= 2);
        }
        finally { _running = false; }
    }

    private void Present(LiveryFrame frame)
    {
        var size = new PixelSize(frame.Width, frame.Height);
        if (_bitmap == null || _bitmap.PixelSize != size)
        {
            _bitmap?.Dispose();
            _bitmap = new(size, new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        }
        using (var locked = _bitmap.Lock())
            for (var row = 0; row < frame.Height; row++)
                Marshal.Copy(frame.Pixels, row * frame.Width, locked.Address + row * locked.RowBytes, frame.Width);
        _frame = frame;
        InvalidateVisual();
    }

    public void Dispose()
    {
        _disposed = true;
        _render?.Cancel();
        _bitmap?.Dispose();
        _bitmap = null;
    }
}
