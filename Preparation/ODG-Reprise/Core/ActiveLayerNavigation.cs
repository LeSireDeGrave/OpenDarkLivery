using System;

namespace OpenDarkLivery.Candidate.Core;

public enum LayerNavigationDirection
{
    Previous = -1,
    Next = 1
}

/// <summary>Changes only the active-layer pointer, while keeping hidden or locked layers out of the creation path.</summary>
public static class ActiveLayerNavigation
{
    public static bool IsValidCreationDestination(ILayer layer) => layer.IsVisible && !layer.IsLocked;

    public static bool TryActivate(IDocument document, ILayer layer)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(layer);
        if (!document.Layers.Contains(layer) || !IsValidCreationDestination(layer)) return false;
        document.ActiveLayerId = layer.Id;
        return true;
    }

    public static bool TryMove(IDocument document, LayerNavigationDirection direction)
    {
        ArgumentNullException.ThrowIfNull(document);
        var step = (int)direction;
        var currentIndex = document.Layers.IndexOf(document.ActiveLayer);
        for (var index = currentIndex + step; index >= 0 && index < document.Layers.Count; index += step)
        {
            if (IsValidCreationDestination(document.Layers[index]))
                return TryActivate(document, document.Layers[index]);
        }
        return false;
    }

    public static bool TryActivateFirstValid(IDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        foreach (var layer in document.Layers)
            if (IsValidCreationDestination(layer)) return TryActivate(document, layer);
        return false;
    }
}
