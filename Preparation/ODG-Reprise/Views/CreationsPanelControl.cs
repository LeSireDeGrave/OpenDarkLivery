// SPDX-License-Identifier: GPL-3.0-or-later
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using OpenDarkLivery.Candidate.ViewModels;

namespace OpenDarkLivery.Candidate.Views;

/// <summary>Non-modal ODG landing panel. Entries are supplied by the shared catalog.</summary>
public sealed class CreationsPanelControl : UserControl
{
    public CreationsPanelControl(CreationCatalog catalog)
    {
        var body = new StackPanel { Margin = new Thickness(12), Spacing = 12 };
        var title = WindowUx.Label("Creations.Title");
        title.FontSize = 18;
        title.FontWeight = Avalonia.Media.FontWeight.SemiBold;
        body.Children.Add(title);
        body.Children.Add(WindowUx.Label("Creations.Introduction"));
        if (catalog.Entries.Count == 0)
        {
            var welcome = WindowUx.Label("Creations.Empty");
            welcome.Bind(TextBlock.ForegroundProperty, new DynamicResourceExtension("SecondaryTextBrush"));
            body.Children.Add(welcome);
        }
        foreach (var group in catalog.Entries.GroupBy(entry => entry.Category))
        {
            var heading = WindowUx.Label(CategoryKey(group.Key));
            heading.FontWeight = Avalonia.Media.FontWeight.SemiBold;
            body.Children.Add(heading);
            foreach (var entry in group)
            {
                var card = new StackPanel { Spacing = 6 };
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 8 };
                row.Children.Add(new OpenDarkIcon { Key = entry.IconKey, Width = 22, Height = 22 });
                var name = WindowUx.Label(entry.NameResourceKey);
                name.FontWeight = Avalonia.Media.FontWeight.SemiBold;
                Grid.SetColumn(name, 1);
                row.Children.Add(name);
                card.Children.Add(row);
                card.Children.Add(WindowUx.Label(entry.DescriptionResourceKey));
                var action = WindowUx.Action(entry.Availability == CreationAvailability.Available ? "Creations.Open" : "Creations.ComingSoon");
                action.Tag = entry.Id;
                action.Command = entry.OpenCommand;
                action.HorizontalAlignment = HorizontalAlignment.Stretch;
                card.Children.Add(action);
                var border = new Border { Child = card, Padding = new Thickness(10), CornerRadius = new CornerRadius(4) };
                border.Bind(Border.BackgroundProperty, new DynamicResourceExtension("PanelBackgroundAlt"));
                body.Children.Add(border);
            }
        }
        Content = new ScrollViewer
        {
            Content = body,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
    }

    internal static string CategoryKey(CreationCategory category) => category == CreationCategory.Generator
        ? "Creations.Generators" : "Creations.Libraries";
}
