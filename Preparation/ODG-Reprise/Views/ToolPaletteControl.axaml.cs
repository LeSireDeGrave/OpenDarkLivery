using System;
using System.Collections;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace OpenDarkLivery.Candidate.Views;

public partial class ToolPaletteControl : UserControl
{
    public static readonly StyledProperty<ICommand?> CreateShapeCommandProperty =
        AvaloniaProperty.Register<ToolPaletteControl, ICommand?>(nameof(CreateShapeCommand));
    private readonly StackPanel _creationTools;
    private readonly ItemsControl _recentShapesList;

    public ToolPaletteControl()
    {
        InitializeComponent();
        _creationTools = this.FindControl<StackPanel>("CreationTools")
            ?? throw new InvalidOperationException("CreationTools est introuvable dans le contrôle.");
        _recentShapesList = this.FindControl<ItemsControl>("RecentShapesList")
            ?? throw new InvalidOperationException("RecentShapesList est introuvable dans le contrôle.");
    }

    public IEnumerable? RecentShapesItemsSource
    {
        get => _recentShapesList.ItemsSource;
        set => _recentShapesList.ItemsSource = value;
    }

    public ICommand? CreateShapeCommand
    {
        get => GetValue(CreateShapeCommandProperty);
        set => SetValue(CreateShapeCommandProperty, value);
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

}
