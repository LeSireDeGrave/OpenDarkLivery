// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Numerics;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal enum ShowroomEnvironment { Dark, Light, Outdoor, Transparent, Image }
internal enum ShowroomFinish { Original, Matte, Satin, Gloss, Metallic, Carbon, Glass }
internal sealed record StudioAtlasTexture(int Material, int Uv, int Width, int Height, byte[] Pixels,
    byte[]? Previous = null, Avalonia.PixelRect? Dirty = null);

internal sealed record ShowroomScene(ShowroomEnvironment Environment = ShowroomEnvironment.Dark,
    ShowroomFinish Finish = ShowroomFinish.Original, float Exposure = 0, float Key = 1, float Fill = 1,
    float LightAngle = 0, bool Floor = false, bool Shadow = true, bool Reflections = true,
    ImagePixels? Background = null, ShowroomHdri? Hdri = null)
{
    internal Vector3 Shade(Vector3 color, Vector3 normal, Vector3 view, Vector3 key, Vector3 fill,
        float metallic, float roughness, float occlusion, Vector3 emission, float coat)
    {
        var (metal, rough) = Finish switch
        {
            ShowroomFinish.Matte => (0f, .9f), ShowroomFinish.Satin => (0f, .55f),
            ShowroomFinish.Gloss => (0f, .15f), ShowroomFinish.Metallic => (.82f, .25f),
            ShowroomFinish.Carbon => (.13f, .35f), ShowroomFinish.Glass => (0f, .09f),
            _ => (metallic, roughness)
        };
        var half = Vector3.Normalize(key + view);
        var nh = MathF.Max(0, Vector3.Dot(normal, half));
        var fresnel = Vector3.Lerp(Vector3.Lerp(new(.04f), color, metal), Vector3.One,
            MathF.Pow(1 - Math.Clamp(Vector3.Dot(normal, view), 0, 1), 5));
        var gloss = MathF.Pow(nh, 2 + 120 * (1 - rough) * (1 - rough)) * (1 - .65f * rough);
        var ambient = Environment == ShowroomEnvironment.Outdoor ? .56f : .32f;
        var diffuse = ambient * occlusion + .55f * Key * MathF.Max(0, Vector3.Dot(normal, key))
            + .23f * Fill * MathF.Max(0, Vector3.Dot(normal, fill));
        var reflect = Reflections ? gloss * Key * fresnel + new Vector3(coat * .24f * MathF.Pow(nh, 85)) : Vector3.Zero;
        if (Hdri != null)
        {
            var incoming = Hdri.Sample(normal);
            diffuse *= .6f + .4f * Math.Clamp(Vector3.Dot(incoming, new(.2126f, .7152f, .0722f)), 0, 4);
            if (Reflections) reflect += .17f * fresnel * Hdri.Sample(Vector3.Reflect(-view, normal)) / (1 + rough);
        }
        return Vector3.Clamp((color * diffuse * (1 - .25f * metal) + reflect + emission) * MathF.Pow(2, Exposure),
            Vector3.Zero, Vector3.One);
    }
}
