// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Named color collection shared by the standard and personal palettes.</summary>
public sealed record ColorPalette(string Id,string Name,IReadOnlyList<string> Colors)
{
    public string Category {get;init;}="";
    public bool Favorite {get;init;}
    public string[] ShadeNames {get;init;}=[];
    public Guid[] ShadeIds {get;init;}=[];
}
public static class ColorPaletteCatalog
{
    public static IReadOnlyDictionary<string,IReadOnlyList<string>> Families { get; }=new Dictionary<string,IReadOnlyList<string>>
    {
        ["Neutres"]=new[]{"#000000","#FFFFFF","#111111","#333333","#666666","#808080","#CCCCCC","#EEEEEE"},
        ["Rouges"]=new[]{"#FF0000","#800000","#CC3333","#FF9999","#B71C1C","#E53935","#EF5350","#FFCDD2"},
        ["Oranges"]=new[]{"#FF8000","#CC5500","#FFCC99","#E65100","#F57C00","#FB8C00","#FFAB40","#FFE0B2"},
        ["Jaunes"]=new[]{"#FFFF00","#CCAA00","#FFFF99","#FFD700","#F9A825","#FBC02D","#FFEB3B","#FFF9C4"},
        ["Verts"]=new[]{"#00FF00","#008000","#66AA33","#99FFCC","#1B5E20","#43A047","#8BC34A","#C5E1A5"},
        ["Cyans"]=new[]{"#00FFFF","#008080","#99FFFF","#006064","#0097A7","#26C6DA","#80DEEA","#B2EBF2"},
        ["Bleus"]=new[]{"#0000FF","#000080","#3388FF","#99CCFF","#0D47A1","#1976D2","#42A5F5","#BBDEFB"},
        ["Violets"]=new[]{"#8000FF","#4B0082","#AA66CC","#CC99FF","#4527A0","#673AB7","#9575CD","#D1C4E9"},
        ["Magentas"]=new[]{"#FF00FF","#800080","#CC3388","#FF99CC","#880E4F","#C2185B","#EC407A","#F8BBD0"},
        ["Bruns"]=new[]{"#804000","#4D2600","#AA7744","#CCAA88","#3E2723","#6D4C41","#A1887F","#D7CCC8"},
        ["Pastels"]=new[]{"#FFF0F5","#FFEBCD","#FFFACD","#E8F5E9","#E0F7FA","#E3F2FD","#F3E5F5","#FCE4EC"},
        ["Foncés"]=new[]{"#260B14","#3D1E0B","#3A3300","#0B2E13","#00363A","#071D49","#24103F","#311B2B"}
    };
    public static ColorPalette Standard { get; }=new("standard","Standard",System.Array.AsReadOnly(Families.Values.SelectMany(c=>c).ToArray()));

    // Public palette identities: never renumber existing entries when display families change.
    private static readonly IReadOnlyDictionary<string, int> StandardNumbers =
        new System.Collections.ObjectModel.ReadOnlyDictionary<string, int>(new Dictionary<string, int>(System.StringComparer.OrdinalIgnoreCase)
        {
            ["#000000"] = 1,
            ["#FFFFFF"] = 2,
            ["#111111"] = 3,
            ["#333333"] = 4,
            ["#666666"] = 5,
            ["#808080"] = 6,
            ["#CCCCCC"] = 7,
            ["#EEEEEE"] = 8,
            ["#FF0000"] = 9,
            ["#800000"] = 10,
            ["#CC3333"] = 11,
            ["#FF9999"] = 12,
            ["#B71C1C"] = 13,
            ["#E53935"] = 14,
            ["#EF5350"] = 15,
            ["#FFCDD2"] = 16,
            ["#FF8000"] = 17,
            ["#CC5500"] = 18,
            ["#FFCC99"] = 19,
            ["#E65100"] = 20,
            ["#F57C00"] = 21,
            ["#FB8C00"] = 22,
            ["#FFAB40"] = 23,
            ["#FFE0B2"] = 24,
            ["#FFFF00"] = 25,
            ["#CCAA00"] = 26,
            ["#FFFF99"] = 27,
            ["#FFD700"] = 28,
            ["#F9A825"] = 29,
            ["#FBC02D"] = 30,
            ["#FFEB3B"] = 31,
            ["#FFF9C4"] = 32,
            ["#00FF00"] = 33,
            ["#008000"] = 34,
            ["#66AA33"] = 35,
            ["#99FFCC"] = 36,
            ["#1B5E20"] = 37,
            ["#43A047"] = 38,
            ["#8BC34A"] = 39,
            ["#C5E1A5"] = 40,
            ["#00FFFF"] = 41,
            ["#008080"] = 42,
            ["#99FFFF"] = 43,
            ["#006064"] = 44,
            ["#0097A7"] = 45,
            ["#26C6DA"] = 46,
            ["#80DEEA"] = 47,
            ["#B2EBF2"] = 48,
            ["#0000FF"] = 49,
            ["#000080"] = 50,
            ["#3388FF"] = 51,
            ["#99CCFF"] = 52,
            ["#0D47A1"] = 53,
            ["#1976D2"] = 54,
            ["#42A5F5"] = 55,
            ["#BBDEFB"] = 56,
            ["#8000FF"] = 57,
            ["#4B0082"] = 58,
            ["#AA66CC"] = 59,
            ["#CC99FF"] = 60,
            ["#4527A0"] = 61,
            ["#673AB7"] = 62,
            ["#9575CD"] = 63,
            ["#D1C4E9"] = 64,
            ["#FF00FF"] = 65,
            ["#800080"] = 66,
            ["#CC3388"] = 67,
            ["#FF99CC"] = 68,
            ["#880E4F"] = 69,
            ["#C2185B"] = 70,
            ["#EC407A"] = 71,
            ["#F8BBD0"] = 72,
            ["#804000"] = 73,
            ["#4D2600"] = 74,
            ["#AA7744"] = 75,
            ["#CCAA88"] = 76,
            ["#3E2723"] = 77,
            ["#6D4C41"] = 78,
            ["#A1887F"] = 79,
            ["#D7CCC8"] = 80,
            ["#FFF0F5"] = 81,
            ["#FFEBCD"] = 82,
            ["#FFFACD"] = 83,
            ["#E8F5E9"] = 84,
            ["#E0F7FA"] = 85,
            ["#E3F2FD"] = 86,
            ["#F3E5F5"] = 87,
            ["#FCE4EC"] = 88,
            ["#260B14"] = 89,
            ["#3D1E0B"] = 90,
            ["#3A3300"] = 91,
            ["#0B2E13"] = 92,
            ["#00363A"] = 93,
            ["#071D49"] = 94,
            ["#24103F"] = 95,
            ["#311B2B"] = 96,
        });
    public static int? StandardNumber(string? text) =>
        VectorColor.TryParse(text, out var color) && color.A == 255 && StandardNumbers.TryGetValue(color.ToHex(), out var number)
            ? number : null;
}
