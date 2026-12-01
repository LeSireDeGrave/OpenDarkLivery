// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Numerics;
using System.Text;

namespace OpenDarkLivery.Candidate.Services;

internal sealed class ShowroomHdri(int width, int height, Vector3[] pixels)
{
    internal (int Width, int Height, Vector3[] Pixels) Texture => (width, height, pixels);
    internal Vector3 Sample(Vector3 direction)
    {
        var u = MathF.Atan2(direction.X, -direction.Z) / (2 * MathF.PI) + .5f;
        var v = MathF.Acos(Math.Clamp(direction.Y, -1, 1)) / MathF.PI;
        return pixels[Math.Min(height - 1, (int)(v * height)) * width + (int)(u * width) % width];
    }

    internal static ShowroomHdri Read(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length > 96 * 1024 * 1024) throw new InvalidDataException("HDRI limitée à 96 Mio.");
        using var input = new BinaryReader(new BufferedStream(stream));
        if (Line() is not ("#?RADIANCE" or "#?RGBE")) throw new InvalidDataException("Image Radiance .hdr attendue.");
        var supported = false;
        for (string line; (line = Line()).Length != 0;) supported |= line == "FORMAT=32-bit_rle_rgbe";
        var axes = Line().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (!supported || axes.Length != 4 || axes[0] != "-Y" || axes[2] != "+X"
            || !int.TryParse(axes[1], out var h) || !int.TryParse(axes[3], out var w)
            || w is < 1 or > 8192 || h is < 1 or > 4096 || (long)w * h > 32_000_000)
            throw new InvalidDataException("HDRI Radiance RGBE equirectangulaire -Y +X attendue (8192 × 4096 maximum).");

        var cols = Math.Min(512, w);
        var rows = Math.Min(256, h);
        var pixels = new Vector3[cols * rows];
        var counts = new int[pixels.Length];
        var scan = new byte[w * 4];
        for (var y = 0; y < h; y++)
        {
            input.BaseStream.ReadExactly(scan.AsSpan(0, 4));
            if (w >= 8 && scan[0] == 2 && scan[1] == 2 && (scan[2] & 128) == 0)
            {
                if ((scan[2] << 8 | scan[3]) != w) throw new InvalidDataException("Ligne RGBE invalide.");
                for (var channel = 0; channel < 4; channel++)
                for (var x = 0; x < w;)
                {
                    var code = input.ReadByte();
                    var run = code > 128;
                    var count = run ? code - 128 : code;
                    if (count == 0 || count > w - x) throw new InvalidDataException("Compression RGBE invalide.");
                    var value = run ? input.ReadByte() : (byte)0;
                    for (var end = x + count; x < end; x++)
                        scan[x * 4 + channel] = run ? value : input.ReadByte();
                }
            }
            else input.BaseStream.ReadExactly(scan.AsSpan(4));
            for (var x = 0; x < w; x++)
            {
                var at = x * 4;
                if (scan[at] == 1 && scan[at + 1] == 1 && scan[at + 2] == 1)
                    throw new InvalidDataException("Ancienne compression RGBE non prise en charge.");
                var gain = scan[at + 3] == 0 ? 0 : MathF.ScaleB(1, scan[at + 3] - 136);
                var cell = y * rows / h * cols + x * cols / w;
                pixels[cell] += Vector3.Min(new(scan[at] * gain, scan[at + 1] * gain, scan[at + 2] * gain), new(64));
                counts[cell]++;
            }
        }
        for (var i = 0; i < pixels.Length; i++) pixels[i] /= counts[i];
        return new(cols, rows, pixels);

        string Line()
        {
            var line = new StringBuilder();
            for (var i = 0; i < 8192; i++)
            {
                var next = input.ReadByte();
                if (next == '\n') return line.ToString().TrimEnd('\r');
                line.Append((char)next);
            }
            throw new InvalidDataException("En-tête HDRI trop long.");
        }
    }
}
