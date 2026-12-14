// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using OpenDarkLivery.Candidate.Views;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.ViewModels;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private readonly List<UiCommand> _cloneCommands = new();
    private IShape? SingleCloneSelection => _selectionService.GetSelectedShapes() is [var shape] ? shape : null;
    private void InitializeLinkedClones()
    {
        ObjectBrowserView.SelectCloneSourceRequested += SelectLinkedSource;
        ObjectBrowserView.ResetCloneSymmetryRequested += ResetCloneSymmetry;
        void Add(string id, string label, Action action, Func<bool> enabled)
        {
            var command = new UiCommand(() => { if (!enabled()) return; EndColorTool(); action(); }, enabled);
            _cloneCommands.Add(command); UiCommands.Register(id, command, label, "Clones");
            ObjectClonesMenu.Items.Add(new MenuItem { Header = label, Command = command });
            CanvasViewport.AddLinkedCloneCommand(label, command);
        }
        Add("clone.create", "Créer un clone lié", () =>
        {
            LinkedCloneService.Create(_viewModel!.Document, SingleCloneSelection!, SelectHistoryShapes); RefreshAfterHistory();
        }, () => _viewModel != null && SingleCloneSelection is { } shape && LinkedCloneService.CanCreate(_viewModel.Document, shape));
        Add("clone.unlink", "Rompre le lien", () =>
        {
            LinkedCloneService.BreakLink(_viewModel!.Document, (LinkedCloneShape)SingleCloneSelection!, SelectHistoryShapes); RefreshAfterHistory();
        }, () => _viewModel != null && SingleCloneSelection is LinkedCloneShape clone && LinkedCloneService.CanEdit(_viewModel.Document, clone));
        Add("clone.resetSymmetry", "Réinitialiser la symétrie",
            () => ResetCloneSymmetry((LinkedCloneShape)SingleCloneSelection!),
            () => _viewModel != null && SingleCloneSelection is LinkedCloneShape clone &&
                LinkedCloneService.CanResetSymmetry(_viewModel.Document, clone));
        Add("clone.source", "Sélectionner la source", () =>
        {
            SelectLinkedSource(((LinkedCloneShape)SingleCloneSelection!).Source);
        }, () => SingleCloneSelection is LinkedCloneShape clone && IsShapeEffectivelyVisible(clone.Source));
        Add("clone.select", "Sélectionner les clones", () =>
        {
            SelectHistoryShapes(LinkedCloneService.ClonesOf(_viewModel!.Document, SingleCloneSelection!).Where(IsShapeEffectivelyVisible).ToArray()); RefreshAfterHistory();
        }, () => _viewModel != null && SingleCloneSelection is { } shape && LinkedCloneService.ClonesOf(_viewModel.Document, shape).Any(IsShapeEffectivelyVisible));
    }

    private void ResetCloneSymmetry(LinkedCloneShape clone)
    {
        if (_viewModel == null) return;
        LinkedCloneService.ResetSymmetry(_viewModel.Document, clone);
        RefreshAfterHistory();
    }

    private void SelectLinkedSource(IShape source)
    {
        if (!IsShapeEffectivelyVisible(source)) return;
        _groupEditPath.Clear();
        if (DocumentHierarchyLocator.Find(_viewModel!.Document, source) is { } location)
            _groupEditPath.AddRange(location.Ancestors);
        _isSynchronizingObjectBrowserSelection = true;
        try { _objectBrowser?.RevealShape(source); }
        finally { _isSynchronizingObjectBrowserSelection = false; }
        SelectHistoryShapes(new[] { source }); RefreshAfterHistory();
    }

    private async Task<CloneSourceDeletion> ChooseCloneDeletionAsync()
    {
        var choice = CloneSourceDeletion.Cancel;
        var dialog = new Window { Title = "Supprimer une source liée", Width = 590, Height = 250,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, CanResize = false };
        var panel = new StackPanel { Margin = new Avalonia.Thickness(20), Spacing = 12 };
        panel.Children.Add(WindowUx.Heading("Clones.Description", "Help.Clones"));
        foreach (var (value, label) in new[] { (CloneSourceDeletion.DeleteClones, "Supprimer source et clones"),
            (CloneSourceDeletion.UnlinkClones, "Délier les clones puis supprimer la source"), (CloneSourceDeletion.Cancel, "Annuler") })
        {
            var button = new Button { Content = label, HorizontalAlignment = HorizontalAlignment.Stretch };
            button.Click += (_, _) => { choice = value; dialog.Close(); }; panel.Children.Add(button);
            if (value == CloneSourceDeletion.Cancel) dialog.Opened += (_, _) => button.Focus();
        }
        dialog.Content = panel; WindowUx.Prepare(dialog);
        await dialog.ShowDialog(this); return choice;
    }
}
