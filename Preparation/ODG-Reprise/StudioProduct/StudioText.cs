// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace OpenDarkLivery.Candidate;

internal sealed record AutoMeshJob(string Id, string Game, string Make, string Label, string Family, int[] Mm,
    bool Premium, string Guide, Dictionary<string,string> References, string Texture = "", string? TargetId = null, string? AgentModel = null)
{
    internal static readonly string Root = Path.Combine(Studio007Start.Root, "AutoMesh");
    internal static readonly string[] Families = ["gt", "prototype", "rally", "touring", "formula", "historic", "road"];
    private static readonly Lazy<Dictionary<string,string[]>> Strings = new(() => {
        var strings=JsonSerializer.Deserialize<Dictionary<string,string[]>>(
            File.ReadAllBytes(Path.Combine(Studio007Start.Root,"StudioLanguages.json")))!;

        return strings;
    });

    internal static string T(string key)
    {
        string[] locales = ["fr", "en", "de", "es", "it", "pt", "nl", "pl", "ja", "zh"];
        var i = Array.IndexOf(locales, App.CurrentLanguage);
        return Strings.Value[key][i < 0 ? 1 : i];
    }

}
