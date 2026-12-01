// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Threading;
using Avalonia;
using Avalonia.Media;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Avalonia.Threading;
using Point = Avalonia.Point;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Views;

internal sealed partial class LiveryPreviewControl
{
    private sealed record GraphicsInfo(string Backend, int MaxTexture, long CacheBytes);
    private GraphicsInfo? _graphics;
    internal event Action<string>? GraphicsChanged;

    private void ProbeGraphics(DrawingContext drawing, Rect area)
    {
        drawing.Custom(new GraphicsProbe(area, graphics =>
        {
            if (graphics.MaxTexture == 0 && Volatile.Read(ref _graphics) is { MaxTexture: > 0 }) return;
            if (graphics == Interlocked.Exchange(ref _graphics, graphics)) return;
            Dispatcher.UIThread.Post(() =>
            {
                if (_disposed || _gpuActive || _forceSoftware || _gpuFailure != null || !GpuMode) return;
                var name = graphics.MaxTexture > 0
                    ? $"Composition {graphics.Backend} · texture maximale du pilote {graphics.MaxTexture:N0} px"
                    : "Composition Skia sans contexte GPU détecté";
                if (graphics.CacheBytes > 0) name += $" · cache graphique {graphics.CacheBytes / (1024d * 1024):N0} Mio";
                GraphicsChanged?.Invoke(name + " · géométrie 3D calculée par le processeur.");
                if (graphics.MaxTexture > 0 && _frame is { } frame
                    && Math.Max(frame.Width, frame.Height) > graphics.MaxTexture) QueueRender();
            });
        }));
    }

    private sealed class GraphicsProbe(Rect bounds, Action<GraphicsInfo> publish) : ICustomDrawOperation
    {
        public Rect Bounds => bounds;
        public bool HitTest(Point point) => false;
        public bool Equals(ICustomDrawOperation? other) => false;
        public void Dispose() { }
        public void Render(ImmediateDrawingContext context)
        {
            if (context.TryGetFeature<ISkiaSharpApiLeaseFeature>() is not { } feature) return;
            using var lease = feature.Lease();
            var graphics = lease.SkCanvas.Context;
            publish(graphics is { IsAbandoned: false }
                ? new(graphics.Backend.ToString(), graphics.MaxTextureSize,
                    graphics is GRContext direct ? direct.GetResourceCacheLimit() : 0)
                : new("Skia", 0, 0));
        }
    }
}
