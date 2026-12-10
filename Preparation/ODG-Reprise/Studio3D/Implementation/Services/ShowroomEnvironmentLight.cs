// SPDX-License-Identifier: GPL-3.0-or-later
// Modified port of ArmorPaint (zlib), revision f6b4bbe6fe6526a24308961884adb684a33f868f:
// paint/sources/io/import_envmap.c and paint/shaders/prefilter_envmap.shader.
// The C# port uses ODL's Y-up frame, deterministic quadrature and no noise asset.
using System;
using System.Numerics;
using System.Threading.Tasks;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal sealed class ShowroomEnvironmentLight
{
    internal readonly record struct Level(int Width, int Height, Vector3[] Pixels);
    internal Vector3[] Harmonics { get; }
    internal Level[] Radiance { get; }

    internal ShowroomEnvironmentLight(Level source)
    {
        Harmonics = Project(source);
        var levels = Math.Min(5, BitOperations.Log2((uint)Math.Max(source.Width, source.Height)));
        using var budget = RasterMemoryBudget.Reserve(checked((long)source.Width * source.Height * 5), source.Width, source.Height);
        Radiance = new Level[levels + 1];
        Radiance[0] = source;
        // The roughness-indexed levels use the upstream cosine hemisphere and n-to-sample blend.
        // A stratified spiral replaces the two noise texture lookups.
        const int samples = 32;
        Span<Vector3> offsets = stackalloc Vector3[samples];
        for (var i = 0; i < samples; i++)
        {
            var radial = (i + .5f) / samples;
            var angle = i * 2.39996323f;
            offsets[i] = new(MathF.Sqrt(radial) * MathF.Cos(angle), MathF.Sqrt(radial) * MathF.Sin(angle), MathF.Sqrt(1 - radial));
        }
        var kernel = offsets.ToArray();
        for (var level = 1; level <= levels; level++)
        {
            var width = Math.Max(1, source.Width >> level);
            var height = Math.Max(1, source.Height >> level);
            var pixels = new Vector3[checked(width * height)];
            var spread = .5f * level / levels;
            Parallel.For(0, height, y =>
            {
                for (var x = 0; x < width; x++)
                {
                    var n = Direction((x + .5f) / width, (y + .5f) / height);
                    var tangent = Vector3.Normalize(Vector3.Cross(n, Math.Abs(n.Y) < .99f ? Vector3.UnitY : Vector3.UnitX));
                    var bitangent = Vector3.Cross(tangent, n);
                    var value = Vector3.Zero;
                    foreach (var sample in kernel)
                    {
                        var ray = sample.X * tangent + sample.Y * bitangent + sample.Z * n;
                        value += Sample(source, Vector3.Normalize(Vector3.Lerp(n, ray, spread)));
                    }
                    pixels[y * width + x] = value / samples;
                }
            });
            Radiance[level] = new(width, height, pixels);
        }
    }

    private static Vector3[] Project(Level source)
    {
        // Exact integrals of the first nine real harmonics over each equirectangular texel.
        // This keeps constant HDRIs neutral even at small resolutions.
        var result = new Vector3[9];
        var longitude = new (double Sin, double Cos, double Sin2, double Cos2, double SinCos)[source.Width];
        var delta = 2 * Math.PI / source.Width;
        for (var x = 0; x < source.Width; x++)
        {
            var a = x * delta - Math.PI;
            var b = a + delta;
            var harmonic = (Math.Sin(2 * b) - Math.Sin(2 * a)) / 4;
            longitude[x] = (Math.Cos(a) - Math.Cos(b), Math.Sin(b) - Math.Sin(a), delta / 2 - harmonic,
                delta / 2 + harmonic, (Math.Cos(2 * a) - Math.Cos(2 * b)) / 4);
        }
        for (var y = 0; y < source.Height; y++)
        {
            var a = Math.PI * y / source.Height;
            var b = Math.PI * (y + 1) / source.Height;
            var ca = Math.Cos(a);
            var cb = Math.Cos(b);
            var integralS = ca - cb;
            var integralS2 = (b - a) / 2 - (Math.Sin(2 * b) - Math.Sin(2 * a)) / 4;
            var integralSC = (ca * ca - cb * cb) / 2;
            var integralS3 = integralS + (cb * cb * cb - ca * ca * ca) / 3;
            var integralS2C = (Math.Pow(Math.Sin(b), 3) - Math.Pow(Math.Sin(a), 3)) / 3;
            var integralSC2 = (ca * ca * ca - cb * cb * cb) / 3;
            for (var x = 0; x < source.Width; x++)
            {
                // In the port's harmonic frame (X, -Z, Y), θ controls X and -Z and φ controls Y.
                var (sin, cos, sin2, cos2, sinCos) = longitude[x];
                var rgb = source.Pixels[y * source.Width + x];
                result[0] += rgb * (float)(.282095 * integralS * delta);
                result[1] += rgb * (float)(.488603 * integralS2 * cos);
                result[2] += rgb * (float)(.488603 * integralSC * delta);
                result[3] += rgb * (float)(.488603 * integralS2 * sin);
                result[4] += rgb * (float)(1.092548 * integralS3 * sinCos);
                result[5] += rgb * (float)(1.092548 * integralS2C * cos);
                result[6] += rgb * (float)(.315392 * (3 * integralSC2 - integralS) * delta);
                result[7] += rgb * (float)(1.092548 * integralS2C * sin);
                result[8] += rgb * (float)(.546274 * integralS3 * (sin2 - cos2));
            }
        }
        return result;
    }

    // Modified port of sh_irradiance in paint/shaders/deferred_light.shader at the same revision.
    internal Vector3 Irradiance(Vector3 normal)
    {
        var (x, y, z) = (normal.X, -normal.Z, normal.Y);
        var h = Harmonics;
        var sum = .429043f * h[8] * (x * x - y * y) + h[6] * (.743125f * z * z - .247708f)
            + .886227f * h[0] + .858086f * (h[4] * (x * y) + h[7] * (x * z) + h[5] * (y * z))
            + 1.023328f * (h[3] * x + h[1] * y + h[2] * z);
        return Vector3.Max(Vector3.Zero, sum / MathF.PI);
    }

    internal Vector3 Reflection(Vector3 direction, float roughness)
    {
        var lod = Math.Clamp(roughness, 0, 1) * (Radiance.Length - 1);
        var low = (int)lod;
        var high = Math.Min(low + 1, Radiance.Length - 1);
        var color = Sample(Radiance[low], direction);
        return high == low ? color : Vector3.Lerp(color, Sample(Radiance[high], direction), lod - low);
    }

    private static Vector3 Direction(float u, float v)
    {
        var theta = (u - .5f) * (2 * MathF.PI);
        var phi = v * MathF.PI;
        var plane = MathF.Sin(phi);
        return new(plane * MathF.Sin(theta), MathF.Cos(phi), -plane * MathF.Cos(theta));
    }

    internal static Vector3 Sample(Level source, Vector3 direction)
    {
        var u = MathF.Atan2(direction.X, -direction.Z) / (2 * MathF.PI) + .5f;
        var v = MathF.Acos(Math.Clamp(direction.Y, -1, 1)) / MathF.PI;
        var x = u * source.Width - .5f;
        var y = v * source.Height - .5f;
        var left = (int)MathF.Floor(x);
        var top = (int)MathF.Floor(y);
        var a = (left + source.Width) % source.Width;
        var b = (a + 1) % source.Width;
        var c = Math.Clamp(top, 0, source.Height - 1) * source.Width;
        var d = Math.Clamp(top + 1, 0, source.Height - 1) * source.Width;
        return Vector3.Lerp(Vector3.Lerp(source.Pixels[c + a], source.Pixels[c + b], x - left),
            Vector3.Lerp(source.Pixels[d + a], source.Pixels[d + b], x - left), y - top);
    }
}
