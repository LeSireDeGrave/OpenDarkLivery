// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.ComponentModel;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.ViewModels;

namespace OpenDarkLivery.Candidate.Views;

public sealed class GradientEditorControl : UserControl, IDisposable
{
    private const double StopHitSize = 24, TrackInset = 14;
    private readonly Border _bar = new() { Height = 24, Margin = new Thickness(TrackInset,0), Name = "GradientBar" };
    private readonly Canvas _stops = new() { Height = 28, MinWidth = TrackInset*2+1, Background = Brushes.Transparent, Name = "GradientStops", Focusable = true };
    private readonly WrapPanel _modes = new() { Name = "FillModes" };
    private readonly Button _add = new() { Content = "+ Stop", Name = "AddStop" };
    private readonly Button _remove = new() { Content = "− Stop", Name = "RemoveStop" };
    private readonly CompactColorPickerControl _picker = new() { Name = "StopColorPicker" };
    private ShapePropertiesViewModel? _properties;
    private IPointer? _pointer;
    private bool _dragging;
    private double _grabOffset;
    private IReadOnlyList<ColorStop>? _shownStops;
    private int _shownActive = -1;
    private double _shownWidth = -1;
    public event Action? StopEditingRequested;

    public GradientEditorControl()
    {
        var root = new StackPanel { Spacing = 6 };
        root.Children.Add(WindowUx.Heading("Gradient.Title", "Help.Gradient"));
        foreach (var mode in ShapePropertiesViewModel.FillModes.Take(4))
        {
            var button = new Button { Content = mode, Tag = mode, Margin = new Thickness(0,0,4,4), Padding = new Thickness(8,5) };
            button.Classes.Add("od-choice");
            ToolTip.SetTip(button, mode switch { "Aucun" => "Désactiver le remplissage", "Uni" => "Remplissage de couleur unie", "Linéaire" => "Dégradé le long d’un axe", _ => "Dégradé radial, circulaire ou elliptique" });
            button.Click += (_,_) => { FinishInteraction(); if (_properties != null && _properties.FillMode != mode) _properties.FillMode = mode; };
            _modes.Children.Add(button);
        }
        root.Children.Add(_modes);
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        status.Bind(TextBlock.TextProperty, new Binding("GradientStatus")); root.Children.Add(status);
        var editor = new StackPanel { Spacing = 6 };
        editor.Bind(IsVisibleProperty, new Binding("HasGradient"));
        var track = new StackPanel { Spacing = 0 }; track.Children.Add(_bar); track.Children.Add(_stops); editor.Children.Add(track);
        ToolTip.SetTip(_bar, "Double-clic : ajouter un stop ici · ou utiliser + Stop");
        _bar.PointerPressed += (_,e) => { if (e.ClickCount == 2 && e.GetCurrentPoint(_bar).Properties.IsLeftButtonPressed) { AddStopAt(e.GetPosition(_bar).X / Math.Max(1,_bar.Bounds.Width)); e.Handled = true; } };
        _stops.AddHandler(PointerPressedEvent, (_,e) =>
        {
            if (!e.GetCurrentPoint(_stops).Properties.IsLeftButtonPressed || HitTestStop(e.GetPosition(_stops)) is not { } index) return;
            e.PreventGestureRecognition();
            if (e.ClickCount == 2) { SelectStop(index); _picker.OpenPicker(); }
            else
            {
                _stops.Focus(); BeginStopDragAt(e.GetPosition(_stops));
                _pointer = e.Pointer; e.Pointer.Capture(_stops);
            }
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
        _stops.PointerMoved += (_,e) =>
        {
            if (_dragging) MoveStopDragAt(e.GetPosition(_stops).X);
            else
            {
                var hit=HitTestStop(e.GetPosition(_stops));
                var tip=hit is { } i?ToolTip.GetTip(_stops.Children[i]):null;
                if(!Equals(ToolTip.GetTip(_stops),tip))ToolTip.SetTip(_stops,tip);
            }
        };
        _stops.PointerReleased += (_,e) => { if (_dragging) { EndStopDrag(); e.Handled = true; } };
        _stops.PointerCaptureLost += (_,_) => { if (_dragging) EndStopDrag(); };
        AddHandler(KeyDownEvent, (_,e) => { if (e.Key == Key.Escape && _dragging) { EndStopDrag(true); e.Handled = true; } }, RoutingStrategies.Tunnel);
        _picker.SetCaption(WindowUx.Text("Gradient.Active"));
        _picker.Bind(CompactColorPickerControl.ColorHexProperty, new Binding("StopColor") { Mode = BindingMode.TwoWay });
        _picker.PickerOpenChanged += open => { if (open) { StopEditingRequested?.Invoke(); _properties?.BeginGradientInteraction(); } else _properties?.EndGradientInteraction(); };
        editor.Children.Add(_picker);
        void Field(string label, string property)
        {
            var row = new WrapPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new TextBlock { Text = label, MinWidth = 55, MaxWidth = 140, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
            var input = new NumericStepperControl { Name = property + "Stepper", Minimum = 0, Maximum = 100, Step = 1, Unit = "%", ShiftMultiplier = 10, HorizontalAlignment = HorizontalAlignment.Left };
            input.Bind(NumericStepperControl.TextProperty, new Binding(property) { Mode = BindingMode.TwoWay });
            input.GotFocus += (_,_) => { StopEditingRequested?.Invoke(); _properties?.BeginGradientInteraction(); };
            input.LostFocus += (_,_) => _properties?.EndGradientInteraction();
            input.AddHandler(KeyDownEvent, (_,e) =>
            {
                if (e.Key == Key.Enter || ((e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0 && e.Key is Key.Z or Key.Y)) _properties?.EndGradientInteraction();
                else _properties?.BeginGradientInteraction();
            }, RoutingStrategies.Tunnel);
            input.AddHandler(KeyUpEvent, (_,e) => { if (e.Key is Key.Up or Key.Down) _properties?.EndGradientInteraction(); }, RoutingStrategies.Bubble);
            input.AddHandler(PointerPressedEvent, (_,_) => _properties?.BeginGradientInteraction(), RoutingStrategies.Tunnel);
            input.AddHandler(Button.ClickEvent, (_,_) => _properties?.EndGradientInteraction(), RoutingStrategies.Bubble);
            row.Children.Add(input); editor.Children.Add(row);
        }
        Field("Position", "StopPosition"); Field("Alpha", "StopAlpha");
        ToolTip.SetTip(_add, "Ajouter un stop au milieu du plus grand intervalle");
        ToolTip.SetTip(_remove, "Supprimer le stop actif (au moins deux stops)");
        _add.Click += (_,_) => AddStopAt(null);
        _remove.Click += (_,_) => { FinishInteraction(); _properties?.RemoveGradientStop(); };
        var buttons = new WrapPanel(); buttons.Children.Add(_add); buttons.Children.Add(_remove); editor.Children.Add(buttons);
        root.Children.Add(editor); Content = root; WindowUx.Localize(this);
        DataContextChanged += (_,_) =>
        {
            FinishInteraction();
            if (_properties != null) _properties.PropertyChanged -= Changed;
            _properties = DataContext as ShapePropertiesViewModel;
            if (_properties != null) _properties.PropertyChanged += Changed;
            Refresh();
        };
        _stops.SizeChanged += (_,_) => Refresh();
        DetachedFromVisualTree += (_,_) => FinishInteraction();
    }

    private double TrackWidth => Math.Max(1,_stops.Bounds.Width - TrackInset*2);
    private double StopCenter(int index) => TrackInset + (_properties?.GradientStops[index].Position ?? 0)*TrackWidth;
    internal Rect StopHitBounds(int index) => new(StopCenter(index)-StopHitSize/2,2,StopHitSize,StopHitSize);
    internal int? HitTestStop(Avalonia.Point point)
    {
        if (_properties == null || !new Rect(_stops.Bounds.Size).Contains(point)) return null;
        return Enumerable.Range(0,_properties.GradientStops.Count).Where(i=>StopHitBounds(i).Contains(point))
            .OrderBy(i=>Math.Abs(point.X-StopCenter(i))).ThenBy(i=>i==_properties.ActiveStop?0:1)
            .Select(i=>(int?)i).FirstOrDefault();
    }
    internal bool BeginStopDragAt(Avalonia.Point point)
    {
        if (HitTestStop(point) is not { } index) return false;
        BeginStopDrag(index); _grabOffset=point.X-StopCenter(index); return true;
    }
    internal void MoveStopDragAt(double x) => MoveStopDrag((x-_grabOffset-TrackInset)/TrackWidth);
    internal void SelectStop(int index)
    {
        FinishInteraction();
        if (_properties == null) return;
        _properties.ActiveStop = index; StopEditingRequested?.Invoke();
    }
    internal void AddStopAt(double? position)
    {
        FinishInteraction(); _properties?.AddGradientStop(position); StopEditingRequested?.Invoke();
    }
    internal void BeginStopDrag(int index)
    {
        SelectStop(index); _properties?.BeginGradientInteraction(); _dragging = true;
    }
    internal void MoveStopDrag(double position)
    {
        if (_dragging && double.IsFinite(position) && _properties != null)
            _properties.StopPosition = (Math.Clamp(position,0,1)*100).ToString("R",CultureInfo.InvariantCulture);
    }
    internal void EndStopDrag(bool cancel = false)
    {
        _dragging = false; var pointer = _pointer; _pointer = null; pointer?.Capture(null);
        _properties?.EndGradientInteraction(cancel);
    }
    private void FinishInteraction() { if (_dragging) EndStopDrag(); else _properties?.EndGradientInteraction(); }
    private void Changed(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is "GradientStops" or "ActiveStop" or "FillMode") Refresh();
    }
    public void Dispose() { FinishInteraction(); if (_properties != null) _properties.PropertyChanged -= Changed; _properties = null; }
    private void Refresh()
    {
        foreach (var button in _modes.Children.OfType<Button>()) button.Classes.Set("selected", Equals(button.Tag,_properties?.FillMode));
        var paint = _properties?.SharedGradient;
        _add.IsEnabled = paint is { Stops.Count: < 256 }; _remove.IsEnabled = paint is { Stops.Count: > 2 };
        if (paint == null) { _stops.Children.Clear(); _shownStops = null; return; }
        var sameStops = _shownStops != null && _shownStops.SequenceEqual(paint.Stops);
        if (sameStops && _shownActive == _properties!.ActiveStop && _shownWidth == _stops.Bounds.Width) return;
        if (!sameStops)
        {
            var brush = new LinearGradientBrush { StartPoint = new(0,.5,RelativeUnit.Relative), EndPoint = new(1,.5,RelativeUnit.Relative) };
            foreach (var stop in paint.Stops) brush.GradientStops.Add(new GradientStop(Color.FromArgb(stop.Color.A,stop.Color.R,stop.Color.G,stop.Color.B),stop.Position));
            _bar.Background = brush;
        }
        _shownStops = paint.Stops; _shownActive = _properties!.ActiveStop; _shownWidth = _stops.Bounds.Width;
        // Keep captured controls alive during a drag; stable sorting determines the active index.
        while (_stops.Children.Count > paint.Stops.Count) _stops.Children.RemoveAt(_stops.Children.Count-1);
        while (_stops.Children.Count < paint.Stops.Count)
        {
            var button = new Button { Width = StopHitSize, Height = StopHitSize, IsHitTestVisible = false, Background = Brushes.Transparent, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, MinWidth = 0, MinHeight = 0, Padding = new Thickness(0), BorderThickness = new Thickness(0),
                Content = new Border { Width = 14, Height = 22, CornerRadius = new CornerRadius(2) } };
            button.Click += (_,_) => SelectStop((int)button.Tag!);
            _stops.Children.Add(button);
        }
        for (var i=0; i<paint.Stops.Count; i++)
        {
            var stop = paint.Stops[i]; var button = (Button)_stops.Children[i]; button.Tag = i;
            // Keep the swatch/active outline visible even when the Button theme is hovered/pressed.
            var marker = (Border)button.Content!;
            marker.Background = Brush.Parse(stop.Color.ToHex());
            marker.BorderThickness = new Thickness(i == _properties!.ActiveStop ? 3 : 1);
            marker.BorderBrush = i == _properties.ActiveStop ? Brushes.Orange : Brushes.Gray;
            button.Classes.Set("selected",i == _properties.ActiveStop);
            button.ZIndex = i == _properties.ActiveStop ? 1 : 0;
            Canvas.SetLeft(button,StopHitBounds(i).X); Canvas.SetTop(button,StopHitBounds(i).Y);
            ToolTip.SetTip(button,$"Stop {i+1} · {stop.Position:P1} · Glisser : position · Double-clic : couleur");
            Avalonia.Automation.AutomationProperties.SetName(button,$"Stop {i+1}");
        }
    }
}
