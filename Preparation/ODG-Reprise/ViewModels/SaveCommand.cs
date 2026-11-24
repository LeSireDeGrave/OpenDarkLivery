using System;
using System.Threading.Tasks;
using System.Windows.Input;
using InteractionPerformance = OpenDarkLivery.Candidate.Core.InteractionPerformance;

namespace OpenDarkLivery.Candidate.ViewModels;

/// <summary>The existing Save workflow, with an awaitable result for local callers.</summary>
public sealed class SaveCommand(Func<Task<bool>> save) : ICommand
{
    private bool _executing;
    public event EventHandler? CanExecuteChanged;
    public bool CanExecute(object? parameter) => !_executing;
    public async void Execute(object? parameter) => await ExecuteAsync();

    // Called on the UI thread, just like ICommand.Execute.
    public async Task<bool> ExecuteAsync()
    {
        using var diagnostics = OpenDarkLivery.Candidate.Services.PersonalLibraryDiagnostics.Begin("save-command");
        InteractionPerformance.Mark("T1.SaveCommand");
        if (!CanExecute(null)) return false;
        InteractionPerformance.Mark("Save.CommandJournal.Begin");
        OpenDarkLivery.Candidate.Services.CrashDiagnosticsRuntime.Current?.RecordCommand("file.save");
        InteractionPerformance.Mark("Save.CommandJournal.End");
        _executing = true;
        CanExecuteChanged?.Invoke(this, EventArgs.Empty);
        try { return await save(); }
        finally
        {
            _executing = false;
            CanExecuteChanged?.Invoke(this, EventArgs.Empty);
            InteractionPerformance.Mark("Save.CommandReturned");
        }
    }
}
