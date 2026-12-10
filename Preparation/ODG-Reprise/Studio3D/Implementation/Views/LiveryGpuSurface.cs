// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using Avalonia.Threading;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate.Views;

internal sealed record GpuShowroomMetrics(string Renderer, string Vendor, string Version, bool Software, int MaxTexture,
    int MaxTarget, long? FreeVideoBytes, PixelSize FrameSize, double? Fps, double SubmitMs, double? GpuMilliseconds,
    int MeshUploads, int FullUploads, int PartialUploads);

internal sealed class LiveryGpuSurface(LiveryObjMesh mesh) : OpenGlControlBase
{
    private ShowroomGpuBackend? _backend;
    private GpuShowroomFrame? _frame;
    private GpuShowroomMesh? _geometry;
    private CancellationTokenSource? _preparation;
    private (int Material, int Uv)[] _atlasMaps = [];
    private bool _failed;
    private CaptureRequest? _capture;
    private long _lastFrame;
    private double? _fps;
    private long _lastNotice;

    private sealed record CaptureRequest(GpuShowroomFrame Frame, TaskCompletionSource<byte[]> Completion, CancellationToken Token);
    internal event Action<GpuShowroomMetrics>? Presented;
    internal event Action<string>? Failed;
    internal bool EverInitialized { get; private set; }
    internal bool HasBackend => _backend != null && !_failed;
    internal GpuShowroomMetrics? Metrics { get; private set; }
    internal byte[]? PresentedPaint { get; private set; }
    internal LiveryCamera? PresentedCamera { get; private set; }

    internal void Submit(GpuShowroomFrame frame)
    {
        _frame = frame;
        if (_failed) return;
        var mappings = frame.Other.Select(p => (p.Material, p.Uv)).OrderBy(p => p.Material).ToArray();
        if ((_geometry == null && _preparation == null) || !_atlasMaps.SequenceEqual(mappings))
            PrepareGeometry(frame, mappings);
        RequestNextFrameRendering();
    }

    private async void PrepareGeometry(GpuShowroomFrame frame, (int Material, int Uv)[] mappings)
    {
        _preparation?.Cancel();
        var preparation = new CancellationTokenSource();
        _preparation = preparation;
        _geometry = null;
        _atlasMaps = mappings;
        try
        {
            var geometry = await Task.Run(() => GpuShowroomMesh.Create(mesh, frame.Other, preparation.Token), preparation.Token);
            if (ReferenceEquals(_preparation, preparation))
            {
                _geometry = geometry;
                RequestNextFrameRendering();
            }
        }
        catch (OperationCanceledException) when (preparation.IsCancellationRequested) { }
        catch (Exception ex) { if (ReferenceEquals(_preparation, preparation)) Fail(ex.GetBaseException().Message); }
        finally
        {
            if (ReferenceEquals(_preparation, preparation)) _preparation = null;
            preparation.Dispose();
        }
    }

    internal async Task<byte[]> Capture(GpuShowroomFrame frame, CancellationToken token = default)
    {
        if (!HasBackend || _geometry == null || _capture != null)
            throw new InvalidOperationException("La surface OpenGL est indisponible pour la capture.");
        var completion = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var request = new CaptureRequest(frame, completion, token);
        _capture = request;
        RequestNextFrameRendering();
        try { return await completion.Task.WaitAsync(token); }
        finally { if (ReferenceEquals(_capture, request)) _capture = null; }
    }

    protected override void OnOpenGlInit(GlInterface gl)
    {
        EverInitialized = true;
        _failed = false;
        try
        {
            var version = GlVersion;
            var gles = version.Type == GlProfileType.OpenGLES;
            if (version.Major < 3 || !gles && version.Major == 3 && version.Minor < 3)
                throw new NotSupportedException($"Le moteur 3D requiert OpenGL 3.3 ou OpenGL ES 3.0. Pilote · {gl.Version}.");
            _backend = new(gl, mesh, gles);
            if (_backend.Software)
            {
                var name = _backend.Renderer;
                _backend.Dispose();
                _backend = null;
                Fail($"Pilote OpenGL logiciel détecté · {name}");
            }
        }
        catch (Exception error) { Fail(error.Message); }
    }

    protected override void OnOpenGlRender(GlInterface gl, int fb)
    {
        if (_failed || _backend == null || _geometry == null || _frame is not { } frame) return;
        if (_capture is { } pending)
        {
            _capture = null;
            try { pending.Completion.TrySetResult(_backend.Capture(_geometry, pending.Frame, fb, pending.Token)); }
            catch (Exception error) { pending.Completion.TrySetException(error); }
        }
        try
        {
            var density = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
            var output = new PixelSize(Math.Max(1, (int)(Bounds.Width * density)), Math.Max(1, (int)(Bounds.Height * density)));
            var started = Stopwatch.GetTimestamp();
            _backend.Present(_geometry, frame, fb, output);
            PresentedPaint = frame.Active?.Pixels;
            PresentedCamera = frame.Camera;
            var now = Stopwatch.GetTimestamp();
            if (_lastFrame != 0)
            {
                var interval = Stopwatch.GetElapsedTime(_lastFrame, now).TotalSeconds;
                _fps = interval < .75 && interval > 0 ? (_fps.HasValue ? .8 * _fps.Value + .2 / interval : 1 / interval) : null;
            }
            _lastFrame = now;
            var uploads = _backend.Uploads;
            var metrics = new GpuShowroomMetrics(_backend.Renderer, _backend.Vendor, _backend.Version, _backend.Software,
                _backend.MaxTexture, _backend.MaxTarget, _backend.AvailableVideoBytes, frame.Size, _fps,
                Stopwatch.GetElapsedTime(started, now).TotalMilliseconds, _backend.GpuMilliseconds,
                uploads.Mesh, uploads.Full, uploads.Partial);
            var notify = Metrics == null || Metrics.FrameSize != metrics.FrameSize
                || Stopwatch.GetElapsedTime(_lastNotice, now).TotalMilliseconds > 200;
            Metrics = metrics;
            if (notify)
            {
                _lastNotice = now;
                Dispatcher.UIThread.Post(() => { if (!_failed) Presented?.Invoke(metrics); });
            }
        }
        catch (Exception error)
        {
            gl.BindFramebuffer(Avalonia.OpenGL.GlConsts.GL_FRAMEBUFFER, fb);
            Fail(error.GetBaseException().Message);
        }
    }

    protected override void OnOpenGlDeinit(GlInterface gl)
    {
        _capture?.Completion.TrySetException(new InvalidOperationException("La surface OpenGL a été détachée."));
        _capture = null;
        _backend?.Dispose();
        _backend = null;
        PresentedPaint = null;
        PresentedCamera = null;
        Metrics = null;
    }

    protected override void OnOpenGlLost()
    {
        _backend = null;
        PresentedPaint = null;
        PresentedCamera = null;
        Metrics = null;
        Fail("Le contexte OpenGL a été perdu.");
    }

    internal void Cancel()
    {
        _preparation?.Cancel();
        _capture?.Completion.TrySetCanceled();
        _capture = null;
    }

    private void Fail(string reason)
    {
        _failed = true;
        _capture?.Completion.TrySetException(new InvalidOperationException(reason));
        _capture = null;
        Dispatcher.UIThread.Post(() => Failed?.Invoke(reason));
    }
}
