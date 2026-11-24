// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Xml;

namespace OpenDarkLivery.Candidate.Core;

public enum ImportDiagnosticKind { Invalid, Unsupported, Limit, Dependency, Cancelled, Internal }
public readonly record struct ImportDiagnostic(ImportDiagnosticKind Kind, string? Message);

/// <summary>Cause recorded where a reader refuses input, retained by every route.</summary>
public interface IImportDiagnosticFailure
{
    ImportDiagnosticKind DiagnosticKind { get; }
}

public static class ImportDiagnostics
{
    public static ImportDiagnostic Read(Exception error)
    {
        // Cancellation and unavailable native libraries survive reader wrappers.
        for (var source = error; source != null; source = source.InnerException)
        {
            if (source is OperationCanceledException) return new(ImportDiagnosticKind.Cancelled, null);
            if (source is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
                return new(ImportDiagnosticKind.Dependency, "Une bibliothèque ou un codec nécessaire est indisponible. Réinstallez le composant fourni avec ODG.");
        }
        if (error.Data[nameof(ImportDiagnostic)] is ImportDiagnostic recorded) return recorded;
        if (error.Data[nameof(SvgDiagnostic)] is SvgDiagnostic svg)
            return new((ImportDiagnosticKind)svg.Kind, svg.Message);
        if (error is IImportDiagnosticFailure failure) return Present(failure.DiagnosticKind, error.Message);
        if (error is RasterImportException raster)
            return Present((ImportDiagnosticKind)raster.Kind, raster.Message);
        if (error is UglyToad.PdfPig.Exceptions.PdfDocumentEncryptedException)
            return Present(ImportDiagnosticKind.Unsupported, "PDF chiffré : cette protection n’est pas prise en charge.");
        if (error is SvgLimitException) return Present(ImportDiagnosticKind.Limit, error.Message);
        if (error is NotSupportedException) return Present(ImportDiagnosticKind.Unsupported, error.Message);
        for (var inner = error.InnerException; inner != null; inner = inner.InnerException)
            if (inner.Data[nameof(ImportDiagnostic)] is ImportDiagnostic || inner.Data[nameof(SvgDiagnostic)] is SvgDiagnostic ||
                inner is IImportDiagnosticFailure or RasterImportException or SvgLimitException)
                return Read(inner);
        if (error is UglyToad.PdfPig.Core.PdfDocumentStackDepthException)
            return Present(ImportDiagnosticKind.Limit, "Ressources PDF trop imbriquées.");
        if (error is InvalidDataException or EndOfStreamException or XmlException or FormatException or
            UglyToad.PdfPig.Core.PdfDocumentFormatException)
            return Present(ImportDiagnosticKind.Invalid, error.Message);
        if (error is System.Text.RegularExpressions.RegexMatchTimeoutException or TimeoutException)
            return Present(ImportDiagnosticKind.Limit, "Délai de lecture dépassé.");
        if (error.InnerException != null) return Read(error.InnerException);
        return Present(ImportDiagnosticKind.Internal, null);
    }

    private static ImportDiagnostic Present(ImportDiagnosticKind kind, string? detail) => new(kind, kind switch
    {
        ImportDiagnosticKind.Cancelled => null,
        ImportDiagnosticKind.Internal => "Erreur interne inattendue lors de la lecture du fichier. Aucun contenu ajouté.",
        ImportDiagnosticKind.Limit when detail?.StartsWith("Limite de sécurité", StringComparison.Ordinal) != true =>
            "Limite de sécurité ou de complexité dépassée.\n" + detail,
        _ => detail
    });

    internal static T WithKind<T>(T error, ImportDiagnosticKind kind) where T : Exception
    {
        error.Data[nameof(ImportDiagnostic)] = Present(kind, error.Message);
        return error;
    }

    public static Exception ForUser(Exception error) => Exception(Read(error), error);

    public static Exception Exception(ImportDiagnostic diagnostic, Exception? inner = null)
    {
        if (diagnostic.Kind == ImportDiagnosticKind.Cancelled) return new OperationCanceledException(null, inner);
        Exception error = diagnostic.Kind == ImportDiagnosticKind.Unsupported
            ? new NotSupportedException(diagnostic.Message, inner) : new InvalidDataException(diagnostic.Message, inner);
        error.Data[nameof(ImportDiagnostic)] = diagnostic;
        return error;
    }
}
