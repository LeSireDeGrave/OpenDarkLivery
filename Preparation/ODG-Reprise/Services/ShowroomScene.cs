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
    ImagePixels? Background = null, ShowroomHdri? Hdri = null, Vector3? KeyDirection = null, Vector3? FillDirection = null,
    Vector3? KeyColor = null, Vector3? FillColor = null, Vector3? WhiteGain = null, float KeyDistance = 0, float FillDistance = 0)
{
    internal Vector3 Shade(Vector3 color, Vector3 normal, Vector3 view, Vector3 key, Vector3 fill,
        float metallic, float roughness, float occlusion, Vector3 emission, float coat, Vector3 point = default,
        Quaternion? environmentRotation = null)
    {
        var (metal, rough) = Finish switch
        {
            ShowroomFinish.Matte => (0f, .9f), ShowroomFinish.Satin => (0f, .55f),
            ShowroomFinish.Gloss => (0f, .15f), ShowroomFinish.Metallic => (.82f, .25f),
            ShowroomFinish.Carbon => (.13f, .35f), ShowroomFinish.Glass => (0f, .09f),
            _ => (metallic, roughness)
        };
        var (keyLight, keyGain) = Light(key, KeyDistance, point);
        var (fillLight, fillGain) = Light(fill, FillDistance, point);
        var half = Vector3.Normalize(keyLight + view);
        var nh = MathF.Max(0, Vector3.Dot(normal, half));
        var fresnel = Vector3.Lerp(Vector3.Lerp(new(.04f), color, metal), Vector3.One,
            MathF.Pow(1 - Math.Clamp(Vector3.Dot(normal, view), 0, 1), 5));
        var gloss = MathF.Pow(nh, 2 + 120 * (1 - rough) * (1 - rough)) * (1 - .65f * rough);
        var ambient = Environment == ShowroomEnvironment.Outdoor ? .56f : .32f;
        var diffuse = (KeyColor ?? Vector3.One) * (.55f * Key * keyGain * MathF.Max(0, Vector3.Dot(normal, keyLight)))
            + (FillColor ?? Vector3.One) * (.23f * Fill * fillGain * MathF.Max(0, Vector3.Dot(normal, fillLight)));
        var reflect = Reflections ? gloss * Key * keyGain * fresnel * (KeyColor ?? Vector3.One) + new Vector3(coat * .24f * MathF.Pow(nh, 85)) : Vector3.Zero;
        if (Hdri != null)
        {
            var rotation = environmentRotation ?? Quaternion.Identity;
            var lighting = Hdri.Lighting;
            diffuse += ambient * occlusion * lighting.Irradiance(Vector3.Transform(normal, rotation));
            if (Reflections)
            {
                var reflected = Vector3.Transform(Vector3.Reflect(-view, normal), rotation);
                reflect += .17f * fresnel * lighting.Reflection(reflected, rough) / (1 + rough);
                if (coat > 0) reflect += coat * .0068f * lighting.Reflection(reflected, .15f);
            }
        }
        else diffuse += new Vector3(ambient * occlusion);
        return Vector3.Clamp((color * diffuse * (1 - .25f * metal) + reflect + emission) * (WhiteGain ?? Vector3.One) * MathF.Pow(2, Exposure),
            Vector3.Zero, Vector3.One);
    }

    private static (Vector3 Direction, float Gain) Light(Vector3 direction, float radius, Vector3 point)
    {
        if (radius == 0) return (direction, 1);
        var delta = direction * radius - point;
        var length = MathF.Max(delta.Length(), .001f);
        var relative = radius / length;
        return (delta / length, relative * relative);
    }
}
