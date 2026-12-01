// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Views;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Services;

internal sealed class StudioMediaRenderer(LiveryPreviewControl view, StudioAtlasTexture? active, StudioAtlasTexture[] other)
{
    internal async Task<byte[]> Capture(StudioShot shot, ShowroomScene scene, int width, int height, bool jpeg,
        bool transparent, CancellationToken token)
    {
        var camera = shot.Camera;
        if (shot.Aperture == 0 || shot.Samples == 1)
            return await view.CaptureShowroom(width, height, jpeg, transparent, active, other, camera, scene, shot.Antialias, token);

        var bytes = RasterMemoryBudget.PixelBytes(width, height);
        if (bytes > Array.MaxLength)
            throw new InvalidOperationException("La profondeur de champ dépasse la capacité du tampon contigu.");
        using var memory = RasterMemoryBudget.Reserve(checked(bytes * 12 + RasterMemoryBudget.WorkspaceBytes), width, height);
        var sum = new float[(int)bytes];
        for (var i = 0; i < shot.Samples; i++)
        {
            token.ThrowIfCancellationRequested();
            var rotation = i * Math.PI * (3 - Math.Sqrt(5));
            var radius = shot.Aperture * Math.Sqrt((i + .5) / shot.Samples);
            var location = new Vector2((float)(Math.Cos(rotation) * radius), (float)(Math.Sin(rotation) * radius));
            var sample = await view.CaptureShowroom(width, height, false, transparent, active, other,
                camera with { OpticalOffset = location, FocusDepth = (float)shot.Focus }, scene, shot.Antialias, token);
            await Task.Run(() => Accumulate(sample, sum, token), token);
        }
        return await Task.Run(() =>
        {
            using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
            var pixels = bitmap.GetPixelSpan();
            for (var i = 0; i < pixels.Length; i++)
                pixels[i] = (byte)Math.Clamp(MathF.Round(sum[i] / shot.Samples), 0, 255);
            return Encode(bitmap, jpeg);
        }, token);
    }

    private static void Accumulate(byte[] photo, float[] sum, CancellationToken token)
    {
        using var decoded = SKBitmap.Decode(photo) ?? throw new InvalidOperationException("Image d’échantillonnage invalide.");
        using var rgba = new SKBitmap(new SKImageInfo(decoded.Width, decoded.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(rgba))
        {
            canvas.Clear(SKColors.Transparent);
            canvas.DrawBitmap(decoded, 0, 0);
            canvas.Flush();
        }
        var pixels = rgba.GetPixelSpan();
        for (var i = 0; i < pixels.Length; i++)
        {
            if ((i & 65535) == 0) token.ThrowIfCancellationRequested();
            sum[i] += pixels[i];
        }
    }

    internal static byte[] Encode(SKBitmap bitmap, bool jpeg)
    {
        using var encoded = bitmap.Encode(jpeg ? SKEncodedImageFormat.Jpeg : SKEncodedImageFormat.Png, jpeg ? 94 : 100)
            ?? throw new InvalidOperationException("Encodage de l’image impossible.");
        return encoded.ToArray();
    }

    internal static ShowroomScene Light(StudioShot shot, ImagePixels? photo, ShowroomHdri? hdri)
    {
        var backdrop = shot.Backdrop switch
        {
            StudioBackdrop.Light => ShowroomEnvironment.Light,
            StudioBackdrop.Outdoor or StudioBackdrop.Circuit => ShowroomEnvironment.Outdoor,
            StudioBackdrop.Photo => ShowroomEnvironment.Image,
            _ => ShowroomEnvironment.Dark
        };
        var reference = Temperature(6500);
        return new(backdrop, Exposure: (float)shot.Exposure, Key: (float)shot.KeyPower, Fill: (float)shot.FillPower,
            Floor: true, Shadow: shot.Shadows, Reflections: shot.Reflections, Background: photo, Hdri: hdri,
            KeyDirection: Direction(shot.KeyAngle, shot.KeyHeight), FillDirection: Direction(shot.FillAngle, shot.FillHeight),
            KeyColor: Temperature(shot.KeyTemperature) / reference, FillColor: Temperature(shot.FillTemperature) / reference,
            WhiteGain: reference / Temperature(shot.WhiteBalance), KeyDistance: (float)shot.KeyDistance, FillDistance: (float)shot.FillDistance);
    }

    private static Vector3 Direction(double azimuth, double elevation)
    {
        var (s, c) = MathF.SinCos(StudioShot.Radians(azimuth));
        var (y, r) = MathF.SinCos(StudioShot.Radians(elevation));
        return new(s * r, y, -c * r);
    }

    private static Vector3 Temperature(double kelvins)
    {
        var t = Math.Max(1, kelvins / 100);
        var r = t <= 66 ? 255 : 329.698727446 * Math.Pow(t - 60, -.1332047592);
        var g = t <= 66 ? 99.4708025861 * Math.Log(t) - 161.1195681661 : 288.1221695283 * Math.Pow(t - 60, -.0755148492);
        var b = t >= 66 ? 255 : t <= 19 ? 0 : 138.5177312231 * Math.Log(t - 10) - 305.0447927307;
        static float Channel(double v) => MathF.Pow((float)Math.Clamp(v / 255, .02, 1), 2.2f);
        return new(Channel(r), Channel(g), Channel(b));
    }
}
