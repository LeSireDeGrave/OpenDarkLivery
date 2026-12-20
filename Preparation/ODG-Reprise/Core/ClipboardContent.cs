// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using OpenDarkLivery.Candidate.Core.Persistence;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>A bounded portable selection, using the existing native node contract.</summary>
internal static class ClipboardContent
{
    private static readonly JsonSerializerOptions Options = new()
    {
        MaxDepth = ProjectPersistenceLimits.MaxJsonDepth,
        Converters = { new JsonStringEnumConverter() }
    };
    internal const double PasteStepMm = 2;

    internal static byte[] Encode(IReadOnlyList<IShape> shapes)
    {
        var rasterBytes=shapes.SelectMany(GroupHierarchy.Leaves).OfType<ImageShape>().Where(s=>s.Link is null).Select(s=>s.Pixels)
            .GroupBy(p=>p.ContentKey).Aggregate(0L,(sum,g)=>checked(sum+RasterMemoryBudget.PixelBytes(g.First().Width,g.First().Height)));
        // Clipboard policy remains 50 MiB. Reject before copying/serializing an asset
        // admitted by the larger documentary import policy.
        if(rasterBytes>ImagePixels.LegacyPixelBytes)
            throw new InvalidDataException("Sélection trop volumineuse pour le presse-papiers.");
        using var reservation=rasterBytes>0?RasterMemoryBudget.Reserve(RasterMemoryBudget.SerializationPeak(rasterBytes)):null;
        var data = Data(shapes);
        PersistenceValidation.Validate(data, data.FormatVersion);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(data, Options);
        if (bytes.Length > ProjectPersistenceLimits.MaxFileSizeBytes)
            throw new InvalidDataException("Sélection trop volumineuse pour le presse-papiers.");
        return bytes;
    }

    private static DocumentData Data(IReadOnlyList<IShape> shapes)
    {
        var id = Guid.NewGuid();
        var mapper = new DocumentNodeMapper(sharedRaster:true);
        var nodes=shapes.Select(mapper.ToData).ToList();
        return new DocumentData
        {
            FormatVersion = shapes.SelectMany(GroupHierarchy.Nodes).Any(s=>s is DynamicArrayShape)?DocumentData.LinkedImageFormatVersion:shapes.SelectMany(GroupHierarchy.Leaves).OfType<ImageShape>().Any(i=>i.Link!=null||i.Sampling!=ImageSampling.Default)?DocumentData.LinkedImageFormatVersion:shapes.SelectMany(GroupHierarchy.Leaves).OfType<ImageShape>().Any(i=>i.Crop!=null||i.Adjustments!=ImageAdjustments.Neutral)
                ?DocumentData.ImageAdjustmentsFormatVersion:mapper.RasterAssets!.Count>0?DocumentData.SharedRasterFormatVersion:DocumentData.ComposedVectorMasterFormatVersion,
            RasterAssets = mapper.RasterAssets!.Count>0?mapper.RasterAssets:null,
            ActiveLayerId = id,
            Layers = new() { new OpenDarkLivery.Candidate.Core.Persistence.LayerData { Id = id, Name = "Clipboard", Nodes = nodes } }
        };
    }

    internal static IShape[] Decode(byte[] bytes, bool rejectLinkedImages = false, bool shareVerifiedPixels = false)
    {
        if (bytes.Length > ProjectPersistenceLimits.MaxFileSizeBytes)
            throw new InvalidDataException("Presse-papiers trop volumineux.");
        var data = JsonSerializer.Deserialize<DocumentData>(bytes, Options)
            ?? throw new InvalidDataException("Contenu ODG vide.");
        if (data.FormatVersion is not (DocumentData.ComposedVectorMasterFormatVersion or DocumentData.SharedRasterFormatVersion or DocumentData.ImageAdjustmentsFormatVersion or DocumentData.LinkedImageFormatVersion) || data.Layers is not { Count: 1 })
            throw new InvalidDataException("Version du presse-papiers ODG non prise en charge.");
        var assets=RasterAssetData.ReadTable(data, shareVerifiedPixels);
        PersistenceValidation.Validate(data, data.FormatVersion,assets);
        // External references must never be accepted, even in a syntactically valid payload.
        var nodes = data.Layers.Single().Nodes!;
        void Check(DocumentNodeData node)
        {
            if (rejectLinkedImages && node.Image?.Link != null)
                throw new InvalidDataException("Image liée refusée : incorporez l’image avant de l’ajouter à la bibliothèque.");
            if (node.Clone != null || node.Text?.PathBinding is { InternalPath: null })
                throw new InvalidDataException("Référence externe dans le presse-papiers ODG.");
            if (node.Group != null) foreach (var child in node.Group.Children) Check(child);
        }
        foreach (var node in nodes) Check(node);
        var mapper = new DocumentNodeMapper(){ReadRasterAssets=assets};
        return nodes.Select(mapper.FromData).Select(ObjectClipboard.DetachedCopy).ToArray();
    }

    internal static IShape[] Paste(IDocument document, IShape[] content, int occurrence,
        IReadOnlyList<IShape> previousSelection, Action<IReadOnlyList<IShape>> select, Point? center = null, string actionName = "Coller", Action<IShape[]>? prepare = null)
    {
        if (content.Length == 0) return Array.Empty<IShape>();
        var copies = content.Select(ObjectClipboard.DetachedCopy).ToArray();
        prepare?.Invoke(copies); // Optional UI metrics, on detached copies only, before placement.
        var bounds = center.HasValue ? AffineShear.Bounds(copies) : default;
        var delta = center is { } at
            ? DocumentAffine.Translation(at.X - bounds.CenterX, at.Y - bounds.CenterY)
            : DocumentAffine.Translation(PasteStepMm * occurrence, PasteStepMm * occurrence);
        return InsertPrepared(document, copies, delta, previousSelection, select, actionName);
    }

    internal static IShape[] InsertPrepared(IDocument document, IShape[] copies, DocumentAffine delta,
        IReadOnlyList<IShape> previousSelection, Action<IReadOnlyList<IShape>> select, string actionName)
    {
        if (copies.Length == 0) return Array.Empty<IShape>();
        var previousLayer=document.ActiveLayer;
        var create=!ActiveLayerNavigation.IsValidCreationDestination(document,previousLayer);
        var layer=create ? new Layer("Décoration") : previousLayer;
        foreach (var copy in copies) copy.DocumentTransform = delta * copy.DocumentTransform;
        // Validate the result before publishing any object or history entry.
        _ = Encode(copies);
        if (layer.Shapes.Count + copies.Length > ProjectPersistenceLimits.MaxShapesPerLayer ||
            document.Layers.SelectMany(l => l.Shapes).SelectMany(ObjectClipboard.Nodes).Count() +
            copies.SelectMany(ObjectClipboard.Nodes).Count() > ProjectPersistenceLimits.MaxTotalNodes)
            throw new InvalidDataException("Le collage dépasse la capacité du document.");
        var destination=document as Document;
        var beforeInks=destination?.GlobalColors;
        var afterInks=destination==null?null:LinkedInks.Import(destination,copies);
        var index = layer.Shapes.Count;
        document.History.Push(new UndoableAction(actionName,
            () => {
                if(destination!=null)destination.GlobalColors=beforeInks!;
                foreach (var copy in copies) layer.Shapes.Remove(copy);
                if(create){ document.RemoveLayer(layer); document.ActiveLayerId=previousLayer.Id; }
                select(previousSelection); document.NotifyModified();
            },
            () => {
                if(destination!=null)destination.GlobalColors=afterInks!;
                if(create){ document.AddLayer(layer); document.ActiveLayerId=layer.Id; }
                for (var i = 0; i < copies.Length; i++) layer.Shapes.Insert(Math.Min(index + i, layer.Shapes.Count), copies[i]);
                select(copies); document.NotifyModified();
            }));
        return copies;
    }
}
