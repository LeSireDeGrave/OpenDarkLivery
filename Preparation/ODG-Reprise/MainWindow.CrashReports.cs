// SPDX-License-Identifier: GPL-3.0-or-later
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Threading;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.ViewModels;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    internal CrashDiagnostics? DiagnosticsOverride { get; set; }
    private CrashDiagnostics? Diagnostics => DiagnosticsOverride ?? CrashDiagnosticsRuntime.Current;
    internal Task CrashReportCompletion { get; private set; } = Task.CompletedTask;
    internal CrashReportWindow? ActiveCrashReportWindow { get; private set; }

    private void InitializeCrashReports()
    {
        var command = new UiCommand(() => CrashReportCompletion = ShowCrashReportAsync(),
            () => Diagnostics?.LatestReport() != null && ActiveCrashReportWindow == null);
        UiCommands.Register("help.crashReport", command);
        this.FindControl<MenuItem>("CrashReportMenu")!.Command = command;
        Opened += (_, _) =>
        {
            if (_workshopShown || _workshops.Pages.Count > 1) return;
            Diagnostics?.Record(DiagnosticEvent.Ready);
            command.RaiseCanExecuteChanged();
            Dispatcher.UIThread.Post(async () =>
            {
                if (!IsVisible) return;
                await OfferProjectRecoveryAsync(true);
                if (IsVisible && Diagnostics?.RecoveredPreviousSession == true && command.CanExecute(null))
                    command.Execute(null);
            });
        };
    }

    private async Task ShowCrashReportAsync()
    {
        if (Diagnostics?.LatestReport() is not { } report || ActiveCrashReportWindow != null) return;
        var window = new CrashReportWindow(report);
        ActiveCrashReportWindow = window;
        try { await window.ShowDialog(this); }
        finally
        {
            ActiveCrashReportWindow = null;
            (UiCommands.FindCommand("help.crashReport") as UiCommand)?.RaiseCanExecuteChanged();
        }
    }
}
