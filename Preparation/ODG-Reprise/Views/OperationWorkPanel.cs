// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using System.Windows.Input;

namespace OpenDarkLivery.Candidate.Views;

/// <summary>The same operation content moves between DockWorkspace and its floating window.</summary>
internal sealed class OperationWorkPanel : Grid
{
    internal ContentControl Body { get; } = new() { Name = "WorkContent", HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    internal OperationWorkPanel(ICommand left, ICommand right, ICommand detach)
    {
        Name = "WorkPanel"; RowDefinitions = new RowDefinitions("Auto,*");
        var header = new StackPanel { Margin = new Thickness(12, 8), Spacing = 6 };
        var title = WindowUx.Label("Work.Title"); title.FontWeight = Avalonia.Media.FontWeight.SemiBold; header.Children.Add(title);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        foreach (var (key, icon, name, command) in new[] {
            ("Work.DockLeft", "dock-left", "WorkDockLeft", left), ("Work.DockRight", "dock-right", "WorkDockRight", right),
            ("Work.Detach", "panels", "WorkDetach", detach) })
        {
            var button = OpenDarkIcons.Button(icon, WindowUx.Text(key)); button.Name = name; button.Classes.Add("od-small");
            button.Command = command;
            button.Bind(ToolTip.TipProperty, new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension(key));
            button.Bind(Avalonia.Automation.AutomationProperties.NameProperty, new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension(key));
            actions.Children.Add(button);
        }
        header.Children.Add(actions);
        var hint = WindowUx.Label("Work.Narrow"); hint.Name = "WorkNarrowHint"; hint.IsVisible = false; header.Children.Add(hint);
        SizeChanged += (_, _) => hint.IsVisible = Bounds.Width < 220;
        Children.Add(header); SetRow(Body, 1); Children.Add(Body);
    }
}
