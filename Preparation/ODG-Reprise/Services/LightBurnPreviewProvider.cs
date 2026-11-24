// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Threading;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

/// <summary>Read-only preview of the exact detached scene supported by LightBurn import V1.</summary>
public sealed class LightBurnPreviewProvider : IPreviewProvider
{
    internal const string UnavailableMessage = "Aperçu indisponible pour ce fichier";
    private readonly Func<string, CancellationToken, (IDocument Document, string Notes)> _import;
    public LightBurnPreviewProvider() => _import = Import;
    internal LightBurnPreviewProvider(Func<string, CancellationToken, IDocument> import) =>
        _import = (path, token) => (import(path, token), "");
    public string Id => "odg.lightburn";
    public string Version => "1-vector";
    public bool Supports(DocumentFormat format) => format == DocumentFormat.LightBurn;

    private static (IDocument Document, string Notes) Import(string path, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var importer = new LightBurnImporter();
        try
        {
            var document = importer.Import(path);
            token.ThrowIfCancellationRequested();
            var notes = string.Join("\n", importer.Warnings.Skip(2));
            // A thumbnail could hide dropped masks, missing text or external images.
            // Refuse even a partial detached scene rather than publish misleading ink.
            if (importer.HasSkippedGraphics) throw new NotSupportedException(notes);
            return (document, notes);
        }
        catch (LightBurnImportException e) when (importer.HasSkippedGraphics)
        { throw new NotSupportedException(e.Message, e); }
    }

    public PreviewResult Create(PreviewRequest request, DocumentFormat format, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var scene = _import(request.Path, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            var image = PreviewSceneRenderer.Render(scene.Document, request.Width, request.Height,
                cancellationToken, request.PixelsPerDip);
            return new(PreviewStatus.Ready, format, image,
                string.IsNullOrEmpty(scene.Notes) ? null : "Aperçu graphique LightBurn V1.\n" + scene.Notes);
        }
        catch (NotSupportedException e)
        { return PreviewResult.Failure(format, e); }
        catch (IOException e)
        { return PreviewResult.Failure(format, e); }
    }
}
