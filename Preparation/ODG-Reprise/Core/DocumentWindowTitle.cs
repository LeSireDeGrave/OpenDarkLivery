// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;

namespace OpenDarkLivery.Candidate.Core;

public static class DocumentWindowTitle
{
    public static string Format(IDocument? document)
    {
        const string applicationName = "OpenDarkLivery";
        if (document == null)
            return applicationName;

        var name = document.Title;
        if (string.IsNullOrWhiteSpace(name) || name == Document.DefaultTitle)
            name = document.FilePath is { Length: > 0 } path ? Path.GetFileName(path) : Document.DefaultTitle;
        return $"{applicationName} — {name}{(document.IsModified ? "*" : "")}";
    }
}
