// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;

namespace OpenDarkLivery.Candidate.Services;

internal sealed partial class StudioModel
{
    private string?[]? _atlasRoles;

    internal string AtlasMaterialLabel(int material)
    {
        var technical = Material(material).Name;
        if (string.IsNullOrWhiteSpace(technical)) technical = material >= 0 ? $"Matériau {material + 1}" : "Faces sans matériau";
        var role = AtlasRole(material);
        return role == null || string.Equals(technical, role, StringComparison.OrdinalIgnoreCase)
            ? technical : $"{role} — {technical}";
    }

    internal int? PreferredBodyMaterial()
    {
        var candidates = Enumerable.Range(0, Materials.Count).Where(i => AtlasRole(i) == "Carrosserie"
            && UvSets.Any(set => HasUsableAtlas(set, i))).Take(2).ToArray();
        return candidates.Length == 1 ? candidates[0] : null;
    }

    private string? AtlasRole(int material)
    {
        if ((uint)material >= Materials.Count) return null;
        if (_atlasRoles == null)
        {
            var roles = Materials.Select(item => Normalize(item.Name) switch
            {
                "body" or "bodypaint" or "carbody" or "carrosserie" or "peinturecarrosserie" => "Carrosserie",
                "tireside" or "tyreside" or "tiresidewall" or "tyresidewall" => "Flancs de pneus",
                "tiretread" or "tyretread" => "Bandes de roulement",
                _ => null
            }).ToArray();
            foreach (var (index, surface) in _triangles.Select(triangle => (triangle.Material, triangle.Surface)).Distinct())
            {
                if ((uint)index >= roles.Length || roles[index] != null) continue;
                var name = Normalize(Material(index).Name);
                if (Normalize(surface) is "bodyhood" or "bodybonnet" or "capotcarrosserie"
                    && (name.StartsWith("paint", StringComparison.Ordinal) || name.StartsWith("carpaint", StringComparison.Ordinal)))
                    roles[index] = "Carrosserie";
            }
            _atlasRoles = roles;
        }
        return _atlasRoles[material];

        static string Normalize(string value) => string.Concat(value.Where(char.IsLetterOrDigit)).ToLowerInvariant();
    }
}
