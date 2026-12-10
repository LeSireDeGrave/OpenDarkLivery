// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Numerics;
using System.Text;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal sealed class ShowroomHdri(int width, int height, Vector3[] pixels)
{
    private readonly Lazy<ShowroomEnvironmentLight> _lighting = new(() => new(new(width, height, pixels)));
    internal ShowroomEnvironmentLight Lighting => _lighting.Value;
    internal (int Width, int Height, Vector3[] Pixels) Texture => (width, height, pixels);
    internal Vector3 Sample(Vector3 direction) => ShowroomEnvironmentLight.Sample(new(width, height, pixels), direction);

    internal static ShowroomHdri Read(string path)
    {
        using var stream = File.OpenRead(path);
        var image = Read(stream);
        _ = image.Lighting; // Path-based imports run on the showroom's resource worker.
        return image;
    }

    internal static ShowroomHdri Read(Stream stream)
    {
        using var input = new BinaryReader(new BufferedStream(stream));
        if (Line() is not ("#?RADIANCE" or "#?RGBE")) throw new InvalidDataException("Image Radiance .hdr attendue.");
        var supported = false;
        for (string line; (line = Line()).Length != 0;) supported |= line == "FORMAT=32-bit_rle_rgbe";
        var axes = Line().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (!supported || axes.Length != 4 || axes[0] != "-Y" || axes[2] != "+X"
            || !int.TryParse(axes[1], out var h) || !int.TryParse(axes[3], out var w)
            || w < 1 || h < 1)
            throw new InvalidDataException("HDRI Radiance RGBE équirectangulaire -Y +X attendue.");

        var length = (long)w * h;
        if (length > Array.MaxLength || (long)w * 4 > Array.MaxLength)
            throw new InvalidDataException("Dimensions incompatibles avec les tampons HDRI contigus.");
        using var memory = RasterMemoryBudget.Reserve(checked(length * 12 + (long)w * 4), w, h);
        var pixels = new Vector3[(int)length];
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
                pixels[y * w + x] = new(scan[at] * gain, scan[at + 1] * gain, scan[at + 2] * gain);
            }
        }
        return new(w, h, pixels);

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
