// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal static partial class LiveryDds
{
    internal sealed record Bc3Level(int Width, int Height, int Offset, int Blocks);
    internal sealed record Bc3PatchLevel(int Width, int Height, int BlocksChanged, int BoundaryBlocksChanged,
        int PixelsChanged, int BoundaryPixelsKept, int MaxRgbError);
    internal sealed record Bc3Patch(byte[] Bytes, IReadOnlyList<Bc3PatchLevel> Levels);

    internal static Bc3Level[] ReadBc3(byte[] bytes)
    {
        const string invalid = "Le BODY de référence doit être un DDS BC3/DXT5 2D valide, avec tous ses niveaux.";
        if (bytes.Length < 128 || !bytes.AsSpan(0, 4).SequenceEqual("DDS "u8)
            || !bytes.AsSpan(84, 4).SequenceEqual("DXT5"u8))
            throw new InvalidDataException(invalid);
        int Field(int at) => BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(at, 4));
        var width = Field(16);
        var height = Field(12);
        var levels = Math.Max(1, Field(28)); // Some DDS writers store zero for a base level alone.
        if (Field(4) != 124 || Field(76) != 32 || (Field(80) & 4) == 0 || Field(112) != 0
            || (Field(8) & 0x800000) != 0 || Field(24) > 1 || width is < 1 or > 6144 || height is < 1 or > 6144
            || Field(28) < 0 || levels > 1 + System.Numerics.BitOperations.Log2((uint)Math.Max(width, height))
            || (levels > 1 && ((Field(8) & 0x20000) == 0 || (Field(108) & 0x400000) == 0)))
            throw new InvalidDataException(invalid);
        var layout = new Bc3Level[levels];
        var offset = 128;
        for (var i = 0; i < levels; i++)
        {
            var blocks = LevelBytes(width, height, 16) / 16;
            layout[i] = new(width, height, offset, blocks);
            offset += blocks * 16;
            width = Math.Max(1, width / 2);
            height = Math.Max(1, height / 2);
        }
        if (offset != bytes.Length) throw new InvalidDataException(invalid);
        return layout;
    }

    internal static void VerifyBc3Reference(byte[] original, byte[] candidate)
    {
        var levels = ReadBc3(original);
        if (candidate.Length != original.Length || !candidate.AsSpan(0, 128).SequenceEqual(original.AsSpan(0, 128)))
            throw new InvalidDataException("Le BODY exporté doit conserver l’en-tête BC3, les dimensions et les mipmaps de la référence du slot.");
        foreach (var level in levels)
            for (var i = level.Offset; i < level.Offset + level.Blocks * 16; i += 16)
                if (!original.AsSpan(i, 8).SequenceEqual(candidate.AsSpan(i, 8)))
                    throw new InvalidDataException("Le canal alpha BC3 exporté diffère de la référence du slot.");
    }

    internal static Bc3Patch PatchBc3(byte[] original, ImagePixels mask, byte[] artwork)
    {
        var levels = ReadBc3(original);
        var width = levels[0].Width;
        var height = levels[0].Height;
        if (artwork.Length != width * height * 4) throw new InvalidDataException("La décoration ne correspond pas aux dimensions du BODY.");
        var (coverage, softened) = SoftenBc3Edges(mask, artwork, width, height);
        artwork = softened;
        var output = (byte[])original.Clone();
        var report = new List<Bc3PatchLevel>(levels.Length);
        foreach (var level in levels)
        {
            if (level.Width != width || level.Height != height)
                (coverage, artwork) = ReducePatch(coverage, artwork, width, height, level.Width, level.Height);
            width = level.Width;
            height = level.Height;
            report.Add(PatchLevel(output, level, coverage, artwork));
        }
        VerifyBc3Reference(original, output);
        if (report[0].BlocksChanged == 0)
            throw new InvalidDataException("Aucune couleur du BODY n’a pu être modifiée dans les zones confirmées.");
        return new(output, report);
    }

    internal static (bool[] Coverage, byte[] Artwork) SoftenBc3Edges(ImagePixels mask, byte[] artwork, int width, int height)
    {
        var coverage = new bool[width * height];
        var distance = new byte[coverage.Length];
        var maskPixels = mask.Rgba;
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var i = y * width + x;
            var pixel = (y * mask.Height / height * mask.Width + x * mask.Width / width) * 4;
            coverage[i] = maskPixels[pixel + 3] == 255 && artwork[i * 4 + 3] != 0;
            distance[i] = coverage[i] ? (byte)10 : (byte)0;
        }
        // A boundary block can share a constrained palette with protected pixels. Keep its original
        // color, then ramp the decoration inward from that block. The alpha of the DDS is independent.
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
            Relax(x, y, -1);
        for (var y = height - 1; y >= 0; y--)
        for (var x = width - 1; x >= 0; x--)
            Relax(x, y, 1);
        var softened = (byte[])artwork.Clone();
        for (var i = 0; i < distance.Length; i++)
        {
            var opacity = Math.Max(0, distance[i] - 3);
            softened[i * 4 + 3] = (byte)((softened[i * 4 + 3] * opacity + 3) / 7);
        }
        return (coverage, softened);

        void Relax(int x, int y, int direction)
        {
            var i = y * width + x;
            var value = (int)distance[i];
            if (value == 0) return;
            var previousX = x + direction;
            if ((uint)previousX < (uint)width) value = Math.Min(value, distance[y * width + previousX] + 1);
            var previousY = y + direction;
            if ((uint)previousY < (uint)height)
                for (var col = Math.Max(0, x - 1); col <= Math.Min(width - 1, x + 1); col++)
                    value = Math.Min(value, distance[previousY * width + col] + 1);
            distance[i] = (byte)value;
        }
    }

    private static (bool[], byte[]) ReducePatch(bool[] mask, byte[] artwork, int width, int height, int nextWidth, int nextHeight)
    {
        var reducedMask = new bool[nextWidth * nextHeight];
        var reducedArtwork = new byte[reducedMask.Length * 4];
        for (var y = 0; y < nextHeight; y++)
        for (var x = 0; x < nextWidth; x++)
        {
            var x0 = x * width / nextWidth;
            var y0 = y * height / nextHeight;
            var x1 = (x + 1) * width / nextWidth;
            var y1 = (y + 1) * height / nextHeight;
            var count = (x1 - x0) * (y1 - y0);
            int painted = 0, a = 0, r = 0, g = 0, b = 0;
            for (var row = y0; row < y1; row++)
            for (var col = x0; col < x1; col++)
            {
                var pixel = row * width + col;
                if (!mask[pixel]) continue;
                var i = pixel * 4;
                var alpha = artwork[i + 3];
                painted++;
                a += alpha;
                r += artwork[i] * alpha;
                g += artwork[i + 1] * alpha;
                b += artwork[i + 2] * alpha;
            }
            // A mixed footprint still contains protected texels. Leave that mip texel original.
            if (painted != count || a == 0) continue;
            var to = y * nextWidth + x;
            reducedMask[to] = true;
            reducedArtwork[to * 4] = (byte)((r + a / 2) / a);
            reducedArtwork[to * 4 + 1] = (byte)((g + a / 2) / a);
            reducedArtwork[to * 4 + 2] = (byte)((b + a / 2) / a);
            reducedArtwork[to * 4 + 3] = (byte)((a + count / 2) / count);
        }
        return (reducedMask, reducedArtwork);
    }

    private static Bc3PatchLevel PatchLevel(byte[] output, Bc3Level level, bool[] mask, byte[] artwork)
    {
        int changed = 0, boundary = 0, colors = 0, kept = 0, maxError = 0;
        Span<Rgb> original = stackalloc Rgb[4];
        Span<Rgb> palette = stackalloc Rgb[4];
        Span<Rgb> targets = stackalloc Rgb[16];
        Span<byte> blockPixels = stackalloc byte[64];
        Span<byte> candidate = stackalloc byte[8];
        var offset = level.Offset + 8;
        for (var y = 0; y < level.Height; y += 4)
        for (var x = 0; x < level.Width; x += 4, offset += 16)
        {
            int bits = 0, count = 0;
            for (var row = 0; row < 4; row++)
            for (var col = 0; col < 4; col++)
            {
                var pixel = Math.Min(y + row, level.Height - 1) * level.Width + Math.Min(x + col, level.Width - 1);
                if (!mask[pixel]) continue;
                bits |= 1 << (row * 4 + col);
                count++;
            }
            if (count == 0) continue;
            var block = output.AsSpan(offset, 8);
            var before = ReadPalette(block, original);
            for (var i = 0; i < 16; i++)
            {
                if ((bits & (1 << i)) == 0) continue;
                var pixel = Math.Min(y + i / 4, level.Height - 1) * level.Width + Math.Min(x + i % 4, level.Width - 1);
                var source = original[Index(before, i)];
                var a = artwork[pixel * 4 + 3];
                int Mix(int ink, int background) => (ink * a + background * (255 - a) + 127) / 255;
                var target = targets[i] = new(Mix(artwork[pixel * 4], source.R),
                    Mix(artwork[pixel * 4 + 1], source.G), Mix(artwork[pixel * 4 + 2], source.B));
                blockPixels[i * 4] = (byte)target.R;
                blockPixels[i * 4 + 1] = (byte)target.G;
                blockPixels[i * 4 + 2] = (byte)target.B;
            }
            block.CopyTo(candidate);
            var selectors = before;
            if (count == 16)
                EncodeBlock(blockPixels, 4, 4, 0, 0, candidate);
            else
            {
                // Keep both original endpoints and all protected selectors. A new palette would shift
                // shared RGB values outside the mask. Unrepresentable paint stays quantized at the edge.
                for (var i = 0; i < 16; i++)
                {
                    if ((bits & (1 << i)) == 0) continue;
                    var best = Index(before, i);
                    for (var j = 0; j < 4; j++)
                        if (targets[i].Distance(original[j]) < targets[i].Distance(original[best])) best = j;
                    selectors = (selectors & ~(3u << (i * 2))) | ((uint)best << (i * 2));
                }
                BinaryPrimitives.WriteUInt32LittleEndian(candidate[4..], selectors);
            }
            selectors = ReadPalette(candidate, palette);
            var blockChanged = false;
            for (var i = 0; i < 16; i++)
            {
                if (x + i % 4 >= level.Width || y + i / 4 >= level.Height || (bits & (1 << i)) == 0) continue;
                var actual = palette[Index(selectors, i)];
                var source = original[Index(before, i)];
                var desired = targets[i];
                maxError = Math.Max(maxError, Math.Max(Math.Abs(actual.R - desired.R),
                    Math.Max(Math.Abs(actual.G - desired.G), Math.Abs(actual.B - desired.B))));
                if (actual != source) { colors++; blockChanged = true; }
                else if (count < 16 && actual != desired) kept++;
            }
            if (!blockChanged) continue;
            changed++;
            if (count < 16) boundary++;
            candidate.CopyTo(block);
        }
        return new(level.Width, level.Height, changed, boundary, colors, kept, maxError);
    }

    private static int Index(uint selectors, int pixel) => (int)((selectors >> (pixel * 2)) & 3);

    private static uint ReadPalette(ReadOnlySpan<byte> block, Span<Rgb> palette)
    {
        palette[0] = Rgb.Unpack(BinaryPrimitives.ReadUInt16LittleEndian(block));
        palette[1] = Rgb.Unpack(BinaryPrimitives.ReadUInt16LittleEndian(block[2..]));
        palette[2] = Rgb.Blend(palette[0], palette[1]);
        palette[3] = Rgb.Blend(palette[1], palette[0]);
        return BinaryPrimitives.ReadUInt32LittleEndian(block[4..]);
    }
}
