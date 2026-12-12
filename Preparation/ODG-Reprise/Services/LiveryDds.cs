// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;

namespace OpenDarkLivery.Candidate.Services;

internal static partial class LiveryDds
{
    private enum BlockFormat { Bc1, Bc3, Bc4 }

    internal static byte[] EncodeBc1(int width, int height, ReadOnlySpan<byte> rgba)
        => Encode(width, height, rgba, BlockFormat.Bc1, mipmaps: true);

    internal static byte[] EncodeBc3(int width, int height, ReadOnlySpan<byte> rgba)
        => Encode(width, height, rgba, BlockFormat.Bc3, mipmaps: false);

    internal static byte[] EncodeBc4(int width, int height, ReadOnlySpan<byte> rgba, bool mipmaps)
        => Encode(width, height, rgba, BlockFormat.Bc4, mipmaps);

    internal static byte[] EncodeTransparentBc3(int width, int height)
    {
        if (width is < 1 or > 6144 || height is < 1 or > 6144)
            throw new ArgumentException("Dimensions DDS incohérentes.");
        var payload = LevelBytes(width, height, 16);
        // Alpha endpoints and selectors of zero decode to transparent in every block.
        return CreateContainer(width, height, BlockFormat.Bc3, levels: 1, payload);
    }

    private static int LevelBytes(int width, int height, int blockBytes) =>
        ((width + 3) / 4) * ((height + 3) / 4) * blockBytes;

    private static byte[] Encode(int width, int height, ReadOnlySpan<byte> rgba, BlockFormat format, bool mipmaps)
    {
        if (width is < 1 or > 6144 || height is < 1 or > 6144 || rgba.Length != (long)width * height * 4)
            throw new ArgumentException("Dimensions DDS incohérentes.");
        var levels = 1;
        var blockBytes = format == BlockFormat.Bc3 ? 16 : 8;
        var bytes = LevelBytes(width, height, blockBytes);
        for (int w = width, h = height; mipmaps && (w > 1 || h > 1);)
        {
            w = Math.Max(1, w / 2);
            h = Math.Max(1, h / 2);
            bytes += LevelBytes(w, h, blockBytes);
            levels++;
        }

        var dds = CreateContainer(width, height, format, levels, bytes);

        var offset = 128;
        for (var level = 0; level < levels; level++)
        {
            for (var y = 0; y < height; y += 4)
            for (var x = 0; x < width; x += 4)
            {
                if (format != BlockFormat.Bc1)
                    EncodeScalar(rgba, width, height, x, y, format == BlockFormat.Bc3 ? 3 : 0, dds.AsSpan(offset, 8));
                if (format != BlockFormat.Bc4)
                    EncodeBlock(rgba, width, height, x, y, dds.AsSpan(offset + blockBytes - 8, 8));
                offset += blockBytes;
            }
            if (level + 1 == levels) break;
            var nextWidth = Math.Max(1, width / 2);
            var nextHeight = Math.Max(1, height / 2);
            rgba = Downsample(rgba, width, height, nextWidth, nextHeight);
            width = nextWidth;
            height = nextHeight;
        }
        return dds;
    }

    private static byte[] CreateContainer(int width, int height, BlockFormat format, int levels, int payloadBytes)
    {
        var dds = new byte[128 + payloadBytes];
        "DDS "u8.CopyTo(dds);
        void Field(int offset, int value) => BinaryPrimitives.WriteInt32LittleEndian(dds.AsSpan(offset, 4), value);
        Field(4, 124);
        Field(8, 0x81007 | (levels > 1 ? 0x20000 : 0));
        Field(12, height);
        Field(16, width);
        Field(20, LevelBytes(width, height, format == BlockFormat.Bc3 ? 16 : 8));
        Field(28, levels);
        Field(76, 32);
        Field(80, 4);
        (format switch { BlockFormat.Bc3 => "DXT5"u8, BlockFormat.Bc4 => "ATI1"u8, _ => "DXT1"u8 }).CopyTo(dds.AsSpan(84));
        Field(108, levels > 1 ? 0x401008 : 0x1000);
        return dds;
    }

    private static void EncodeScalar(ReadOnlySpan<byte> rgba, int width, int height, int x, int y, int channel, Span<byte> block)
    {
        Span<byte> values = stackalloc byte[16];
        byte min = 255, max = 0;
        for (var row = 0; row < 4; row++)
        for (var col = 0; col < 4; col++)
        {
            var at = (Math.Min(y + row, height - 1) * width + Math.Min(x + col, width - 1)) * 4 + channel;
            var value = rgba[at];
            min = Math.Min(min, value);
            max = Math.Max(max, value);
            values[row * 4 + col] = value;
        }
        block[0] = max;
        block[1] = min;
        if (max == min) return;
        Span<int> palette = stackalloc int[8];
        palette[0] = max;
        palette[1] = min;
        for (var i = 1; i <= 6; i++) palette[i + 1] = ((7 - i) * max + i * min) / 7;
        ulong indices = 0;
        for (var i = 0; i < values.Length; i++)
        {
            var best = 0;
            for (var j = 1; j < palette.Length; j++)
                if (Math.Abs(values[i] - palette[j]) < Math.Abs(values[i] - palette[best])) best = j;
            indices |= (ulong)best << (i * 3);
        }
        for (var i = 0; i < 6; i++) block[2 + i] = (byte)(indices >> (i * 8));
    }

    private static byte[] Downsample(ReadOnlySpan<byte> source, int width, int height, int nextWidth, int nextHeight)
    {
        var output = new byte[nextWidth * nextHeight * 4];
        for (var y = 0; y < nextHeight; y++)
        for (var x = 0; x < nextWidth; x++)
        {
            var x0 = x * width / nextWidth;
            var y0 = y * height / nextHeight;
            var x1 = (x + 1) * width / nextWidth;
            var y1 = (y + 1) * height / nextHeight;
            var count = (x1 - x0) * (y1 - y0);
            var r = 0;
            var g = 0;
            var b = 0;
            for (var row = y0; row < y1; row++)
            for (var col = x0; col < x1; col++)
            {
                var at = (row * width + col) * 4;
                r += source[at]; g += source[at + 1]; b += source[at + 2];
            }
            var to = (y * nextWidth + x) * 4;
            output[to] = (byte)((r + count / 2) / count);
            output[to + 1] = (byte)((g + count / 2) / count);
            output[to + 2] = (byte)((b + count / 2) / count);
            output[to + 3] = 255;
        }
        return output;
    }

    private readonly record struct Rgb(int R, int G, int B)
    {
        internal int Distance(Rgb other) => Square(R - other.R) * 2 + Square(G - other.G) * 4 + Square(B - other.B);
        internal ushort Pack() => (ushort)(((R * 31 + 127) / 255 << 11) | ((G * 63 + 127) / 255 << 5) | (B * 31 + 127) / 255);
        internal static Rgb Unpack(ushort rgb) => new((rgb >> 11) * 255 / 31, ((rgb >> 5) & 63) * 255 / 63, (rgb & 31) * 255 / 31);
        internal static Rgb Blend(Rgb a, Rgb b) => new((2 * a.R + b.R) / 3, (2 * a.G + b.G) / 3, (2 * a.B + b.B) / 3);
        private static int Square(int i) => i * i;
    }

    private static void EncodeBlock(ReadOnlySpan<byte> rgba, int width, int height, int x, int y, Span<byte> block)
    {
        Span<Rgb> colors = stackalloc Rgb[16];
        for (var row = 0; row < 4; row++)
        for (var col = 0; col < 4; col++)
        {
            var at = (Math.Min(y + row, height - 1) * width + Math.Min(x + col, width - 1)) * 4;
            colors[row * 4 + col] = new(rgba[at], rgba[at + 1], rgba[at + 2]);
        }
        var first = Farthest(colors, colors[0]);
        var second = Farthest(colors, first);
        var a = first.Pack();
        var b = second.Pack();
        if (a < b) (a, b) = (b, a);
        // BC1's four-color mode requires a strictly greater first endpoint.
        if (a == b)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(block, a == 0 ? (ushort)1 : a);
            BinaryPrimitives.WriteUInt16LittleEndian(block[2..], a == 0 ? a : (ushort)(a - 1));
            BinaryPrimitives.WriteUInt32LittleEndian(block[4..], a == 0 ? 0x55555555u : 0);
            return;
        }
        var c0 = Rgb.Unpack(a);
        var c1 = Rgb.Unpack(b);
        Span<Rgb> palette = [c0, c1, Rgb.Blend(c0, c1), Rgb.Blend(c1, c0)];
        uint indices = 0;
        for (var i = 0; i < colors.Length; i++)
        {
            var best = 0;
            var distance = int.MaxValue;
            for (var j = 0; j < 4; j++)
            {
                var delta = colors[i].Distance(palette[j]);
                if (delta < distance) { best = j; distance = delta; }
            }
            indices |= (uint)best << (i * 2);
        }
        BinaryPrimitives.WriteUInt16LittleEndian(block, a);
        BinaryPrimitives.WriteUInt16LittleEndian(block[2..], b);
        BinaryPrimitives.WriteUInt32LittleEndian(block[4..], indices);
    }

    private static Rgb Farthest(ReadOnlySpan<Rgb> candidates, Rgb from)
    {
        var farthest = from;
        var max = 0;
        foreach (var candidate in candidates)
        {
            var distance = from.Distance(candidate);
            if (distance > max) { max = distance; farthest = candidate; }
        }
        return farthest;
    }
}
