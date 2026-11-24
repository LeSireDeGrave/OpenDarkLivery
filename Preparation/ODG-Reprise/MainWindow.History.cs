// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Avalonia.Controls;
using Avalonia.Media;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private bool _navigatingHistory;

    private string HistoryText(string key) => this.TryFindResource(key, out var value) && value is string text ? text : "—";

    private void RefreshHistoryMenu()
    {
        if (_navigatingHistory || _viewModel == null) return;
        HistoryMenuItem.Items.Clear();
        foreach (var step in _viewModel.Document.History.Steps)
        {
            var label = HistoryText(step.LabelKey);
            var item = new MenuItem
            {
                Header = step.IsCurrent ? $"✓ {label} — {HistoryText("History.Current")}" :
                    step.IsFuture ? $"{label} — {HistoryText("History.Future")}" : label,
                FontWeight = step.IsCurrent ? FontWeight.Bold : FontWeight.Normal,
                IsEnabled = !step.IsCurrent, Tag = step.StateId
            };
            item.Click += (_, _) => NavigateHistory(step.StateId);
            HistoryMenuItem.Items.Add(item);
        }
    }

    private void NavigateHistory(long stateId)
    {
        if (_navigatingHistory || _viewModel == null) return;
        _navigatingHistory = true;
        try { _viewModel.Document.History.NavigateTo(stateId); }
        finally { _navigatingHistory = false; RefreshAfterHistory(); }
    }

    private void OnHistoryLanguageChanged() => UpdateHistoryUi();
}
