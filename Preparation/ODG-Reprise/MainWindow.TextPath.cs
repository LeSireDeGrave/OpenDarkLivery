// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.ViewModels;
using OpenDarkLivery.Candidate.Views;
using WorldPoint = OpenDarkLivery.Candidate.Core.Point;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private UiCommand? _placeTextOnPath, _removeTextFromPath, _reverseTextOnPath;
    private TextShape? _textPathDrag;
    private IShapeStateSnapshot? _textPathDragBefore;
    private Control? _textPathHandle;
    private bool _textPathCharacterSelection;
    private int _textPathSelectionAnchor;
    private double _textPathGrabOffsetMm;
    private IPointer? _textPathPointer;

    private void InitializeTextPathCommands()
    {
        _placeTextOnPath = new(() =>
        {
            EndInlineTextEditing();
            TextPathService.Place(_viewModel!.Document, _selectionService.GetSelectedShapes(), SelectHistoryShapes);
            RefreshAfterHistory();
        }, () => _viewModel != null && TextPathService.CanPlace(_viewModel.Document, _selectionService.GetSelectedShapes()));
        _removeTextFromPath = new(() =>
        {
            EndInlineTextEditing();
            TextPathService.Remove(_viewModel!.Document, _selectionService.GetSelectedShapes(), SelectHistoryShapes);
            RefreshAfterHistory();
        }, () => _viewModel != null && TextPathService.CanRemove(_viewModel.Document, _selectionService.GetSelectedShapes()));
        _reverseTextOnPath = new(() =>
        {
            EndInlineTextEditing();
            if (_selectionService.GetSelectedShapes() is [ITextShape text])
                TextPathService.Change(_viewModel!.Document, text, b => b with { Reversed = !b.Reversed }, "Retourner le texte", SelectHistoryShapes);
            RefreshAfterHistory();
        }, () => _viewModel != null && TextPathService.CanRemove(_viewModel.Document, _selectionService.GetSelectedShapes()));
        foreach (var (key, command, prefix, icon) in new[]
                 { ("Place", _placeTextOnPath, "PlaceTextOnPath", "path"), ("Remove", _removeTextFromPath, "RemoveTextFromPath", "text"), ("Reverse", _reverseTextOnPath, "ReverseTextOnPath", "rotate") })
        {
            command.SetContext(() => { EndMeasurement(); EndColorTool(); },
                () => !_symmetryActive && !_booleanActive && !_contourActive);
            BindTextPathMenus(command, this.FindControl<MenuItem>(prefix + "MenuItem")!,
                CanvasViewport.FindControl<MenuItem>(prefix + "ContextMenuItem")!);
            UiCommands.Register("text.path." + key, command, TextPathLabel(key), "text");
            _textActions.Add(new ShellAction("text.path." + key, TextPathLabel(key), icon, "text", command));
        }
        BindTextPathProperties();
        App.LanguageChanged += RefreshTextPathLanguage;
        Closed += (_, _) => App.LanguageChanged -= RefreshTextPathLanguage;
    }
    internal static void BindTextPathMenus(UiCommand command, MenuItem main, MenuItem context)
    {
        main.Command = context.Command = command;
        void Refresh() => main.IsEnabled = context.IsEnabled = command.CanExecute(null);
        // Avalonia otherwise postpones a closed MenuItem's CanExecute evaluation.
        command.CanExecuteChanged += (_, _) => Refresh();
        Refresh();
    }
    private string TextPathLabel(string key) => this.TryFindResource("TextPath." + key, out var value) && value is string s ? s : key;
    private void RefreshTextPathLanguage()
    {
        for (var i = 0; i < _textActions.Count; i++)
            if (_textActions[i].Id.StartsWith("text.path.", StringComparison.Ordinal))
                _textActions[i] = _textActions[i] with { Label = TextPathLabel(_textActions[i].Id[10..]) };
        UpdateShellContext();
    }
    private void BindTextPathProperties()
    {
        if (_placeTextOnPath == null || _removeTextFromPath == null || _reverseTextOnPath == null) return;
        _shapeProperties?.ConfigureTextPath(() => _viewModel!.Document, _placeTextOnPath, _removeTextFromPath, _reverseTextOnPath, SelectHistoryShapes, EndInlineTextEditing);
    }
    private void RefreshTextPathCommands()
    {
        _placeTextOnPath?.RaiseCanExecuteChanged(); _removeTextFromPath?.RaiseCanExecuteChanged(); _reverseTextOnPath?.RaiseCanExecuteChanged();
    }
    private void DrawTextPathHandle()
    {
        if (_textPathHandle != null) DrawingCanvas.Children.Remove(_textPathHandle);
        _textPathHandle = null;
        if (!_editingPreferences.EditingGuides.ShowHandles) return;
        if (_inlineEditedText != null || _selectionService.GetSelectedShapes() is not [TextShape { PathBinding: not null, PathVisualState: { } visual }]) return;
        var scale = CanvasViewport.ViewportState.EffectivePixelsPerMillimeter;
        var handle = new Avalonia.Controls.Shapes.Ellipse
        {
            Width = 8 / scale, Height = 8 / scale, StrokeThickness = 1 / scale,
            Fill = SemanticThemeResource.GetBrush(this, "AccentBrush"), Stroke = Brushes.White,
            IsHitTestVisible = false, UseLayoutRounding = false
        };
        Canvas.SetLeft(handle, visual.Anchor.X - handle.Width / 2); Canvas.SetTop(handle, visual.Anchor.Y - handle.Height / 2);
        DrawingCanvas.Children.Add(handle); _textPathHandle = handle;
    }
    private bool TextPathPointerPress(PointerPressedEventArgs e)
    {
        if (_measurement.IsActive || _colorTool != ColorTool.None || _symmetryActive || _booleanActive || _contourActive ||
            _textTool.IsCreationActive || !e.GetCurrentPoint(CanvasViewport.InteractionSurface).Properties.IsLeftButtonPressed || CanvasViewport.IsPanning) return false;
        var point = GetWorldPointerPosition(e); var world = new WorldPoint(point.X, point.Y);
        var tolerance = EditingInteractionMetrics.ScreenHitTolerancePx / CanvasViewport.ViewportState.EffectivePixelsPerMillimeter;
        if (_inlineEditedText is TextShape { PathBinding: not null, PathVisualState: { } editVisual } &&
            _inlineTextVisual?.PathLayout is { } editing && editVisual.DistanceToInk(world) <= tolerance && _inlineTextEditor is { } editor)
        {
            var index = editing.HitCharacter(world);
            _textPathSelectionAnchor = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? editor.SelectionStart : index;
            editor.CaretIndex = index; editor.SelectionStart = _textPathSelectionAnchor; editor.SelectionEnd = index; editor.Focus();
            _textPathCharacterSelection = true; _textPathPointer = e.Pointer;
            e.Pointer.Capture(CanvasViewport.InteractionSurface); e.Handled = true; return true;
        }
        if (_inlineEditedText != null || e.ClickCount > 1 || _selectionService.GetSelectedShapes() is not [TextShape { PathBinding: not null, PathVisualState: { } visual } text] ||
            IsEffectivelyLocked(text) || (visual.Anchor.DistanceTo(world) > 7 / CanvasViewport.ViewportState.EffectivePixelsPerMillimeter && visual.DistanceToInk(world) > tolerance) ||
            !text.TryResolvePathGeometry(out var path)) return false;
        _textPathDrag = text; _textPathDragBefore = ShapeStateCapture.Capture(text);
        _textPathPointer = e.Pointer;
        _textPathGrabOffsetMm = text.PathBinding.PositionMm - path.ClosestDistance(world);
        e.Pointer.Capture(CanvasViewport.InteractionSurface); e.Handled = true; return true;
    }
    private bool TextPathPointerMove(PointerEventArgs e)
    {
        if (!_textPathCharacterSelection && _textPathDrag == null) return false;
        var point = GetWorldPointerPosition(e); var world = new WorldPoint(point.X, point.Y);
        if (_textPathCharacterSelection && _inlineTextVisual?.PathLayout is { } editing && _inlineTextEditor is { } editor)
        {
            editor.SelectionStart = _textPathSelectionAnchor; editor.SelectionEnd = editing.HitCharacter(world);
            e.Handled = true; return true;
        }
        if (_textPathDrag is not { PathBinding: { } binding } text || !text.TryResolvePathGeometry(out var support)) return false;
        var position = support.ClosestDistance(world) + _textPathGrabOffsetMm;
        text.PathBinding = binding with { PositionMm = support.IsClosed ? TextPathGeometry.Wrap(position, support.Length) : position };
        RedrawShapes(); _shapeProperties?.NotifyTextPathProperties(); e.Handled = true; return true;
    }
    private bool FinishTextPathPointer(PointerEventArgs e, bool cancel)
    {
        if (_textPathCharacterSelection) { _textPathCharacterSelection = false; _textPathPointer = null; e.Pointer.Capture(null); return true; }
        if (_textPathDrag is not { } text || _textPathDragBefore is not { } before) return false;
        _textPathDrag = null; _textPathDragBefore = null; _textPathPointer = null;
        if (cancel) before.Restore();
        else RecordShapeHistory("Déplacement sur le chemin", new[] { before }, new[] { ShapeStateCapture.Capture(text) }, coalesce: false);
        e.Pointer.Capture(null); _shapeProperties?.Refresh(); RedrawShapes(); e.Handled = true; return true;
    }
    private void CancelTextPathPointer()
    {
        var pointer = _textPathPointer; _textPathPointer = null;
        _textPathCharacterSelection = false;
        if (_textPathDragBefore is { } before) { _textPathDragBefore = null; _textPathDrag = null; before.Restore(); RedrawShapes(); }
        pointer?.Capture(null);
    }
}
