// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private Window? _navigation3dWindow;

    private void OnNavigation3dClick(object? sender, RoutedEventArgs args) => ShowNavigation3d();

    private void ShowNavigation3d()
    {
        if (_navigation3dWindow is { } open)
        {
            open.Activate();
            return;
        }

        var current = DockShell.Layout.Navigation3d;
        var panel = new StackPanel { Margin = new Thickness(18), Spacing = 8 };
        var rotateX = Check("Inverser la rotation X", current.InvertRotationX);
        var rotateY = Check("Inverser la rotation Y", current.InvertRotationY);
        var rotation = Sensitivity("Sensibilité de rotation (%)", current.RotationPercent);
        var panX = Check("Inverser le déplacement X", current.InvertPanX);
        var panY = Check("Inverser le déplacement Y", current.InvertPanY);
        var pan = Sensitivity("Sensibilité du déplacement (%)", current.PanPercent);
        var invertWheel = Check("Inverser le zoom à la molette", current.InvertWheel);
        var zoom = Sensitivity("Sensibilité du zoom (%)", current.ZoomPercent);
        var resetting = false;
        void Change()
        {
            if (resetting || rotation.Value is not { } r || pan.Value is not { } p || zoom.Value is not { } z) return;
            SetNavigation3d(new(rotateX.IsChecked == true, rotateY.IsChecked == true,
                panX.IsChecked == true, panY.IsChecked == true, invertWheel.IsChecked == true, (int)r, (int)p, (int)z));
        }
        foreach (var check in new[] { rotateX, rotateY, panX, panY, invertWheel }) check.IsCheckedChanged += (_, _) => Change();
        foreach (var input in new[] { rotation, pan, zoom }) input.ValueChanged += (_, _) => Change();

        panel.Children.Add(LiveryButton("Rétablir les réglages par défaut", () =>
        {
            var defaults = Navigation3dPreferences.Default;
            resetting = true;
            rotateX.IsChecked = defaults.InvertRotationX;
            rotateY.IsChecked = defaults.InvertRotationY;
            panX.IsChecked = defaults.InvertPanX;
            panY.IsChecked = defaults.InvertPanY;
            invertWheel.IsChecked = defaults.InvertWheel;
            rotation.Value = defaults.RotationPercent;
            pan.Value = defaults.PanPercent;
            zoom.Value = defaults.ZoomPercent;
            resetting = false;
            SetNavigation3d(defaults);
        }));
        var dialog = new Window
        {
            Title = "Navigation 3D", Width = 430, MinWidth = 340, MaxHeight = 620, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }
        };
        _navigation3dWindow = dialog;
        dialog.Closed += (_, _) => _navigation3dWindow = null;
        dialog.Show(this);

        CheckBox Check(string caption, bool value)
        {
            var control = new CheckBox { Content = caption, IsChecked = value };
            panel.Children.Add(control);
            return control;
        }

        NumericUpDown Sensitivity(string caption, int value)
        {
            var control = new NumericUpDown { Minimum = Navigation3dPreferences.MinPercent, Maximum = Navigation3dPreferences.MaxPercent,
                Increment = 5, FormatString = "0", Value = value, MinWidth = 96 };
            AutomationProperties.SetName(control, caption);
            panel.Children.Add(LiveryRow(LiveryLabel(caption), control));
            return control;
        }
    }

    private void SetNavigation3d(Navigation3dPreferences preferences)
    {
        preferences = preferences.Normalize();
        if (DockShell.Layout.Navigation3d == preferences) return;
        DockShell.Layout.Navigation3d = preferences;
        if (_freeWorkshopLayout != null) _freeWorkshopLayout.Navigation3d = preferences;
        _activeWorkshop3d?.SetNavigation(preferences);
        _layoutSaveTimer.Stop();
        _layoutSaveTimer.Start();
    }
}
