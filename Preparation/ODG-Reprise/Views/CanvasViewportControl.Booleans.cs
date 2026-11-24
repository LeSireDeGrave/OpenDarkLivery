// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Views;

public partial class CanvasViewportControl
{
    public Action<BooleanOperation>? BooleanRequested { get; set; }
    public Action? BooleanSwapRequested { get; set; }
    public Action? BooleanApplyRequested { get; set; }
    public Action? BooleanCancelRequested { get; set; }
    public Action? BooleanSelectConcernedRequested { get; set; }
    public Action<ILayer>? BooleanDestinationRequested { get; set; }
    private bool _settingBooleanDestinations;
    public void SetBooleanDestinations(IReadOnlyList<ILayer> layers, ILayer selected, string warning)
    {
        _settingBooleanDestinations = true;
        try
        {
            var combo = this.FindControl<ComboBox>("BooleanDestination")!;
            var items = layers.Select(l => new ComboBoxItem { Content = l.Name, Tag = l }).ToArray();
            combo.ItemsSource = items;
            combo.SelectedItem = items.FirstOrDefault(i => ReferenceEquals(i.Tag, selected));
            this.FindControl<TextBlock>("BooleanDestinationWarning")!.Text = warning;
            this.FindControl<TextBlock>("BooleanDestinationWarning")!.IsVisible = !string.IsNullOrWhiteSpace(warning);
        }
        finally { _settingBooleanDestinations = false; }
    }
    private void OnBooleanDestinationChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_settingBooleanDestinations && (sender as ComboBox)?.SelectedItem is ComboBoxItem { Tag: ILayer layer })
            BooleanDestinationRequested?.Invoke(layer);
    }
    internal static bool ShowsBooleanCommands(int selectionCount) => selectionCount == 2;
    public void SetBooleanContext(int selectionCount)
    {
        if (this.FindControl<MenuItem>("BooleanContextMenuItem") is { } menu)
            menu.IsVisible = ShowsBooleanCommands(selectionCount);
    }
    public void SetBooleanPreview(string a, string b, string message, bool canApply, bool hasConcerned = false)
    {
        this.FindControl<Border>("BooleanPreviewBar")!.IsVisible = true;
        this.FindControl<TextBlock>("BooleanSourceA")!.Text = a;
        this.FindControl<TextBlock>("BooleanSourceB")!.Text = b;
        this.FindControl<TextBlock>("BooleanStatus")!.Text = message;
        this.FindControl<Button>("BooleanApply")!.IsEnabled = canApply;
        this.FindControl<Button>("BooleanSelectConcerned")!.IsVisible = hasConcerned;
    }
    public void HideBooleanPreview() => this.FindControl<Border>("BooleanPreviewBar")!.IsVisible = false;
    private void OnBooleanUnion(object? sender, RoutedEventArgs e) => BooleanRequested?.Invoke(BooleanOperation.Union);
    private void OnBooleanDifference(object? sender, RoutedEventArgs e) => BooleanRequested?.Invoke(BooleanOperation.Difference);
    private void OnBooleanIntersection(object? sender, RoutedEventArgs e) => BooleanRequested?.Invoke(BooleanOperation.Intersection);
    private void OnBooleanXor(object? sender, RoutedEventArgs e) => BooleanRequested?.Invoke(BooleanOperation.Xor);
    private void OnBooleanSwap(object? sender, RoutedEventArgs e) => BooleanSwapRequested?.Invoke();
    private void OnBooleanApply(object? sender, RoutedEventArgs e) => BooleanApplyRequested?.Invoke();
    private void OnBooleanCancel(object? sender, RoutedEventArgs e) => BooleanCancelRequested?.Invoke();
    private void OnBooleanSelectConcerned(object? sender, RoutedEventArgs e) => BooleanSelectConcernedRequested?.Invoke();
}
