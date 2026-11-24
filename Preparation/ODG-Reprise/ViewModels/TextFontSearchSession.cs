// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate.ViewModels;

/// <summary>
/// Vue filtrée mutable d'une collection source stable. La recherche et la navigation
/// ne valident jamais une police : seul CommitActive/Commit déclenche un choix.
/// </summary>
public sealed class TextFontSearchSession
{
    private IReadOnlyList<TextFontChoice> _source;
    private string _query = "";

    public TextFontSearchSession(IReadOnlyList<TextFontChoice> source)
    { _source = source ?? throw new ArgumentNullException(nameof(source)); Refilter(); }

    public IReadOnlyList<TextFontChoice> Source => _source;
    public ObservableCollection<TextFontChoice> Results { get; } = new();
    public TextFontQuickFilter Filter { get; private set; }
    public int ActiveIndex { get; private set; } = -1;
    public TextFontChoice? Active => ActiveIndex >= 0 && ActiveIndex < Results.Count ? Results[ActiveIndex] : null;
    public bool HasResults => Results.Count > 0;

    public void ReplaceSource(IReadOnlyList<TextFontChoice> source)
    { _source = source ?? throw new ArgumentNullException(nameof(source)); Refilter(); }

    public void Search(string? query)
    { _query = query?.Trim() ?? ""; Refilter(); }

    public void SetFilter(TextFontQuickFilter filter)
    { if (!Enum.IsDefined(filter)) throw new ArgumentOutOfRangeException(nameof(filter)); Filter = filter; Refilter(); }

    public void MoveActive(int delta)
    {
        if (Results.Count == 0) { ActiveIndex = -1; return; }
        ActiveIndex = Math.Clamp((ActiveIndex < 0 ? 0 : ActiveIndex) + delta, 0, Results.Count - 1);
    }

    public TextFontChoice? CommitActive() => Active;
    public TextFontChoice Commit(TextFontChoice choice) => Results.Contains(choice)
        ? choice : throw new ArgumentException("La police ne fait pas partie des résultats.", nameof(choice));

    private void Refilter()
    {
        Results.Clear();
        if (_query.Length == 0)
        {
            foreach (var choice in _source)
                if (MatchesFilter(choice)) Results.Add(choice);
        }
        else
        {
            // Trois passes stables : la priorité de pertinence ne perturbe pas
            // l'ordre ODG/Système déjà établi par la collection source.
            for (var rank = 0; rank <= 2; rank++)
                foreach (var choice in _source)
                    if (MatchesFilter(choice) && MatchRank(choice.FamilyName, _query) == rank)
                        Results.Add(choice);
        }
        ActiveIndex = Results.Count == 0 ? -1 : 0;
    }

    private static int MatchRank(string familyName, string query)
    {
        if (familyName.StartsWith(query, StringComparison.OrdinalIgnoreCase)) return 0;
        for (var index = 1; index <= familyName.Length - query.Length; index++)
            if (!char.IsLetterOrDigit(familyName[index - 1]) &&
                familyName.AsSpan(index).StartsWith(query, StringComparison.OrdinalIgnoreCase)) return 1;
        return familyName.Contains(query, StringComparison.OrdinalIgnoreCase) ? 2 : -1;
    }

    private bool MatchesFilter(TextFontChoice choice) => Filter switch
    {
        TextFontQuickFilter.All => true,
        TextFontQuickFilter.Odg => choice.Source == TextFontSource.Odg,
        TextFontQuickFilter.System => choice.Source == TextFontSource.System,
        TextFontQuickFilter.FineStroke => choice.Classification == UserFontClassification.FineStroke,
        TextFontQuickFilter.SingleStroke => choice.Classification == UserFontClassification.SingleStroke,
        TextFontQuickFilter.Stencil => choice.Classification == UserFontClassification.Stencil,
        _ => false
    };
}
