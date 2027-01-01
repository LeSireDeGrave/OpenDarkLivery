// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

public enum FileBrowserPurpose { Open, Import }
internal enum FileBrowserPlatform { Windows, Unix }
public sealed record FileBrowserEntry(string Path, string Name, bool IsDirectory,
    FileAttributes Attributes, long? Length = null, DateTime? ModifiedUtc = null)
{
    public string Type => IsDirectory ? "Dossier" : System.IO.Path.GetExtension(Name).TrimStart('.').ToUpperInvariant() switch
    {
        "" => "Fichier", "ODG" => "Projet ODG", "JPG" or "JPEG" or "PNG" or "BMP" or "WEBP" => "Image",
        var extension => extension
    };
    public string Size => Length is not { } bytes ? "" : bytes < 1024 ? $"{bytes} o"
        : bytes < 1024 * 1024 ? $"{bytes / 1024d:0.#} Ko" : $"{bytes / (1024d * 1024):0.#} Mo";
    public string Date => ModifiedUtc?.ToLocalTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.CurrentCulture) ?? "";
}
public sealed record FileBrowserFilter(string Name, IReadOnlyList<string> Extensions, bool AllFiles = false)
{
    public override string ToString() => Name;
}
public sealed record FileBrowserLocation(string Name, string Path);

/// <summary>Directory-only enumeration and display policy; never imports or mutates a document.</summary>
internal static class FileBrowserListing
{
    internal static FileBrowserPlatform Platform => OperatingSystem.IsWindows() ? FileBrowserPlatform.Windows : FileBrowserPlatform.Unix;
    internal static bool IsHidden(string name, FileAttributes attributes, FileBrowserPlatform platform) =>
        (attributes & FileAttributes.Hidden) != 0 || (platform == FileBrowserPlatform.Windows
            ? (attributes & FileAttributes.System) != 0 : name.StartsWith(".", StringComparison.Ordinal));

    internal static IReadOnlyList<FileBrowserFilter> Filters(FileBrowserPurpose purpose)
    {
        var imports = ImportExportService.CreateDefault().GetSupportedImportFormats();
        var supported = purpose == FileBrowserPurpose.Open ? imports.Concat(new[] { ".odg" }).ToArray() : imports;
        var filters = new List<FileBrowserFilter>
        {
            new("Tous les formats compatibles", supported), new("Tous les fichiers", Array.Empty<string>(), true)
        };
        void Add(string name, params string[] extensions)
        {
            var available = extensions.Where(e => supported.Contains(e, StringComparer.OrdinalIgnoreCase)).ToArray();
            if (available.Length > 0) filters.Add(new(name, available));
        }
        Add("Projet ODG", ".odg"); Add("SVG", ".svg"); Add("PDF", ".pdf"); Add("Illustrator — dessins compatibles (*.ai)", ".ai");
        Add("DXF", ".dxf"); Add("CDR", ".cdr"); Add("Images", ".png", ".jpg", ".jpeg", ".bmp", ".webp", ".dds");
        Add("Projets LightBurn (*.lbrn;*.lbrn2)", ".lbrn", ".lbrn2");
        return filters;
    }

    internal static (string Path, FileBrowserEntry[] Entries, bool Truncated) Read(string path, CancellationToken token)
    {
        var directory = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(path)); var entries = new List<FileBrowserEntry>(); var count = 0;
        foreach (var item in new DirectoryInfo(directory).EnumerateFileSystemInfos())
        {
            token.ThrowIfCancellationRequested(); if (++count > 50_000) break;
            try
            {
                var attributes = item.Attributes; var isDirectory = (attributes & FileAttributes.Directory) != 0;
                entries.Add(new(item.FullName, item.Name, isDirectory, attributes,
                    item is FileInfo file ? file.Length : null, item.LastWriteTimeUtc));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* An inaccessible entry must not block its siblings. */ }
        }
        return (directory, entries.ToArray(), count > 50_000);
    }

    internal static FileBrowserEntry[] Visible(IEnumerable<FileBrowserEntry> entries, FileBrowserFilter filter,
        string? search, bool showHidden, int sort, FileBrowserPlatform? platform = null)
    {
        var query = entries.Where(e => (showHidden || !IsHidden(e.Name, e.Attributes, platform ?? Platform)) &&
            (string.IsNullOrEmpty(search) || e.Name.Contains(search, StringComparison.OrdinalIgnoreCase)) &&
            (e.IsDirectory || filter.AllFiles || filter.Extensions.Contains(System.IO.Path.GetExtension(e.Name), StringComparer.OrdinalIgnoreCase)));
        var ordered = query.OrderBy(e => !e.IsDirectory);
        return (sort switch
        {
            1 => ordered.ThenByDescending(e => e.ModifiedUtc),
            2 => ordered.ThenBy(e => e.Type, StringComparer.CurrentCultureIgnoreCase),
            _ => ordered
        }).ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    internal static IReadOnlyList<FileBrowserLocation> QuickAccess()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var locations = new[]
        {
            new FileBrowserLocation("Dossier personnel", home),
            new FileBrowserLocation("Bureau", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)),
            new FileBrowserLocation("Documents", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)),
            new FileBrowserLocation("Téléchargements", string.IsNullOrWhiteSpace(home) ? "" : System.IO.Path.Combine(home, "Downloads"))
        };
        return locations.Where(l => !string.IsNullOrWhiteSpace(l.Path) && Directory.Exists(l.Path))
            .DistinctBy(l => l.Path).ToArray();
    }

    internal static IReadOnlyList<FileBrowserLocation> Breadcrumbs(string path)
    {
        var result = new List<FileBrowserLocation>();
        for (var directory = new DirectoryInfo(System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(path))); directory != null; directory = directory.Parent)
            result.Add(new(directory.Name.Length == 0 ? directory.FullName : directory.Name, directory.FullName));
        result.Reverse(); return result;
    }
}
