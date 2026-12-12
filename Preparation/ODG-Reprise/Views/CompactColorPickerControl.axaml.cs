// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.ViewModels;

namespace OpenDarkLivery.Candidate.Views;

public partial class CompactColorPickerControl : UserControl
{
    public static readonly StyledProperty<string> ColorHexProperty = AvaloniaProperty.Register<CompactColorPickerControl, string>(
        nameof(ColorHex), "#000000", defaultBindingMode: Avalonia.Data.BindingMode.TwoWay);
    public static RecentColorService RecentColors { get; } = new();
    private bool _synchronizing=true;
    private bool _changedWhileOpen;
    private byte _alpha = 255;

    public CompactColorPickerControl()
    {
        InitializeComponent();
        AlphaInput.SetCaption("Opacité de la couleur");
        AlphaInput.BeginEdit = BeginColorOpacity;
        _synchronizing=false;
        SynchronizeFromHex();
        FillPalette(StandardColorsPanel,QuickPalette,standard:true);
    }

    public string ColorHex { get => GetValue(ColorHexProperty); set => SetValue(ColorHexProperty, value); }
    public bool IsPickerOpen { get; private set; }
    public event Action<bool>? PickerOpenChanged;
    public void SetCaption(string caption)
    {
        var swatch = (Control)SwatchButton.Content!;
        SwatchButton.Content = null;
        swatch.Width = 18; swatch.Height = 18;
        SwatchButton.Width = double.NaN;
        SwatchButton.Content = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 6,
            Children = { swatch, new TextBlock { Text = caption, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center } } };
        ToolTip.SetTip(SwatchButton, caption + " : HEX, RGB, HSV et alpha");
        Avalonia.Automation.AutomationProperties.SetName(SwatchButton, caption);
    }
    public void OpenPicker() => SwatchButton.Flyout?.ShowAt(SwatchButton);
    public static IReadOnlyList<string> QuickPalette => ColorPaletteCatalog.Standard.Colors;
    public static readonly DirectProperty<CompactColorPickerControl, string> StandardColorLabelProperty =
        AvaloniaProperty.RegisterDirect<CompactColorPickerControl, string>(nameof(StandardColorLabel), picker => picker.StandardColorLabel);
    public string StandardColorLabel => PaletteLabel(ColorHex);
    private static string PaletteLabel(string? text) => ColorPaletteCatalog.StandardNumber(text) is { } number ? $"Couleur {number:00}" : "";
    public static string ColorTooltip(string text,string? identity=null)
    {
        var color=VectorColor.Parse(text);var label=identity==null?PaletteLabel(text):"Couleur "+identity;
        return (label.Length>0?label+"\n":"")+$"{color.ToHex()}\nR {color.R} · V {color.G} · B {color.B}";
    }

    public void SelectColor(string colorText)
    {
        var color = VectorColor.Parse(colorText);
        ApplyColor(color); AddRecent();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ColorHexProperty)
        {
            RaisePropertyChanged(StandardColorLabelProperty, PaletteLabel(change.OldValue as string), StandardColorLabel);
            SynchronizeFromHex();
        }
    }

    private void OnSwatchClick(object? sender, RoutedEventArgs e) => RefreshRecentColors();
    internal void UseBodyPaintFields()
    {
        NumericHsv.IsVisible = true;
        AlphaControls.IsVisible = false;
        HexTextBox.PlaceholderText = "#RRGGBB";
    }
    private void OnPickerOpened(object? sender, EventArgs e) => SetPickerOpen(true);
    private void OnPickerClosed(object? sender, EventArgs e) => SetPickerOpen(false);

    internal void SetPickerOpen(bool isOpen)
    {
        IsPickerOpen = isOpen;
        if (isOpen)
        {
            _changedWhileOpen = false;
            SynchronizeFromHex();
            RefreshRecentColors();
        }
        else if (_changedWhileOpen) AddRecent();
        PickerOpenChanged?.Invoke(isOpen);
    }

    private void SynchronizeFromHex()
    {
        if (_synchronizing) return;
        if (!VectorColor.TryParse(ColorHex, out var color))
        {
            HexTextBox.Text = ColorHex;
            Swatch.Background = Brushes.Transparent; LargePreview.Background = Brushes.Transparent;
            MixedIndicator.IsVisible = string.Equals(ColorHex, "Multiple", StringComparison.Ordinal);
            return;
        }
        _synchronizing = true;
        _alpha = color.A;
        MixedIndicator.IsVisible = false;
        var (h, s, v) = ToHsv(color);
        HueSlider.Value = h; SaturationSlider.Value = s; ValueSlider.Value = v;
        SynchronizeNumericHsv(h, s, v);
        HexTextBox.Text = color.ToHex(); SetPreview(color); UpdateVisualTracks(h, s);
        SynchronizeRgb(color);
        _synchronizing = false;
    }

    private void OnHsvChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_synchronizing) return;
        var color = FromHsv(HueSlider.Value, SaturationSlider.Value, ValueSlider.Value, _alpha);
        ApplyColor(color);
    }

    private void OnHexLostFocus(object? sender, RoutedEventArgs e) => ApplyHexText();
    private void SynchronizeNumericHsv(double hue, double saturation, double value)
    {
        HueInput.Value = (decimal)hue;
        SaturationInput.Value = (decimal)(saturation * 100);
        ValueInput.Value = (decimal)(value * 100);
    }

    private void OnNumericHsvChanged(object? sender, NumericUpDownValueChangedEventArgs e)
    {
        if (_synchronizing || HueInput?.Value is not { } hue || SaturationInput?.Value is not { } saturation
            || ValueInput?.Value is not { } value) return;
        ApplyColor(FromHsv((double)hue, (double)saturation / 100, (double)value / 100, _alpha));
    }
    private void OnHexTextChanged(object? sender,TextChangedEventArgs e)
    {
        if(_synchronizing || HexTextBox.Text?.Length is not (7 or 9))return;
        TrySelectColor(HexTextBox.Text);
    }
    private void SynchronizeRgb(VectorColor color)
    { RedInput.Value=color.R;GreenInput.Value=color.G;BlueInput.Value=color.B;AlphaInput.SetValue(color.A / 255d); }
    private void OnRgbChanged(object? sender,NumericUpDownValueChangedEventArgs e)
    {
        if (_synchronizing || RedInput?.Value is not { } red || GreenInput?.Value is not { } green || BlueInput?.Value is not { } blue)
            return;
        ApplyColor(new VectorColor((byte)red, (byte)green, (byte)blue, _alpha));
    }

    private OpacityControl.Edit? BeginColorOpacity()
    {
        if (_synchronizing || !VectorColor.TryParse(ColorHex, out var before)) return null;
        var after = before;
        return new(value =>
        {
            after = before with { A = (byte)Math.Round(value * 255) };
            SetPreview(after);
        }, cancel =>
        {
            if (cancel || before == after) SetPreview(before);
            else ApplyColor(after);
        });
    }
    private void OnHexKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        ApplyHexText(); e.Handled = true;
    }

    private void ApplyHexText()
    {
        if (TrySelectColor(HexTextBox.Text)) AddRecent();
        else HexTextBox.Text = ColorHex;
    }

    internal bool TrySelectColor(string? colorText)
    {
        if (!VectorColor.TryParse(colorText, out var color)) return false;
        ApplyColor(color);
        return true;
    }

    private void OnPaletteClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string text }) SelectColor(text);
    }

    private void ApplyColor(VectorColor color)
    {
        _synchronizing = true; _alpha = color.A;
        SetCurrentValue(ColorHexProperty, color.ToHex()); HexTextBox.Text = ColorHex; SetPreview(color);
        MixedIndicator.IsVisible = false;
        var (h, s, v) = ToHsv(color); HueSlider.Value = h; SaturationSlider.Value = s; ValueSlider.Value = v;
        SynchronizeNumericHsv(h, s, v);
        UpdateVisualTracks(h, s); _changedWhileOpen |= IsPickerOpen;
        SynchronizeRgb(color);
        _synchronizing = false;
    }

    private void SetPreview(VectorColor color)
    {
        var brush = new SolidColorBrush(Color.FromArgb(color.A, color.R, color.G, color.B));
        Swatch.Background = brush; LargePreview.Background = brush;
    }

    private void AddRecent()
    {
        if (VectorColor.TryParse(ColorHex, out _)) RecentColors.Add(ColorHex);
        RefreshRecentColors();
    }

    private void RefreshRecentColors()
        =>FillPalette(RecentColorsPanel,RecentColors.Colors);
    private void FillPalette(Panel panel,System.Collections.Generic.IEnumerable<string> colors,bool standard=false)
    {
        panel.Children.Clear();
        foreach (var text in colors)
        {
            var color = VectorColor.Parse(text);
            var button = new Button { Width = 24, Height = 24, Padding = new Thickness(0), Margin = new Thickness(2),
                Tag = text, Background = new SolidColorBrush(Color.FromArgb(color.A, color.R, color.G, color.B)),
                BorderThickness=new Thickness(1) };
            var identity=standard?null:PaletteSectionLabels.Recent(RecentColors).ForColor(text);
            StandardPaletteChip.Label(button,text,identity);
            button.Bind(BorderBrushProperty,new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("BorderBrush"));ToolTip.SetTip(button,ColorTooltip(text,identity));
            button.Click += OnPaletteClick; panel.Children.Add(button);
        }
    }

    internal static (double Hue, double Saturation, double Value) ToHsv(VectorColor color)
    {
        var hsv = Color.FromArgb(color.A, color.R, color.G, color.B).ToHsv();
        return (hsv.H, hsv.S, hsv.V);
    }

    internal static VectorColor FromHsv(double hue, double saturation, double value, byte alpha = 255)
    {
        var rgb = new HsvColor(alpha / 255d, hue, saturation, value).ToRgb();
        return new(rgb.R, rgb.G, rgb.B, rgb.A);
    }

    private void UpdateVisualTracks(double hue, double saturation)
    {
        var vivid = new HsvColor(1, hue, 1, 1).ToRgb();
        var selected = new HsvColor(1, hue, saturation, 1).ToRgb();
        SaturationTrack.Background = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, .5, RelativeUnit.Relative), EndPoint = new RelativePoint(1, .5, RelativeUnit.Relative),
            GradientStops = new GradientStops { new(Colors.White, 0), new(vivid, 1) }
        };
        ValueTrack.Background = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, .5, RelativeUnit.Relative), EndPoint = new RelativePoint(1, .5, RelativeUnit.Relative),
            GradientStops = new GradientStops { new(Colors.Black, 0), new(selected, 1) }
        };
    }
}
