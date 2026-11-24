// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;

namespace OpenDarkLivery.Candidate.ViewModels;

public enum CreationCategory { Generator, Library }
public enum CreationAvailability { Available, ComingSoon }

/// <summary>ODG presentation metadata and an opening command, independent of the document model.
/// The command owner chooses its parameter UI and eventual document/history integration.</summary>
public sealed record CreationEntry(
    string Id,
    string NameResourceKey,
    string DescriptionResourceKey,
    CreationCategory Category,
    string IconKey,
    ICommand OpenCommand,
    CreationAvailability Availability)
{
    public bool CanOpen => Availability == CreationAvailability.Available && OpenCommand.CanExecute(null);
}

/// <summary>One catalog shared by the ODG menu and panel; no generators registered in this foundation.</summary>
public sealed class CreationCatalog
{
    public IReadOnlyList<CreationEntry> Entries { get; }

    public CreationCatalog(IEnumerable<CreationEntry>? entries = null)
    {
        var items = (entries ?? Array.Empty<CreationEntry>()).ToArray();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in items)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(entry.Id);
            ArgumentException.ThrowIfNullOrWhiteSpace(entry.NameResourceKey);
            ArgumentException.ThrowIfNullOrWhiteSpace(entry.DescriptionResourceKey);
            ArgumentException.ThrowIfNullOrWhiteSpace(entry.IconKey);
            ArgumentNullException.ThrowIfNull(entry.OpenCommand);
            if (!ids.Add(entry.Id)) throw new ArgumentException($"Duplicate creation ID: {entry.Id}", nameof(entries));
            if (!Enum.IsDefined(entry.Category) || !Enum.IsDefined(entry.Availability))
                throw new ArgumentException("Invalid creation category or availability", nameof(entries));
            if (entry.Availability == CreationAvailability.ComingSoon && entry.OpenCommand.CanExecute(null))
                throw new ArgumentException("A coming-soon creation must have an unavailable command", nameof(entries));
        }
        Entries = Array.AsReadOnly(items);
    }
}
