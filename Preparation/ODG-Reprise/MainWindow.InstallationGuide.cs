// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Avalonia;
using Avalonia.Controls;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private static void FitInstallationDialog(Window dialog, StackPanel body, StackPanel? footer = null)
    {
        var available = new Size(dialog.Width - 16, double.PositiveInfinity);
        body.Measure(available);
        footer?.Measure(available);
        dialog.Height = Math.Clamp(body.DesiredSize.Height + (footer?.DesiredSize.Height ?? 0) + 10,
            dialog.MinHeight, dialog.MaxHeight);
    }
}
