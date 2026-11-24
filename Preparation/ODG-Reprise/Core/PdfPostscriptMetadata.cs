// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Text;

namespace OpenDarkLivery.Candidate.Core;

internal sealed class PdfPostscriptMetadata
{
    internal FrozenSet<string> Names { get; }
    internal bool Unknown { get; }
    internal bool CanMatch(string postscript) => Unknown || Names.Contains(postscript);
    internal PdfPostscriptMetadata(IEnumerable<string> names, bool unknown)
    { Names = names.ToFrozenSet(StringComparer.Ordinal); Unknown = unknown; }
    private static readonly PdfPostscriptMetadata Uncertain = new(Array.Empty<string>(), true);
    private static readonly Encoding StrictUnicode = new UnicodeEncoding(true, false, true);
    private enum NameState { KnownValid, KnownInvalid, Unknown }

    internal static PdfPostscriptMetadata Read(ReadOnlySpan<byte> table)
    {
        if (table.Length < 6 || BinaryPrimitives.ReadUInt16BigEndian(table) > 1) return Uncertain;
        int count = BinaryPrimitives.ReadUInt16BigEndian(table[2..]);
        int storage = BinaryPrimitives.ReadUInt16BigEndian(table[4..]);
        if (table.Length < 6 + count * 12 || storage < 6 + count * 12 || storage > table.Length) return Uncertain;
        var names = new HashSet<string>(StringComparer.Ordinal);
        bool found = false, unknown = false;
        for (int i = 0; i < count; i++)
        {
            var record = table.Slice(6 + i * 12, 12);
            if (BinaryPrimitives.ReadUInt16BigEndian(record[6..]) != 6) continue;
            found = true;
            int platform = BinaryPrimitives.ReadUInt16BigEndian(record);
            int encoding = BinaryPrimitives.ReadUInt16BigEndian(record[2..]);
            int length = BinaryPrimitives.ReadUInt16BigEndian(record[8..]);
            int offset = storage + BinaryPrimitives.ReadUInt16BigEndian(record[10..]);
            if (offset > table.Length || length > table.Length - offset) return Uncertain;
            var value = table.Slice(offset, length);
            string? decoded = null;
            if (platform == 0 || (platform == 3 && encoding is 0 or 1 or 10))
            {
                if (length % 2 != 0) return Uncertain;
                try { decoded = StrictUnicode.GetString(value); }
                catch (DecoderFallbackException) { unknown = true; }
            }
            else if (platform == 1 && encoding is 0 or 1)
            {
                // Mac Japanese is not Windows CP932: 0x5C denotes yen. Only
                // decode its invariant ASCII subset; retain uncertainty for
                // multibyte/extended characters rather than guessing a mapping.
                if (!value.ContainsAnyInRange((byte)128, byte.MaxValue) &&
                    (encoding != 1 || !value.Contains((byte)0x5C)))
                    decoded = Encoding.ASCII.GetString(value);
            }
            var state = decoded is null ? NameState.Unknown : IsValidPostscriptName(decoded)
                ? NameState.KnownValid : NameState.KnownInvalid;
            if (state == NameState.KnownValid) names.Add(decoded!);
            else if (state == NameState.Unknown) unknown = true;
        }
        return new(names, !found || unknown);
    }

    private static bool IsValidPostscriptName(string name)
    {
        // Certain decoding with invalid syntax is distinct from unknown decoding.
        if (name.Length is 0 or > 63) return false;
        foreach (var character in name)
            if (character is < '!' or > '~' || "[](){}<>/%".Contains(character)) return false;
        return true;
    }
}
