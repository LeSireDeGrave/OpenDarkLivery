// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Views;

internal sealed class PathSimplificationPanel : UserControl
{
    internal ComboBox Mode { get; } = new() { Name = "SimplifyMode", ItemsSource = new[] { "Exact — géométrie inchangée", "Contrôlé — tolérance en mm" }, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch, ItemTemplate = WindowUx.WrappedChoice };
    internal NumericStepperControl Tolerance { get; } = new() { Name = "SimplifyTolerance", Minimum = .000001, Maximum = 100, Step = .01, Unit = "mm", Text = "0.1", Culture = CultureInfo.InvariantCulture };
    internal TextBlock Status { get; } = new() { Name = "SimplifyStatus", TextWrapping = TextWrapping.Wrap };
    internal Grid Previews { get; } = new() { Name = "SimplifyPreviews", ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 8, IsVisible = false };
    internal Button Apply { get; }
    internal ProgressBar Busy { get; } = new() { Name = "SimplifyBusy", IsIndeterminate = true, Height = 4 };
    private readonly Grid _toleranceInput = new() { ColumnSpacing = 8, RowSpacing = 6 };
    private readonly Slider _slider = new() { Minimum = .001, Maximum = 1, Value = .1, VerticalAlignment = VerticalAlignment.Center, Name = "SimplifyToleranceSlider" };
    internal PathSimplificationOptions Options
    {
        get
        {
            if (Mode.SelectedIndex == 0) return new();
            if (!double.TryParse(Tolerance.Text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var tolerance))
                throw new PathSimplificationException("Saisir une tolérance valide en mm.");
            return new(Mode.SelectedIndex == 0 ? PathSimplificationMode.Exact : PathSimplificationMode.Controlled, tolerance);
        }
    }
    internal PathSimplificationPanel(System.Windows.Input.ICommand apply, System.Windows.Input.ICommand cancel, Action changed)
    {
        var body = new StackPanel { Spacing = 10 };
        body.Children.Add(new TextBlock { Text = "Simplifier les nœuds", FontSize = 16, FontWeight = FontWeight.SemiBold });
        body.Children.Add(Mode);
        var toleranceRow = new StackPanel { Spacing = 5, IsVisible = false, Name = "SimplifyToleranceRow" };
        toleranceRow.Children.Add(new TextBlock { Text = "Écart maximal dans le document" });
        _toleranceInput.Children.Add(_slider); _toleranceInput.Children.Add(Tolerance); toleranceRow.Children.Add(_toleranceInput);
        body.Children.Add(toleranceRow);
        body.Children.Add(new TextBlock { Text = "Extrémités, premier nœud et nœuds sélectionnés conservés. Les arrondis vivants et les liens dépendants sont protégés par refus.", TextWrapping = TextWrapping.Wrap });
        body.Children.Add(Status); body.Children.Add(Busy); body.Children.Add(Previews);
        var buttons = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 8 };
        var stop = WindowUx.Action("Action.Cancel", "SimplifyCancel"); stop.Command = cancel;
        Apply = new Button { Name = "SimplifyApply", Content = "Appliquer", Command = apply, ContentTemplate = WindowUx.WrappedChoice };
        foreach (var button in new[] { stop, Apply }) { button.MinHeight = 32; button.HorizontalAlignment = HorizontalAlignment.Stretch; }
        buttons.Name = "SimplifyActions"; buttons.Children.Add(stop); Grid.SetColumn(Apply, 1); buttons.Children.Add(Apply);
        var shell = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
        shell.Children.Add(new ScrollViewer { Name = "SimplifyScroll", Content = body, Padding = new Thickness(12), HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });
        var footer = new Border { Child = buttons, Padding = new Thickness(12, 8), BorderThickness = new Thickness(0, 1, 0, 0) };
        footer.Bind(Border.BorderBrushProperty, new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("BorderBrush"));
        Grid.SetRow(footer, 1); shell.Children.Add(footer); Content = shell;
        SizeChanged += (_, _) => ArrangeResponsive(); ArrangeResponsive();
        Mode.SelectionChanged += (_, _) => { toleranceRow.IsVisible = Mode.SelectedIndex == 1; changed(); };
        bool synchronizing = false;
        _slider.PropertyChanged += (_, e) =>
        {
            if (e.Property != Slider.ValueProperty || synchronizing) return;
            synchronizing = true; Tolerance.Text = _slider.Value.ToString("0.######", CultureInfo.InvariantCulture); synchronizing = false; changed();
        };
        Tolerance.PropertyChanged += (_, e) =>
        {
            if (e.Property != NumericStepperControl.TextProperty || synchronizing) return;
            synchronizing = true;
            if (double.TryParse(Tolerance.Text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var value)) _slider.Value = Math.Clamp(value, _slider.Minimum, _slider.Maximum);
            synchronizing = false; changed();
        };
    }
    private void ArrangeResponsive()
    {
        var narrow = Bounds.Width < 440;
        _toleranceInput.ColumnDefinitions = new ColumnDefinitions(narrow ? "*" : "*,160");
        _toleranceInput.RowDefinitions = new RowDefinitions(narrow ? "Auto,Auto" : "Auto");
        Grid.SetColumn(Tolerance, narrow ? 0 : 1); Grid.SetRow(Tolerance, narrow ? 1 : 0);
        Tolerance.HorizontalAlignment = narrow ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
        Previews.ColumnDefinitions = new ColumnDefinitions(narrow ? "*" : "*,*");
        Previews.RowDefinitions = new RowDefinitions(narrow ? "Auto,Auto" : "Auto"); Previews.RowSpacing = 8;
        for (var i = 0; i < Previews.Children.Count; i++) { Grid.SetColumn(Previews.Children[i], narrow ? 0 : i); Grid.SetRow(Previews.Children[i], narrow ? i : 0); }
    }
    internal void SetBusy()
    { Busy.IsVisible = true; Previews.IsVisible = false; Status.Text = "Certification de l’aperçu…"; }
    internal void SetPreviews(Control before, Control after)
    {
        Previews.Children.Clear();
        foreach (var (label, visual, column) in new[] { ("Avant", before, 0), ("Après", after, 1) })
        {
            var content = new StackPanel { Spacing = 4 };
            content.Children.Add(new TextBlock { Text = label }); content.Children.Add(visual);
            var border = new Border { Child = content, Padding = new Thickness(6), CornerRadius = new CornerRadius(4) };
            border.Bind(Border.BackgroundProperty, new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("PanelBackgroundAlt"));
            Grid.SetColumn(border, column); Previews.Children.Add(border);
        }
        Busy.IsVisible = false; Previews.IsVisible = true; ArrangeResponsive();
    }
}
