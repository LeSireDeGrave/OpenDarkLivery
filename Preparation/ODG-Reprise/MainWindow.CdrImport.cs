// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using OpenDarkLivery.Candidate.Views;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private async Task<IDocument?> PrepareCdrImportAsync(string path, ImportExportService service)
    {
        using var cancellation = new CancellationTokenSource();
        var dialog = new Window
        {
            Title = "Importer un CDR", Width = 420, SizeToContent = SizeToContent.Height,
            CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var status = new TextBlock { Text = "Conversion du CDR…", TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        var cancel = new Button { Content = "Annuler" };
        void Cancel() { cancel.IsEnabled = false; status.Text = "Annulation…"; cancellation.Cancel(); }
        cancel.Click += (_, _) => Cancel();
        var finished = false;
        dialog.Closing += (_, e) => { if (!finished) { e.Cancel = true; Cancel(); } };
        dialog.Content = new StackPanel { Margin = new Avalonia.Thickness(20), Spacing = 16, Children = { status, cancel } };
        IDocument? result = null;
        Exception? error = null;
        dialog.Opened += async (_, _) =>
        {
            try
            {
                result = await service.ImportAsync(path, cancellation.Token);
                if (cancellation.IsCancellationRequested) result = null;
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
            catch (Exception ex) { error = ex; }
            finally { finished = true; dialog.Close(); }
        };
        WindowUx.Prepare(dialog);
        await dialog.ShowDialog(this);
        if (error != null) throw error;
        return result;
    }
}
