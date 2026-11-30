// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Reparents existing roots without changing their geometry, styles, children or IDs.</summary>
public static class LayerMergeService
{
    public const string Label = "Fusionner les calques";

    public static string? UnavailableReason(IDocument document, IReadOnlyCollection<Guid> ids)
    {
        var layers = document.Layers.Where(layer => ids.Contains(layer.Id)).ToArray();
        if (layers.Length < 2) return "Sélectionnez au moins deux calques.";
        if (document is Document { Livery: { } project } && layers.Any(layer => project.IsRasterLayer(layer.Id)))
            return "Utilisez un groupe de calques pour conserver les réglages de peinture raster.";
        var roots = layers.SelectMany(layer => layer.Shapes).ToArray();
        // Both the Navigator and MainWindow render in Layers order, then Shapes order.
        // A single destination cannot straddle objects in an unselected intervening layer.
        var after = document.Layers.SelectMany(layer => ReferenceEquals(layer, layers[0]) ? roots :
            layers.Contains(layer) ? Enumerable.Empty<IShape>() : layer.Shapes);
        return document.Layers.SelectMany(layer => layer.Shapes).SequenceEqual(after) ? null :
            "Cette fusion changerait l’ordre Z avec un calque non sélectionné. Sélectionnez aussi les calques intermédiaires.";
    }

    public static ICommand Prepare(IDocument document, IReadOnlyCollection<Guid> ids)
    {
        if (UnavailableReason(document, ids) is { } reason) throw new InvalidOperationException(reason);
        var states = document.Layers.Where(layer => ids.Contains(layer.Id)).Select(layer =>
            new LayerState(layer, document.Layers.IndexOf(layer), layer.IsVisible, layer.IsLocked,
                layer.Shapes.Select(shape => new RootState(shape, shape.IsVisible, shape.IsLocked)).ToArray())).ToArray();
        var destination = states[0].Layer;
        var activeBefore = document.ActiveLayerId;
        var visibleAfter = states.Any(state => state.Visible);
        var lockedAfter = states.All(state => state.Locked);
        return new UndoableAction(Label, undo: () =>
        {
            using var resolution = new CloneSourceResolutionScope(LinkedCloneService.Leaves(document));
            foreach (var state in states.Skip(1))
            {
                document.AddLayer(state.Layer);
                document.MoveLayer(state.Layer, state.Index);
                foreach (var root in state.Roots)
                {
                    destination.RemoveShape(root.Shape);
                    state.Layer.AddShape(root.Shape);
                }
            }
            foreach (var state in states)
            {
                foreach (var root in state.Roots)
                {
                    root.Shape.IsVisible = root.Visible;
                    root.Shape.IsLocked = root.Locked;
                }
                state.Layer.IsVisible = state.Visible;
                state.Layer.IsLocked = state.Locked;
            }
            document.ActiveLayerId = activeBefore;
            document.NotifyModified();
        }, redo: () =>
        {
            using var resolution = new CloneSourceResolutionScope(LinkedCloneService.Leaves(document));
            foreach (var state in states)
                foreach (var root in state.Roots)
                {
                    // Bake only inherited states that the destination can no longer express.
                    // Group roots carry these flags; their children are never modified.
                    root.Shape.IsVisible = visibleAfter ? state.Visible && root.Visible : root.Visible;
                    root.Shape.IsLocked = lockedAfter ? root.Locked : state.Locked || root.Locked;
                    if (!ReferenceEquals(state.Layer, destination))
                    {
                        state.Layer.RemoveShape(root.Shape);
                        destination.AddShape(root.Shape);
                    }
                }
            destination.IsVisible = visibleAfter;
            destination.IsLocked = lockedAfter;
            // Keep ActiveLayer valid during layer collection notifications.
            document.ActiveLayerId = destination.Id;
            foreach (var state in states.Skip(1)) document.RemoveLayer(state.Layer);
            document.NotifyModified();
        });
    }

    private sealed record RootState(IShape Shape, bool Visible, bool Locked);
    private sealed record LayerState(ILayer Layer, int Index, bool Visible, bool Locked, RootState[] Roots);
}
