// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using OpenDarkLivery.Candidate.Services;
using UglyToad.PdfPig;

namespace OpenDarkLivery.Candidate.Core;

public sealed class PdfExporter : IExporter
{
    public const double PointsPerMillimeter=72/25.4;
    public string FormatName=>"PDF";
    public string[] SupportedExtensions=>new[]{".pdf"};
    public bool CanExport(string path)=>string.Equals(Path.GetExtension(path),".pdf",StringComparison.OrdinalIgnoreCase);
    public void Export(IDocument document,string path)=>Export(document,path,new());
    public void Export(IDocument document,string path,PdfExportOptions options)
    {
        using var scene=PdfExportScene.Capture(document,options);
        scene.Write(path);
    }

    internal static void Validate(byte[] bytes,ShapeBounds bounds)
    {
        using var pdf=PdfDocument.Open(bytes,new ParsingOptions { UseLenientParsing=false });
        var page=pdf.GetPage(1);
        if(pdf.NumberOfPages!=1 || Math.Abs(page.Width/PointsPerMillimeter-bounds.Width)>1e-7 ||
            Math.Abs(page.Height/PointsPerMillimeter-bounds.Height)>1e-7)
            throw new IOException("Dimensions du PDF exporté non conformes.");
    }
}
