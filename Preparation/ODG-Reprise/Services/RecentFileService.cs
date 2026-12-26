// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace OpenDarkLivery.Candidate.Services;

public sealed record RecentProjectInfo(string Path,DateTimeOffset? Opened,bool Pinned);

/// <summary>Recent paths for successfully opened or saved documents.</summary>
public sealed class RecentFileService
{
    public const int MaximumCount = 10;
    private static StringComparer PathComparer => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private string[] _files = Array.Empty<string>();
    public IReadOnlyList<string> Files => Array.AsReadOnly(_files);
    public event Action? Changed;
    private readonly Dictionary<string,RecentProjectInfo> details=new(PathComparer);
    public RecentProjectInfo[] Details=>_files.Select(Info).ToArray();
    public RecentProjectInfo Info(string path)=>details.GetValueOrDefault(path)??new(path,null,false);
    public void TogglePin(string path)
    {
        if(!_files.Contains(path,PathComparer))return;
        var current=Info(path);
        details[path]=current with{Pinned=!current.Pinned};
        Set(_files,true);
    }

    public static string[] Normalize(IEnumerable<string>? paths,IEnumerable<RecentProjectInfo>? metadata=null)
    {
        var result = new List<string>();
        var pins=(metadata??[]).Where(x=>x is {Pinned:true}).Select(x=>x.Path).ToHashSet(PathComparer);
        int ordinary=0;
        foreach (var path in paths ?? Array.Empty<string>())
        {
            if (string.IsNullOrWhiteSpace(path)) continue;
            try
            {
                var full = Path.GetFullPath(path);
                if(result.Contains(full,PathComparer))continue;
                if(pins.Contains(full)||ordinary++<MaximumCount)result.Add(full);
                if(ordinary>=MaximumCount&&pins.Count==0)break;
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { }
        }
        return result.ToArray();
    }

    public void Load(IEnumerable<string>? paths,IEnumerable<RecentProjectInfo>? metadata=null)
    {
        details.Clear();
        foreach(var entry in metadata??[])
            if(entry!=null&&!string.IsNullOrWhiteSpace(entry.Path))details[entry.Path]=entry;
        Set(Normalize(paths,details.Values),true);
    }
    public void RecordUsed(string path,bool opened=true)
    {
        if(Normalize([path]).FirstOrDefault() is not {} full)return;
        if(opened)details[full]=Info(full) with{Opened=DateTimeOffset.UtcNow};
        Set(Normalize(new[]{full}.Concat(_files),details.Values),opened);
    }
    public void Remove(string path) => Set(_files.Where(p => !PathComparer.Equals(p, Path.GetFullPath(path))).ToArray());
    public void Clear() => Set(Array.Empty<string>());

    public string DisplayName(string path)
    {
        var name = Path.GetFileName(path);
        return _files.Count(p => PathComparer.Equals(Path.GetFileName(p), name)) > 1
            ? $"{name} — {Path.GetDirectoryName(path)}" : name;
    }

    private void Set(string[] paths,bool force=false)
    {
        if (!force&&_files.SequenceEqual(paths, StringComparer.Ordinal)) return;
        foreach(var key in details.Keys.Except(paths,PathComparer).ToArray())details.Remove(key);
        _files = paths;
        Changed?.Invoke();
    }
}
