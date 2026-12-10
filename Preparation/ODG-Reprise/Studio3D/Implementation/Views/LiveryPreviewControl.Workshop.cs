// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate.Views;

internal sealed partial class LiveryPreviewControl
{
    private bool _workshopPicking;
    private WorkshopSurfaceHit? _hoveredFace;
    private PixelSelection? _uvMask;
    private HashSet<int>? _selectedIslands;
    private WriteableBitmap? _surfaceOverlay;
    private int[] _overlayPixels = [];
    private bool _surfaceOverlayDirty;
    private bool _showSelectionOverlay = true;
    internal event Action<WorkshopSurfaceHit?, KeyModifiers>? SurfacePicked;
    internal event Action<WorkshopSurfaceHit?>? SurfaceHovered;
    internal LiveryCamera Camera => _camera;
    internal (PixelRect Area, TimeSpan Duration, long Timestamp) LastTextureUpdate { get; set; }
    internal void RestoreCamera(LiveryCamera camera)
    {
        _camera = camera;
        QueueRender();
    }

    internal void UseStudioCamera(LiveryCamera camera, ShowroomScene scene)
    {
        _manualFrame = true;
        _camera = camera;
        _scene = scene;
        QueueRender();
    }

    internal void SetWorkshopPicking(bool active)
    {
        _workshopPicking = active;
        SetHoveredFace(null);
    }

    internal void SetUvSelection(PixelSelection? selection, int[]? islands)
    {
        _uvMask = selection;
        _selectedIslands = islands == null ? null : new(islands);
        _gpuIslands = islands;
        InvalidateSurfaceOverlay();
    }

    internal void PresentSelectionOverlay(bool visible)
    {
        if (_showSelectionOverlay == visible) return;
        _showSelectionOverlay = visible;
        InvalidateVisual();
        if (_gpuActive || _selection != null) QueueRender();
    }

    private WorkshopSurfaceHit? WorkshopHit(Point point)
    {
        if (_gpuActive) return GpuHit(point);
        if (RouteFrame is not { } frame) return null;
        var image = ImageRect(frame);
        if (image.Width <= 0 || image.Height <= 0) return null;
        return WorkshopSurfacePicking.At(mesh, frame, (int)Math.Floor((point.X - image.X) / image.Width * frame.Width),
            (int)Math.Floor((point.Y - image.Y) / image.Height * frame.Height));
    }

    private void SetHoveredFace(WorkshopSurfaceHit? hit)
    {
        var previous = _hoveredFace;
        _hoveredFace = hit;
        if ((previous?.Island, previous?.Material, previous?.Surface) == (hit?.Island, hit?.Material, hit?.Surface)) return;
        InvalidateSurfaceOverlay();
        SurfaceHovered?.Invoke(hit);
    }

    private void InvalidateSurfaceOverlay()
    {
        _surfaceOverlayDirty = true;
        InvalidateVisual();
        if (_gpuActive) QueueRender();
    }

    private void DrawSurfaceOverlay(DrawingContext context, Rect destination)
    {
        if (!_showSelectionOverlay || _frame == null || _uvMask == null && _hoveredFace == null) return;
        if (_surfaceOverlayDirty)
        {
            _surfaceOverlayDirty = false;
            var frame = _frame;
            var size = new PixelSize(frame.Width, frame.Height);
            if (_surfaceOverlay == null || _surfaceOverlay.PixelSize != size)
            {
                _surfaceOverlay?.Dispose();
                _surfaceOverlay = new(size, new Avalonia.Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul);
                _overlayPixels = new int[frame.FaceIndices.Length];
            }
            for (var i = 0; i < frame.FaceIndices.Length; i++)
            {
                var face = frame.FaceIndices[i];
                _overlayPixels[i] = 0;
                if (face < 0) continue;
                var triangle = mesh.Faces[face];
                if (_hoveredFace is { } hover && triangle.Material == hover.Material
                    && (hover.Island >= 0 ? mesh.Islands[face] == hover.Island : triangle.Surface == hover.Surface))
                    _overlayPixels[i] = 1;
                if (_uvMask is not { } mask || !triangle.ActiveUv) continue;
                var uv = frame.Uvs[i];
                if (_selectedIslands?.Contains(mesh.Islands[face]) ?? Inside(mask, uv))
                    _overlayPixels[i] = 2;
            }
            // Encode the perimeter brightly and the interior with a low alpha.
            for (var y = 0; y < frame.Height; y++)
            for (var x = 0; x < frame.Width; x++)
            {
                var i = y * frame.Width + x;
                var tag = _overlayPixels[i] & 3;
                if (tag == 0) continue;
                var edge = x == 0 || x == frame.Width - 1 || y == 0 || y == frame.Height - 1
                    || (_overlayPixels[i - 1] & 3) != tag || (_overlayPixels[i + 1] & 3) != tag
                    || (_overlayPixels[i - frame.Width] & 3) != tag || (_overlayPixels[i + frame.Width] & 3) != tag;
                _overlayPixels[i] = (tag == 2 ? 0x00ffd65c : 0x006be8f0) | tag
                    | (int)((edge ? 208u : 37u) << 24);
            }
            using var target = _surfaceOverlay.Lock();
            for (var row = 0; row < frame.Height; row++)
                Marshal.Copy(_overlayPixels, row * frame.Width, target.Address + row * target.RowBytes, frame.Width);
        }
        if (_surfaceOverlay != null) context.DrawImage(_surfaceOverlay, destination);

        static bool Inside(PixelSelection mask, Vector2 uv)
        {
            var x = (int)Math.Floor(uv.X * mask.Width);
            var y = (int)Math.Floor(uv.Y * mask.Height);
            return (uint)x < mask.Width && (uint)y < mask.Height && mask.Coverage[y * mask.Width + x] != 0;
        }
    }
}
