// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.ViewModels;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private DocumentBackgroundMode _documentBackgroundMode;

    private void InitializeDocumentBackground()
    {
        _documentBackgroundMode = (Application.Current as App)?.DocumentBackground ?? DocumentBackgroundMode.Auto;
        void Register(DocumentBackgroundMode mode, MenuItem menu)
        {
            var command = new UiCommand(() => SetDocumentBackground(mode));
            UiCommands.Register("view.documentBackground." + mode, command, "Fond du document : " + menu.Header, "Affichage");
            menu.Command = command;
        }
        Register(DocumentBackgroundMode.Auto, DocumentBackgroundAuto);
        Register(DocumentBackgroundMode.Light, DocumentBackgroundLight);
        Register(DocumentBackgroundMode.Dark, DocumentBackgroundDark);
        var cycle = new UiCommand(() => SetDocumentBackground((DocumentBackgroundMode)(((int)_documentBackgroundMode + 1) % 3)));
        UiCommands.Register("view.documentBackground.cycle", cycle, "Fond du document", "Affichage");
        DocumentBackgroundButton.Command = cycle;
        RefreshDocumentBackground();
    }

    private void SetDocumentBackground(DocumentBackgroundMode mode)
    {
        _documentBackgroundMode = mode;
        (Application.Current as App)?.SetDocumentBackground(mode);
        RefreshDocumentBackground();
    }

    private void RefreshDocumentBackground()
    {
        var resolved = _documentBackgroundMode == DocumentBackgroundMode.Auto
            ? _viewModel == null ? DocumentBackgroundMode.Light : DocumentBackgroundContrast.Choose(_viewModel.Document)
            : _documentBackgroundMode;
        CanvasViewport.BoundsOverlay.SetDocumentBackground(resolved);
        RefreshLiveryPaintBackground(_viewModel?.Document as Document);
        DocumentBackgroundAuto.IsChecked = _documentBackgroundMode == DocumentBackgroundMode.Auto;
        DocumentBackgroundLight.IsChecked = _documentBackgroundMode == DocumentBackgroundMode.Light;
        DocumentBackgroundDark.IsChecked = _documentBackgroundMode == DocumentBackgroundMode.Dark;
        var label = _documentBackgroundMode switch
        {
            DocumentBackgroundMode.Light => "Clair",
            DocumentBackgroundMode.Dark => "Sombre",
            _ => "Automatique"
        };
        ToolTip.SetTip(DocumentBackgroundButton, "Fond du document : " + label);
    }

    private void RefreshLiveryPaintBackground(Document? document)
    {
        var project = document?.Livery;
        CanvasViewport.BoundsOverlay.SetLiveryPaint(_documentBackgroundMode == DocumentBackgroundMode.Auto &&
            project != null && !LiveryGames.Get(project.Game).PreserveAlpha(project) ? Color.Parse(project.BaseColor) : null);
    }
}
