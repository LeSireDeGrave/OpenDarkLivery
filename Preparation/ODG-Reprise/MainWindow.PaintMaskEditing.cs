// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;
using Point = OpenDarkLivery.Candidate.Core.Point;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private async Task LoadPaintMaskAsync()
    {
        if (_paintPropertiesDocument is not { Livery: { } project } document || IsFinalArtworkPreview) return;
        var file = (await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Importer un masque de carrosserie",
            FileTypeFilter = [new FilePickerFileType("Masque PNG") { Patterns = ["*.png"] }]
        })).SingleOrDefault()?.TryGetLocalPath();
        if (file == null || _paintPropertiesDocument != document || document.Livery != project) return;
        RunPaintAction(() => StagePaintMask(document, project, PaintMask.FromPng(file, project)));
    }

    private void RunPaintAction(Action action)
    {
        try { _paintError!.Text = ""; action(); }
        catch (Exception error) when (error is IOException or InvalidDataException or InvalidOperationException or ArgumentException
            or UnauthorizedAccessException)
        { _paintError!.Text = error.Message; }
    }

    private void StagePaintMask(Document document, LiveryProject project, PaintMask mask)
    {
        var protection = LiveryTextures.TechnicalImage(document, project.ProtectedLayer, project.ProtectedHash);
        if (project.ProtectedLayer != null && protection == null)
            throw new InvalidDataException("La protection de cette voiture est indisponible.");
        mask = BasePaint.ExcludeProtection(mask, protection);
        _paintDraft = mask;
        _paintDraftPreview?.Dispose();
        _paintDraftPreview = BuildMaskOverlay(mask, project);
        RefreshBasePaintPanel(document);
        RedrawShapes();
    }

    private void ConfirmPaintMask()
    {
        if (_paintPropertiesDocument is not { Livery: { } project } document || _paintDraft == null
            || IsFinalArtworkPreview || !VectorColor.TryParse(_paintColor!.ColorHex, out var color)) return;
        RunPaintAction(() =>
        {
            ApplyPaintEdit(document, project, _paintDraft, color, _paintOpacity!.Value ?? 1);
            CompactColorPickerControl.RecentColors.Add(color.ToHex());
            ResetPaintMaskEdit();
            ShowStudioCreation();
            RedrawShapes();
        });
    }

    private void StartPaintMaskTool(PaintMaskTool tool, bool subtract = false)
    {
        if (_paintPropertiesDocument is not { Livery: { } project } document || IsFinalArtworkPreview) return;
        EndColorTool();
        SelectCreationTool();
        SetArtworkView(ArtworkView.TemplateUv);
        _paintMaskTool = tool;
        _subtractPaintPolygon = subtract;
        _paintPoints.Clear();
        if (_paintDraft == null && project.Paint is { Origin: not "Free" } paint && BasePaint.Pixels(document, project) is { } pixels)
            RunPaintAction(() => StagePaintMask(document, project, PaintMask.FromPaint(paint, pixels)));
        CanvasViewport.InteractionSurface.Focus();
        CreationHint(tool == PaintMaskTool.Polygon
            ? "Cliquez sur le contour de la zone, puis utilisez « Ajouter la zone tracée »."
            : "Tracez sur l’atlas UV. Molette pour zoomer, bouton du milieu pour déplacer la vue.");
    }

    private void ResetPaintMaskEdit()
    {
        _paintMaskTool = PaintMaskTool.None;
        var pointer = _paintMaskPointer;
        _paintMaskPointer = null;
        pointer?.Capture(null);
        _paintPoints.Clear();
        _paintDraft = null;
        _paintDraftPreview?.Dispose();
        _paintDraftPreview = null;
        if (_paintPropertiesDocument is { } document) RefreshBasePaintPanel(document);
    }

    private void CapturePaintSelection(bool subtract)
    {
        if (_paintPropertiesDocument is not { Livery: { } project } document || IsFinalArtworkPreview) return;
        RunPaintAction(() =>
        {
            var shapes = _selectionService.GetSelectedShapes().Where(IsArtworkNodeInteractive).ToArray();
            if (shapes.Length == 0 || shapes.SelectMany(GroupHierarchy.RenderLeaves).Any(shape => shape is ImageShape or ITextShape))
                throw new InvalidOperationException("Sélectionnez une zone vectorielle remplie, tracée avec la plume ou le polygone.");
            var scene = RasterExportScene.Capture(document, RasterExportScope.Selection, shapes, null,
                shape => CreateShapeControl(shape), frameBounds: document.PageBounds);
            var image = LiveryTextures.ReadRenderedPng(scene.EncodeTexture(project.Width, project.Height));
            MergePaintMask(document, project, image, subtract);
        });
    }

    private void FinishPaintPolygon()
    {
        if (_paintMaskTool != PaintMaskTool.Polygon || _paintPropertiesDocument is not { Livery: { } project } document) return;
        RunPaintAction(() =>
        {
            if (_paintPoints.Count < 3) throw new InvalidOperationException("Placez au moins trois points sur le contour.");
            var zone = PaintMask.FromZones(project, [_paintPoints.ToArray()]);
            _paintPoints.Clear();
            CombinePaintMask(document, project, zone.Coverage, _subtractPaintPolygon);
        });
    }

    private void MergePaintMask(Document document, LiveryProject project, ImagePixels pixels, bool subtract)
    {
        var rgba = pixels.Rgba;
        var alpha = new byte[rgba.Length / 4];
        for (var i = 0; i < alpha.Length; i++) alpha[i] = rgba[i * 4 + 3];
        CombinePaintMask(document, project, alpha, subtract);
    }

    private void CombinePaintMask(Document document, LiveryProject project, byte[] delta, bool subtract)
    {
        var original = _paintDraft;
        if (original == null && project.Paint is { Origin: not "Free" } paint && BasePaint.Pixels(document, project) is { } pixels)
            original = PaintMask.FromPaint(paint, pixels);
        StagePaintMask(document, project, PaintMask.Combine(original, delta, subtract));
    }

    private static Bitmap BuildMaskOverlay(PaintMask mask, LiveryProject project)
    {
        var scale = Math.Min(1, 1024d / Math.Max(project.Width, project.Height));
        var width = Math.Max(1, (int)(project.Width * scale));
        var height = Math.Max(1, (int)(project.Height * scale));
        var rgba = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var value = mask.Coverage[y * project.Height / height * project.Width + x * project.Width / width];
            var i = (y * width + x) * 4;
            rgba[i] = (byte)(115 - value * 100 / 255);
            rgba[i + 1] = (byte)(23 + value * 207 / 255);
            rgba[i + 2] = 130;
            rgba[i + 3] = (byte)(40 + value * 73 / 255);
        }
        using var stream = new MemoryStream(LiveryTextures.EncodePng(width, height, rgba));
        return new Bitmap(stream);
    }

    private Point PaintMaskPosition(PointerEventArgs args)
    {
        var at = GetWorldPointerPosition(args);
        var page = _paintPropertiesDocument!.PageBounds;
        return new((at.X - page.MinX) / page.Width, (at.Y - page.MinY) / page.Height);
    }

    private bool PressPaintMaskPointer(PointerPressedEventArgs args)
    {
        if (_paintMaskTool == PaintMaskTool.None || _paintPropertiesDocument == null || CanvasViewport.IsPanning
            || !args.GetCurrentPoint(CanvasViewport.InteractionSurface).Properties.IsLeftButtonPressed) return false;
        var point = PaintMaskPosition(args);
        if (point.X < 0 || point.Y < 0 || point.X > 1 || point.Y > 1 || _paintPoints.Count >= 4096) return true;
        _paintPoints.Add(point);
        if (_paintMaskTool != PaintMaskTool.Polygon)
        {
            _paintMaskPointer = args.Pointer;
            args.Pointer.Capture(CanvasViewport.InteractionSurface);
        }
        CanvasViewport.RefreshPaintOverlay();
        args.Handled = true;
        return true;
    }

    private bool MovePaintMaskPointer(PointerEventArgs args)
    {
        if (_paintMaskPointer != args.Pointer || _paintPropertiesDocument == null) return false;
        if (_paintPoints.Count < 4096) _paintPoints.Add(PaintMaskPosition(args));
        CanvasViewport.RefreshPaintOverlay();
        args.Handled = true;
        return true;
    }

    private bool ReleasePaintMaskPointer(PointerReleasedEventArgs args)
    {
        if (_paintMaskPointer != args.Pointer || _paintPropertiesDocument is not { Livery: { } project } document) return false;
        _paintMaskPointer = null;
        args.Pointer.Capture(null);
        var points = _paintPoints.ToArray();
        _paintPoints.Clear();
        RunPaintAction(() => CombinePaintMask(document, project, PaintMask.Stroke(project, points), _paintMaskTool == PaintMaskTool.Eraser));
        args.Handled = true;
        return true;
    }

    private void DrawPaintMaskOverlay()
    {
        if (_paintPropertiesDocument is not { } document || IsFinalArtworkPreview) return;
        var page = document.PageBounds;
        var viewport = CanvasViewport.ViewportState;
        var overlay = CanvasViewport.InteractionOverlayCanvas;
        if (_paintDraftPreview != null)
        {
            var origin = viewport.WorldToScreen(new(page.MinX, page.MinY));
            var matrix = viewport.Transform;
            var image = new Image { Source = _paintDraftPreview, Width = page.Width, Height = page.Height,
                Stretch = Stretch.Fill, IsHitTestVisible = false,
                RenderTransformOrigin = new Avalonia.RelativePoint(0, 0, Avalonia.RelativeUnit.Relative),
                RenderTransform = new MatrixTransform(new Avalonia.Matrix(matrix.M11, matrix.M12, matrix.M21, matrix.M22, origin.X, origin.Y)) };
            overlay.Children.Add(image);
        }
        Avalonia.Point Project(Point point) => viewport.WorldToScreen(
            new(page.MinX + point.X * page.Width, page.MinY + point.Y * page.Height));
        if (_paintPoints.Count != 0)
            overlay.Children.Add(new Avalonia.Controls.Shapes.Polyline { Points = _paintPoints.Select(Project).ToArray(),
                Stroke = _paintMaskTool == PaintMaskTool.Eraser || _subtractPaintPolygon ? Brushes.MediumPurple : Brushes.SpringGreen,
                StrokeThickness = 2, IsHitTestVisible = false });
    }
}
