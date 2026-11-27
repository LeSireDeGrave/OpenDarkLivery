// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace OpenDarkLivery.Candidate.Core;

internal sealed class CompressedRgba
{
    private const int BlockSize = 15 * 1024 * 1024;
    internal IReadOnlyList<byte[]> Blocks { get; }
    internal CompressedRgba(byte[][] blocks) => Blocks = blocks;

    internal static CompressedRgba Encode(ReadOnlySpan<byte> rgba)
    {
        var blocks = new byte[(rgba.Length + BlockSize - 1) / BlockSize][];
        for (var i = 0; i < blocks.Length; i++)
        {
            var start = i * BlockSize;
            using var buffer = new MemoryStream();
            using (var zip = new ZLibStream(buffer, CompressionLevel.Fastest, leaveOpen: true))
                zip.Write(rgba.Slice(start, Math.Min(BlockSize, rgba.Length - start)));
            blocks[i] = buffer.ToArray();
        }
        return new(blocks);
    }

    internal byte[] Decode(int length)
    {
        if (Blocks.Count != (length + BlockSize - 1) / BlockSize)
            throw new InvalidDataException("Nombre de blocs RGBA incohérent.");
        var rgba = new byte[length];
        for (var i = 0; i < Blocks.Count; i++)
        {
            var start = i * BlockSize;
            using var compressed = new MemoryStream(Blocks[i], writable: false);
            using var inflater = new ZLibStream(compressed, CompressionMode.Decompress);
            inflater.ReadExactly(rgba.AsSpan(start, Math.Min(BlockSize, length - start)));
            if (inflater.ReadByte() != -1) throw new InvalidDataException("Bloc RGBA plus grand que déclaré.");
        }
        return rgba;
    }
}
