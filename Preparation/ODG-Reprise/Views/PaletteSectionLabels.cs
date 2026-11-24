using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.ViewModels;

namespace OpenDarkLivery.Candidate.Views;

/// <summary>Presentation-only identities, retained while the section's owner lives.</summary>
internal sealed class PaletteSectionLabels(string prefix)
{
    private readonly Dictionary<string,string> _labels=new(StringComparer.Ordinal);
    internal string ForColor(string color)
    {
        var canonical=VectorColor.Parse(color).ToHex();
        if(!_labels.TryGetValue(canonical,out var label))
            _labels.Add(canonical,label=prefix+(_labels.Count+1).ToString("00",System.Globalization.CultureInfo.InvariantCulture));
        return label;
    }

    private static readonly ConditionalWeakTable<RecentColorService,PaletteSectionLabels> RecentOwners=new();
    private static readonly ConditionalWeakTable<IDocument,PaletteSectionLabels> DocumentOwners=new();
    internal static PaletteSectionLabels Recent(RecentColorService owner) => RecentOwners.GetValue(owner,_=>new("R"));
    internal static PaletteSectionLabels Document(IDocument owner) => DocumentOwners.GetValue(owner,_=>new("D"));

    internal static IReadOnlyList<(string Color,string Label)> QuickEntries(IDocument? document,RecentColorService recent)
    {
        var entries=ColorPaletteCatalog.Standard.Colors.Select(c=>(Color:c,Label:ColorPaletteCatalog.StandardNumber(c)!.Value.ToString("00",System.Globalization.CultureInfo.InvariantCulture))).ToList();
        entries.AddRange(recent.Colors.Select(c=>(c,Recent(recent).ForColor(c))));
        if(document!=null)entries.AddRange(ColorsPanelControl.DocumentColors(document).Select(c=>(c,Document(document).ForColor(c))));
        return entries;
    }
}
