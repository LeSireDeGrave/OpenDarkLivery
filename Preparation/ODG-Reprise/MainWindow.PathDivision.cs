// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using Avalonia.Controls;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.ViewModels;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private UiCommand? _dividePathCommand;
    private void InitializePathDivision()
    {
        _dividePathCommand = new UiCommand(DivideSelectionByPath, () => EditingCommandContext() &&
            _pathNodeEditing == null && _viewModel != null && !_selectionService.GetSelectedShapes().Any(IsFinalizedVectorComposition) && PathDivision.CanApply(_viewModel.Document, _selectionService.GetSelectedShapes()));
        _dividePathCommand.CanExecuteChanged += (_, _) => UpdatePathDivisionBar();
        UiCommands.Register(PathDivision.CommandId, _dividePathCommand, PathDivision.Label, "Chemin");
        this.FindControl<MenuItem>("DividePathMenuItem")!.Command = _dividePathCommand;
        CanvasViewport.FindControl<Button>("DividePathButton")!.Command = _dividePathCommand;
    }
    private void RefreshPathDivision() => _dividePathCommand?.RaiseCanExecuteChanged();

    private void UpdatePathDivisionBar()
    {
        if (CanvasViewport?.FindControl<Border>("DividePathBar") is { } bar)
            bar.IsVisible = _dividePathCommand?.CanExecute(null) == true;
    }
    private void DivideSelectionByPath()
    {
        if (_viewModel == null) return;
        try
        {
            CanvasViewport.FindControl<TextBlock>("DividePathStatus")!.Text = "";
            PathDivision.Apply(_viewModel.Document, _selectionService.GetSelectedShapes(), SelectHistoryShapes);
            RefreshAfterHistory();
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or NotSupportedException or BooleanGeometryException)
        {
            CanvasViewport.FindControl<TextBlock>("DividePathStatus")!.Text = "Coupe non appliquée : " + e.Message;
        }
    }
}
