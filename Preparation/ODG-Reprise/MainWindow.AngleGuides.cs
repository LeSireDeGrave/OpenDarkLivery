// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private void OnAngleOptionsClick(object? sender, RoutedEventArgs e)
    {
        ApplyAngleOptions();
    }
    private void ApplyAngleOptions()
    {
        _editingPreferences.EditingGuides.ShowAngles = ShowAnglesMenuItem.IsChecked;
        _editingPreferences.EditingGuides.Angles.IsEnabled = SnapAnglesMenuItem.IsChecked;
        CanvasViewport.ShowsAngles = _editingPreferences.EditingGuides.ShowAngles;
        ApplyEditingGuideVisibility();
        RedrawShapes();
    }

    private void OnAngleStepClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string step } && double.TryParse(step, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
        {
            SetAngleStep(value);
        }
    }
    private void SetAngleStep(double value)
    {
        _editingPreferences.EditingGuides.Angles.IncrementDegrees = value;
        AngleStepMenu.Header = $"Pas angulaire : {value}°";
    }
}
