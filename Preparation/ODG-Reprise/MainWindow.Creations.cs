// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia.Controls;
using Avalonia.Markup.Xaml.MarkupExtensions;
using OpenDarkLivery.Candidate.ViewModels;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private readonly CreationCatalog _creationCatalog = new();

    private void InitializeCreations()
    {
        var open = new UiCommand(() =>
        {
            if (!DockShell.IsPanelPresented("creations")) DockShell.ShowPanel("creations");
        });
        UiCommands.Register("creations.open", open, WindowUx.Text("Creations.Title"), WindowUx.Text("Creations.Title"));
        var overview = new MenuItem { Name = "OpenCreationsMenu", Command = open, Classes = { "od-navigation" } };
        overview.Bind(MenuItem.HeaderProperty, new DynamicResourceExtension("Creations.Show"));
        CreationsMenu.Items.Add(overview);
        CreationsMenu.Items.Add(new MenuItem{Header=PatternTitle,Command=new UiCommand(OpenPatterns)});
        foreach (var entry in _creationCatalog.Entries)
        {
            UiCommands.Register(entry.Id, entry.OpenCommand, WindowUx.Text(entry.NameResourceKey), WindowUx.Text("Creations.Title"));
            var menu = new MenuItem { Tag = entry.Id, Command = entry.OpenCommand };
            menu.Bind(MenuItem.HeaderProperty, new DynamicResourceExtension(entry.NameResourceKey));
            menu.Bind(ToolTip.TipProperty, new DynamicResourceExtension(entry.DescriptionResourceKey));
            CreationsMenu.Items.Add(menu);
        }
        DockShell.PanelActivated += id =>
        {
            if (id == "creations") open.Execute(null);
        };
        RefreshCreationsLanguage();
        App.LanguageChanged += RefreshCreationsLanguage;
        Closed += (_, _) => App.LanguageChanged -= RefreshCreationsLanguage;
        InitializePlugins();
        RefreshStudio3dMenu();
    }

    private void RefreshCreationsLanguage()
    {
        DockShell.LocalizePanelTitle("creations", "Creations.Title", "Creations.TabHint");
        UpdatePanelMenu();
    }
}
