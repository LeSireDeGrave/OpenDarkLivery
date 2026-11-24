// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Globalization;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.ViewModels;
using OpenDarkLivery.Candidate.Viewport;
using OpenDarkLivery.Candidate.Views;
using WorldPoint = OpenDarkLivery.Candidate.Core.Point;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private readonly MeasurementSession _measurement = new();
    private Avalonia.Point? _measurementScreen;
    private bool _measurementShift;
    private bool _measurementGrid;
    private void OnMeasurementGridClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    { _measurementGrid = MeasurementGridMenu.IsChecked; CanvasViewport.RefreshPaintOverlay(); }
    private bool CanMeasure() => _viewModel != null && _inlineTextEditor == null && _pathCreation == null &&
        !_symmetryActive && !_booleanActive && !_contourActive && _resizePointer == null && _dragPointer == null &&
        _pathNodePointer == null && _bezierControlPointer == null;
    private void ToggleMeasurement()
    {
        if (_measurement.IsActive) { EndMeasurement(); return; }
        if (!CanMeasure()) return;
        if (_smartCutActive) CancelSmartCut();
        _measurement.Activate(); CanvasViewport.IsMeasuring = true;
        CanvasViewport.InteractionSurface.Cursor = new Cursor(StandardCursorType.Cross);
        CanvasViewport.InteractionSurface.Focus(); UpdateShellContext(); RedrawShapes();
    }
    private void EndMeasurement()
    {
        if (!_measurement.IsActive) return;
        _measurement.Clear(); _measurementScreen = null; _measurementShift = false;
        CanvasViewport.IsMeasuring = false; CanvasViewport.InteractionSurface.Cursor = new Cursor(StandardCursorType.Arrow);
        CanvasViewport.RefreshPaintOverlay(); if (_shellReady) { MainToolBar.Refresh(); UpdateShellContext(); }
        RedrawShapes();
    }
    private void UpdateMeasurementPoint()
    {
        if (!_measurement.IsActive || _measurementScreen is not { } screen || _viewModel == null || CanvasViewport.IsPanning) return;
        var viewport = CanvasViewport.ViewportState; var world = viewport.ScreenToWorld(screen);
        var grid = GridScaleCalculator.Calculate(CanvasViewport.InteractionSurface.Bounds.Width, viewport.EffectivePixelsPerMillimeter, viewport.ScreenOrigin.X);
        var step = _measurementGrid ? grid.ShowsMinorLines ? grid.MinorStep : grid.MajorStep : 0;
        _measurement.Move(new(world.X, world.Y), viewport.EffectivePixelsPerMillimeter, _measurementShift, _areSmartGuidesEnabled && _isSnapEnabled,
            (candidate, compatible) => _shapeSnapService.FindPoint(candidate,
                _viewModel.Document.Layers.Where(l => l.IsVisible).SelectMany(l => l.Shapes),
                CanvasViewport.AreGuidesVisible ? _viewModel.Document.Guides : Array.Empty<WorkspaceGuide>(),
                viewport.EffectivePixelsPerMillimeter, _isSnapEnabled, step, compatible));
    }
    private bool MeasurementPress(PointerPressedEventArgs e)
    {
        if (!_measurement.IsActive) return false;
        if (CanvasViewport.IsPanning || e.GetCurrentPoint(CanvasViewport.InteractionSurface).Properties.IsMiddleButtonPressed) return true;
        if (e.GetCurrentPoint(CanvasViewport.InteractionSurface).Properties.IsLeftButtonPressed)
        {
            _measurementScreen = e.GetPosition(CanvasViewport.InteractionSurface); _measurementShift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
            UpdateMeasurementPoint(); _measurement.Click(); CanvasViewport.InteractionSurface.Focus(); CanvasViewport.RefreshPaintOverlay();
        }
        e.Handled = true; return true;
    }
    private bool MeasurementMove(PointerEventArgs e)
    {
        if (!_measurement.IsActive) return false;
        _measurementScreen = e.GetPosition(CanvasViewport.InteractionSurface); _measurementShift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        if (!CanvasViewport.IsPanning) { CanvasViewport.InteractionSurface.Cursor = new Cursor(StandardCursorType.Cross); CanvasViewport.RefreshPaintOverlay(); }
        e.Handled = true; return true;
    }
    private bool MeasurementKey(KeyEventArgs e, bool down)
    {
        if (!_measurement.IsActive) return false;
        if (e.Key == Key.Escape && down) EndMeasurement();
        else if (e.Key is Key.LeftShift or Key.RightShift)
        { _measurementShift = down; CanvasViewport.RefreshPaintOverlay(); }
        else return true;
        e.Handled = true; return true;
    }
    private void DrawMeasurement()
    {
        if (!_measurement.IsActive) return;
        // Recompute the pending point after zoom/pan/layout; completed points stay in world coordinates.
        UpdateMeasurementPoint();
        if (!_editingPreferences.EditingGuides.ShowDistances) return;
        MeasurementOverlay.Draw(CanvasViewport.InteractionOverlayCanvas, _measurement, CanvasViewport.ViewportState,
            CanvasViewport.InteractionSurface.Bounds.Size, CultureInfo.CurrentCulture,
            _editingPreferences.EditingGuides.ShowAngles, _editingPreferences.EditingGuides.ShowAlignment);
    }
}
