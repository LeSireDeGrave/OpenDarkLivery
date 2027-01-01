// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Services;

internal static class ArtworkBlending
{
    internal const string LinearNormal = "28-linear";
    private static readonly Lazy<SKBlender> LinearSourceOver = new(CreateLinearSourceOver);

    internal static SKBlendMode? Map(string mode) => mode switch
    {
        "norm" or "pass" or "0" or "28" or "61" or LinearNormal => SKBlendMode.SrcOver,
        "mul " or "3" or "30" => SKBlendMode.Multiply,
        "scrn" or "4" or "31" => SKBlendMode.Screen,
        "over" or "23" => SKBlendMode.Overlay,
        "diff" or "6" or "32" => SKBlendMode.Difference,
        "dark" or "9" or "35" => SKBlendMode.Darken,
        "lite" or "10" or "36" => SKBlendMode.Lighten,
        "div " or "16" or "42" => SKBlendMode.ColorDodge,
        "idiv" or "17" or "43" => SKBlendMode.ColorBurn,
        "hLit" or "18" or "44" => SKBlendMode.HardLight,
        "sLit" or "19" or "45" => SKBlendMode.SoftLight,
        "smud" or "52" => SKBlendMode.Exclusion,
        "odl.add" => SKBlendMode.Plus,
        "odl.subtract" => SKBlendMode.SrcOver,
        "odl.hue" => SKBlendMode.Hue,
        "odl.saturation" => SKBlendMode.Saturation,
        "odl.color" => SKBlendMode.Color,
        "odl.luminosity" => SKBlendMode.Luminosity,
        _ => null
    };

    internal static bool CanRender(string mode, bool group) => group
        ? mode is "norm" or "pass" or "0" or "28" or "61"
        : Map(mode) != null;

    internal static SKBlender? Blender(string mode) => mode switch {
        LinearNormal => LinearSourceOver.Value,
        "odl.subtract" => RasterPaintLayers.Blender(RasterBlend.Subtract),
        _ => null
    };

    private static SKBlender CreateLinearSourceOver()
    {
        const string shader = """
            float3 decode(float3 value) {
                return mix(value / 12.92, pow((value + 0.055) / 1.055, float3(2.4)),
                           step(float3(0.04045), value));
            }
            float3 encode(float3 value) {
                return mix(value * 12.92, 1.055 * pow(value, float3(1.0 / 2.4)) - 0.055,
                           step(float3(0.0031308), value));
            }
            half4 main(half4 src, half4 dst) {
                if (src.a == 0.0 || dst.a == 0.0 || src.a == 1.0) return src + dst * (1.0 - src.a);
                float remainder = float(dst.a) * (1.0 - float(src.a));
                float alpha = float(src.a) + remainder;
                float3 rgb = (decode(float3(src.rgb) / float(src.a)) * float(src.a)
                    + decode(float3(dst.rgb) / float(dst.a)) * remainder) / alpha;
                return half4(encode(rgb) * alpha, alpha);
            }
            """;
        using var effect = SKRuntimeEffect.CreateBlender(shader, out var error)
            ?? throw new InvalidOperationException("Composition RVB linéaire indisponible. " + error);
        return effect.ToBlender();
    }
}
