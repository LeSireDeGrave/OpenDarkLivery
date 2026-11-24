// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using OpenDarkLivery.Candidate.Core.Persistence;
using SkiaSharp;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Rendering.Skia;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Filters;
using UglyToad.PdfPig.Geometry;
using UglyToad.PdfPig.Graphics;
using UglyToad.PdfPig.Graphics.Colors;
using UglyToad.PdfPig.Graphics.Core;
using UglyToad.PdfPig.Graphics.Operations;
using UglyToad.PdfPig.Outline.Destinations;
using UglyToad.PdfPig.Parser;
using UglyToad.PdfPig.PdfFonts;
using UglyToad.PdfPig.Rendering.Skia.Helpers;
using UglyToad.PdfPig.Tokenization.Scanner;
using UglyToad.PdfPig.Tokens;
using UglyToad.PdfPig.XObjects;

namespace OpenDarkLivery.Candidate.Core;

internal sealed record PdfRasterPage(double Width, double Height, double UserUnit);

internal sealed class PdfRasterPageFactory : BasePageFactory<PdfRasterPage>
{
    public PdfRasterPageFactory(IPdfTokenScanner scanner, IResourceStore resources, ILookupFilterProvider filters,
        IPageContentParser parser, ParsingOptions options) : base(scanner, resources, filters, PdfDashPattern.CreateParser(options.MaxStackDepth), options) { }

    protected override PdfRasterPage ProcessPage(int number, DictionaryToken dictionary, NamedDestinations destinations,
        MediaBox mediaBox, CropBox cropBox, UserSpaceUnit units, PageRotationDegrees rotation,
        TransformationMatrix matrix, IReadOnlyList<IGraphicsStateOperation> operations)
    {
        var unit = dictionary.TryGet(NameToken.Create("UserUnit"), PdfScanner, out NumericToken? value) ? value.Data : 1;
        var width = rotation.Value % 180 == 0 ? cropBox.Bounds.Width : cropBox.Bounds.Height;
        var height = rotation.Value % 180 == 0 ? cropBox.Bounds.Height : cropBox.Bounds.Width;
        if (!double.IsFinite(unit) || unit <= 0 || !double.IsFinite(width * unit) || !double.IsFinite(height * unit) ||
            width <= 0 || height <= 0 || Math.Max(width, height) * unit * PdfImporter.MillimetersPerPoint > ProjectPersistenceLimits.MaxDocumentDimensionMm)
            throw new PdfImportException("Dimensions physiques de page PDF invalides ou excessives.", kind: double.IsFinite(unit) && unit > 0 && double.IsFinite(width * unit) && double.IsFinite(height * unit) && width > 0 && height > 0 ? ImportDiagnosticKind.Limit : ImportDiagnosticKind.Invalid);
        // The raster renderer also paints annotations: reject instead of importing an excluded feature silently.
        if (dictionary.TryGet(NameToken.Annots, PdfScanner, out ArrayToken? annotations) && annotations.Length > 0)
            throw new PdfImportException("Cette page contient des annotations ou formulaires, hors périmètre de l'import PDF B3.", kind: ImportDiagnosticKind.Unsupported);
        return new(width * unit, height * unit, unit);
    }
}
