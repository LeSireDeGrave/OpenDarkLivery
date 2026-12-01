// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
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
using Avalonia.Threading;
using SkiaSharp;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using Point = Avalonia.Point;
using Vector = Avalonia.Vector;

namespace OpenDarkLivery.Candidate.Views;

internal sealed partial class LiveryPreviewControl(LiveryObjMesh mesh, LiveryZone[] zones, bool showroom = false) : Control, IDisposable
{
    private LiveryCamera _camera = new((mesh.Source?.IsGltf == true ? MathF.PI : 0) + .65f,
        mesh.Source == null ? -.21f : -.32f, mesh.Source == null ? 3.1f : 2.05f, Vector2.Zero);
    private LiveryPreviewMode _mode;
    private ShowroomScene? _scene;
    private StudioAtlasTexture[]? _otherAtlases;
    private DispatcherTimer? _turntable;
    private DispatcherTimer? _settle;
    private bool _cameraMoving;
    private bool _manualFrame;
    private Size _arrangedSize;
    private double _frameMilliseconds;
    private double _motionMilliseconds;
    private ShowroomQuality _quality = new();
    private Navigation3dPreferences _navigation = Navigation3dPreferences.Default;
    private float _rotationSpeed;
    private long _rotationTick;
    private bool _rotationFramePending;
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
    private bool _pan, _moved, _navigateOnly;
    private (Point From, Point To)[] _surfaceOutline = [];
    internal bool SurfaceEditing { get; set; }
    internal bool SurfaceDrawingAvailable { get; set; }
    internal bool CanPaintSurface => SurfaceDrawingAvailable && _mode == LiveryPreviewMode.Paint;
    private (int Width, int Height)? _routeSize;
    private IReadOnlyList<LiveryRoutePoint> _route = Array.Empty<LiveryRoutePoint>();
    private bool _curve;
    private double _routeWidth;
    private IBrush _routeBrush = Brushes.Orange;
    internal event Action<LiveryRoutePoint>? RoutePicked;
    internal (LiveryCamera Camera, int Width, int Height)? RouteView
    {
        get
        {
            if (!_gpuActive) return RouteFrame is { } frame ? (frame.Camera, frame.Width, frame.Height) : null;
            return _gpu is { PresentedCamera: { } camera, Metrics: { } stats } && camera == _camera
                ? (camera, _routeSize?.Width ?? stats.FrameSize.Width, _routeSize?.Height ?? stats.FrameSize.Height) : null;
        }
    }
    internal LiveryFrame? RouteFrame => _frame is { } frame && frame.Camera == _camera
        && (_routeSize is not { } size || (frame.Width, frame.Height) == size) ? frame : null;
    internal event Action<Vector2, string, int>? Picked;
    internal event Action<string>? RenderError;
    internal event Action? TextureQualityChanged;
    internal ShowroomQuality Quality => _quality;
    internal Size RenderArea => _arrangedSize;
    internal double ScreenDensity => TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
    internal void SetNavigation(Navigation3dPreferences preferences) => _navigation = preferences;

    internal void SetQuality(ShowroomQuality value)
    {
        _quality = value;
        TextureQualityChanged?.Invoke();
        QueueRender();
    }

    internal void SetScene(ShowroomScene scene) { _scene = scene; QueueRender(); }
    internal void SetOtherAtlases(StudioAtlasTexture[] atlases) { _otherAtlases = atlases; QueueRender(); }
    internal StudioAtlasTexture? OtherAtlas(int material) => Array.Find(_otherAtlases ?? [], a => a.Material == material);
    internal void UpdateOtherAtlasRegion(StudioAtlasTexture source, PixelRect area, byte[] rgba)
    {
        var pixels = (byte[])source.Pixels.Clone();
        for (var y = 0; y < area.Height; y++)
            rgba.AsSpan(y * area.Width * 4, area.Width * 4).CopyTo(pixels.AsSpan(((area.Y + y) * source.Width + area.X) * 4));
        SetOtherAtlases(Array.ConvertAll(_otherAtlases ?? [], atlas => atlas.Material == source.Material
            ? atlas with { Pixels = pixels, Previous = source.Pixels, Dirty = area } : atlas));
    }
    internal void SetProjection(bool orthographic)
    {
        _camera = _camera with { Orthographic = orthographic };
        if (showroom && !_manualFrame) FitCamera(Bounds.Size);
        QueueRender();
    }

    internal void SetRotation(float degreesPerSecond)
    {
        _rotationSpeed = degreesPerSecond * MathF.PI / 180;
        UpdateRotationClock();
        if (degreesPerSecond == 0) QueueRender();
    }

    private void UpdateRotationClock()
    {
        _rotationTick = Stopwatch.GetTimestamp();
        if (_rotationSpeed == 0 || _gpuActive)
        {
            _turntable?.Stop();
            if (_gpuActive && _rotationSpeed != 0) RequestRotationFrame();
            return;
        }
        if (_turntable == null)
        {
            _turntable = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(55) };
            _turntable.Tick += (_, _) => AdvanceRotation();
        }
        _turntable.Start();
    }

    private void RequestRotationFrame()
    {
        if (_rotationFramePending || !_gpuActive || _disposed || _rotationSpeed == 0
            || TopLevel.GetTopLevel(this) is not { } top) return;
        _rotationFramePending = true;
        top.RequestAnimationFrame(_ =>
        {
            _rotationFramePending = false;
            if (!_gpuActive || _disposed || _rotationSpeed == 0) return;
            AdvanceRotation();
            RequestRotationFrame();
        });
    }

    private void AdvanceRotation()
    {
        var now = Stopwatch.GetTimestamp();
        var elapsed = (float)Stopwatch.GetElapsedTime(_rotationTick, now).TotalSeconds;
        _rotationTick = now;
        if (_running || !IsEffectivelyVisible || _pressed != null || SurfaceEditing) return;
        _camera = _camera with { Yaw = MathF.IEEERemainder(_camera.Yaw + _rotationSpeed * elapsed, MathF.Tau) };
        QueueRender();
    }

    internal async Task<byte[]> CaptureShowroom(int width, int height, bool jpeg, bool transparent,
        StudioAtlasTexture? active = null, StudioAtlasTexture[]? nativeAtlases = null, LiveryCamera? shot = null,
        ShowroomScene? lighting = null, bool antialias = true, CancellationToken token = default)
    {
        var cost = ShowroomQuality.PhotoCost(width, height, jpeg);
        var (camera, mode, texture, tw, th, scene) = (_camera, _mode, _texture, _textureWidth, _textureHeight,
            _scene ?? new ShowroomScene());
        token.ThrowIfCancellationRequested();
        if (shot is { } explicitCamera) camera = explicitCamera;
        if (lighting != null) scene = lighting;
        if (shot != null) mode = LiveryPreviewMode.Paint;
        if (active != null) (texture, tw, th) = (active.Pixels, active.Width, active.Height);
        if (transparent && !jpeg) scene = scene with { Environment = ShowroomEnvironment.Transparent };
        if (jpeg && scene.Environment == ShowroomEnvironment.Transparent) scene = scene with { Environment = ShowroomEnvironment.Dark };
        var atlases = nativeAtlases ?? _otherAtlases;
        if (shot == null && showroom && !_manualFrame) camera = LiveryPreviewRenderer.FrameModel(mesh, camera, width, height);
        if (_gpuActive && _gpu is { HasBackend: true } surface)
        {
            try
            {
                using var memory = RasterMemoryBudget.Reserve(cost, width, height);
                var paint = texture != null ? new GpuPaint(texture, tw, th) : null;
                var frame = GpuFrame(camera, scene, new(width, height), paint, atlases ?? [], false) with { Antialias = antialias, Mode = mode };
                var rgba = await surface.Capture(frame, token);
                return await Task.Run(() =>
                {
                    using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
                    for (var y = 0; y < height; y++)
                        Marshal.Copy(rgba, y * width * 4, bitmap.GetPixels() + y * bitmap.RowBytes, width * 4);
                    return EncodePhoto(bitmap, jpeg);
                }, token);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                RenderError?.Invoke("Capture OpenGL indisponible · " + ex.GetBaseException().Message + " · reprise CPU à la résolution demandée.");
            }
        }
        return await Task.Run(() =>
        {
            var supersample = shot != null && antialias;
            var renderWidth = supersample ? checked(width * 2) : width;
            var renderHeight = supersample ? checked(height * 2) : height;
            var renderingCost = supersample ? checked(cost + ShowroomQuality.PhotoCost(renderWidth, renderHeight, false)) : cost;
            using var memory = RasterMemoryBudget.Reserve(renderingCost + (long)mesh.Positions.Length * 24, width, height);
            var frame = LiveryPreviewRenderer.Render(mesh, texture, tw, th, zones, camera, mode,
                renderWidth, renderHeight, token, scene: scene, capture: true, opaque: jpeg, otherAtlases: atlases,
                filteredTextures: showroom);
            using var bitmap = new SKBitmap(new SKImageInfo(renderWidth, renderHeight, SKColorType.Bgra8888, SKAlphaType.Unpremul));
            for (var y = 0; y < renderHeight; y++)
                Marshal.Copy(frame.Pixels, y * renderWidth, bitmap.GetPixels() + y * bitmap.RowBytes, renderWidth);
            if (!supersample) return EncodePhoto(bitmap, jpeg);
            using var resized = bitmap.Resize(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul),
                new SKSamplingOptions(SKFilterMode.Linear)) ?? throw new InvalidOperationException("Résolution du suréchantillonnage impossible.");
            return EncodePhoto(resized, jpeg);
        }, token);
    }

    private static byte[] EncodePhoto(SKBitmap bitmap, bool jpeg)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(jpeg ? SKEncodedImageFormat.Jpeg : SKEncodedImageFormat.Png, jpeg ? 94 : 100)
            ?? throw new InvalidOperationException("Encodage de la capture impossible.");
        return encoded.ToArray();
    }

    internal void SetTexture(byte[] texture, int width, int height)
    {
        _texture = texture;
        _textureWidth = width;
        _textureHeight = height;
        _gpuPaint = _gpu == null ? null : new(texture, width, height);
        QueueRender();
    }

    internal void UpdateTextureRegion(PixelRect area, byte[] rgba)
    {
        if (_texture == null || area.Right > _textureWidth || area.Bottom > _textureHeight)
            throw new InvalidOperationException("La texture active a changé.");
        var buffer = (byte[])_texture.Clone();
        for (var y = 0; y < area.Height; y++)
            rgba.AsSpan(y * area.Width * 4, area.Width * 4).CopyTo(buffer.AsSpan(((area.Y + y) * _textureWidth + area.X) * 4));
        if (_gpu is { } surface)
        {
            var previous = _texture;
            if (_gpuPaint is { Dirty: { } pending, Previous: { } resident }
                && !ReferenceEquals(surface.PresentedPaint, previous))
            {
                var (x, y) = (Math.Min(area.X, pending.X), Math.Min(area.Y, pending.Y));
                area = new(x, y, Math.Max(area.Right, pending.Right) - x, Math.Max(area.Bottom, pending.Bottom) - y);
                previous = resident;
            }
            _gpuPaint = new(buffer, _textureWidth, _textureHeight, previous, area);
        }
        _texture = buffer;
        QueueRender();
    }

    internal void ClearTexture()
    {
        _texture = null;
        _gpuPaint = null;
        QueueRender();
    }

    internal Task<byte[]> CaptureAms2Preview(double exposure, int background)
    {
        var texture = _texture ?? throw new InvalidOperationException("La livrée doit être rendue avant la capture.");
        var (width, height, camera) = (_textureWidth, _textureHeight, _camera);
        return Task.Run(() =>
        {
            var frame = LiveryPreviewRenderer.Render(mesh, texture, width, height, zones, camera,
                LiveryPreviewMode.Paint, Ams2Preview.Width, Ams2Preview.Height, CancellationToken.None);
            var rgba = new byte[frame.Pixels.Length * 4];
            var gain = Math.Pow(2, Math.Clamp(exposure, -2, 2));
            for (var i = 0; i < frame.Pixels.Length; i++)
            {
                var at = i * 4;
                var pixel = frame.Pixels[i];
                if (frame.FaceIndices[i] < 0)
                {
                    if (background == 2) continue;
                    if (background == 1) pixel = 0xf2f0eb;
                }
                double multiplier = frame.FaceIndices[i] < 0 ? 1 : gain;
                rgba[at] = Channel(pixel >> 16, multiplier);
                rgba[at + 1] = Channel(pixel >> 8, multiplier);
                rgba[at + 2] = Channel(pixel, multiplier);
                rgba[at + 3] = 255;
            }
            return Ams2Preview.Encode(ImagePixels.FromRgba(frame.Width, frame.Height, rgba));
        });

        static byte Channel(int channel, double gain) => (byte)Math.Min(255, Math.Round((channel & 255) * gain));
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
        _camera = new(yaw, pitch, mesh.Source == null ? 3.1f : 2.05f, Vector2.Zero, _camera.Orthographic);
        if (showroom) FitModel();
        else QueueRender();
    }

    internal void FitModel()
    {
        _manualFrame = false;
        _camera = _camera with { Distance = mesh.Source == null ? 3.1f : 2.05f };
        FitCamera(Bounds.Size);
        QueueRender();
    }

    private void FitCamera(Size size)
    {
        if (size.Width >= 2 && size.Height >= 2)
            _camera = LiveryPreviewRenderer.FrameModel(mesh, _camera, (int)size.Width, (int)size.Height);
    }

    internal void LockRouteView(LiveryCamera camera, int width, int height)
    {
        _routeSize = (width, height);
        _camera = camera;
        if (_gpuActive || RouteFrame == null) QueueRender();
    }

    internal Task<LiveryFrame> CaptureRouteVisibility(CancellationToken token)
    {
        if (RouteView is not { } view) throw new InvalidOperationException("Attendez l’affichage du modèle 3D.");
        if (!_gpuActive && RouteFrame is { } existing) return Task.FromResult(existing);
        var (camera, width, height) = view;
        var (texture, tw, th, mode, scene, atlases) = (_texture, _textureWidth, _textureHeight, _mode, _scene, _otherAtlases);
        return Task.Run(() =>
        {
            using var memory = RasterMemoryBudget.Reserve((long)width * height * 28 + (long)mesh.Positions.Length * 24, width, height);
            return LiveryPreviewRenderer.Render(mesh, texture, tw, th, zones, camera, mode,
                width, height, token, scene: scene, otherAtlases: atlases);
        }, token);
    }

    internal void UnlockRouteView()
    {
        _routeSize = null;
        QueueRender();
    }

    internal void SetRoute(IReadOnlyList<LiveryRoutePoint> points, double width, bool curve, IBrush brush)
    {
        _route = points;
        _routeWidth = width;
        _curve = curve;
        _routeBrush = brush;
        InvalidateVisual();
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (finalSize != _arrangedSize)
        {
            _arrangedSize = finalSize;
            if (showroom && !_manualFrame) FitCamera(finalSize);
            QueueRender(finalSize);
            if (showroom) TextureQualityChanged?.Invoke();
        }
        return finalSize;
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var destination = new Rect(Bounds.Size);
        if (_gpuActive)
        {
            context.FillRectangle(Brushes.Transparent, destination);
            if (RouteView is { } view) DrawRoute(context, ImageRect(view.Width, view.Height), view.Width, view.Height);
            DrawSurfaceOutline(context);
            return;
        }
        context.FillRectangle(Brushes.DarkSlateGray, destination);
        if (showroom) ProbeGraphics(context, destination);
        if (_bitmap == null || _frame == null) return;
        var image = ImageRect(_frame);
        context.DrawImage(_bitmap, image);
        DrawSurfaceOverlay(context, image);
        DrawRoute(context, image, _frame.Width, _frame.Height);
        DrawSurfaceOutline(context);
    }

    internal void SetSurfaceOutline((Point From, Point To)[] outline)
    {
        if (_surfaceOutline.Length == 0 && outline.Length == 0) return;
        _surfaceOutline = outline;
        InvalidateVisual();
    }

    private void DrawSurfaceOutline(DrawingContext context)
    {
        if (_surfaceOutline.Length == 0) return;
        var shadow = new Pen(Brushes.Black, 3);
        var line = new Pen(Brushes.White, 1.15);
        foreach (var (from, to) in _surfaceOutline) context.DrawLine(shadow, from, to);
        foreach (var (from, to) in _surfaceOutline) context.DrawLine(line, from, to);
    }

    private void DrawRoute(DrawingContext context, Rect image, int width, int height)
    {
        if (_route.Count == 0) return;
        var path = LiveryUvContinuity.Sample(_route, width, height, _curve);
        var thickness = _routeWidth * Math.Min(image.Width, image.Height);
        var pen = new Pen(_routeBrush, Math.Max(1, thickness), lineCap: PenLineCap.Round);
        var outline = new Pen(Brushes.Black, Math.Max(1, thickness) + 2, lineCap: PenLineCap.Round);
        Point Map(double x, double y) => new(image.X + image.Width * x, image.Y + image.Height * y);
        using (context.PushClip(image))
        {
            for (var i = 1; i < path.Count; i++)
                context.DrawLine(outline, Map(path[i - 1].x / width, path[i - 1].y / height),
                    Map(path[i].x / width, path[i].y / height));
            for (var i = 1; i < path.Count; i++)
                context.DrawLine(pen, Map(path[i - 1].x / width, path[i - 1].y / height),
                    Map(path[i].x / width, path[i].y / height));
            foreach (var anchor in _route)
                context.DrawEllipse(Brushes.White, new Pen(Brushes.Black), Map(anchor.X, anchor.Y), 4, 4);
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        var pointer = e.GetCurrentPoint(this);
        if (!pointer.Properties.IsLeftButtonPressed && !pointer.Properties.IsRightButtonPressed && !pointer.Properties.IsMiddleButtonPressed) return;
        _pressed = _last = pointer.Position;
        _moved = false;
        _pan = pointer.Properties.IsRightButtonPressed;
        _navigateOnly = pointer.Properties.IsMiddleButtonPressed;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (_pressed is not { } start)
        {
            if (_workshopPicking) SetHoveredFace(WorkshopHit(e.GetPosition(this)));
            return;
        }
        var at = e.GetPosition(this);
        if (!_moved && Math.Max(Math.Abs(at.X - start.X), Math.Abs(at.Y - start.Y)) < 3) return;
        _moved = true;
        SetHoveredFace(null);
        _manualFrame |= _pan;
        if (_routeSize != null) return;
        var delta = at - _last;
        _last = at;
        _camera = _navigation.Drag(_camera, _pan, delta.X, delta.Y, Bounds.Width, Bounds.Height);
        RenderWhileMoving();
    }

    internal void WarmSurfacePicking() => PrepareGpuPicking();

    internal (LiveryCamera Camera, int Width, int Height, Func<SkiaSharp.SKPoint, WorkshopSurfaceHit?> Hit)? SurfaceRayFrame()
    {
        if (_pickingTree is not { } tree || Bounds.Width < 2 || Bounds.Height < 2) return null;
        var width = (int)Math.Round(Bounds.Width);
        var height = (int)Math.Round(Bounds.Height);
        var camera = _camera;
        var (mode, paint, other) = (_mode, _gpuPaint, _otherAtlases);
        Func<int, Vector3, bool> visible = (face, weights) => IsFaceVisible(face, weights, mode, paint, other);
        return (camera, width, height, point =>
        {
            if (point.X < 0 || point.Y < 0 || point.X >= width || point.Y >= height) return null;
            var (origin, direction) = WorkshopSurfacePicking.Ray(mesh, camera, width, height, point.X, point.Y);
            return tree.At(origin, direction, visible);
        });
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (_pressed == null) return;
        if (!_navigateOnly && !_pan && !_moved && _workshopPicking && (_gpuActive || RouteFrame != null))
            SurfacePicked?.Invoke(WorkshopHit(e.GetPosition(this)), e.KeyModifiers);
        else if (!_navigateOnly && !_pan && !_moved && _gpuActive && RoutePicked is { } route && RouteView is { } view)
        {
            var point = e.GetPosition(this);
            var image = ImageRect(view.Width, view.Height);
            if (GpuHit(point) != null)
                route(new((point.X - image.X) / image.Width, (point.Y - image.Y) / image.Height));
        }
        else if (!_navigateOnly && !_pan && !_moved && RouteFrame is { } frame && Bounds.Width > 0 && Bounds.Height > 0)
        {
            var point = e.GetPosition(this);
            var image = ImageRect(frame);
            var u = (point.X - image.X) / image.Width;
            var v = (point.Y - image.Y) / image.Height;
            var x = (int)Math.Floor(u * frame.Width);
            var y = (int)Math.Floor(v * frame.Height);
            if (x >= 0 && y >= 0 && x < frame.Width && y < frame.Height)
            {
                var at = y * frame.Width + x;
                var face = frame.FaceIndices[at];
                if (face >= 0)
                {
                    if (RoutePicked is { } pick) pick(new(u, v));
                    else Picked?.Invoke(frame.Uvs[at], mesh.Faces[face].Surface, mesh.Islands[face]);
                }
            }
        }
        _pressed = null;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) => _pressed = null;
    protected override void OnPointerExited(PointerEventArgs e) => SetHoveredFace(null);

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        if (_routeSize != null || SurfaceEditing) { e.Handled = true; return; }
        _manualFrame = true;
        _camera = _navigation.Wheel(_camera, e.Delta.Y);
        RenderWhileMoving();
        e.Handled = true;
    }

    private void RenderWhileMoving()
    {
        if (showroom)
        {
            if (_settle == null)
            {
                _settle = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
                _settle.Tick += (_, _) =>
                {
                    _settle.Stop();
                    _cameraMoving = false;
                    if (!_manualFrame) FitCamera(Bounds.Size);
                    QueueRender();
                };
            }
            _cameraMoving = true;
            _settle.Stop();
            _settle.Start();
        }
        QueueRender();
    }

    private async void QueueRender(Size? newSize = null)
    {
        if (_disposed) return;
        var size = newSize ?? Bounds.Size;
        if (size.Width < 2 || size.Height < 2) return;
        if (QueueGpu(size)) return;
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
                if (_disposed || _gpuActive) break;
                var active = _cameraMoving || _turntable?.IsEnabled == true;
                var camera = _camera;
                var mode = _mode;
                var texture = _texture;
                var tw = _textureWidth;
                var th = _textureHeight;
                var selection = _showSelectionOverlay ? _selection : null;
                var scene = _scene;
                var atlases = _otherAtlases;
                using var render = new CancellationTokenSource();
                _render = render;
                try
                {
                    var meshBytes = (long)mesh.Positions.Length * 24;
                    var reduced = false;
                    var dimensions = _routeSize is { } route ? new PixelSize(route.Width, route.Height)
                        : _quality.Frame(size, ScreenDensity, active, active && _motionMilliseconds > 0 ? _motionMilliseconds : _frameMilliseconds,
                            RasterMemoryBudget.CurrentBudget(), meshBytes, out reduced);
                    if (showroom && Volatile.Read(ref _graphics) is { MaxTexture: > 0 } gpu
                        && Math.Max(dimensions.Width, dimensions.Height) > gpu.MaxTexture)
                    {
                        var scale = gpu.MaxTexture / (double)Math.Max(dimensions.Width, dimensions.Height);
                        dimensions = new(Math.Max(1, (int)(dimensions.Width * scale)), Math.Max(1, (int)(dimensions.Height * scale)));
                        RenderError?.Invoke($"Limite de texture du pilote {gpu.Backend} · aperçu {dimensions.Width} × {dimensions.Height}. L’export conserve sa résolution.");
                    }
                    var (width, height) = (dimensions.Width, dimensions.Height);
                    if (reduced) RenderError?.Invoke($"Mémoire disponible limitée · aperçu {width} × {height}. Ajustez la qualité dans Caméra. Les exports gardent leur résolution.");
                    var started = Stopwatch.GetTimestamp();
                    using var reservation = RasterMemoryBudget.Reserve((long)width * height * 28 + meshBytes, width, height);
                    var frame = await Task.Run(() => LiveryPreviewRenderer.Render(mesh, texture, tw, th, zones,
                        camera, mode, width, height, render.Token, selection, scene, otherAtlases: atlases,
                        filteredTextures: showroom && !active));
                    if (!_disposed && !render.IsCancellationRequested)
                    {
                        var elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                        if (active) _motionMilliseconds = _motionMilliseconds == 0 ? elapsed : .7 * _motionMilliseconds + .3 * elapsed;
                        else { _frameMilliseconds = elapsed; _motionMilliseconds = 0; }
                        Present(frame);
                    }
                }
                catch (OperationCanceledException) when (render.IsCancellationRequested) { }
                catch (Exception ex) { if (!_disposed) RenderError?.Invoke(ex.GetBaseException().Message); }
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
            _bitmap = new(size, new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul);
        }
        using (var locked = _bitmap.Lock())
            for (var row = 0; row < frame.Height; row++)
                Marshal.Copy(frame.Pixels, row * frame.Width, locked.Address + row * locked.RowBytes, frame.Width);
        _frame = frame;
        if (showroom && !_gpuActive)
        {
            var cause = _forceSoftware ? "choix manuel" : _gpuFailure ?? (!GpuMode ? "vue de diagnostic UV"
                : _gpuContextDelayed ? "interopérabilité OpenGL indisponible dans le contexte actuel" : "contexte OpenGL en attente");
            var texture = _texture != null ? $" · texture {_textureWidth} × {_textureHeight}" : "";
            ReportGraphics($"3D logicielle (CPU) · {cause} · rendu {frame.Width} × {frame.Height}{texture} · calcul {(_motionMilliseconds > 0 ? _motionMilliseconds : _frameMilliseconds):F2} ms");
        }
        _surfaceOverlayDirty = true;
        InvalidateVisual();
    }

    private Rect ImageRect(LiveryFrame frame) => ImageRect(frame.Width, frame.Height);

    private Rect ImageRect(int width, int height)
    {
        if (_routeSize == null) return new Rect(Bounds.Size);
        var scale = Math.Min(Bounds.Width / width, Bounds.Height / height);
        return new((Bounds.Width - width * scale) / 2, (Bounds.Height - height * scale) / 2, width * scale, height * scale);
    }

    public void Dispose()
    {
        _gpuDiagnosticTimer?.Stop();
        _gpu?.Cancel();
        _pickingPreparation?.Cancel();
        _disposed = true;
        _turntable?.Stop();
        _settle?.Stop();
        _render?.Cancel();
        _bitmap?.Dispose();
        _surfaceOverlay?.Dispose();
        _bitmap = null;
    }
}
