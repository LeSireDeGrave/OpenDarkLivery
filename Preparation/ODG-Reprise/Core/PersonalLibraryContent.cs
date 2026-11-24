// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using OpenDarkLivery.Candidate.Services;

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
        var shapes = ClipboardContent.Decode(bytes, rejectLinkedImages: true); Validate(shapes); return shapes;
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
        => ClipboardContent.Paste(target, content, 0, previous.ToArray(), select, center, "Insérer depuis la bibliothèque", prepare);
}
