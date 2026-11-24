// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;

namespace OpenDarkLivery.Candidate.Core;

public static class DocumentWindowTitle
{
    public static string Format(IDocument document)
    {
        var name = document.FilePath is { Length: > 0 } path
            ? Path.GetFileName(path)
            : document.Title;
        return $"OpenDarkLivery — candidate ODG - {name}{(document.IsModified ? "*" : "")}";
    }
}
