// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Threading.Tasks;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Politique multiplateforme Save/Save As, indépendante du file picker UI.</summary>
public static class DocumentFileWorkflow
{
    public static async Task<bool> SaveAsync(
        IDocument document,
        bool saveAs,
        Func<string?, Task<string?>> requestPath)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(requestPath);
        var path = !saveAs && !string.IsNullOrWhiteSpace(document.FilePath)
            ? document.FilePath
            : await requestPath(document.FilePath);
        if (string.IsNullOrWhiteSpace(path)) return false;
        document.Save(path);
        return true;
    }
}
