// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.IO;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Bounded metadata reads only; pixel decompression belongs exclusively to Skia.</summary>
internal static class RasterMetadata
{
    internal readonly record struct Metadata(double? X = null, double? Y = null, ImageOrientation? Orientation = null);
    private static double? Positive(double value) => double.IsFinite(value) && value > 0 ? value : null;
    private static uint BE(ReadOnlySpan<byte> b) => BinaryPrimitives.ReadUInt32BigEndian(b);
    private static uint LE(ReadOnlySpan<byte> b) => BinaryPrimitives.ReadUInt32LittleEndian(b);
    internal static Metadata Read(ReadOnlySpan<byte> bytes, DocumentFormat format)
    {
        switch (format)
        {
            case DocumentFormat.Png:
            {
                var dpi = new Metadata(); var exif = new Metadata(); var ended = false;
                for (var offset = 8; offset < bytes.Length;)
                {
                    if (bytes.Length - offset < 12) throw new InvalidDataException();
                    var length = BE(bytes[offset..]);
                    if (length > bytes.Length - offset - 12) throw new InvalidDataException();
                    var type = bytes.Slice(offset + 4, 4); var payload = bytes.Slice(offset + 8, (int)length);
                    if (Crc(bytes.Slice(offset + 4, (int)length + 4)) != BE(bytes[(offset + 8 + (int)length)..])) throw new InvalidDataException();
                    if (type.SequenceEqual("IHDR"u8))
                    {
                        if (length != 13 || BE(payload) == 0 || BE(payload[4..]) == 0) throw new InvalidDataException();
                        if ((ulong)BE(payload) * BE(payload[4..]) > (ulong)RasterMemoryBudget.MaxAssetBytes / 4)
                            throw new RasterImportException(RasterImporter.SizeError, kind: RasterImportFailure.Limit);
                    }
                    if (type.SequenceEqual("pHYs"u8))
                    {
                        if (length != 9) throw new InvalidDataException();
                        if (payload[8] == 1) dpi = new(Positive(BE(payload) * .0254), Positive(BE(payload[4..]) * .0254));
                    }
                    if (type.SequenceEqual("eXIf"u8)) exif = Exif(payload);
                    if (type.SequenceEqual("acTL"u8)) throw new RasterImportException("Les images animées ne sont pas prises en charge dans cet import.", kind: RasterImportFailure.Unsupported);
                    if (type.SequenceEqual("IEND"u8)) { if (length != 0) throw new InvalidDataException(); ended = true; break; }
                    offset += checked((int)length + 12);
                }
                if (!ended) throw new InvalidDataException();
                return new(dpi.X ?? exif.X, dpi.Y ?? exif.Y, exif.Orientation);
            }
            case DocumentFormat.Jpeg:
            {
                if (bytes.Length < 4 || !bytes[^2..].SequenceEqual(new byte[] { 255, 217 })) throw new InvalidDataException();
                var jfif = new Metadata(); var exif = new Metadata();
                for (var offset = 2; offset < bytes.Length;)
                {
                    if (bytes[offset++] != 255) throw new InvalidDataException();
                    while (offset < bytes.Length && bytes[offset] == 255) offset++;
                    if (offset >= bytes.Length) throw new InvalidDataException();
                    var marker = bytes[offset++];
                    if (marker is 0xda or 0xd9) break;
                    if (marker is 0x01 or >= 0xd0 and <= 0xd7) continue;
                    if (offset + 2 > bytes.Length) throw new InvalidDataException();
                    var length = BinaryPrimitives.ReadUInt16BigEndian(bytes[offset..]);
                    if (length < 2 || length > bytes.Length - offset) throw new InvalidDataException();
                    var payload = bytes.Slice(offset + 2, length - 2);
                    if (marker == 0xe0 && payload.StartsWith("JFIF\0"u8) && payload.Length >= 12)
                    {
                        var factor = payload[7] == 1 ? 1 : payload[7] == 2 ? 2.54 : 0;
                        jfif = new(Positive(BinaryPrimitives.ReadUInt16BigEndian(payload[8..]) * factor),
                            Positive(BinaryPrimitives.ReadUInt16BigEndian(payload[10..]) * factor));
                    }
                    if (marker == 0xe1 && payload.StartsWith("Exif\0\0"u8)) exif = Exif(payload[6..]);
                    offset += length;
                }
                return new(exif.X ?? jfif.X, exif.Y ?? jfif.Y, exif.Orientation);
            }
            case DocumentFormat.Bmp:
            {
                if (bytes.Length < 26 || LE(bytes[2..]) > bytes.Length || LE(bytes[10..]) >= bytes.Length) throw new InvalidDataException();
                var header = LE(bytes[14..]);
                if (header > bytes.Length - 14) throw new InvalidDataException();
                return header >= 40 ? new(Positive(BinaryPrimitives.ReadInt32LittleEndian(bytes[38..]) * .0254),
                    Positive(BinaryPrimitives.ReadInt32LittleEndian(bytes[42..]) * .0254)) : new();
            }
            case DocumentFormat.WebP:
            {
                if (bytes.Length < 12 || LE(bytes[4..]) != bytes.Length - 8) throw new InvalidDataException();
                var dpi = new Metadata();
                for (var offset = 12; offset < bytes.Length;)
                {
                    if (bytes.Length - offset < 8) throw new InvalidDataException();
                    var length = LE(bytes[(offset + 4)..]);
                    if (length > bytes.Length - offset - 8) throw new InvalidDataException();
                    var payload = bytes.Slice(offset + 8, (int)length);
                    if (bytes.Slice(offset, 4).SequenceEqual("EXIF"u8)) dpi = Exif(payload.StartsWith("Exif\0\0"u8) ? payload[6..] : payload);
                    offset += checked(8 + (int)length + (int)(length & 1));
                    if (offset > bytes.Length) throw new InvalidDataException();
                }
                return dpi;
            }
            default: throw new InvalidDataException();
        }
    }

    // TIFF IFD0 metadata inside EXIF only; this does not decode or import TIFF files.
    private static Metadata Exif(ReadOnlySpan<byte> b)
    {
        if (b.Length < 8) throw new InvalidDataException();
        var little = b[..2].SequenceEqual("II"u8);
        if (!little && !b[..2].SequenceEqual("MM"u8)) throw new InvalidDataException();
        if (U16(b[2..], little) != 42) throw new InvalidDataException();
        var offset = U32(b[4..], little);
        if (offset > b.Length - 2) throw new InvalidDataException();
        var count = U16(b[(int)offset..], little);
        if (count * 12L + offset + 6 > b.Length) throw new InvalidDataException();
        double? x = null, y = null; var unit = 2; ImageOrientation? orientation = null;
        for (var i = 0; i < count; i++)
        {
            var entry = b.Slice((int)offset + 2 + i * 12, 12); var tag = U16(entry, little);
            if (tag == 0x112 && U16(entry[2..], little) == 3 && U32(entry[4..], little) == 1)
            {
                var orientationValue = U16(entry[8..], little);
                if (orientationValue is < 1 or > 8) throw new InvalidDataException();
                orientation = (ImageOrientation)orientationValue;
            }
            if (tag == 0x128 && U16(entry[2..], little) == 3 && U32(entry[4..], little) == 1) unit = U16(entry[8..], little);
            if (tag is not (0x11a or 0x11b) || U16(entry[2..], little) != 5 || U32(entry[4..], little) != 1) continue;
            var valueOffset = U32(entry[8..], little);
            if (valueOffset > b.Length - 8) throw new InvalidDataException();
            var value = b[(int)valueOffset..]; var denominator = U32(value[4..], little);
            var resolution = denominator == 0 ? null : Positive((double)U32(value, little) / denominator);
            if (tag == 0x11a) x = resolution; else y = resolution;
        }
        var factor = unit == 2 ? 1 : unit == 3 ? 2.54 : 0;
        return new(x.HasValue ? Positive(x.Value * factor) : null, y.HasValue ? Positive(y.Value * factor) : null, orientation);
    }
    private static ushort U16(ReadOnlySpan<byte> b, bool little) => little ? BinaryPrimitives.ReadUInt16LittleEndian(b) : BinaryPrimitives.ReadUInt16BigEndian(b);
    private static uint U32(ReadOnlySpan<byte> b, bool little) => little ? LE(b) : BE(b);
    private static uint Crc(ReadOnlySpan<byte> bytes)
    {
        uint crc = uint.MaxValue;
        foreach (var value in bytes) { crc ^= value; for (var bit = 0; bit < 8; bit++) crc = (crc >> 1) ^ ((crc & 1) != 0 ? 0xedb88320u : 0); }
        return ~crc;
    }
}
