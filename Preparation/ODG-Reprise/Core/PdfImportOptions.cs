// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using OpenDarkLivery.Candidate.Core.Persistence;

namespace OpenDarkLivery.Candidate.Core;

public enum PdfImportMode { Vector, Raster }

/// <summary>Per-import policy; documentary ODG limits remain authoritative.</summary>
public sealed record PdfImportLimits
{
    public long MaxFileBytes { get; init; } = ProjectPersistenceLimits.MaxFileSizeBytes;
    public int MaxPages { get; init; } = 1_000;
    public int MaxObjects { get; init; } = 100_000;
    public int MaxOperations { get; init; } = 500_000;
    public int MaxResourceDepth { get; init; } = 64;
    public long MaxDecodedBytes { get; init; } = 256L * 1024 * 1024;
    public int MaxImageBytes { get; init; } = ImagePixels.LegacyPixelBytes;

    internal void Validate()
    {
        if (MaxFileBytes <= 0 || MaxFileBytes > int.MaxValue || MaxPages <= 0 || MaxObjects <= 0 ||
            MaxOperations <= 0 || MaxResourceDepth <= 0 || MaxDecodedBytes <= 0 || MaxImageBytes <= 0 ||
            MaxImageBytes > ImagePixels.LegacyPixelBytes)
            throw new ArgumentOutOfRangeException(nameof(PdfImportLimits));
    }
}

public sealed record PdfImportOptions
{
    public int PageNumber { get; init; } = 1;
    public PdfImportMode Mode { get; init; } = PdfImportMode.Vector;
    public double Dpi { get; init; } = 150;
    public PdfImportLimits Limits { get; init; } = new();
    // Opt-in only. A caller must surface every warning before applying the result.
    public string? RasterSubstituteFontFamily { get; init; }
    public Action<string>? FontSubstitutionWarning { get; init; }
}

public sealed record PdfImportInfo(int PageCount);

public class PdfImportException : IOException, IImportDiagnosticFailure
{
    public ImportDiagnosticKind DiagnosticKind { get; }
    public PdfImportException(string message, Exception? inner = null, ImportDiagnosticKind kind = ImportDiagnosticKind.Invalid) : base(message, inner) { DiagnosticKind = kind; }
}

/// <summary>Only representational limits may offer rasterisation; corrupt files never do.</summary>
public sealed class PdfVectorNotSupportedException : PdfImportException
{
    public PdfVectorNotSupportedException(string detail) : base($"Import PDF vectoriel : {detail} Choisissez le mode rasterisé pour cette page.", kind: ImportDiagnosticKind.Unsupported) { }
}

internal sealed class PdfImportBudget(PdfImportLimits limits)
{
    private long _decoded;
    private int _operations;
    public PdfImportLimits Limits { get; } = limits;
    public void Decoded(long bytes)
    {
        if (bytes < 0 || bytes > Limits.MaxDecodedBytes - _decoded)
            throw new PdfImportException("Le PDF dépasse le budget de données décodées configuré. Aucun contenu ajouté.", kind: ImportDiagnosticKind.Limit);
        _decoded += bytes;
    }
    public void Operations(int count)
    {
        if (count > Limits.MaxOperations - _operations)
            throw new PdfImportException("Le PDF dépasse le nombre d'opérations configuré.", kind: ImportDiagnosticKind.Limit);
        _operations += count;
    }
    public long Image(int width, int height)
    {
        var bytes = checked((long)width * height * 4);
        if (width <= 0 || height <= 0 || bytes <= 0 || bytes > Limits.MaxImageBytes)
            throw new PdfImportException("Dimensions d'image PDF excessives. Réduisez la résolution du mode rasterisé.", kind: width <= 0 || height <= 0 || bytes <= 0 ? ImportDiagnosticKind.Invalid : ImportDiagnosticKind.Limit);
        return bytes;
    }
}
