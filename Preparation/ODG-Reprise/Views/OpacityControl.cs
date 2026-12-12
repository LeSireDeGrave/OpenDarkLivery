// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;

namespace OpenDarkLivery.Candidate.Views;

public sealed class OpacityControl : Grid
{
    internal sealed record Edit(Action<double> Preview, Action<bool> Finish);
    internal Func<Edit?>? BeginEdit { get; set; }

    private readonly Slider _slider = new()
    {
        Minimum = 0, Maximum = 100, SmallChange = 1, LargeChange = 5, TickFrequency = 1,
        IsSnapToTickEnabled = true, Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center
    };
    private readonly TextBox _number = new() { MaxLength = 12, HorizontalContentAlignment = HorizontalAlignment.Right };
    private Edit? _edit;
    private bool _gesture, _sync, _numberDirty;
    private double? _value = 1;
    private double? _before;

    public OpacityControl()
    {
        ColumnDefinitions = new("*,70");
        ColumnSpacing = 6;
        Children.Add(_slider);
        SetColumn(_number, 1);
        Children.Add(_number);
        _slider.ValueChanged += (_, _) => { if (!_sync) Change(_slider.Value / 100); };
        _slider.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (e.GetCurrentPoint(_slider).Properties.IsLeftButtonPressed) _gesture = true;
        }, RoutingStrategies.Tunnel);
        _slider.AddHandler(PointerReleasedEvent, (_, _) => End(false), RoutingStrategies.Bubble, handledEventsToo: true);
        _slider.AddHandler(Thumb.DragCompletedEvent, (_, _) => End(false), RoutingStrategies.Bubble, handledEventsToo: true);
        _slider.PointerCaptureLost += (_, _) => End(false);
        _slider.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Escape && _gesture) { End(true); e.Handled = true; }
            else if (IsAdjustmentKey(e.Key)) _gesture = true;
        }, RoutingStrategies.Tunnel);
        _slider.AddHandler(KeyUpEvent, (_, e) =>
        {
            if (IsAdjustmentKey(e.Key)) End(false);
        }, RoutingStrategies.Bubble, handledEventsToo: true);
        _slider.LostFocus += (_, _) => End(false);
        _number.PropertyChanged += (_, change) => { if (!_sync && change.Property == TextBox.TextProperty) _numberDirty = true; };
        _number.LostFocus += (_, _) => CommitNumber();
        _number.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Enter) CommitNumber();
            else if (e.Key == Key.Escape) ShowValue();
            else return;
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
        SetCaption("Opacité");
        ShowValue();
    }

    internal double? Value => _value;

    internal void SetCaption(string caption)
    {
        AutomationProperties.SetName(_slider, caption);
        AutomationProperties.SetName(_number, caption + " (%)");
        ToolTip.SetTip(_number, "0–100 %");
    }

    internal void SetValue(double? value)
    {
        if (_edit != null || _numberDirty) return;
        _value = value;
        ShowValue();
    }

    internal void End(bool cancel)
    {
        _gesture = false;
        if (_edit is not { } edit) return;
        _edit = null;
        if (cancel) _value = _before;
        edit.Finish(cancel);
        ShowValue();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        End(false);
        base.OnDetachedFromVisualTree(e);
    }

    private void Change(double value)
    {
        if (_edit == null)
        {
            _before = _value;
            _edit = BeginEdit?.Invoke();
        }
        if (_edit == null) { ShowValue(); return; }
        _value = Math.Clamp(value, 0, 1);
        ShowValue();
        _edit.Preview(_value.Value);
        if (!_gesture) End(false);
    }

    private void CommitNumber()
    {
        if (!_numberDirty) return;
        var text = _number.Text?.Trim().TrimEnd('%').Trim();
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out var value)
            && double.IsFinite(value) && value is >= 0 and <= 100)
            Change(value / 100);
        ShowValue();
    }

    private void ShowValue()
    {
        _sync = true;
        try
        {
            _slider.Value = (_value ?? .5) * 100;
            _number.Text = _value is { } value ? (value * 100).ToString("0.##", CultureInfo.CurrentCulture) + " %" : "";
            _number.PlaceholderText = _value.HasValue ? null : "Multiple";
            _numberDirty = false;
        }
        finally { _sync = false; }
    }

    private static bool IsAdjustmentKey(Key key) => key is Key.Up or Key.Down or Key.Left or Key.Right
        or Key.Home or Key.End or Key.PageUp or Key.PageDown;
}
