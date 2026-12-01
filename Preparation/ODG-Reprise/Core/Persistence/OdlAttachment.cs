// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core.Persistence;

internal sealed class OdlAttachment
{
    private readonly Dictionary<string, byte[]> _blocks = new(StringComparer.Ordinal);
    internal string[] Paths { get; }
    internal byte[] Bytes { get; }

    internal OdlAttachment(byte[] bytes)
    {
        OdlArchive.Require(bytes.Length > 0, "Ressource ODL incorporée vide.");
        Bytes = bytes;
        var paths = new List<string>();
        for (long offset = 0; offset < bytes.Length; offset += OdlArchive.MaxAssetBytes)
        {
            var block = bytes.AsSpan((int)offset, (int)Math.Min(bytes.Length - offset, OdlArchive.MaxAssetBytes));
            var path = "assets/" + OdlArchive.Hash(block) + ".odx";
            if (!_blocks.ContainsKey(path)) _blocks.Add(path, offset == 0 && block.Length == bytes.Length ? bytes : block.ToArray());
            paths.Add(path);
        }
        Paths = paths.ToArray();
    }

    private OdlAttachment(byte[] bytes, string[] paths, Dictionary<string, byte[]> blocks)
    { Bytes = bytes; Paths = paths; _blocks = blocks; }

    internal string[] Capture(Dictionary<string, byte[]>? blobs)
    {
        if (blobs != null)
            foreach (var (path, bytes) in _blocks) blobs.TryAdd(path, bytes);
        return Paths;
    }

    internal static OdlAttachment? Restore(string[]? paths, Dictionary<string, byte[]> blobs, HashSet<string> used)
    {
        if (paths == null) return null;
        OdlArchive.Require(paths.Length >= 1 && paths.All(path =>
            path != null && path.EndsWith(".odx", StringComparison.Ordinal) && blobs.ContainsKey(path)),
            "Ressource ODL incorporée absente.");
        var size = paths.Sum(path => (long)blobs[path].Length);
        OdlArchive.Require(size <= Array.MaxLength && paths.SkipLast(1).All(path => blobs[path].Length == OdlArchive.MaxAssetBytes),
            "La ressource incorporée dépasse la capacité du tampon ou ses blocs sont incohérents.");
        using var memory = RasterMemoryBudget.Reserve(paths.Length == 1 ? 0 : size);
        var bytes = paths.Length == 1 ? blobs[paths[0]] : new byte[(int)size];
        var blocks = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var offset = 0;
        foreach (var path in paths)
        {
            var block = blobs[path];
            if (paths.Length > 1) block.CopyTo(bytes, offset);
            offset += block.Length;
            used.Add(path);
            blocks.TryAdd(path, block);
        }
        return new(bytes, paths, blocks);
    }
}
