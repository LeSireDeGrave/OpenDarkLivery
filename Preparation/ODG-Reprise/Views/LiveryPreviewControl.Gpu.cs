// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Threading;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate.Views;

internal sealed partial class LiveryPreviewControl
{
    private LiveryGpuSurface? _gpu;
    private GpuPaint? _gpuPaint;
    private int[]? _gpuIslands;
    private WorkshopRayTree? _pickingTree;
    private CancellationTokenSource? _pickingPreparation;
    private DispatcherTimer? _gpuDiagnosticTimer;
    private bool _gpuActive, _forceSoftware;
    private bool _gpuContextDelayed;
    private string? _gpuFailure;
    internal GpuShowroomMetrics? GpuMetrics => _gpuActive ? _gpu?.Metrics : null;
    internal bool HasRenderingDecision => GpuMetrics != null || _forceSoftware || _gpuContextDelayed || _gpuFailure != null;
    internal string? GpuFailure => _gpuFailure;
    internal string? GraphicsDescription { get; private set; }
    private bool GpuMode => _mode is LiveryPreviewMode.Paint or LiveryPreviewMode.Wireframe or LiveryPreviewMode.Neutral;

    internal LiveryGpuSurface AttachGpu()
    {
        var surface = new LiveryGpuSurface(mesh) { IsHitTestVisible = false };
        _gpu = surface;
        surface.Presented += OnGpuPresented;
        surface.Failed += OnGpuFailure;
        return surface;
    }

    internal void SetForceSoftware(bool force)
    {
        _forceSoftware = force;
        if (force) ShowSoftware("choix manuel");
        QueueRender();
    }

    private void OnGpuPresented(GpuShowroomMetrics info)
    {
        if (_disposed || _forceSoftware || !GpuMode || _gpu?.HasBackend != true) return;
        var changed = !_gpuActive;
        _gpuActive = true;
        _gpuFailure = null;
        if (changed)
        {
            _gpuDiagnosticTimer?.Stop();
            _render?.Cancel();
            InvalidateVisual();
            PrepareGpuPicking();
            UpdateRotationClock();
        }
        var fps = info.Fps is { } rate ? $" · {rate:F1} i/s" : "";
        var video = info.FreeVideoBytes is { } free ? $" · VRAM libre {free / 1048576d:N0} Mio" : "";
        var gpuTime = info.GpuMilliseconds is { } time ? $" · GPU {time:F2} ms" : "";
        var texture = _gpuPaint is { } paint ? $" · atlas actif {paint.Width} × {paint.Height}" : "";
        var atlases = _otherAtlases is { Length: > 0 } other ? " · autres atlas " + string.Join(", ",
            other.Select(a => $"{a.Width} × {a.Height}")) : "";
        ReportGraphics($"3D matérielle · {info.Renderer} ({info.Vendor}) · {info.Version} · rendu {info.FrameSize.Width} × {info.FrameSize.Height}{texture}{atlases}{fps}{video}{gpuTime} · soumission CPU {info.SubmitMs:F2} ms");
    }

    private void OnGpuFailure(string detail)
    {
        if (_disposed) return;
        _gpuDiagnosticTimer?.Stop();
        _gpuFailure = detail;
        if (_forceSoftware) return;
        ShowSoftware(detail);
        QueueRender();
    }

    private void ShowSoftware(string detail)
    {
        var changed = _gpuActive;
        _gpuActive = false;
        ReportGraphics("3D logicielle (CPU) · " + detail);
        if (changed) UpdateRotationClock();
        InvalidateVisual();
    }

    private void ReportGraphics(string description)
    {
        if (GraphicsDescription == description) return;
        GraphicsDescription = description;
        GraphicsChanged?.Invoke(description);
    }

    private bool QueueGpu(Size size)
    {
        if (_gpu == null || _forceSoftware || _gpuFailure != null) return false;
        if (!GpuMode)
        {
            if (_gpuActive) ShowSoftware("vue de diagnostic UV");
            return false;
        }
        try
        {
            if (!_gpu.EverInitialized && _gpuDiagnosticTimer == null)
            {
                _gpuDiagnosticTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
                _gpuDiagnosticTimer.Tick += (_, _) =>
                {
                    _gpuDiagnosticTimer.Stop();
                    if (!_disposed && !_forceSoftware && !_gpuActive && _gpu.EverInitialized == false && IsEffectivelyVisible && GpuMode)
                    {
                        _gpuContextDelayed = true;
                        QueueRender();
                    }
                };
                _gpuDiagnosticTimer.Start();
            }
            var budget = RasterMemoryBudget.CurrentBudget();
            var stats = _gpu.Metrics;
            if (stats?.FreeVideoBytes is > 0) budget = Math.Min(budget, stats.FreeVideoBytes.Value);
            var reduced = false;
            var dimensions = _routeSize is { } route ? new PixelSize(route.Width, route.Height)
                : _quality.Frame(size, ScreenDensity, _cameraMoving || _rotationSpeed != 0,
                    stats?.GpuMilliseconds ?? 0, budget, 0, out reduced);
            if (stats is { MaxTarget: > 0 } && Math.Max(dimensions.Width, dimensions.Height) > stats.MaxTarget)
            {
                var factor = stats.MaxTarget / (double)Math.Max(dimensions.Width, dimensions.Height);
                dimensions = new(Math.Max(1, (int)(dimensions.Width * factor)), Math.Max(1, (int)(dimensions.Height * factor)));
                reduced = true;
            }
            if (reduced) RenderError?.Invoke($"Ressources graphiques disponibles · aperçu {dimensions.Width} × {dimensions.Height}");
            _gpu.Submit(GpuFrame(_camera, _scene ?? new(), dimensions, _gpuPaint, _otherAtlases ?? [], true));
            return _gpuActive;
        }
        catch (Exception ex)
        {
            _gpuFailure = ex.GetBaseException().Message;
            ShowSoftware(_gpuFailure);
            return false;
        }
    }

    private GpuShowroomFrame GpuFrame(LiveryCamera camera, ShowroomScene scene, PixelSize size, GpuPaint? paint,
        StudioAtlasTexture[] atlases, bool overlays) => new(camera, scene, _mode, paint, atlases,
            overlays && _showSelectionOverlay ? _uvMask : null, overlays && _showSelectionOverlay ? _selection : null,
            overlays && _showSelectionOverlay ? _hoveredFace : null, overlays && _showSelectionOverlay ? _gpuIslands : null,
            size, !overlays || !_cameraMoving && _rotationSpeed == 0, overlays && _routeSize != null);

    private async void PrepareGpuPicking()
    {
        if (_pickingTree != null || _pickingPreparation != null) return;
        var preparation = new CancellationTokenSource();
        _pickingPreparation = preparation;
        try { _pickingTree = await Task.Run(() => new WorkshopRayTree(mesh, preparation.Token), preparation.Token); }
        catch (OperationCanceledException) when (preparation.IsCancellationRequested) { }
        catch (Exception ex) { if (!_disposed) RenderError?.Invoke(ex.GetBaseException().Message); }
        finally { _pickingPreparation = null; preparation.Dispose(); }
    }

    private WorkshopSurfaceHit? GpuHit(Avalonia.Point point)
    {
        if (_pickingTree == null || _gpu is not { PresentedCamera: { } camera, Metrics: { } stats }) return null;
        var size = stats.FrameSize;
        var image = ImageRect(size.Width, size.Height);
        if (!image.Contains(point) || image.Width <= 0 || image.Height <= 0) return null;
        var ray = WorkshopSurfacePicking.Ray(mesh, camera, size.Width, size.Height,
            (float)((point.X - image.X) / image.Width * size.Width), (float)((point.Y - image.Y) / image.Height * size.Height));
        return _pickingTree.At(ray.Origin, ray.Direction, IsGpuFaceVisible);
    }

    private bool IsGpuFaceVisible(int index, Vector3 weights) =>
        IsFaceVisible(index, weights, _mode, _gpuPaint, _otherAtlases);

    private bool IsFaceVisible(int index, Vector3 weights, LiveryPreviewMode mode, GpuPaint? paint, StudioAtlasTexture[]? atlases)
    {
        var face = mesh.Faces[index];
        if (mesh.Source is not { } source) return true;
        var material = source.Material(face.Material);
        if (material.Alpha is not ("MASK" or "BLEND")) return true;
        var alpha = material.Color.W;
        if (mode == LiveryPreviewMode.Paint)
        {
            var textureUv = WorkshopSurfacePicking.Blend(Uv(face.A), Uv(face.B), Uv(face.C), weights);
            var original = (material.Placement ?? ModelTexturePlacement.Default).Map(textureUv);
            var other = atlases?.FirstOrDefault(atlas => atlas.Material == face.Material);
            if (other != null && face.SourceTriangle >= 0 && source.PaintTriangleUvs(face.SourceTriangle, other.Uv) is { } secondary)
                alpha *= Sample(other.Pixels, other.Width, other.Height, WorkshopSurfacePicking.Blend(secondary.A, secondary.B, secondary.C, weights), 3);
            else if (face.ActiveUv && paint is { } active)
                alpha *= Sample(active.Pixels, active.Width, active.Height,
                    WorkshopSurfacePicking.Blend(mesh.Uvs[face.A.Uv], mesh.Uvs[face.B.Uv], mesh.Uvs[face.C.Uv], weights), 3);
            else if (material.Image is { } id && source.PreviewImage(id) is { } image)
                alpha *= Sample(image.Rgba, image.Width, image.Height, original, 3);
            if (material.OpacityImage is { } opacity && source.PreviewImage(opacity) is { } map)
                alpha *= Sample(map.Rgba, map.Width, map.Height, original, 0);
        }
        return material.Alpha == "MASK" ? alpha >= material.Cutoff : alpha >= .001f;

        Vector2 Uv(MeshCorner corner) => mesh.Uvs[corner.MaterialUv >= 0 ? corner.MaterialUv : corner.Uv];
        static float Sample(ReadOnlySpan<byte> pixels, int width, int height, Vector2 uv, int channel)
        {
            var x = Math.Clamp((int)(uv.X * width), 0, width - 1);
            var y = Math.Clamp((int)(uv.Y * height), 0, height - 1);
            return pixels[(y * width + x) * 4 + channel] / 255f;
        }
    }
}
