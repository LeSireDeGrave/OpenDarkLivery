// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Views;
using CanvasShape = Avalonia.Controls.Shapes.Shape;
using WorldPoint = OpenDarkLivery.Candidate.Core.Point;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private ShapeType? _dragCreationTool;
    private IPointer? _creationPointer;
    private Avalonia.Point _creationScreenStart;
    private WorldPoint _creationStart;
    private CanvasShape? _creationPreview;
    private TextBlock? _artworkInteractionHint;
    private Control? _workshopCreationTools;

    private bool IsFinalArtworkPreview => _artworkView is ArtworkView.FinalExport or ArtworkView.Variant;

    private void CreationHint(string message)
    {
        if (_artworkInteractionHint == null) return;
        _artworkInteractionHint.Text = message;
        _artworkInteractionHint.IsVisible = message.Length != 0;
    }

    private void SelectCreationTool()
    {
        StopRasterTool();
        if (_colorTool!=ColorTool.None) EndColorTool();
        if (_paintDraft!=null || _paintMaskTool!=PaintMaskTool.None) ResetPaintMaskEdit();
        EndInlineTextEditing();
        CancelImagePlacement();
        CancelDragCreation();
        if (_pathCreation != null) CancelPathCreation();
        if (_pathNodeEditing != null) ExitPathEditing();
        _textTool.Reset();
        CanvasViewport.InteractionSurface.Cursor = new Cursor(StandardCursorType.Arrow);
        CanvasViewport.InteractionSurface.Focus();
        CreationHint("");
        RedrawShapes();
    }

    private void BeginDragCreation(ShapeType type)
    {
        _dragCreationTool = type;
        CanvasViewport.InteractionSurface.Cursor = new Cursor(StandardCursorType.Cross);
        CanvasViewport.InteractionSurface.Focus();
        RefreshTransformationSelection();
        CreationHint(type switch
        {
            ShapeType.Rectangle => "Glissez pour tracer un rectangle.",
            ShapeType.Ellipse => "Glissez pour tracer une ellipse.",
            ShapeType.Line => "Glissez du début à la fin du segment.",
            _ => "Glissez pour tracer un polygone régulier."
        });
    }

    private bool PressDragCreation(PointerPressedEventArgs e, Avalonia.Point screen, Avalonia.Point world)
    {
        if (_dragCreationTool is not { } type) return false;
        _creationPointer = e.Pointer;
        _creationScreenStart = screen;
        _creationStart = new(world.X, world.Y);
        _creationPreview = type switch
        {
            ShapeType.Line => new Avalonia.Controls.Shapes.Line(),
            ShapeType.Ellipse => new Avalonia.Controls.Shapes.Ellipse(),
            ShapeType.RegularPolygon => new Avalonia.Controls.Shapes.Polygon(),
            _ => new Avalonia.Controls.Shapes.Rectangle()
        };
        var ink = SemanticThemeResource.GetBrush(this, "CanvasSelectionBrush", "AccentBrush");
        _creationPreview.Fill = ink;
        if (_creationPreview is Avalonia.Controls.Shapes.Line)
        {
            _creationPreview.Stroke = ink;
            _creationPreview.StrokeThickness = 2 / CanvasViewport.ViewportState.EffectivePixelsPerMillimeter;
        }
        _creationPreview.Opacity = 0.55;
        _creationPreview.IsHitTestVisible = false;
        DrawingCanvas.Children.Add(_creationPreview);
        UpdateDragCreation(world);
        e.Pointer.Capture(CanvasViewport.InteractionSurface);
        e.Handled = true;
        return true;
    }

    private void UpdateDragCreation(Avalonia.Point world)
    {
        if (_creationPreview is not { } preview) return;
        if (preview is Avalonia.Controls.Shapes.Line line)
        {
            line.StartPoint = new(_creationStart.X, _creationStart.Y);
            line.EndPoint = world;
            return;
        }
        if (preview is Avalonia.Controls.Shapes.Polygon polygon)
        {
            var centerX = (_creationStart.X + world.X) / 2;
            var centerY = (_creationStart.Y + world.Y) / 2;
            var radiusX = Math.Abs(_creationStart.X - world.X) / 2;
            var radiusY = Math.Abs(_creationStart.Y - world.Y) / 2;
            polygon.Points = Enumerable.Range(0, 6).Select(i =>
            {
                var angle = Math.PI * (i / 3d - .5);
                return new Avalonia.Point(centerX + radiusX * Math.Cos(angle), centerY + radiusY * Math.Sin(angle));
            }).ToList();
            return;
        }
        Canvas.SetLeft(preview, Math.Min(_creationStart.X, world.X));
        Canvas.SetTop(preview, Math.Min(_creationStart.Y, world.Y));
        preview.Width = Math.Abs(world.X - _creationStart.X);
        preview.Height = Math.Abs(world.Y - _creationStart.Y);
    }

    private bool ReleaseDragCreation(PointerReleasedEventArgs e)
    {
        if (e.Pointer != _creationPointer || _dragCreationTool is not { } type) return false;
        var screen = e.GetPosition(CanvasViewport.InteractionSurface);
        var world = GetWorldPointerPosition(e);
        var dx = Math.Abs(screen.X - _creationScreenStart.X);
        var dy = Math.Abs(screen.Y - _creationScreenStart.Y);
        bool dimensions = type == ShapeType.Line ? dx >= 3 || dy >= 3 : dx >= 3 && dy >= 3;
        var start = _creationStart;
        CancelDragCreation();
        if (dimensions)
        {
            var shape = type == ShapeType.Line ? new LineShape(start, new(world.X, world.Y))
                : ShapeCatalog.CreateDefault(type, new((start.X + world.X) / 2, (start.Y + world.Y) / 2));
            if (type != ShapeType.Line) shape.Resize(Math.Abs(world.X - start.X), Math.Abs(world.Y - start.Y));
            CommitDrawnShape(shape);
        }
        else
        {
            BeginDragCreation(type);
            CreationHint("Glissez sur le dessin pour donner une largeur et une hauteur à la forme.");
        }
        e.Handled = true;
        return true;
    }

    private void CancelDragCreation()
    {
        var pointer = _creationPointer;
        _creationPointer = null;
        if (_creationPreview != null) DrawingCanvas.Children.Remove(_creationPreview);
        _creationPreview = null;
        if (_dragCreationTool == null) return;
        _dragCreationTool = null;
        CanvasViewport.InteractionSurface.Cursor = new Cursor(StandardCursorType.Arrow);
        CreationHint("");
        pointer?.Capture(null);
        RefreshTransformationSelection();
    }

    private bool CommitDrawnShape(IShape shape)
    {
        if (IsFinalArtworkPreview || _viewModel == null) return false;
        if (!_viewModel.AddDrawnShape(shape, _selectionService.GetSelectedShapes().ToArray(), SelectHistoryShapes))
        {
            CreationHint("Rendez visible et déverrouillez un calque pour dessiner.");
            return false;
        }
        _lastTransformBodyClick = null;
        _groupEditPath.Clear();
        SelectHistoryShapes([shape]);
        UpdateSelectionUI();
        RedrawShapes();
        CreationHint("");
        UpdateRecentShapes();
        return true;
    }
}
