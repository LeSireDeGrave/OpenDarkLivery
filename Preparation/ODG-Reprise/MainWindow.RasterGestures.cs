// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;
using SkiaSharp;
using ScreenPoint = Avalonia.Point;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private SKPoint RasterPoint(ScreenPoint screen, Document document, (int Width, int Height) size)
    {
        var world = CanvasViewport.ViewportState.ScreenToWorld(screen);
        var page = document.PageBounds;
        return new((float)Math.Clamp((world.X - page.MinX) / page.Width * size.Width, -512, size.Width + 512),
            (float)Math.Clamp((world.Y - page.MinY) / page.Height * size.Height, -512, size.Height + 512));
    }

    private ScreenPoint RasterScreen(SKPoint pixel, Document document, (int Width, int Height) size)
    {
        var page = document.PageBounds;
        return CanvasViewport.ViewportState.WorldToScreen(
            new(page.MinX + pixel.X / size.Width * page.Width, page.MinY + pixel.Y / size.Height * page.Height));
    }

    private static double RasterPressure(PointerPoint point) =>
        point.Pointer.Type == PointerType.Pen && point.Properties.IsLeftButtonPressed ? Math.Clamp(point.Properties.Pressure, .03, 1) : 1;

    private static RasterSymmetry? ActiveRasterSymmetry(Document document, (int Width, int Height) size)
    {
        var axis = GuideAxes.Current(document.Guides);
        if (axis?.Symmetry is not { IsLive: true } settings || axis.Orientation == GuideOrientation.Inclined) return null;
        var page = document.PageBounds;
        var position = axis.Orientation == GuideOrientation.Horizontal
            ? (axis.PositionMm - page.MinY) / page.Height * size.Height
            : (axis.PositionMm - page.MinX) / page.Width * size.Width;
        return position > 0 && position < (axis.Orientation == GuideOrientation.Horizontal ? size.Height : size.Width)
            ? new(axis.Orientation, position, settings.SourceSide)
            : null;
    }

    private bool PressRasterPointer(PointerPressedEventArgs e)
    {
        var surface = CanvasViewport.InteractionSurface;
        var pointer = e.GetCurrentPoint(surface);
        if (!RasterActive || CanvasViewport.IsPanning || !pointer.Properties.IsLeftButtonPressed
            || _viewModel?.Document is not Document { Livery: { } project } document) return false;
        e.Handled = true;
#if ODL_STUDIO_3D
        if (_rasterPointer != null || _cancelSurfaceStroke != null) return true;
#else
        if (_rasterPointer != null) return true;
#endif
        surface.Focus();
        RasterStatus("");
        var size = RasterSize(project);
        var at = RasterPoint(pointer.Position, document, size);
        var x = (int)Math.Floor(at.X);
        var y = (int)Math.Floor(at.Y);
        if ((uint)x >= size.Width || (uint)y >= size.Height)
        {
            if (_rasterTool == RasterTool.Island)
                PickUvIsland(document, project, size, x, y, e.KeyModifiers);
            return true;
        }
        _rasterPosition = at;
        _rasterPressure = RasterPressure(pointer);
        if (RasterSelectionTool)
        {
            switch (_rasterTool)
            {
                case RasterTool.Wand:
                case RasterTool.Color:
                    ColorPixelSelection(document, project, size, x, y, e.KeyModifiers);
                    break;
                case RasterTool.Island:
                    PickUvIsland(document, project, size, x, y, e.KeyModifiers);
                    break;
                case RasterTool.Polygon:
                case RasterTool.UvAssist:
                    if (_rasterPoints.Count == 0) _rasterPolygonModifiers = e.KeyModifiers;
                    if (_rasterTool == RasterTool.UvAssist)
                        _rasterPosition = at = SnapUvVertex(at, document, project, size);
                    if (_rasterPoints.Count < 8192) _rasterPoints.Add(at);
                    if (e.ClickCount >= 2) CommitRasterSelection(document, project, _rasterPolygonModifiers | e.KeyModifiers);
                    else if (_rasterTool == RasterTool.UvAssist) RasterStatus("Entrée pour fermer · Retour arrière pour corriger");
                    break;
                default:
                    _rasterPoints.Clear();
                    _rasterPoints.Add(at);
                    _rasterPointer = e.Pointer;
                    e.Pointer.Capture(surface);
                    break;
            }
            CanvasViewport.RefreshPaintOverlay();
            return true;
        }
        var symmetry = ActiveRasterSymmetry(document, size);
        if (symmetry?.IsSource(at.X, at.Y) == false)
        {
            RasterStatus("Commencez le geste du côté source de l’axe de symétrie.");
            return true;
        }
        if (!BeginRasterStroke(document, project, size, symmetry: symmetry)) return true;
        var gesture = _rasterGesture!;
        if (_rasterTool == RasterTool.Bucket)
        {
            gesture.Stroke.Bucket(x, y, _rasterTolerance);
            CommitRasterStroke();
            return true;
        }
        _rasterPoints.Clear();
        _rasterPoints.Add(at);
        _rasterPointer = e.Pointer;
        e.Pointer.Capture(surface);
        if (RasterDabTool)
        {
            gesture.Stroke.Move(at, _rasterPressure);
            RequestRasterPreview(gesture);
            if (_rasterTool == RasterTool.Spray) _sprayClock.Start();
        }
        CanvasViewport.RefreshPaintOverlay();
        return true;
    }

    private bool MoveRasterPointer(PointerEventArgs e)
    {
        if (!RasterActive || CanvasViewport.IsPanning || _viewModel?.Document is not Document { Livery: { } project } document) return false;
        var size = RasterSize(project);
        var surface = CanvasViewport.InteractionSurface;
        var pointer = e.GetCurrentPoint(surface);
        var point = RasterPoint(pointer.Position, document, size);
        if (_rasterTool == RasterTool.UvAssist) point = SnapUvVertex(point, document, project, size);
        _rasterPosition = point;
        _rasterPressure = RasterPressure(pointer);
        if (_rasterPointer == e.Pointer)
        {
            if (_rasterGesture is { } gesture && RasterDabTool)
            {
                foreach (var sample in e.GetIntermediatePoints(surface))
                    gesture.Stroke.Move(RasterPoint(sample.Position, document, size), RasterPressure(sample));
                gesture.Stroke.Move(point, _rasterPressure);
                RequestRasterPreview(gesture);
            }
            else if (_rasterTool == RasterTool.Lasso && _rasterPoints.Count < 8192
                && SKPoint.Distance(_rasterPoints[^1], point) >= .8)
                _rasterPoints.Add(point);
        }
        if (_rasterTool == RasterTool.Island) ScheduleUvHover();
        else CanvasViewport.RefreshPaintOverlay();
        e.Handled = true;
        return true;
    }

    private bool ReleaseRasterPointer(PointerReleasedEventArgs e)
    {
        if (_rasterPointer != e.Pointer || _viewModel?.Document is not Document { Livery: { } project } document) return false;
        var pointer = e.GetCurrentPoint(CanvasViewport.InteractionSurface);
        var point = RasterPoint(pointer.Position, document, RasterSize(project));
        _rasterPosition = point;
        _rasterPointer = null;
        e.Pointer.Capture(null);
        _sprayClock.Stop();
        if (_rasterGesture is { } gesture)
        {
            if (_rasterTool == RasterTool.Gradient) gesture.Stroke.Gradient(_rasterPoints[0], point, _rasterOtherInk);
            else if (RasterDabTool) gesture.Stroke.FinishPath(point, _rasterPressure);
            CommitRasterStroke();
            _rasterPoints.Clear();
        }
        else
        {
            _rasterPoints.Add(point);
            CommitRasterSelection(document, project, e.KeyModifiers);
        }
        CanvasViewport.RefreshPaintOverlay();
        e.Handled = true;
        return true;
    }

    private bool BeginRasterStroke(Document document, LiveryProject project, (int Width, int Height) size,
        RasterBrush? projectedBrush = null, Func<SKPoint, double, IEnumerable<(int X, int Y, SKPoint Screen)>>? projection = null,
        Func<SKPoint, (int X, int Y)?>? center = null, RasterSymmetry? symmetry = null)
    {
        byte[]? coverage = null;
        if (_rasterScope == RasterPaintScope.Selection)
        {
            if (!ActiveUvIslandsMatch(document, project))
            {
                SetPixelSelection(null);
                RasterStatus("La carte UV ou le matériau a changé. Recréez la sélection.");
                return false;
            }
            if (_pixelSelection is not { } selected || selected.IsEmpty)
            {
                RasterStatus("Créez une sélection de pixels, ou choisissez Libre.");
                return false;
            }
            coverage = selected.Coverage;
        }
        else if (_rasterScope == RasterPaintScope.Uv)
        {
            coverage = RasterUvPaintCoverage(document, project, size);
            if (coverage == null)
            {
                ShowMissingRasterUvCoverage(document, project);
                return false;
            }
        }
        if (_limitToPaintable)
        {
            if (KnownPaintableSurfaces(document, project) is not { IsEmpty: false } paintable)
            {
                RasterStatus("Surfaces peinturables indisponibles pour cette limite.");
                return false;
            }
            coverage = PaintableIntersection(coverage, paintable);
        }
        if (coverage != null || projection != null)
            coverage = ProtectRasterScope(document, project, size, coverage ?? PixelSelection.All(size.Width, size.Height).Coverage);
        var originalLayer = _rasterTarget is { } target && document.Layers.Contains(target) && project.IsRasterLayer(target.Id)
            ? target : null;
        if (originalLayer is { IsLocked: true } or { IsVisible: false })
        {
            RasterStatus("Affichez et déverrouillez le calque de peinture sélectionné.");
            return false;
        }
        if (originalLayer == null && _rasterTool is RasterTool.Eraser or RasterTool.Smudge)
        {
            RasterStatus("Sélectionnez un calque de peinture contenant de la peinture.");
            return false;
        }
        _rasterGesture = CreateRasterGesture(document, project, size, originalLayer, coverage,
            projectedBrush ?? _rasterBrush, projection, center, symmetry);
        if (_rasterGesture == null) return false;
        if (_rasterTool != RasterTool.Bucket) RedrawShapes();
        return true;
    }

    private RasterGesture? CreateRasterGesture(Document document, LiveryProject project, (int Width, int Height) size,
        ILayer? originalLayer, byte[]? coverage, RasterBrush brush,
        Func<SKPoint, double, IEnumerable<(int X, int Y, SKPoint Screen)>>? projection = null,
        Func<SKPoint, (int X, int Y)?>? center = null, RasterSymmetry? symmetry = null)
    {
        var layer = originalLayer ?? NewRasterLayer(document);
        var settings = originalLayer == null ? new LiveryLayerSettings(layer.Id, Raster: new(size.Width, size.Height)) : project.Settings(layer);
        if (settings.Raster is not { } raster || (raster.Width, raster.Height) != size)
        {
            RasterStatus("Ce calque de peinture a une autre résolution. Créez un calque pour la résolution actuelle.");
            return null;
        }
        var tiles = RasterPaintLayers.Read(document, layer.Shapes, size.Width, size.Height);
        var stroke = new RasterPaintStroke(size.Width, size.Height, tiles, coverage, _rasterTool, brush, _rasterInk, projection, center, symmetry);
        var visual = new RasterPaintLayerControl(document, layer, settings, layer.Shapes);
        return new(document, project, layer, originalLayer == null, settings, tiles, stroke, visual);
    }

    private void CommitRasterStroke()
    {
        if (_rasterGesture is not { } gesture) return;
        _rasterGesture = null;
        if (PrepareRasterChange(gesture) is not { } changes) { RedrawShapes(); return; }
        gesture.Document.History.Push(new LiveryEdit(RasterToolName(_rasterTool), () => changes(true), () => changes(false)));
        if (gesture.IsNew) SelectRasterLayer(gesture.Layer);
        RedrawShapes();
    }

    private Action<bool>? PrepareRasterChange(RasterGesture gesture)
    {
        var (document, project, layer, isNew, settings, originals, stroke, _) = gesture;
        if (document.Livery != project || !isNew && (!document.Layers.Contains(layer) || layer.IsLocked || !layer.IsVisible))
        {
            return null;
        }
        var changes = new List<(ImageShape? Before, ImageShape? After)>();
        var raster = settings.Raster!;
        foreach (var key in stroke.Changed)
        {
            var before = originals.GetValueOrDefault(key);
            var pixels = stroke.Finish(key);
            if (ReferenceEquals(before?.AvailablePixels, pixels)) continue;
            var after = pixels == null ? null : RasterPaintLayers.MakeTile(document, raster.Width, raster.Height, key, pixels, before?.Id);
            changes.Add((before, after));
        }
        if (changes.Count == 0) return null;
        var regions = changes.Select(change => (change.After ?? change.Before)!.GetWorldBounds()).ToArray();
        var changed = new ShapeBounds(regions.Min(region => region.MinX), regions.Min(region => region.MinY),
            regions.Max(region => region.MaxX), regions.Max(region => region.MaxY));
        var updated = isNew ? WithRasterSettings(project, settings) : project;
        return Apply;

        void Apply(bool forward)
        {
            document.RasterChangeBounds = changed;
            using var rows = _objectBrowser?.DeferRefresh();
            using var batch = document.DeferStateChanges();
            if (forward && isNew) { document.AddLayer(layer); document.Livery = updated; }
            foreach (var change in changes)
            {
                var remove = forward ? change.Before : change.After;
                var add = forward ? change.After : change.Before;
                if (remove != null) layer.Shapes.Remove(remove);
                if (add != null) layer.Shapes.Add(add);
            }
            if (!forward && isNew)
            {
                document.Livery = project;
                document.RemoveLayer(layer);
            }
        }
    }

    private void CancelRasterGesture()
    {
        var redraw = _rasterGesture != null;
        var dirty = _rasterGesture?.DraftBounds;
        _rasterGesture = null;
        _queuedRasterPreview = null;
        _sprayClock.Stop();
        var pointer = _rasterPointer;
        _rasterPointer = null;
        _rasterPoints.Clear();
        pointer?.Capture(null);
#if ODL_STUDIO_3D
        if (dirty is { } region) _refreshRasterWorkshop?.Invoke(region);
#endif
        if (redraw) RedrawShapes();
    }

    private bool RasterKey(KeyEventArgs e)
    {
        if (!RasterActive || e.Source is TextBox or NumericUpDown
            || _viewModel?.Document is not Document { Livery: { } project } document) return false;
        if (e.Key == Key.Escape)
        {
#if ODL_STUDIO_3D
            if (_cancelSurfaceStroke is { } stop) stop();
            else
#endif
            if (_rasterPointer != null || _rasterPoints.Count > 0) { CancelRasterGesture(); CanvasViewport.RefreshPaintOverlay(); }
            else if (_pixelSelection != null) SetPixelSelection(null);
            else StopRasterTool();
            return e.Handled = true;
        }
        if (_rasterTool is RasterTool.Polygon or RasterTool.UvAssist && _rasterPoints.Count > 0)
        {
            if (e.Key == Key.Enter) { CommitRasterSelection(document, project, _rasterPolygonModifiers | e.KeyModifiers); return e.Handled = true; }
            if (e.Key == Key.Back) { _rasterPoints.RemoveAt(_rasterPoints.Count - 1); CanvasViewport.RefreshPaintOverlay(); return e.Handled = true; }
        }
        if (!e.KeyModifiers.HasFlag(KeyModifiers.Control) && !e.KeyModifiers.HasFlag(KeyModifiers.Meta)) return false;
        switch (e.Key)
        {
            case Key.A:
                var (w, h) = RasterSize(project);
                SetPixelSelection(PixelSelection.All(w, h)); break;
            case Key.I: ChangePixelSelection(selection => selection.Invert()); break;
            case Key.D: SetPixelSelection(null); break;
            case Key.Z or Key.Y when _rasterPointer != null: CancelRasterGesture(); CanvasViewport.RefreshPaintOverlay(); break;
            default: return false;
        }
        return e.Handled = true;
    }

    private void ColorPixelSelection(Document document, LiveryProject project, (int Width, int Height) size,
        int x, int y, KeyModifiers modifiers)
    {
        VectorColor Sample(int col, int row, byte[] pixels)
        {
            var i = (row * size.Width + col) * 4;
            return new(pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]);
        }
        var pixels = CaptureLiveryPaint(document, project, null, size.Width, size.Height,
            preserveAlpha: true, applyUvPadding: false, matchWorkingVisibility: true);
        var seed = Sample(x, y, pixels);
        bool Matches(int col, int row) => PixelSelection.Similar(Sample(col, row, pixels), seed, _rasterTolerance);
        if (_rasterTool == RasterTool.Wand)
        {
            MergePixelSelection(PixelSelection.Flood(size.Width, size.Height, x, y, Matches), modifiers);
            return;
        }
        var coverage = new byte[checked(size.Width * size.Height)];
        for (var row = 0; row < size.Height; row++)
        for (var col = 0; col < size.Width; col++)
            if (Matches(col, row)) coverage[row * size.Width + col] = 255;
        MergePixelSelection(new(size.Width, size.Height, coverage), modifiers);
    }

    private void CommitRasterSelection(Document document, LiveryProject project, KeyModifiers modifiers)
    {
        if (_rasterPoints.Count >= (_rasterTool is RasterTool.Rectangle or RasterTool.Ellipse ? 2 : 3))
        {
            var size = RasterSize(project);
            MergePixelSelection(PixelSelection.Shape(size.Width, size.Height, _rasterTool, _rasterPoints), modifiers,
                _rasterTool == RasterTool.UvAssist && _snapUvWireframe && _uvAssistInk.HasValue
                    ? UvEntryOrigin.WireframeAssisted : UvEntryOrigin.UserSelection);
            if (_rasterTool == RasterTool.UvAssist)
            {
                _rasterScope = RasterPaintScope.Selection;
                RasterStatus("Contour sélectionné · affinez ou mémorisez dans Profil UV.");
            }
        }
        _rasterPoints.Clear();
        CanvasViewport.RefreshPaintOverlay();
    }

    private void MergePixelSelection(PixelSelection selection, KeyModifiers modifiers, UvEntryOrigin origin = UvEntryOrigin.UserSelection)
    {
        var combine = (modifiers.HasFlag(KeyModifiers.Shift), modifiers.HasFlag(KeyModifiers.Alt)) switch
        {
            (true, true) => PixelSelectionOperation.Intersect,
            (true, false) => PixelSelectionOperation.Add,
            (false, true) => PixelSelectionOperation.Subtract,
            _ => _pixelSelectionOperation
        };
        if (_pixelSelection is { } previous) SetPixelSelection(previous.Combine(selection, combine));
        else if (combine is PixelSelectionOperation.Replace or PixelSelectionOperation.Add) SetPixelSelection(selection);
        else return;
        _uvSelectionOrigin = origin;
    }

    private void ChangePixelSelection(Func<PixelSelection, PixelSelection> change)
    {
        if (_pixelSelection is { } selection) SetPixelSelection(change(selection));
    }

    private void SetPixelSelection(PixelSelection? selection)
    {
        _chosenUvIslands = [];
        _chosenUvAtlas = null;
        _pixelSelection = selection;
        _pixelOutline = selection == null || selection.IsEmpty ? null
            : ReferenceEquals(selection, _uvHoverSelection) ? _uvHoverOutline : SelectionOutline(selection);
        if (selection == null) _uvSelectionOrigin = UvEntryOrigin.UserSelection;
        CanvasViewport.RefreshPaintOverlay();
#if ODL_STUDIO_3D
        _refreshWorkshopUvSelection?.Invoke();
#endif
    }

    private static StreamGeometry SelectionOutline(PixelSelection selection)
    {
        var factor = Math.Max(1, (int)Math.Ceiling(Math.Max(selection.Width, selection.Height) / 1536d));
        var width = (selection.Width + factor - 1) / factor;
        var height = (selection.Height + factor - 1) / factor;
        var flags = new bool[width * height];
        foreach (var (x, y) in selection.CoveredPixels())
            flags[y / factor * width + x / factor] |= selection.Coverage[y * selection.Width + x] >= 128;
        bool Inside(int x, int y) => (uint)x < width && (uint)y < height && flags[y * width + x];
        var outline = new StreamGeometry();
        using var drawing = outline.Open();
        for (var y = 0; y <= height; y++)
            Runs(width, x => Inside(x, y - 1) != Inside(x, y), (a, b) => Add(a, y, b, y));
        for (var x = 0; x <= width; x++)
            Runs(height, y => Inside(x - 1, y) != Inside(x, y), (a, b) => Add(x, a, x, b));
        return outline;

        void Add(int x1, int y1, int x2, int y2)
        {
            drawing.BeginFigure(new(Math.Min(selection.Width, x1 * factor), Math.Min(selection.Height, y1 * factor)), false);
            drawing.LineTo(new(Math.Min(selection.Width, x2 * factor), Math.Min(selection.Height, y2 * factor)));
            drawing.EndFigure(false);
        }
        static void Runs(int count, Func<int, bool> edge, Action<int, int> add)
        {
            var start = -1;
            for (var i = 0; i <= count; i++)
            {
                if (i < count && edge(i)) { if (start < 0) start = i; }
                else if (start >= 0) { add(start, i); start = -1; }
            }
        }
    }

    private void DrawRasterPaintingOverlay()
    {
        if ((!RasterActive && _pixelOutline == null) || _viewModel?.Document is not Document { Livery: { } project } document) return;
        var size = RasterSize(project);
        var origin = RasterScreen(new(0, 0), document, size);
        var x = RasterScreen(new(size.Width, 0), document, size) - origin;
        var y = RasterScreen(new(0, size.Height), document, size) - origin;
        var overlay = CanvasViewport.InteractionOverlayCanvas;
        var transform = new MatrixTransform(new Matrix(x.X / size.Width, x.Y / size.Width,
            y.X / size.Height, y.Y / size.Height, origin.X, origin.Y));
        if (_rasterTool == RasterTool.Island && _uvHoverOutline is { } preview && !ReferenceEquals(preview, _pixelOutline))
        {
            preview.Transform = transform;
            overlay.Children.Add(new Avalonia.Controls.Shapes.Path { Name = "UvHoverOutline", Data = preview, Stroke = Brushes.Black,
                StrokeThickness = 2, Stretch = Stretch.None, IsHitTestVisible = false });
            overlay.Children.Add(new Avalonia.Controls.Shapes.Path { Data = preview, Stroke = Brushes.White,
                StrokeThickness = 1, StrokeDashArray = [1, 2], Stretch = Stretch.None, IsHitTestVisible = false });
        }
        if (_pixelOutline is { } outline)
        {
            outline.Transform = transform;
            overlay.Children.Add(new Avalonia.Controls.Shapes.Path { Data = outline, Stroke = Brushes.Black,
                StrokeThickness = 2, Stretch = Stretch.None, IsHitTestVisible = false });
            overlay.Children.Add(new Avalonia.Controls.Shapes.Path { Data = outline, Stroke = Brushes.White,
                StrokeThickness = 1, StrokeDashArray = [4, 3], Stretch = Stretch.None, IsHitTestVisible = false });
        }
        if (!RasterActive || _rasterPosition is not { } at) return;
        var screen = RasterScreen(at, document, size);
        if (_rasterTool == RasterTool.Island && _uvHoverLabel is { } label)
        {
            var caption = WorkshopPanel(WorkshopSecondary(label), 4);
            caption.MaxWidth = Math.Min(380, overlay.Bounds.Width);
            caption.IsHitTestVisible = false;
            Canvas.SetLeft(caption, Math.Max(0, Math.Min(screen.X + 12, overlay.Bounds.Width - caption.MaxWidth)));
            Canvas.SetTop(caption, Math.Max(0, screen.Y - 25));
            overlay.Children.Add(caption);
        }
        if (_rasterTool == RasterTool.UvAssist)
        {
            DrawEllipse(screen, 8, 8, Brushes.Black, 2.5);
            DrawEllipse(screen, 8, 8, Brushes.White, 1);
        }
        if (RasterDabTool)
        {
            var diameter = _rasterBrush.Diameter * Math.Sqrt(_rasterBrush.Pressure ? _rasterPressure : 1);
            var width = Math.Max(2, diameter * (Math.Abs(x.X) / size.Width + Math.Abs(y.X) / size.Height));
            var height = Math.Max(2, diameter * (Math.Abs(x.Y) / size.Width + Math.Abs(y.Y) / size.Height));
            DrawEllipse(screen, width, height, Brushes.Black, 2.5);
            DrawEllipse(screen, width, height, Brushes.White, 1);
            if (ActiveRasterSymmetry(document, size) is { } axis && axis.IsSource(at.X, at.Y))
            {
                var reflected = RasterScreen(axis.Reflect(at), document, size);
                if (reflected != screen)
                {
                    DrawEllipse(reflected, width, height, Brushes.Black, 2.5);
                    DrawEllipse(reflected, width, height, Brushes.White, 1);
                }
            }
        }
        if (_rasterPoints.Count == 0) return;
        var start = RasterScreen(_rasterPoints[0], document, size);
        if (_rasterTool is RasterTool.Rectangle or RasterTool.Ellipse)
        {
            Avalonia.Controls.Shapes.Shape draftOutline = _rasterTool == RasterTool.Rectangle
                ? new Avalonia.Controls.Shapes.Rectangle() : new Avalonia.Controls.Shapes.Ellipse();
            draftOutline.Stroke = Brushes.White;
            draftOutline.StrokeThickness = 1.2;
            draftOutline.StrokeDashArray = [4, 3];
            draftOutline.Width = Math.Abs(screen.X - start.X);
            draftOutline.Height = Math.Abs(screen.Y - start.Y);
            draftOutline.IsHitTestVisible = false;
            Canvas.SetLeft(draftOutline, Math.Min(screen.X, start.X));
            Canvas.SetTop(draftOutline, Math.Min(screen.Y, start.Y));
            overlay.Children.Add(draftOutline);
        }
        else if (_rasterTool is RasterTool.Lasso or RasterTool.Polygon or RasterTool.UvAssist or RasterTool.Gradient)
            overlay.Children.Add(new Avalonia.Controls.Shapes.Polyline
            {
                Points = _rasterPoints.Select(point => RasterScreen(point, document, size)).Append(screen).ToList(),
                Stroke = Brushes.White, StrokeThickness = 1.5, StrokeDashArray = [4, 3], IsHitTestVisible = false
            });

        void DrawEllipse(ScreenPoint center, double width, double height, IBrush ink, double thickness)
        {
            var visual = new Avalonia.Controls.Shapes.Ellipse { Width = width, Height = height, Stroke = ink,
                StrokeThickness = thickness, IsHitTestVisible = false };
            Canvas.SetLeft(visual, center.X - width / 2);
            Canvas.SetTop(visual, center.Y - height / 2);
            overlay.Children.Add(visual);
        }
    }
}
