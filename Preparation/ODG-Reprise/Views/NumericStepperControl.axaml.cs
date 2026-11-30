// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.Threading;
using System.Diagnostics;

namespace OpenDarkLivery.Candidate.Views;

public partial class NumericStepperControl : UserControl
{
    public event Action? ValueStepped;
    public CultureInfo Culture { get; set; } = CultureInfo.CurrentCulture;

    public static readonly StyledProperty<string> TextProperty =
        AvaloniaProperty.Register<NumericStepperControl, string>(
            nameof(Text), "", defaultBindingMode: BindingMode.TwoWay,coerce:(owner,text)=>((NumericStepperControl)owner).BoundText(text));
    public static readonly StyledProperty<double> MinimumProperty=AvaloniaProperty.Register<NumericStepperControl,double>(nameof(Minimum),double.NegativeInfinity);
    public static readonly StyledProperty<double> MaximumProperty=AvaloniaProperty.Register<NumericStepperControl,double>(nameof(Maximum),double.PositiveInfinity);
    public double Minimum { get=>GetValue(MinimumProperty);set=>SetValue(MinimumProperty,value); }
    public double Maximum { get=>GetValue(MaximumProperty);set=>SetValue(MaximumProperty,value); }
    public double ShiftMultiplier { get; set; }=1;
    public string FormatString { get; set; } = "0.##########";
    private bool _shiftPressed;
    private readonly DispatcherTimer _repeatTimer = new();
    private readonly Stopwatch _holdClock = new();
    private Button? _heldButton;
    private IPointer? _heldPointer;
    private Window? _holdWindow;
    private int _holdDirection;
    private double _nextRepeat;
    public static readonly StyledProperty<double> StepProperty =
        AvaloniaProperty.Register<NumericStepperControl, double>(nameof(Step), 1);
    public static readonly StyledProperty<string> UnitProperty =
        AvaloniaProperty.Register<NumericStepperControl, string>(nameof(Unit), "");

    public NumericStepperControl()
    {
        InitializeComponent();
        this.FindControl<TextBox>("ValueEditor")!.AddHandler(KeyDownEvent, OnEditorKeyDown, RoutingStrategies.Tunnel);
        foreach(var name in new[]{"IncrementButton","DecrementButton"})
        {
            var button = this.FindControl<Button>(name)!;
            button.AddHandler(PointerPressedEvent, OnStepPressed, RoutingStrategies.Tunnel);
            button.AddHandler(PointerReleasedEvent, (_, e) => { if (_heldButton == button) { StopHold(); e.Handled = true; } }, RoutingStrategies.Tunnel);
            button.PointerCaptureLost += (_, _) => StopHold();
            // Capturing can invalidate pointer-over even while the cursor is inside.
            // Cancel only a real departure, not that synthetic exit.
            button.PointerExited += (_, e) =>
            {
                if (_heldButton == button && !new Rect(button.Bounds.Size).Contains(e.GetPosition(button))) StopHold();
            };
            button.PointerMoved += (_, e) =>
            {
                if (_heldButton == button && !new Rect(button.Bounds.Size).Contains(e.GetPosition(button))) StopHold();
            };
        }
        _repeatTimer.Tick += (_, _) =>
        {
            if (_heldButton == null || _heldPointer?.Captured != _heldButton || !IsEffectivelyEnabled || !IsEffectivelyVisible)
                StopHold();
            else RepeatAt(_holdClock.Elapsed.TotalMilliseconds);
        };
        LostFocus += (_, _) => StopHold();
        DataContextChanged += (_, _) => StopHold();
        DetachedFromVisualTree += (_, _) => StopHold();
    }
    private void OnStepPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Handled || sender is not Button button || !IsEffectivelyEnabled || !e.GetCurrentPoint(button).Properties.IsLeftButtonPressed) return;
        StopHold();
        _heldButton = button; _heldPointer = e.Pointer;
        _heldPointer.Capture(button);
        _holdWindow = TopLevel.GetTopLevel(this) as Window;
        if (_holdWindow != null) _holdWindow.Deactivated += OnHoldDeactivated;
        BeginHold(button.Name == "IncrementButton" ? 1 : -1, e.KeyModifiers.HasFlag(KeyModifiers.Shift));
        _holdClock.Restart();
        _repeatTimer.Interval = TimeSpan.FromMilliseconds(20);
        _repeatTimer.Start();
        e.Handled = true;
    }
    private void OnHoldDeactivated(object? sender, EventArgs e) => StopHold();
    internal void BeginHold(int direction, bool shift = false)
    {
        _holdDirection = direction; _shiftPressed = shift; _nextRepeat = 400;
        ApplyStep(direction, shift);
    }
    internal static double RepeatInterval(double elapsedMilliseconds) => Math.Max(40, 160 - Math.Max(0, elapsedMilliseconds - 400) / 20);
    internal void RepeatAt(double elapsedMilliseconds)
    {
        if (_holdDirection == 0 || elapsedMilliseconds < _nextRepeat) return;
        ApplyStep(_holdDirection, _shiftPressed);
        // Never replay missed ticks after a blocked UI thread.
        _nextRepeat = elapsedMilliseconds + RepeatInterval(elapsedMilliseconds);
    }
    internal void StopHold()
    {
        _repeatTimer.Stop(); _holdClock.Stop(); _holdDirection = 0; _shiftPressed = false;
        if (_holdWindow != null) _holdWindow.Deactivated -= OnHoldDeactivated;
        _holdWindow = null;
        var pointer = _heldPointer; var button = _heldButton;
        _heldPointer = null; _heldButton = null;
        if (button != null && pointer?.Captured == button) pointer.Capture(null);
    }
    private string BoundText(string text)
    {
        if(Minimum>Maximum || !TryParse(text,out var value) || !double.IsFinite(value))return text;
        var bounded=Math.Clamp(value,Minimum,Maximum);
        return bounded==value?text:bounded.ToString("0.##########",Culture);
    }
    private void OnEditorKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled || sender is not TextBox { AcceptsReturn: false, IsReadOnly: false } ||
            !IsEnabled || (e.KeyModifiers & ~KeyModifiers.Shift) != 0 || e.Key is not (Key.Up or Key.Down)) return;
        if (ApplyStep(e.Key == Key.Up ? 1 : -1, e.KeyModifiers.HasFlag(KeyModifiers.Shift))) e.Handled = true;
    }

    public string Text { get => GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public double Step { get => GetValue(StepProperty); set => SetValue(StepProperty, value); }
    public string Unit { get => GetValue(UnitProperty); set => SetValue(UnitProperty, value); }

    internal void SetFieldAccessibility(string label)
    {
        var editor = this.FindControl<TextBox>("ValueEditor")!;
        AutomationProperties.SetName(editor, label);
        ToolTip.SetTip(editor, label + " · Flèches haut et bas pour régler");
        this.FindControl<TextBlock>("UnitLabel")!.IsVisible = Unit.Length != 0;
        foreach (var (id, prefix) in new[] { ("IncrementButton", "Augmenter"), ("DecrementButton", "Diminuer") })
        {
            var button = this.FindControl<Button>(id)!;
            var name = prefix + " · " + label;
            AutomationProperties.SetName(button, name);
            ToolTip.SetTip(button, name);
            button.Focusable = true;
        }
    }

    public bool Increment(bool shift=false) => ApplyStep(1,shift);
    public bool Decrement(bool shift=false) => ApplyStep(-1,shift);

    private void OnIncrementClick(object? sender, RoutedEventArgs e) { Increment(_shiftPressed);_shiftPressed=false; }
    private void OnDecrementClick(object? sender, RoutedEventArgs e) { Decrement(_shiftPressed);_shiftPressed=false; }

    private bool ApplyStep(int direction,bool shift)
    {
        if (!double.IsFinite(Step) || Step <= 0 || !TryParse(Text, out var current) || !double.IsFinite(current) ||
            double.IsNaN(Minimum) || double.IsNaN(Maximum) || Minimum>Maximum)
            return false;
        var multiplier = shift ? ShiftMultiplier : 1;
        if (!double.IsFinite(multiplier) || multiplier <= 0) return false;
        var next = Math.Clamp(current + direction * Step * multiplier, Minimum, Maximum);
        if (!double.IsFinite(next)) return false;
        string formatted;
        try { formatted = next.ToString(FormatString, Culture); }
        catch (FormatException) { return false; }
        if (!TryParse(formatted, out var parsed) || !double.IsFinite(parsed) || parsed < Minimum || parsed > Maximum) return false;
        SetCurrentValue(TextProperty, formatted);
        // A rejected business setter raises its own validation state. Pull the
        // authoritative source value back so the editor never displays a value
        // that the shape did not accept.
        BindingOperations.GetBindingExpressionBase(this, TextProperty)?.UpdateTarget();
        ValueStepped?.Invoke();
        return true;
    }

    private bool TryParse(string? text, out double value) =>
        double.TryParse(text, NumberStyles.Float, Culture, out value) ||
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
}
