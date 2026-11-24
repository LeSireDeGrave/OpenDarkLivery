// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace OpenDarkLivery.Candidate.Services;

/// <summary>Recent paths for successfully opened or saved documents.</summary>
public sealed class RecentFileService
{
    public const int MaximumCount = 10;
    private static StringComparer PathComparer => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private string[] _files = Array.Empty<string>();
    public IReadOnlyList<string> Files => Array.AsReadOnly(_files);
    public event Action? Changed;

    public static string[] Normalize(IEnumerable<string>? paths)
    {
        var result = new List<string>();
        foreach (var path in paths ?? Array.Empty<string>())
        {
            if (string.IsNullOrWhiteSpace(path)) continue;
            try
            {
                var full = Path.GetFullPath(path);
                if (!result.Contains(full, PathComparer)) result.Add(full);
                if (result.Count == MaximumCount) break;
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { }
        }
        return result.ToArray();
    }

    public void Load(IEnumerable<string>? paths) => Set(Normalize(paths));
    public void RecordUsed(string path) => Set(Normalize(new[] { path }.Concat(_files)));
    public void Remove(string path) => Set(_files.Where(p => !PathComparer.Equals(p, Path.GetFullPath(path))).ToArray());
    public void Clear() => Set(Array.Empty<string>());

    public string DisplayName(string path)
    {
        var name = Path.GetFileName(path);
        return _files.Count(p => PathComparer.Equals(Path.GetFileName(p), name)) > 1
            ? $"{name} — {Path.GetDirectoryName(path)}" : name;
    }

    private void Set(string[] paths)
    {
        if (_files.SequenceEqual(paths, StringComparer.Ordinal)) return;
        _files = paths;
        Changed?.Invoke();
    }
}
