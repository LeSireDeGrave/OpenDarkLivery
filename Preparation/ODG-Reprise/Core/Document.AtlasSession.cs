// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using OpenDarkLivery.Candidate.Core.Persistence;

namespace OpenDarkLivery.Candidate.Core;

public sealed partial class Document
{
    internal sealed record AtlasEditor(ILayer[] Layers, Guid ActiveLayer, ShapeBounds Bounds, WorkspaceGuide[] Guides,
        LiveryProject Livery, Dictionary<string, byte[]> Images, Dictionary<Guid, OdlOriginalImage> Objects,
        History.AtlasState History);

    internal AtlasEditor HoldAtlasEditor() => new(Layers.ToArray(), ActiveLayerId, PageBounds, Guides.ToArray(),
        Livery!, OdlOriginalImages, OdlOriginalImageObjects, ((History)History).CaptureAtlasState());

    internal static Document StageAtlasEditor(AtlasEditor state)
    {
        var stage = new Document();
        stage.Clear();
        foreach (var layer in state.Layers) stage.AddLayer(layer);
        foreach (var guide in state.Guides) stage.Guides.Add(guide);
        stage.ActiveLayerId = state.ActiveLayer;
        stage.PageBounds = state.Bounds;
        stage.Livery = state.Livery;
        stage.OdlOriginalImages = state.Images;
        stage.OdlOriginalImageObjects = state.Objects;
        return stage;
    }
}
