// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using OpenDarkLivery.App.Viewport;
using OpenDarkLivery.Core;
using Point = Avalonia.Point;
using ModelPoint = OpenDarkLivery.Core.Point;

namespace OpenDarkLivery.App.Controls;

public sealed class LiveryCanvas : Control, IDisposable
{
    public LiveryDocument Document { get; private set; } = new();
    public ViewportState Camera { get; } = new();
    private readonly WheelInputNormalizer _wheel = new();
    private readonly Dictionary<ImageAsset, Bitmap> _images = new();
    private IPointer? _pointer;
    private Point _start, _last, _delta;
    private bool _pan, _move, _marquee, _additive, _fitted;
    private Guid[] _initialSelection = [];
    public LiveryCanvas()
    {
        Focusable = true; ClipToBounds = true;
        Document.Changed += OnDocumentChanged;
        SizeChanged += (_, _) => { if (!_fitted && Bounds.Width > 0 && Bounds.Height > 0) FitPage(); };
    }
    private void OnDocumentChanged(object? sender, EventArgs e) => InvalidateVisual();
    public void ReplaceDocument(LiveryDocument document)
    {
        CancelGesture();
        Document.Changed -= OnDocumentChanged;
        foreach (var image in _images.Values) image.Dispose();
        _images.Clear();
        Document = document;
        Document.Changed += OnDocumentChanged;
        _fitted = false;
        FitPage(); InvalidateVisual();
    }
    public void FitPage()
    {
        CancelGesture();
        if (Bounds.Width <= 0 || Bounds.Height <= 0) return;
        Camera.FitWorldSize(Document.PageWidth, Document.PageHeight, Bounds.Size, 30);
        Camera.SetCurrentZoomAsReference(); _fitted = true; InvalidateVisual();
    }
    public void CancelGesture()
    {
        var pointer = _pointer; _pointer = null;
        _pan = _move = _marquee = false; _delta = default;
        pointer?.Capture(null); InvalidateVisual();
    }
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (_pointer != null) return;
        Focus(); _start = _last = e.GetPosition(this); _delta = default;
        var properties = e.GetCurrentPoint(this).Properties;
        _pan = properties.IsMiddleButtonPressed || properties.IsRightButtonPressed;
        if (!_pan && !properties.IsLeftButtonPressed) return;
        _additive = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        _initialSelection = Document.Selection.ToArray();
        if (!_pan)
        {
            var p = Camera.ScreenToWorld(_start);
            var hit = Document.Items.LastOrDefault(i => i.Contains(new ModelPoint(p.X, p.Y)));
            if (hit != null)
            {
                if (_additive) Document.Select(Document.Selection.Contains(hit.Id) ? Document.Selection.Where(id => id != hit.Id) : Document.Selection.Append(hit.Id));
                else if (!Document.Selection.Contains(hit.Id)) Document.Select(new[] { hit.Id });
                _move = Document.Selection.Contains(hit.Id);
            }
            else _marquee = true;
        }
        _pointer = e.Pointer; e.Pointer.Capture(this); e.Handled = true;
        InvalidateVisual();
    }
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_pointer != e.Pointer) return;
        var p = e.GetPosition(this);
        if (_pan) Camera.PanBy(new Point(p.X - _last.X, p.Y - _last.Y));
        else _delta = Camera.ScreenDeltaToWorld(new Point(p.X - _start.X, p.Y - _start.Y));
        _last = p; InvalidateVisual(); e.Handled = true;
    }
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_pointer != e.Pointer) return;
        var p = e.GetPosition(this);
        var delta = Camera.ScreenDeltaToWorld(new Point(p.X - _start.X, p.Y - _start.Y));
        try
        {
            if (_move && Point.Distance(p, _start) >= 2)
                Document.TransformSelection(DocumentAffine.Translation(delta.X, delta.Y));
            else if (_marquee)
            {
                var rect = SelectionDragCoordinates.Calculate(Camera, _start, p).WorldBounds;
                var ids = Document.Items.Where(i =>
                {
                    var b = i.Bounds;
                    return rect.Contains(new Rect(b.MinX, b.MinY, b.Width, b.Height));
                }).Select(i => i.Id);
                Document.Select(_additive ? _initialSelection.Concat(ids) : ids);
            }
        }
        finally { CancelGesture(); }
        e.Handled = true;
    }
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) { base.OnPointerCaptureLost(e); CancelGesture(); }
    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (_pointer != null) return;
        var direction = WheelInputNormalizer.Direction(_wheel.Normalize(e.Delta.X, e.Delta.Y));
        if (direction != 0) Camera.ZoomAt(e.GetPosition(this), Math.Pow(1.1, direction));
        InvalidateVisual(); e.Handled = true;
    }
    public override void Render(DrawingContext context)
    {
        base.Render(context);
        context.DrawRectangle(new SolidColorBrush(Color.Parse("#242830")), null, new Rect(Bounds.Size));
        var scale = Camera.EffectivePixelsPerMillimeter;
        using (context.PushTransform(new Matrix(scale, 0, 0, scale, Camera.ScreenOrigin.X, Camera.ScreenOrigin.Y)))
        {
            context.DrawRectangle(Brushes.White, new Pen(Brushes.Gray, 1 / scale), new Rect(0, 0, Document.PageWidth, Document.PageHeight));
            foreach (var item in Document.Items)
            {
                var m = item.Transform;
                if (_move && Document.Selection.Contains(item.Id)) m = DocumentAffine.Translation(_delta.X, _delta.Y) * m;
                var style = item.VisualStyle;
                using (context.PushTransform(new Matrix(m.A, m.B, m.C, m.D, m.E, m.F)))
                using (context.PushOpacity(style.Opacity))
                {
                    var bounds = new Rect(0, 0, item.Width, item.Height);
                    var pen = new Pen(new SolidColorBrush(Color.FromUInt32(style.StrokeArgb)), style.StrokeWidth);
                    var fill = new SolidColorBrush(Color.FromUInt32(style.FillArgb));
                    switch (item.Kind)
                    {
                        case ItemKind.Rectangle: context.DrawRectangle(fill, pen, bounds); break;
                        case ItemKind.Ellipse: context.DrawEllipse(fill, pen, bounds); break;
                        case ItemKind.Text:
                            var text = new FormattedText(item.Text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(FontFamily.Default), 28, fill);
                            text.MaxTextWidth = item.Width;
                            text.MaxTextHeight = item.Height;
                            using (context.PushClip(bounds)) context.DrawText(text, default);
                            break;
                        case ItemKind.Image when item.Image is { } asset:
                            if (!_images.TryGetValue(asset, out var bitmap))
                            {
                                using var stream = new MemoryStream(asset.Bytes.ToArray());
                                bitmap = new Bitmap(stream); _images.Add(asset, bitmap);
                            }
                            context.DrawImage(bitmap, bounds); break;
                    }
                    if (Document.Selection.Contains(item.Id)) context.DrawRectangle(null,
                        new Pen(Brushes.DeepPink, 2 / (scale * m.MaxScale)), bounds.Inflate(3 / (scale * m.MaxScale)));
                }
            }
        }
        if (_marquee)
        {
            var rect = SelectionDragCoordinates.Calculate(Camera, _start, _last).ScreenBounds;
            context.DrawRectangle(null, new Pen(Brushes.DeepPink, 1), rect);
        }
    }
    public void Dispose()
    {
        CancelGesture(); Document.Changed -= OnDocumentChanged;
        foreach (var image in _images.Values) image.Dispose();
        _images.Clear();
    }
}
