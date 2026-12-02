// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record VehicleModelEntry(string Name, string Tags, string Collection, string Slug, string Sha256)
{
    internal string DownloadUrl => $"https://models.vinish.dev/{Collection}/{Slug}.glb";
    internal string SourceUrl => $"https://vinish.dev/free-3d-models/{Collection}";
    internal string Credit => $"« {Name} » par vinish.dev · CC BY 4.0 · {SourceUrl} · https://creativecommons.org/licenses/by/4.0/";
    public override string ToString() => $"{Name} · {Tags}";
}

internal static class VehicleModelFinder
{
    private static readonly VehicleModelEntry[] Catalog =
    [
        new("Executive Sedan", "berline route", "realistic-cars", "executive-sedan",
            "EBEE0B15F33EA53442B8F0B803CCEACBA636F935BDC89B78220F4D18671B408C"),
        new("Boxy Off-Roader", "tout-terrain 4×4", "realistic-cars", "boxy-off-roader",
            "E05C64F1B8F131C1A1D88D55C506AFC008BBD5378A8523123DC006C5812ABA7E"),
        new("GT Race Car", "GT compétition circuit", "racing", "gt-race-car",
            "91D04B2FB47E2D7D2158D65ADCDBF74279AA2FB713BF5E572F36715124E955D5")
    ];

    internal static IReadOnlyList<VehicleModelEntry> Search(string? query)
    {
        var terms = (query ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        const CompareOptions comparison = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
        var compare = CultureInfo.InvariantCulture.CompareInfo;
        return Catalog.Where(entry => terms.All(term => compare.IndexOf($"{entry.Name} {entry.Tags}", term, comparison) >= 0)).ToArray();
    }
}
