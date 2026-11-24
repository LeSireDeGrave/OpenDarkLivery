// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Media;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate.Views;

public readonly record struct ResolvedTextFont(FontFamily Family, string RenderedFamilyName, bool IsRequestedFamilyAvailable);
public enum TextFontSource { Odg, System }
public enum TextFontQuickFilter { All, Odg, System, FineStroke, SingleStroke, Stencil }
public sealed record TextFontChoice(string FamilyName, TextFontSource Source,
    UserFontClassification? Classification = null)
{
    public string DisplayName => $"{(Source == TextFontSource.Odg ? "ODG" : "Système")} — {FamilyName}";
}

/// <summary>Découverte et fallback communs Avalonia, sans API propre à un OS.</summary>
public static class TextFontResolver
{
    private static IUserFontRegistry? _userFonts;
    public static void Configure(IUserFontRegistry? userFonts) => _userFonts = userFonts;

    public static IReadOnlyList<TextFontChoice> AvailableChoices()
    {
        var odg = (_userFonts?.Fonts ?? Array.Empty<UserFontEntry>())
            .Select(entry => new TextFontChoice(entry.FamilyName, TextFontSource.Odg, entry.Classification)).ToArray();
        var odgNames = odg.Select(choice => choice.FamilyName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var system = SystemFamilies().Select(font => font.Name)
            .Where(name => !string.IsNullOrWhiteSpace(name) && !odgNames.Contains(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase)
            .Select(name => new TextFontChoice(name, TextFontSource.System));
        return odg.OrderBy(choice => choice.FamilyName, StringComparer.CurrentCultureIgnoreCase).Concat(system).ToArray();
    }

    public static IReadOnlyList<string> AvailableFamilies()
    {
        return AvailableChoices().Select(choice => choice.FamilyName).ToArray();
    }

    // A per-operation snapshot avoids re-enumerating SystemFonts for each PDF
    // candidate. It is not a global cache: registry changes apply on the next call.
    internal static IReadOnlyList<(string Name, ResolvedTextFont Font)> CaptureAvailableFonts(IReadOnlyList<FontFamily>? systemSnapshot = null)
    {
        var registry = _userFonts;
        var system = systemSnapshot ?? SystemFamilies();
        var byName = system.Where(f => !string.IsNullOrWhiteSpace(f.Name))
            .GroupBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var privateNames = (registry?.Fonts ?? Array.Empty<UserFontEntry>())
            .Select(f => f.FamilyName).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToArray();
        var privateSet = privateNames.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var result = new List<(string, ResolvedTextFont)>();
        foreach (var name in privateNames)
        {
            if (registry?.TryResolve(name, out var family) == true)
                result.Add((name, new(family, name, true)));
            else if (byName.TryGetValue(name, out var available))
                result.Add((name, new(available, available.Name, true)));
            else
                result.Add((name, new(FontFamily.Default, FontFamily.Default.Name, false)));
        }
        foreach (var font in byName.Values.Where(f => !privateSet.Contains(f.Name))
                     .OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            // Resolve has always honored registry overrides even when the
            // registry does not expose that family in its discovery list.
            if (registry?.TryResolve(font.Name, out var overridden) == true)
                result.Add((font.Name, new(overridden, font.Name, true)));
            else
                result.Add((font.Name, new(font, font.Name, true)));
        }
        return result;
    }

    public static ResolvedTextFont Resolve(string requestedFamily)
    {
        // La bibliothèque privée gagne toujours sur le système pour une famille homonyme.
        if (_userFonts?.TryResolve(requestedFamily, out var userFamily) == true)
            return new(userFamily, requestedFamily, true);
        var available = SystemFamilies().FirstOrDefault(font =>
            string.Equals(font.Name, requestedFamily, StringComparison.OrdinalIgnoreCase));
        // Réutiliser l'objet exposé par FontManager évite de reparcourir comme une
        // expression URI un nom pourtant déjà validé par le backend de polices.
        if (available != null) return new(available, available.Name, true);
        FontFamily fallback;
        try { fallback = FontManager.Current.DefaultFontFamily; }
        catch (InvalidOperationException) { fallback = FontFamily.Default; }
        return new(fallback, fallback.Name, string.Equals(requestedFamily, "Default", StringComparison.OrdinalIgnoreCase));
    }

    public static bool IsUserFont(string familyName) => _userFonts?.Fonts.Any(entry =>
        string.Equals(entry.FamilyName, familyName, StringComparison.OrdinalIgnoreCase)) == true;

    private static IReadOnlyList<FontFamily> SystemFamilies()
    {
        try { return FontManager.Current.SystemFonts.ToArray(); }
        catch (InvalidOperationException)
        {
            // Design-time/headless fallback. L'application desktop initialise le
            // FontManager avant de construire le viewport.
            return Array.Empty<FontFamily>();
        }
    }
}
