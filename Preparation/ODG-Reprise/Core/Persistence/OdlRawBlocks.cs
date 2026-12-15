// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.CompilerServices;

namespace OpenDarkLivery.Candidate.Core.Persistence;

// Hold immutable pixels only, never shapes or the live document. On input,
// decompress ZIP members directly into the final contiguous pixel buffer.
internal sealed class OdlRawBlocks
{
    private static readonly ConditionalWeakTable<ImagePixels, string[]> Names = new();
    private readonly Dictionary<string, ImagePixels> _sources = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ImagePixels> _compressed = new(StringComparer.Ordinal);
    internal void RememberCompressed(ImagePixels pixels) => _compressed.Add(pixels.ContentKey, pixels);
    internal ImagePixels? Compressed(string key) => _compressed.GetValueOrDefault(key);
    private readonly Dictionary<string, (ImagePixels Pixels, int Offset, int Size)> _blocks = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ZipArchiveEntry>? _entries;

    internal OdlRawBlocks() { }
    internal OdlRawBlocks(IEnumerable<ZipArchiveEntry> entries) =>
        _entries = entries.ToDictionary(e => e.FullName, StringComparer.Ordinal);
    internal bool FromArchive => _entries != null;
    internal int Count => _entries?.Count ?? _blocks.Count;
    internal bool Has(string path) => _entries?.ContainsKey(path) ?? _blocks.ContainsKey(path);

    internal static string[] Paths(ImagePixels pixels) => Names.GetValue(pixels, static p =>
    {
        var names = new List<string>();
        var data = p.Rgba;
        while (!data.IsEmpty)
        {
            int length = Math.Min(data.Length, OdlArchive.MaxAssetBytes);
            names.Add("assets/" + OdlArchive.Hash(data[..length]) + ".rgba");
            data = data[length..];
        }
        return names.ToArray();
    });

    internal string[] Add(ImagePixels pixels)
    {
        _sources.Add(pixels.ContentKey, pixels);
        var names = Paths(pixels);
        int offset = 0;
        foreach (var name in names)
        {
            int size = Math.Min(pixels.Rgba.Length - offset, OdlArchive.MaxAssetBytes);
            _blocks.TryAdd(name, (pixels, offset, size));
            offset += size;
        }
        return names;
    }

    internal void Write(ZipArchive zip)
    {
        foreach (var (path, block) in _blocks.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            using var output = zip.CreateEntry(path, CompressionLevel.Optimal).Open();
            output.Write(block.Pixels.Rgba.Slice(block.Offset, block.Size));
        }
    }

    // Validate the actual on-disk bytes before reusing a frozen image. Never
    // trust a ZIP name or an image id alone, even for our own temporary file.
    internal void Verify(IEnumerable<ZipArchiveEntry> entries)
    {
        var buffer = new byte[81920];
        int count = 0;
        foreach (var entry in entries)
        {
            OdlArchive.Require(_blocks.TryGetValue(entry.FullName, out var block) && entry.Length == block.Size,
                "Bloc RGBA absent ou de taille incorrecte.");
            var expected = block.Pixels.Rgba.Slice(block.Offset, block.Size);
            OdlArchive.Require(OdlArchive.Hash(expected) == Path.GetFileNameWithoutExtension(entry.FullName),
                "Pixels modifiés pendant la sauvegarde.");
            using var input = entry.Open();
            while (!expected.IsEmpty)
            {
                var span = buffer.AsSpan(0, Math.Min(expected.Length, buffer.Length));
                OdlArchive.Require(input.ReadAtLeast(span, span.Length, false) == span.Length &&
                    span.SequenceEqual(expected[..span.Length]), "Échec de vérification du bloc RGBA.");
                expected = expected[span.Length..];
            }
            OdlArchive.Require(input.ReadByte() == -1, "Bloc RGBA trop long.");
            count++;
        }
        OdlArchive.Require(count == Count, "Bloc RGBA manquant.");
    }

    internal ImagePixels Resolve(OdlRaster raster, HashSet<string> used)
    {
        OdlArchive.Require(raster.Originals is { Length: 0 } && raster.Parts != null, "Références RGBA invalides.");
        var paths = new[] { raster.Path }.Concat(raster.Parts).ToArray();
        used.UnionWith(paths);
        if (_entries == null)
        {
            var source = _sources[raster.Id];
            OdlArchive.Require(Paths(source).SequenceEqual(paths), "Blocs RGBA modifiés.");
            return source;
        }
        int size = checked(raster.Width * raster.Height * 4);
        OdlArchive.Require(paths.Sum(path => _entries[path].Length) == size, "Longueur RGBA incorrecte.");
        var bytes = GC.AllocateUninitializedArray<byte>(size);
        int offset = 0;
        foreach (var path in paths)
        {
            var entry = _entries[path];
            var block = bytes.AsSpan(offset, checked((int)entry.Length));
            using var input = entry.Open();
            OdlArchive.Require(!block.IsEmpty && input.ReadAtLeast(block, block.Length, false) == block.Length &&
                input.ReadByte() == -1 && Path.GetFileNameWithoutExtension(path) == OdlArchive.Hash(block),
                "Bloc RGBA tronqué ou altéré.");
            offset += block.Length;
        }
        return ImagePixels.TakeRgba(raster.Width, raster.Height, bytes, raster.DpiX, raster.DpiY,
            raster.OriginX, raster.OriginY, raster.Orientation);
    }
}
