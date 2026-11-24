using System;
using System.Windows.Input;

namespace OpenDarkLivery.Candidate.ViewModels;

/// <summary>In-process command contract. Consumers must use the owning UI thread.</summary>
public sealed record CommandDescriptor(string Id, string Name, string Category, ICommand Command, Func<bool>? Active = null)
{
    public bool IsAvailable => Command.CanExecute(null);
    public bool? IsActive => Active?.Invoke();
    public bool TryExecute()
    {
        if (!IsAvailable) return false;
        Command.Execute(null);
        return true;
    }
}
