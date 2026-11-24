using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;

namespace OpenDarkLivery.Candidate.Views;

internal static class SemanticThemeResource
{
    public static IBrush GetBrush(IResourceHost resourceHost, string resourceKey, string? fallbackKey = null, IBrush? fallbackBrush = null)
    {
        // Custom-drawn viewport controls must resolve against their concrete current
        // variant. A variant-less lookup can temporarily return the previous theme
        // during a hot transition, which left the grid painted dark in Light mode.
        var requestedTheme = Application.Current?.RequestedThemeVariant;
        var actualTheme = (resourceHost as StyledElement)?.ActualThemeVariant;
        var concreteTheme = requestedTheme is { } requested && requested != ThemeVariant.Default
            ? requested
            : actualTheme != null && actualTheme != ThemeVariant.Default ? actualTheme : null;
        object? value = null;
        var found = concreteTheme != null &&
            resourceHost.TryFindResource(resourceKey, concreteTheme, out value);
        if (!found && !resourceHost.TryFindResource(resourceKey, out value) &&
            !TryFindSystemThemeResource(resourceHost, resourceKey, out value))
        {
            if (fallbackKey != null) return GetBrush(resourceHost, fallbackKey);
            if (fallbackBrush != null) return fallbackBrush;
            throw new InvalidOperationException(
                $"La ressource de thème '{resourceKey}' est introuvable dans le scope du contrôle.");
        }

        if (value is not IBrush brush)
            throw new InvalidOperationException(
                $"La ressource de thème '{resourceKey}' doit être un IBrush, mais vaut " +
                $"'{value?.GetType().FullName ?? "null"}'.");

        return brush;
    }

    private static bool TryFindSystemThemeResource(
        IResourceHost resourceHost,
        string resourceKey,
        out object? value)
    {
        value = null;
        var platformTheme = Application.Current?.PlatformSettings?.GetColorValues().ThemeVariant;
        var concreteTheme = platformTheme switch
        {
            PlatformThemeVariant.Dark => ThemeVariant.Dark,
            PlatformThemeVariant.Light => ThemeVariant.Light,
            _ => null
        };

        return concreteTheme != null &&
            resourceHost.TryFindResource(resourceKey, concreteTheme, out value);
    }
}
