using Avalonia.Controls;
using Avalonia.Interactivity;

namespace OpenDarkLivery.Candidate.Views;

public partial class PageSetupDialog : Window
{
    public double PageWidth { get; private set; } = 400;
    public double PageHeight { get; private set; } = 300;
    public string Unit { get; private set; } = "mm";

    public PageSetupDialog()
    {
        InitializeComponent();
    }

    private void OnOkClick(object? sender, RoutedEventArgs e)
    {
        if (WidthBox != null && double.TryParse(WidthBox.Text, out double w))
            PageWidth = w;
        
        if (HeightBox != null && double.TryParse(HeightBox.Text, out double h))
            PageHeight = h;

        Unit = (UnitCombo?.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "mm";

        Close(true);
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e)
    {
        Close(false);
    }
}
