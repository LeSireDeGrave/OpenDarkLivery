// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.ViewModels;

/// <summary>Préférence UI partagée, volontairement absente du document ODG.</summary>
public sealed class RecentColorService
{
    public const int MaximumCount = 12;
    public ObservableCollection<string> Colors { get; } = new();
    public event Action? Changed;

    public void Add(string colorText)
    {
        var normalized = VectorColor.Parse(colorText).ToHex();
        if(Colors.Count>0 && Colors[0]==normalized)return;
        for (var index = Colors.Count - 1; index >= 0; index--)
            if (string.Equals(Colors[index], normalized, StringComparison.OrdinalIgnoreCase)) Colors.RemoveAt(index);
        Colors.Insert(0, normalized);
        while (Colors.Count > MaximumCount) Colors.RemoveAt(Colors.Count - 1);
        Changed?.Invoke();
    }

    public void Clear() { Colors.Clear();Changed?.Invoke(); }
}
