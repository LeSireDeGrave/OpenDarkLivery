// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private async Task OpenLayeredArtworkAsync(string path)
    {
        if (_odlIoBusy || _viewModel?.Document is not Document current) return;
        var dialog = new Window
        {
            Title = "Ouvrir un PSD ou XCF",
            Width = 520, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var content = new StackPanel { Margin = new Thickness(22), Spacing = 12 };
        content.Children.Add(WorkshopHeading(Path.GetFileName(path), 20));
        content.Children.Add(WorkshopSecondary("Choisissez l’usage du document dans OpenDarkLivery."));
        content.Children.Add(WorkshopButton("Document graphique libre", () => dialog.Close("artwork"), true));
        content.Children.Add(WorkshopButton("Template UV pour une voiture", () => dialog.Close("uv")));
        content.Children.Add(WorkshopButton("Annuler", () => dialog.Close()));
        dialog.Content = content;
        var usage = await dialog.ShowDialog<string?>(this);
        if (usage == "uv")
        {
            BeginWorkshopCreation(false, template: path);
            return;
        }
        if (usage != "artwork" || !await ConfirmDiscardChangesAsync()) return;

        try
        {
            LayeredArtwork artwork;
            Document prepared;
            SetOdlBusy(true);
            try
            {
                (artwork, prepared) = await Task.Run(() =>
                {
                    var imported = LayeredArtwork.Read(path);
                    return (imported, imported.ToDocument(path));
                });
            }
            finally { SetOdlBusy(false); }

            OdlSession.Reset();
            _workshopDesignSourcePath = null;
            current.AdoptOdl(prepared, null);
            current.History.InvalidateSavePoint();
            current.NotifyModified();
            RefreshOpenedDocument();
            CanvasViewport.CancelPendingImportedFit();
            RefreshDocumentBackground();
            await ShowLayeredImportReportAsync(prepared.LayeredSource!, artwork.Entries);
        }
        catch (Exception ex) { await OdlMessage("Import PSD / XCF refusé", ex.Message); }
    }

    private Task ShowLayeredImportReportAsync(LayeredSource source, int? entries = null)
    {
        var report = new Window
        {
            Title = "Rapport d’import " + source.Format,
            Width = 640, Height = 400, WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var notes = new StackPanel { Spacing = 6 };
        foreach (var diagnostic in source.Diagnostics)
            notes.Children.Add(new TextBlock { Text = diagnostic, TextWrapping = TextWrapping.Wrap });
        if (notes.Children.Count == 0) notes.Children.Add(WorkshopSecondary("Aucune incompatibilité détectée."));
        var done = WorkshopButton("Continuer dans l’éditeur", () => report.Close(), true);
        DockPanel.SetDock(done, Dock.Bottom);
        var heading = WorkshopHeading($"{source.Format} · {source.Width} × {source.Height} px" +
            (entries.HasValue ? $" · {entries} entrées de calques" : ""), 19);
        DockPanel.SetDock(heading, Dock.Top);
        report.Content = new DockPanel
        {
            Margin = new Thickness(18),
            Children = { heading, done, new ScrollViewer { Margin = new Thickness(0, 12), Content = notes } }
        };
        report.Opened += (_, _) => done.Focus();
        return report.ShowDialog(this);
    }

    private async void OnLayeredImportReport(object? sender, RoutedEventArgs e)
    {
        if (_viewModel?.Document is Document { LayeredSource: { } source })
            await ShowLayeredImportReportAsync(source);
        else await OdlMessage("Rapport d’import PSD / XCF", "Le document actif ne contient aucun rapport d’import.");
    }
}
