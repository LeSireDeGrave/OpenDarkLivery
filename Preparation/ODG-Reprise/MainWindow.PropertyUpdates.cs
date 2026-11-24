// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.ViewModels;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private int _propertyUpdateDepth;
    private bool _propertyDocumentChanged;
    private bool _finishingPropertyUpdate;
    private PropertyUpdateKind _propertyUpdateKind;
    private readonly HashSet<IShape> _propertyUpdatedShapes = new();

    private IDisposable BeginPropertyUpdate(PropertyUpdateKind kind)
    {
        if (_propertyUpdateDepth++ == 0)
        {
            _propertyDocumentChanged = false;
            _propertyUpdatedShapes.Clear();
            _propertyUpdateKind = kind;
        }
        else if (kind > _propertyUpdateKind) _propertyUpdateKind = kind;
        return new PropertyUpdateScope(this);
    }

    private sealed class PropertyUpdateScope(MainWindow window) : IDisposable
    {
        private MainWindow? _window = window;
        public void Dispose()
        {
            var owner = _window;
            _window = null;
            owner?.EndPropertyUpdate();
        }
    }

    private void EndPropertyUpdate()
    {
        if (--_propertyUpdateDepth != 0) return;
        _finishingPropertyUpdate = true;
        try
        {
            if (_propertyDocumentChanged)
                OnDocumentStateChanged(_viewModel?.Document, EventArgs.Empty);
            else if (_propertyUpdatedShapes.Count > 0)
                _viewModel?.Document.NotifyModified();
            // The single document event also refreshes the browser rows.
        }
        finally
        {
            _finishingPropertyUpdate = false;
            _propertyDocumentChanged = false;
            _propertyUpdatedShapes.Clear();
        }
    }

    private bool TryRefreshPropertyPaint()
    {
        if (!_finishingPropertyUpdate || _propertyUpdateKind != PropertyUpdateKind.Paint ||
            _propertyUpdatedShapes.Count == 0 || DrawingCanvas == null || _viewModel == null ||
            _pathNodeEditing != null || _inlineTextEditor != null || _symmetryActive ||
            _booleanActive || _contourActive ||
            _viewModel.GetAllShapes().Any(shape => shape is LinkedCloneShape)) return false;

        // Reuse the existing render geometry. Special renderers keep the complete
        // redraw path, once per logical edit, including dependent linked clones.
        var visuals = new Dictionary<IShape, Control>();
        foreach (var control in DrawingCanvas.Children)
            if (control.Tag is IShape shape && _propertyUpdatedShapes.Contains(shape))
                if (!visuals.TryAdd(shape, control)) return false;
        foreach (var shape in _propertyUpdatedShapes)
            if (shape.VisualStyle.StainedGlass != null ||
                !visuals.TryGetValue(shape, out var control) ||
                (control is ShadowPresenter shadow ? shadow.Child : control) is not Avalonia.Controls.Shapes.Shape)
                return false;

        foreach (var shape in _propertyUpdatedShapes)
        {
            var control = visuals[shape];
            var shadow = control as ShadowPresenter;
            var painted = (Avalonia.Controls.Shapes.Shape)(shadow?.Child ?? control);
            painted.Stroke = ShapeStrokeBrush(shape);
            if (shape.VisualStyle.FillGradient == null)
                painted.Fill = ShapeFillBrush(shape, ShapePropertiesViewModel.CanFill(shape));
            if (shadow != null)
            {
                shadow.SetVisualOpacity(ShapeVisualOpacity(shape, _selectionPreview.Contains(shape)));
                shadow.InvalidateVisual();
            }
            else control.Opacity = ShapeVisualOpacity(shape, _selectionPreview.Contains(shape));
        }
        PublishPointerIndex();
        return true;
    }
}
