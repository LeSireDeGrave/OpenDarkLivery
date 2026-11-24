// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;

namespace OpenDarkLivery.Candidate;

// Isolation of host state only; no document, geometry or interaction implementation.
internal static class CandidatePaths
{
    private static string? _dataDirectory;
    internal static string DataDirectory => _dataDirectory ?? Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "candidate-state"));

    internal static void UseDataDirectory(string path)
    {
        if (!Path.IsPathFullyQualified(path))
            throw new ArgumentException("Le dossier des préférences doit être un chemin absolu.", nameof(path));
        _dataDirectory = Path.GetFullPath(path);
    }
}
