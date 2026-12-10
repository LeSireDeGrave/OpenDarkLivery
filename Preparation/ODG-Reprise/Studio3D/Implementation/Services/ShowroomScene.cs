// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Numerics;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal enum ShowroomEnvironment { Dark, Light, Outdoor, Transparent, Image }
internal enum ShowroomFinish { Original, Matte, Satin, Gloss, Metallic, Carbon, Glass }
internal sealed record StudioAtlasTexture(int Material, int Uv, int Width, int Height, byte[] Pixels,
    byte[]? Previous = null, Avalonia.PixelRect? Dirty = null, StudioChannelPaint? Channels = null);

internal sealed record ShowroomScene(ShowroomEnvironment Environment = ShowroomEnvironment.Dark,
    ShowroomFinish Finish = ShowroomFinish.Original, float Exposure = 0, float Key = 1, float Fill = 1,
    float LightAngle = 0, bool Floor = false, bool Shadow = true, bool Reflections = true,
    ImagePixels? Background = null, ShowroomHdri? Hdri = null, Vector3? KeyDirection = null, Vector3? FillDirection = null,
    Vector3? KeyColor = null, Vector3? FillColor = null, Vector3? WhiteGain = null, float KeyDistance = 0, float FillDistance = 0)
{
    internal Vector3 Shade(Vector3 color, Vector3 normal, Vector3 view, Vector3 key, Vector3 fill,
        float metallic, float roughness, float occlusion, Vector3 emission, float coat, Vector3 point = default,
        Quaternion? environmentRotation = null, float coatRoughness = .15f)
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
        var half = keyLight + view;
        var nh = half.LengthSquared() > 1e-8f ? MathF.Max(0, Vector3.Dot(normal, Vector3.Normalize(half))) : 0;
        var grazing = MathF.Pow(1 - Math.Clamp(Vector3.Dot(normal, view), 0, 1), 5);
        var fresnel = Vector3.Lerp(Vector3.Lerp(new(.04f), color, metal), Vector3.One, grazing);
        var gloss = MathF.Pow(nh, 2 + 120 * (1 - rough) * (1 - rough)) * (1 - .65f * rough);
        var ambient = Environment == ShowroomEnvironment.Outdoor ? .56f : .32f;
        var diffuse = (KeyColor ?? Vector3.One) * (.55f * Key * keyGain * MathF.Max(0, Vector3.Dot(normal, keyLight)))
            + (FillColor ?? Vector3.One) * (.23f * Fill * fillGain * MathF.Max(0, Vector3.Dot(normal, fillLight)));
        coatRoughness = Math.Clamp(coatRoughness,0,1);
        var film = Reflections ? Math.Clamp(coat,0,1) * (.04f + .96f*grazing) : 0;
        var coatSmoothness = 1 - coatRoughness;
        var lamp = Key * keyGain * (KeyColor ?? Vector3.One);
        var reflect = Reflections ? gloss * fresnel * lamp : Vector3.Zero;
        var clearcoat = film > 0
            ? film * .70f * (1 - .65f * coatRoughness) * MathF.Pow(nh,2 + 115 * coatSmoothness * coatSmoothness) * lamp
            : Vector3.Zero;
        if (Hdri != null)
        {
            var rotation = environmentRotation ?? Quaternion.Identity;
            var lighting = Hdri.Lighting;
            diffuse += ambient * occlusion * lighting.Irradiance(Vector3.Transform(normal, rotation));
            if (Reflections)
            {
                var reflected = Vector3.Transform(Vector3.Reflect(-view, normal), rotation);
                reflect += .17f * fresnel * lighting.Reflection(reflected, rough) / (1 + rough);
                if (film > 0) clearcoat += .17f * film * lighting.Reflection(reflected,coatRoughness) / (1 + coatRoughness);
            }
        }
        else diffuse += new Vector3(ambient * occlusion);
        var substrate = color * diffuse * (1 - .25f * metal) + reflect;
        return Vector3.Clamp((substrate * (1-film) + clearcoat + emission) * (WhiteGain ?? Vector3.One) * MathF.Pow(2, Exposure),
            Vector3.Zero, Vector3.One);
    }

    internal static float GlassOpacity(Vector3 normal, bool reflections) =>
        .32f + (reflections ? .60f * MathF.Pow(1 - Math.Clamp(-normal.Z,0,1),5) : 0);

    internal static float CarbonWeave(Vector3 point, Vector3 normal, float footprint)
    {
        var blend = Vector3.Abs(normal);
        blend *= blend;
        var strength = 1 - Math.Clamp((footprint * 145 - .2f) / .8f, 0, 1);
        var weave = Vector3.Dot(blend, new(Weave(point.Y, point.Z), Weave(point.X, point.Z), Weave(point.X, point.Y)));
        return .74f + .23f * strength * weave;

        static float Weave(float u, float v)
        {
            var x = (int)MathF.Floor(u * 145);
            var y = (int)MathF.Floor(v * 145);
            var thread = ((x - y) & 3) < 2;
            return (thread ? 1f : -1f) * (.55f + .45f * MathF.Cos(MathF.Tau * 145 * (thread ? u : v)));
        }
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
