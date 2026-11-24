// SPDX-License-Identifier: GPL-3.0-or-later
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace OpenDarkLivery.Candidate.Views;

internal static class DxfUnitsDialog
{
    internal static async Task<double?> ChooseAsync(Window owner)
    {
        var units = new ComboBox { Name = "DxfMissingUnits", ItemsSource = new[] { "Millimètre (1 mm)", "Centimètre (10 mm)", "Mètre (1 000 mm)", "Pouce (25,4 mm)", "Pied (304,8 mm)" }, SelectedIndex = -1, HorizontalAlignment = HorizontalAlignment.Stretch };
        var confirm = new Button { Name = "DxfUnitsConfirm", Content = "Utiliser ces unités", IsEnabled = false };
        var cancel = new Button { Content = "Annuler" };
        var dialog = new Window { Title = "DXF — unités manquantes", Width = 480, SizeToContent = SizeToContent.Height, CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        double? factor = null;
        units.SelectionChanged += (_, _) => confirm.IsEnabled = units.SelectedIndex >= 0;
        confirm.Click += (_, _) => { factor = new[] { 1d, 10, 1000, 25.4, 304.8 }[units.SelectedIndex]; dialog.Close(); };
        cancel.Click += (_, _) => dialog.Close();
        dialog.Content = new StackPanel { Margin = new Thickness(20), Spacing = 12, Children = {
            WindowUx.Heading("Dxf.UnitMessage", "Help.DxfUnit"), units, confirm, cancel } };
        WindowUx.Prepare(dialog);
        await dialog.ShowDialog(owner);
        return factor;
    }
}
