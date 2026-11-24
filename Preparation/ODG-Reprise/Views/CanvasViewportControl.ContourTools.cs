// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Interactivity;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Views;

public partial class CanvasViewportControl
{
    public Action<bool>? ContourToolRequested { get; set; }
    public Action? ContourOptionsChanged { get; set; }
    public Action? ContourApplyRequested { get; set; }
    public Action? ContourCancelRequested { get; set; }
    public Action? ContourSelectSourceRequested { get; set; }
    public void ObserveContourToolInputs()
    {
        foreach (var name in new[] { "OffsetDistance", "OffsetMiterLimit", "RepairTolerance" })
            this.FindControl<NumericUpDown>(name)!.PropertyChanged += (_, e) =>
            {
                if (e.Property == NumericUpDown.TextProperty) ContourOptionsChanged?.Invoke();
            };
    }
    public void SetContourToolContext(IShape? source)
    {
        var offset=source is ITextShape || source!=null && ShapeTopologyInspector.GetTopology(source)!=ShapeTopology.NotAPath;
        this.FindControl<MenuItem>("OffsetContextMenuItem")!.IsVisible=offset;
        this.FindControl<MenuItem>("RepairContextMenuItem")!.IsVisible=source is ITypedPathShape;
    }
    public OffsetOptions ReadOffsetOptions() => new(ReadNumber("OffsetDistance"),(OffsetJoin)this.FindControl<ComboBox>("OffsetJoinChoice")!.SelectedIndex,ReadNumber("OffsetMiterLimit"));
    public RepairOptions ReadRepairOptions() => new(ReadNumber("RepairTolerance"),(RepairClosure)this.FindControl<ComboBox>("RepairClosureChoice")!.SelectedIndex,
        this.FindControl<CheckBox>("RepairCleanup")!.IsChecked==true);
    private double ReadNumber(string name)
    {
        var input = this.FindControl<NumericUpDown>(name)!;
        if (!decimal.TryParse(input.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out var value) ||
            value < input.Minimum || value > input.Maximum || value != input.Value)
            throw new ContourToolException("Saisissez une valeur numérique valide dans les limites du champ.");
        return (double)value;
    }
    public void ShowContourTool(bool repair,string source)
    {
        this.FindControl<Border>("ContourToolBar")!.IsVisible=true;
        this.FindControl<TextBlock>("ContourToolTitle")!.Text=WindowUx.Format(repair?"Contour.RepairTitle":"Contour.OffsetTitle", source);
        this.FindControl<WrapPanel>("OffsetOptionsPanel")!.IsVisible=!repair;
        this.FindControl<TextBlock>("OffsetConvention")!.IsVisible=!repair;
        this.FindControl<StackPanel>("RepairOptionsPanel")!.IsVisible=repair;
        this.FindControl<TextBlock>("RepairLegend")!.IsVisible=repair;
        this.FindControl<Button>("ContourToolApply")!.Content=WindowUx.Text(repair?"Repair.ApplyAll":"Action.Apply");
    }
    public void SetContourToolStatus(string message,bool canApply,string anomalies="",bool selectConcerned=false)
    {
        this.FindControl<TextBlock>("ContourToolStatus")!.Text=message;
        this.FindControl<TextBlock>("RepairAnomalies")!.Text=anomalies;
        this.FindControl<Button>("ContourToolApply")!.IsEnabled=canApply;
        this.FindControl<Button>("ContourSelectSource")!.IsVisible=selectConcerned;
    }
    public void HideContourTool() => this.FindControl<Border>("ContourToolBar")!.IsVisible=false;
    private void OnOffsetRequested(object? sender,RoutedEventArgs e) => ContourToolRequested?.Invoke(false);
    private void OnRepairRequested(object? sender,RoutedEventArgs e) => ContourToolRequested?.Invoke(true);
    private void OnContourOptionsChanged(object? sender,RoutedEventArgs e) => ContourOptionsChanged?.Invoke();
    private void OnContourApply(object? sender,RoutedEventArgs e) => ContourApplyRequested?.Invoke();
    private void OnContourCancel(object? sender,RoutedEventArgs e) => ContourCancelRequested?.Invoke();
    private void OnContourSelectSource(object? sender,RoutedEventArgs e) => ContourSelectSourceRequested?.Invoke();
}
