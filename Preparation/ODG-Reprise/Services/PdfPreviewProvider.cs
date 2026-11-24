// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Text;
using System.Threading;
using OpenDarkLivery.Candidate.Core;
using SkiaSharp;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Rendering.Skia;

namespace OpenDarkLivery.Candidate.Services;

/// <summary>First-page adapter for the existing bounded PDF raster engine.</summary>
public sealed class PdfPreviewProvider : IPreviewProvider
{
    public string Id => "pdf";
    public string Version => "1";
    public bool Supports(DocumentFormat format) => PdfImporter.Supports(format);

    public PreviewResult Create(PreviewRequest request, DocumentFormat format, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        try
        {
            var limits = new PdfImportLimits { MaxFileBytes=32*1024*1024 };
            using var input = File.OpenRead(request.Path);
            if(input.Length==0 || input.Length>limits.MaxFileBytes)
                throw new PdfImportException("Taille du PDF excessive ou vide.", kind: input.Length == 0 ? ImportDiagnosticKind.Invalid : ImportDiagnosticKind.Limit);
            var bytes = new byte[checked((int)input.Length)]; input.ReadExactly(bytes);
            token.ThrowIfCancellationRequested();
            if(!Encoding.ASCII.GetString(bytes,Math.Max(0,bytes.Length-1024),Math.Min(1024,bytes.Length)).TrimEnd().EndsWith("%%EOF",StringComparison.Ordinal))
                throw new PdfImportException("PDF tronqué : fin de fichier absente.");
            var parsing = new PdfParsingOptions(new PdfImportOptions { Mode=PdfImportMode.Raster, Limits=limits });
            parsing.Budget.Decoded(bytes.Length);
            using var pdf = PdfDocument.Open(bytes,parsing);
            if(pdf.NumberOfPages is < 1 || pdf.NumberOfPages>limits.MaxPages || pdf.Structure.CrossReferenceTable.ObjectOffsets.Count>limits.MaxObjects)
                throw new PdfImportException("Nombre de pages ou d’objets PDF excessif.", kind: pdf.NumberOfPages < 1 ? ImportDiagnosticKind.Invalid : ImportDiagnosticKind.Limit);
            pdf.AddPageFactory<PdfRasterPage,PdfRasterPageFactory>();
            var page = pdf.GetPage<PdfRasterPage>(1);
            var scale = Math.Min(request.Width/page.Width,request.Height/page.Height);
            var width = Math.Clamp((int)Math.Ceiling(page.Width*scale),1,request.Width);
            var height = Math.Clamp((int)Math.Ceiling(page.Height*scale),1,request.Height);
            parsing.Budget.Decoded(parsing.Budget.Image(width,height));
            token.ThrowIfCancellationRequested();
            pdf.AddSkiaPageFactory(); using var picture=pdf.GetPageAsSKPicture(1);
            token.ThrowIfCancellationRequested();
            using var bitmap=new SKBitmap(width,height,SKColorType.Rgba8888,SKAlphaType.Premul);
            using(var canvas=new SKCanvas(bitmap))
            {
                canvas.Clear(SKColors.Transparent);
                canvas.Scale((float)(scale*page.UserUnit)); canvas.DrawPicture(picture);
            }
            token.ThrowIfCancellationRequested();
            return new(PreviewStatus.Ready,format,PreviewSceneRenderer.Encode(bitmap),
                pdf.NumberOfPages>1 ? $"Première page — 1 / {pdf.NumberOfPages}" : null);
        }
        catch(OperationCanceledException) { throw; }
        catch(Exception ex) when(ex is not OutOfMemoryException)
        { return PreviewResult.Failure(format, ex); }
    }
}
