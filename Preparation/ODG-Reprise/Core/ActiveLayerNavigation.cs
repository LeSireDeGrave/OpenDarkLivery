using System;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

// A copy must not inherit a protected container. The optional new layer
// belongs to the same history entry as its copies.
internal sealed class CopyDestination(IDocument document)
{
    private readonly ILayer previous = document.ActiveLayer;
    private ILayer? target;
    private bool created;

    internal void Add(IShape copy)
    {
        if (target == null)
        {
            bool Writable(ILayer layer) => ActiveLayerNavigation.IsValidCreationDestination(document, layer) &&
                (document is not Document doc || ArtworkLayerRoles.ForLayer(doc, layer) == ArtworkLayerRole.Decoration);
            target = Writable(previous) ? previous : document.Layers.FirstOrDefault(Writable);
            created = target == null;
            target ??= new Layer("Décoration");
        }
        EnsureLayer();
        target.Shapes.Add(copy);
    }

    internal void EnsureLayer()
    {
        if (target == null) return;
        if (created && !document.Layers.Contains(target)) document.AddLayer(target);
        document.ActiveLayerId = target.Id;
    }

    internal void Undo()
    {
        if (target == null) return;
        if (created) document.RemoveLayer(target);
        document.ActiveLayerId = previous.Id;
    }
}

public enum LayerNavigationDirection
{
    Previous = -1,
    Next = 1
}

/// <summary>Changes only the active-layer pointer, while keeping hidden or locked layers out of the creation path.</summary>
public static class ActiveLayerNavigation
{
    public static bool IsValidCreationDestination(ILayer layer) => layer.IsVisible && !layer.IsLocked;

    internal static bool IsValidCreationDestination(IDocument document, ILayer layer) =>
        IsValidCreationDestination(layer) &&
        (document is not Document { Livery: { } project } || !project.IsTechnical(layer.Id)
            && !project.IsPaintLayer(layer.Id) && !project.IsRasterLayer(layer.Id)
            && project.Settings(layer).Composition?.Graphics?.Adjustment!=true);

    public static bool TryActivate(IDocument document, ILayer layer)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(layer);
        if (!document.Layers.Contains(layer) || !IsValidCreationDestination(document, layer)) return false;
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
            if (TryActivate(document, document.Layers[index])) return true;
        }
        return false;
    }

    public static bool TryActivateFirstValid(IDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        foreach (var layer in document.Layers)
            if (TryActivate(document, layer)) return true;
        return false;
    }
}
