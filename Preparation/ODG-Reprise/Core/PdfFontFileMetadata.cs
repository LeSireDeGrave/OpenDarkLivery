// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers;
using System.Buffers.Binary;
using System.IO;

namespace OpenDarkLivery.Candidate.Core;

// Reads only an sfnt directory and its name table; it does not select a face or
// parse a font program. TTC table offsets are absolute within the collection.
internal static class PdfFontFileMetadata
{
    internal static bool TryRead(string file, int collectionFace,
        out PdfPostscriptMetadata metadata, out long nameBytes)
    {
        using var input = new FileStream(file, new FileStreamOptions {
            Mode = FileMode.Open, Access = FileAccess.Read,
            Share = FileShare.ReadWrite | FileShare.Delete, BufferSize = 0,
            Options = FileOptions.RandomAccess
        });
        metadata = new(Array.Empty<string>(), true);
        nameBytes = 0;
        Span<byte> header = stackalloc byte[12];
        input.ReadExactly(header);
        uint signature = BinaryPrimitives.ReadUInt32BigEndian(header);
        if (signature == 0x74746366) // ttcf
        {
            uint count = BinaryPrimitives.ReadUInt32BigEndian(header[8..]);
            if ((uint)collectionFace >= count) throw new InvalidDataException("Invalid TTC face index");
            input.Position = 12L + collectionFace * 4L;
            input.ReadExactly(header[..4]);
            input.Position = BinaryPrimitives.ReadUInt32BigEndian(header);
            input.ReadExactly(header);
            signature = BinaryPrimitives.ReadUInt32BigEndian(header);
        }
        else if (collectionFace != 0) throw new InvalidDataException("Face index on a non-collection font");
        if (signature is not (0x00010000 or 0x74727565 or 0x4f54544f or 0x74797031)) return false;
        int countTables = BinaryPrimitives.ReadUInt16BigEndian(header[4..]);
        int size = countTables * 16;
        byte[] rented = ArrayPool<byte>.Shared.Rent(size);
        try
        {
            var directory = rented.AsSpan(0, size);
            input.ReadExactly(directory);
            uint offset = 0, length = 0;
            bool cmap = false, maxp = false;
            for (int i = 0; i < countTables; i++)
            {
                var record = directory.Slice(i * 16, 16);
                uint tag = BinaryPrimitives.ReadUInt32BigEndian(record);
                if (tag == 0x636d6170) cmap = true;
                if (tag == 0x6d617870) maxp = true;
                if (tag != 0x6e616d65) continue;
                offset = BinaryPrimitives.ReadUInt32BigEndian(record[8..]);
                length = BinaryPrimitives.ReadUInt32BigEndian(record[12..]);
            }
            if (length == 0)
            {
                metadata = new(Array.Empty<string>(), cmap && maxp);
                return true;
            }
            // Oversized/inconsistent metadata is uncertainty, never evidence
            // against a font. The caller then retains the existing backend.
            if (length > 16 * 1024 * 1024 || (long)offset + length > input.Length)
                throw new InvalidDataException("Invalid name table bounds");
            input.Position = offset;
            var table = new byte[(int)length];
            input.ReadExactly(table);
            nameBytes = length;
            metadata = PdfPostscriptMetadata.Read(table);
            return true;
        }
        finally { ArrayPool<byte>.Shared.Return(rented); }
    }
}
