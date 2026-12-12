using System;
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using OpenDarkLivery.Candidate.ViewModels;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Views;

public partial class ShapePropertiesControl : UserControl
{
    protected override Avalonia.Size MeasureOverride(Avalonia.Size availableSize)
    {
        using var performance = InteractionPerformance.Measure("Properties.Measure");
        return base.MeasureOverride(availableSize);
    }
    protected override Avalonia.Size ArrangeOverride(Avalonia.Size finalSize)
    {
        using var performance = InteractionPerformance.Measure("Properties.Arrange");
        return base.ArrangeOverride(finalSize);
    }
    private readonly TextBlock _selectionInfo;
    private readonly TextBox _textContentEditor;

    public ShapePropertiesControl()
    {
        InitializeComponent();
        _selectionInfo = this.FindControl<TextBlock>("SelectionInfo")
            ?? throw new InvalidOperationException("SelectionInfo est introuvable dans le contrôle.");
        _textContentEditor = this.FindControl<TextBox>("TextContentEditor")
            ?? throw new InvalidOperationException("TextContentEditor est introuvable dans le contrôle.");
        ConnectOpacity("ObjectOpacityEditor", "Opacité de l’objet", nameof(ShapePropertiesViewModel.StyleOpacity), false);
        ConnectOpacity("ShadowOpacityEditor", "Opacité de l’ombre", nameof(ShapePropertiesViewModel.ShadowOpacity), true);
        foreach (var (name, property) in new[] { ("InclinationXEditor", nameof(ShapePropertiesViewModel.InclinationX)),
            ("InclinationYEditor", nameof(ShapePropertiesViewModel.InclinationY)) })
        {
            var editor = this.FindControl<NumericStepperControl>(name)!.FindControl<TextBox>("ValueEditor")!;
            editor.GotFocus += (_, _) => (DataContext as ShapePropertiesViewModel)?.BeginShearPropertyEdit(property);
            editor.LostFocus += (_, _) => (DataContext as ShapePropertiesViewModel)?.EndShearPropertyEdit();
            editor.AddHandler(KeyDownEvent, (_, e) =>
            {
                if (e.Key is not (Key.Enter or Key.Escape)) return;
                (DataContext as ShapePropertiesViewModel)?.EndShearPropertyEdit(cancel: e.Key == Key.Escape, continueEditing: true);
                e.Handled = true;
            }, RoutingStrategies.Tunnel);
        }
    }

    private void ConnectOpacity(string name, string caption, string property, bool shadow)
    {
        var editor = this.FindControl<OpacityControl>(name)!;
        editor.SetCaption(caption);
        ShapePropertiesViewModel? model = null;
        editor.BeginEdit = () => model?.BeginOpacityEdit(shadow);
        DataContextChanged += (_, _) =>
        {
            editor.End(false);
            if (model != null) model.PropertyChanged -= OnChange;
            model = DataContext as ShapePropertiesViewModel;
            if (model != null) model.PropertyChanged += OnChange;
            Refresh();
        };
        void OnChange(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == property) Refresh();
        }
        void Refresh()
        {
            editor.IsEnabled = model?.CanEditOpacity(shadow) == true;
            editor.SetValue(model?.ReadOpacity(shadow));
        }
    }

    public event Action? OpenStainedGlassRequested;
    private void OnOpenStainedGlassClick(object? sender,RoutedEventArgs e)
    {if(this.FindControl<WrapPanel>("StainedGlassSummary")!.IsEnabled)OpenStainedGlassRequested?.Invoke();}
    public void RefreshStainedGlassSummary(IShape? shape)
    {
        var summary=this.FindControl<WrapPanel>("StainedGlassSummary")!;
        summary.IsVisible=shape?.VisualStyle.StainedGlass!=null;summary.IsEnabled=summary.IsVisible;
        this.FindControl<TextBlock>("StainedGlassSummaryText")!.Text=shape?.VisualStyle.StainedGlass is { } fill
            ?$"Vitrail : {(shape.VisualStyle.FillEnabled?"actif":"inactif")} — {fill.Regions.Count} régions":"";
    }

    public string? SelectionInfoText
    {
        get => _selectionInfo.Text;
        set => _selectionInfo.Text = value;
    }

    public event EventHandler<RoutedEventArgs>? HideRequested;
    public event EventHandler<RoutedEventArgs>? AddFontRequested;
    public event EventHandler<RoutedEventArgs>? RemoveFontRequested;

    public void FocusTextContent(bool selectAll)
    {
        Dispatcher.UIThread.Post(() =>
        {
            _textContentEditor.Focus();
            if (selectAll)
                _textContentEditor.SelectAll();
            else
                _textContentEditor.CaretIndex = _textContentEditor.Text?.Length ?? 0;
        }, DispatcherPriority.Input);
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

    private void OnHideClick(object? sender, RoutedEventArgs e) =>
        HideRequested?.Invoke(this, e);

    private void OnSwapFillAndStrokeClick(object? sender, RoutedEventArgs e) =>
        (DataContext as ShapePropertiesViewModel)?.SwapFillAndStroke();

    private void OnAddFontClick(object? sender, RoutedEventArgs e) => AddFontRequested?.Invoke(this, e);
    private void OnRemoveFontClick(object? sender, RoutedEventArgs e) => RemoveFontRequested?.Invoke(this, e);

    private void OnTextAlignmentClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag } && Enum.TryParse<TextHorizontalAlignment>(tag, out var alignment) &&
            DataContext is ShapePropertiesViewModel viewModel) viewModel.SetTextAlignment(alignment);
    }

    private void OnPivotAnchorClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag } && Enum.TryParse<RotationPivotAnchor>(tag, out var anchor) &&
            DataContext is ShapePropertiesViewModel viewModel) viewModel.SetRotationPivotAnchor(anchor);
    }

    private void OnRotationPresetClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag } &&
            double.TryParse(tag, NumberStyles.Float, CultureInfo.InvariantCulture, out var degrees) &&
            DataContext is ShapePropertiesViewModel viewModel)
        {
            viewModel.ApplyRotationPreset(degrees);
        }
    }

    private void OnResetRotationPivotClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ShapePropertiesViewModel viewModel)
            viewModel.ResetRotationPivot();
    }

    private void OnResetSizeClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ShapePropertiesViewModel viewModel) viewModel.ResetSize();
    }

    private void OnResetRotationClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ShapePropertiesViewModel viewModel) viewModel.ResetRotation();
    }

    private void OnResetShapeClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ShapePropertiesViewModel viewModel) viewModel.ResetShape();
    }
}
