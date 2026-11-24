// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using OpenDarkLivery.Candidate.Views;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    internal static void BindFlattenMenus(OpenDarkLivery.Candidate.ViewModels.UiCommand command, params MenuItem[] menus)
    {
        void Refresh()
        {
            var enabled = command.CanExecute(null);
            foreach (var menu in menus) menu.IsEnabled = enabled;
        }
        foreach (var menu in menus) menu.Command = command;
        // MenuItem can defer its own CanExecute refresh until its popup opens.
        // Keep the shared command's state immediate even while menus are closed.
        command.CanExecuteChanged += (_, _) => Refresh();
        Refresh();
    }

    private bool CanFlattenSelection() => _viewModel != null && ShellCanTransform() &&
        !_selectionService.GetSelectedShapes().Any(IsFinalizedVectorComposition) &&
        FlattenService.CanFlatten(_viewModel.Document, _selectionService.GetSelectedShapes());

    private async Task FlattenSelectionAsync()
    {
        if (_viewModel == null || !CanFlattenSelection()) return;
        var selected = _selectionService.GetSelectedShapes();
        var document = _viewModel.Document;
        try
        {
            // Validate before opening the choice dialog; preparation never mutates the document.
            var copy = FlattenService.Prepare(document, selected, true, SelectHistoryShapes);
            var replace = FlattenService.Prepare(document, selected, false, SelectHistoryShapes);
            var groupedResult = selected.Any(shape => shape is IGroupShape or VectorMasterShape { IsComposed: true } ||
                shape.VisualStyle.StainedGlass != null);
            var descriptionKey = selected.SelectMany(GroupHierarchy.Nodes).Any(shape => shape.VisualStyle.StainedGlass != null)
                ? "Flatten.GroupDescription" : groupedResult ? "Flatten.CompositionDescription" : "Flatten.Description";
            var choice = await ChooseFlattenModeAsync(descriptionKey);
            if (choice == null) return;
            var command = choice.Value ? copy : replace;
            ExitPathEditing();
            command.Execute();
            document.History.Record(command);
            _objectBrowser?.RefreshTree(); _shapeProperties?.Refresh();
            UpdateSelectionUI(); RedrawShapes();
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or NotSupportedException)
        {
            await ShowMessage("Aplatir impossible", error.Message);
        }
    }

    private async Task<bool?> ChooseFlattenModeAsync(string descriptionKey)
    {
        bool? choice = null;
        var dialog = new Window { Title = "Aplatir", Width = 610, Height = 195,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, CanResize = false };
        var copy = new Button { Content = "Créer une copie et aplatir", IsDefault = true };
        var replace = new Button { Content = "Aplatir" };
        var cancel = new Button { Content = "Annuler", IsCancel = true };
        copy.Click += (_, _) => { choice = true; dialog.Close(); };
        replace.Click += (_, _) => { choice = false; dialog.Close(); };
        cancel.Click += (_, _) => dialog.Close();
        dialog.Content = new StackPanel { Margin = new Thickness(20), Spacing = 24, Children =
        {
            WindowUx.Heading(descriptionKey, descriptionKey == "Flatten.Description" ? "Help.Flatten" : descriptionKey),
            new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                Spacing = 10, Children = { copy, replace, cancel } }
        } };
        dialog.Opened += (_, _) => copy.Focus();
        WindowUx.Prepare(dialog);
        await dialog.ShowDialog(this);
        return choice;
    }
}
