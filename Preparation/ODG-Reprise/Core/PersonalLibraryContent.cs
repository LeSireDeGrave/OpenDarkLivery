// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Core.Persistence;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Adapter for the existing portable native selection contract; no library-specific geometry.</summary>
internal static class PersonalLibraryContent
{
    internal static IShape[] Capture(IDocument document, IEnumerable<IShape> selection)
    {
        using var timing = InteractionPerformance.Measure("Library.Capture");
        var detached = ObjectClipboard.Capture(document, selection);
        Validate(detached);
        return detached;
    }
    internal static void Validate(IShape[] shapes)
    {
        if (shapes.Length == 0) throw new InvalidDataException("Sélectionnez au moins un objet à ajouter à la bibliothèque.");
        if (shapes.SelectMany(ObjectClipboard.Nodes).OfType<ImageShape>().Any(i => i.Link != null))
            throw new InvalidDataException("Cette création contient une image liée. Incorporez-la avec les propriétés de l’image avant de l’ajouter : la bibliothèque doit rester autonome.");
    }
    internal static IShape[] Decode(byte[] bytes)
    {
        if(bytes.AsSpan().StartsWith("PK\x03\x04"u8))
        {
            using var stream=new MemoryStream(bytes,false);
            var doc=OdlArchive.Read(stream,allowAtlases:false).Document;
            if(doc.Livery!=null || doc.Layers.Count!=1)throw new InvalidDataException("La bibliothèque attend un seul calque graphique.");
            var objects=doc.ActiveLayer.Shapes.ToArray();
            Validate(objects);
            return objects;
        }
        var shapes = ClipboardContent.Decode(bytes, rejectLinkedImages: true, shareVerifiedPixels: true); Validate(shapes); return shapes;
    }
    internal static byte[] Encode(IShape[] shapes)
    {
        if(!shapes.SelectMany(ObjectClipboard.Nodes).OfType<ImageShape>().Any(i=>i.DdsOriginal!=null))
            return ClipboardContent.Encode(shapes);
        var doc=new Document();
        foreach(var shape in shapes)doc.ActiveLayer.Shapes.Add(shape.Clone());
        doc.GlobalColors=LinkedInks.Import(doc,doc.ActiveLayer.Shapes.ToArray());
        using var buffer=new MemoryStream();
        OdlArchive.Write(buffer,OdlGraphMapper.CaptureForSave(doc));
        return buffer.ToArray();
    }
    internal static byte[] Thumbnail(IShape[] shapes, CancellationToken token)
    {
        using var timing = InteractionPerformance.Measure("Library.Thumbnail");
        var document = new Document();
        // The caller owns a detached snapshot. The existing renderer reads it
        // and detaches text/expanded geometry itself where rendering needs it.
        foreach (var shape in shapes) document.ActiveLayer.Shapes.Add(shape);
        using var png = PreviewSceneRenderer.Render(document, 192, 160, token).OpenRead();
        using var output = new MemoryStream(); png.CopyTo(output); return output.ToArray();
    }
    internal static IReadOnlyList<IShape> Insert(IDocument target, IShape[] content, Point center,
        IReadOnlyList<IShape> previous, Action<IReadOnlyList<IShape>> select, Action<IShape[]>? prepare = null)
    {
        var placement = PreparePlacement(content, prepare);
        return placement.Insert(target, placement.TranslationTo(center), previous, select);
    }

    internal static Placement PreparePlacement(IShape[] content, Action<IShape[]>? prepare)
    {
        var shapes = content.Select(ObjectClipboard.DetachedCopy).ToArray();
        Validate(shapes);
        prepare?.Invoke(shapes);
        // Use the visible composition as the anchor. Hidden children remain editable.
        var visible = shapes.SelectMany(shape => GroupHierarchy.VisibleLeaves(shape)).ToArray();
        var bounds = AffineShear.Bounds(visible.Length == 0 ? shapes : visible);
        return new Placement(shapes, new Point(bounds.CenterX, bounds.CenterY));
    }

    internal sealed record Placement(IShape[] Shapes, Point Anchor)
    {
        internal DocumentAffine TranslationTo(Point center) =>
            DocumentAffine.Translation(center.X - Anchor.X, center.Y - Anchor.Y);

        internal IShape[] Insert(IDocument target, DocumentAffine translation, IReadOnlyList<IShape> previous,
            Action<IReadOnlyList<IShape>> select) =>
            ClipboardContent.InsertPrepared(target, Shapes, translation, previous, select, "Insérer depuis la bibliothèque");
    }
}
