// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Views;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Services;

/// <summary>Detached native text rendering. No glyph-to-document conversion or live metrics updates.</summary>
internal sealed class PreviewTextVisual
{
    private readonly VectorTextControl _visual;
    private readonly Size _size;
    private readonly Rect _ink;
    internal DocumentAffine LocalTransform { get; }
    internal ShapeBounds Bounds { get; }

    private PreviewTextVisual(ITextShape source)
    {
        var text = (ITextShape)source.Clone();
        var font = TextFontResolver.Resolve(text.FontFamilyName);
        _visual = new VectorTextControl(text, font.Family) { UseLayoutRounding = false };
        _visual.Measure(Size.Infinity);
        _size = _visual.DesiredSize;
        _visual.Width = _size.Width; _visual.Height = _size.Height;
        LocalTransform = DocumentAffine.Translation(text.PositionX, text.PositionY)
            * DocumentAffine.Rotation(ReflectionGeometry.VisualRotation(text))
            * new DocumentAffine(text.ScaleX, 0, 0, text.ScaleY * (text.Reflection.FlipY ? -1 : 1), 0, 0)
            * DocumentAffine.Translation(-_size.Width / 2, -_size.Height / 2);
        var ink = _visual.VisualBounds ?? new Rect(_size);
        _ink = ink;
        var world = AffineGeometry.EffectiveTransform(source) * LocalTransform;
        var points = new[] { ink.TopLeft, ink.TopRight, ink.BottomLeft, ink.BottomRight };
        var first = world.Apply(new Core.Point(points[0].X, points[0].Y));
        var bounds = new ShapeBounds(first.X, first.Y, first.X, first.Y);
        foreach (var point in points)
        {
            var p = world.Apply(new Core.Point(point.X, point.Y));
            bounds = new(Math.Min(bounds.MinX, p.X), Math.Min(bounds.MinY, p.Y),
                Math.Max(bounds.MaxX, p.X), Math.Max(bounds.MaxY, p.Y));
        }
        Bounds = bounds;
    }

    internal static PreviewTextVisual Capture(ITextShape source, CancellationToken token) => OnUi(() => new PreviewTextVisual(source), token);

    internal SKBitmap Render(double pixelsPerMm, CancellationToken token) => OnUi(() =>
    {
        token.ThrowIfCancellationRequested();
        var pixelWidth = Math.Ceiling(_ink.Width * pixelsPerMm);
        var pixelHeight = Math.Ceiling(_ink.Height * pixelsPerMm);
        if (!double.IsFinite(pixelsPerMm) || pixelsPerMm <= 0 || !double.IsFinite(pixelWidth) || !double.IsFinite(pixelHeight)
            || pixelWidth > 4096 || pixelHeight > 4096 || pixelWidth * pixelHeight > 4 * 1024 * 1024)
            throw new NotSupportedException("Texte trop grand pour cet aperçu.");
        var width = Math.Max(1, (int)pixelWidth); var height = Math.Max(1, (int)pixelHeight);
        var transform = new Matrix(pixelsPerMm, 0, 0, pixelsPerMm,
            -_ink.X * pixelsPerMm, -_ink.Y * pixelsPerMm);
        var surface = new InkSurface(_visual, transform)
            { Width = width, Height = height, UseLayoutRounding = false, ClipToBounds = true };
        surface.Measure(Size.Infinity); surface.Arrange(new Rect(0, 0, width, height));
        using var bitmap = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
        bitmap.Render(surface);
        using var png = new MemoryStream(); bitmap.Save(png, PngBitmapEncoderOptions.Default); png.Position = 0;
        token.ThrowIfCancellationRequested();
        return SKBitmap.Decode(png) ?? throw new IOException("Rendu texte de l’aperçu indisponible.");
    }, token);

    // Cull and clip the ink-sized surface, not a child whose logical layout
    // rectangle can lie entirely outside the bitmap after baseline shifting.
    private sealed class InkSurface(VectorTextControl visual, Matrix transform) : Control
    {
        public override void Render(DrawingContext context)
        {
            using (context.PushTransform(transform)) visual.Render(context);
        }
    }

    internal SKRect LocalRectangle => new((float)_ink.Left, (float)_ink.Top, (float)_ink.Right, (float)_ink.Bottom);
    private static T OnUi<T>(Func<T> action, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (Dispatcher.UIThread.CheckAccess()) return action();
        return Dispatcher.UIThread.InvokeAsync(action, DispatcherPriority.Background, token).GetAwaiter().GetResult();
    }
}
