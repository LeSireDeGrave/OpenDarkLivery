// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;

namespace OpenDarkLivery.Candidate.Core;

internal enum SvgDiagnosticKind { Invalid, Unsupported, Limit, Dependency, Cancelled, Internal }
internal readonly record struct SvgDiagnostic(SvgDiagnosticKind Kind, string Message);
internal sealed class SvgLimitException(string message) : NotSupportedException(message);

/// <summary>One classification/message across the SVG importer, preview and open router.</summary>
internal static class SvgImportDiagnostics
{
    internal static SvgDiagnostic Read(Exception error)
    {
        // Rewrapping in another route must retain the original diagnostic unchanged.
        if (error.Data[nameof(SvgDiagnostic)] is SvgDiagnostic recorded) return recorded;
        var source = error;
        while (source.InnerException != null && source is not (SvgLimitException or NotSupportedException))
        {
            source = source.InnerException;
            if (source.Data[nameof(SvgDiagnostic)] is SvgDiagnostic nested) return nested;
        }
        if (source is OperationCanceledException) throw source;
        var common = ImportDiagnostics.Read(source);
        if (common.Kind == ImportDiagnosticKind.Cancelled) throw new OperationCanceledException(null, source);
        if (source is ArgumentException or OverflowException or IndexOutOfRangeException)
            common = new(ImportDiagnosticKind.Invalid, source.Message);
        var kind = (SvgDiagnosticKind)common.Kind;
        if (kind is SvgDiagnosticKind.Dependency or SvgDiagnosticKind.Internal) return new(kind, common.Message!);
        var headline = kind switch
        {
            SvgDiagnosticKind.Limit => "Limite de sécurité ou de complexité SVG dépassée.",
            SvgDiagnosticKind.Unsupported => "Ce SVG utilise une fonction qu'ODG ne peut pas encore reproduire fidèlement.",
            _ => "Fichier SVG invalide ou endommagé."
        };
        var message = source.Message.StartsWith("Ce SVG utilise", StringComparison.Ordinal) ? source.Message : headline + "\n" + source.Message;
        return new(kind, message);
    }

    internal static InvalidDataException ForUser(Exception source)
    {
        var diagnostic = Read(source);
        var error = new InvalidDataException(diagnostic.Message, source);
        error.Data[nameof(SvgDiagnostic)] = diagnostic;
        return error;
    }
}
