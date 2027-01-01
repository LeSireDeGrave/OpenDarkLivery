// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.ViewModels;

public sealed partial class ObjectBrowserViewModel
{
    private TransformLinks? _lastTransformLinks;

    internal bool ToggleTransformLink(object row)
    {
        if (_document is not Document document) return false;
        var before = document.TransformationLinks;
        var after = row switch
        {
            ObjectBrowserShapeRowViewModel shape when shape.CanToggleTransformLink => before.ToggleObject(shape.Shape.Id),
            ObjectBrowserLayerRowViewModel layer when layer.CanToggleTransformLink => before.ToggleLayer(layer.Layer.Id),
            ObjectBrowserLayerGroup group when group.CanToggleTransformLink => before.ToggleFolder(group.Key),
            _ => before
        };
        if (ReferenceEquals(before, after)) return false;
        Apply(after);
        document.History.Record(new UndoableAction("Modifier la liaison de transformation", () => Apply(before), () => Apply(after)) { NotifiesDocument = true });
        return true;

        void Apply(TransformLinks links)
        {
            using var refresh = DeferRefresh();
            document.TransformationLinks = links;
            document.NotifyMetadataChanged();
        }
    }
}
