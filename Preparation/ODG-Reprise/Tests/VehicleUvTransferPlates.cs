// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using OpenDarkLivery.Candidate.Services;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Tests;

internal static class VehicleUvTransferPlates
{
    private const int Atlas = 1024;
    private const int Width = 580;
    private const int Height = 400;

    internal static void Write(string folder, string method, DenseTriangle[] original, DenseTriangle[] transfer,
        IReadOnlyDictionary<string, DenseCamera> cameras, CancellationToken token)
    {
        using var atlas = CreateAtlas(original);
        File.WriteAllBytes(Path.Combine(folder, "mire.png"), StudioMediaRenderer.Encode(atlas, false));
        var texture = atlas.Pixels;
        var selected = new[] { "haut-000", "milieu-015", "bas-090", "bas-270", "milieu-195" };
        foreach (var view in selected.Where(cameras.ContainsKey))
        {
            var camera = cameras[view];
            var x = Width / (double)camera.Width;
            var y = Height / (double)camera.Height;
            camera = camera with { Width = Width, Height = Height, Fx = camera.Fx * x, Fy = camera.Fy * y,
                Cx = camera.Cx * x, Cy = camera.Cy * y };
            using var sheet = new SKBitmap(Width * 2, Height + 28);
            using var canvas = new SKCanvas(sheet);
            using var reference = Render(original, camera, texture, token);
            using var candidate = Render(transfer, camera, texture, token);
            using var brush = new SKPaint { Color = SKColors.White, IsAntialias = true };
            using var font = new SKFont(SKTypeface.Default, 15);
            canvas.Clear(new SKColor(20, 24, 31));
            canvas.DrawBitmap(reference, 0, 0);
            canvas.DrawBitmap(candidate, Width, 0);
            canvas.DrawText("Atlas de référence", 12, Height + 19, SKTextAlign.Left, font, brush);
            canvas.DrawText("Atlas transféré", Width + 12, Height + 19, SKTextAlign.Left, font, brush);
            File.WriteAllBytes(Path.Combine(folder, method + "-" + view + ".png"), StudioMediaRenderer.Encode(sheet, false));
        }
    }

    private static SKBitmap CreateAtlas(DenseTriangle[] reference)
    {
        var image = new SKBitmap(Atlas, Atlas, SKColorType.Bgra8888, SKAlphaType.Opaque);
        var pixels = new SKColor[Atlas * Atlas];
        Array.Fill(pixels, new SKColor(28, 38, 51));
        foreach (var face in reference)
        {
            if (face.Ua is not { } a || face.Ub is not { } b || face.Uc is not { } c) continue;
            AutoMeshDenseQualification.Raster(a * Atlas, b * Atlas, c * Atlas, Atlas, Atlas, (x, y, i, j, k) =>
            {
                var p = face.A * i + face.B * j + face.C * k;
                var diagonal = p.X * .47f + p.Z;
                var stripe = diagonal - MathF.Floor(diagonal + .5f);
                var grid = x % 48 <= 1 || y % 48 <= 1;
                pixels[y * Atlas + x] = grid ? new(121, 164, 198) : MathF.Abs(stripe) < .085f ? new(244, 152, 41)
                    : MathF.Abs(stripe + .113f) < .014f ? new(242, 245, 240) : new(35, 91, 172);
            });
        }
        image.Pixels = pixels;
        using var canvas = new SKCanvas(image);
        using var brush = new SKPaint { IsAntialias = true, StrokeWidth = 2 };
        using var font = new SKFont(SKTypeface.Default, 22);
        for (var y = 52; y < Atlas - 28; y += 84)
        for (var x = 56; x < Atlas - 38; x += 87)
        {
            if (pixels[y * Atlas + x] == new SKColor(28, 38, 51)) continue;
            brush.Color = new(228, 249, 216);
            brush.IsStroke = true;
            canvas.DrawCircle(x, y, 19, brush);
            brush.IsStroke = false;
            using var chevron = new SKPath();
            chevron.MoveTo(x + 16, y - 22);
            chevron.LineTo(x + 39, y - 6);
            chevron.LineTo(x + 26, y - 4);
            chevron.LineTo(x + 28, y + 3);
            chevron.Close();
            canvas.DrawPath(chevron, brush);
            canvas.DrawText("37", x, y + 8, SKTextAlign.Center, font, brush);
            font.Size = 12;
            canvas.DrawText("ODL RACING", x + 1, y + 33, SKTextAlign.Center, font, brush);
            font.Size = 22;
        }
        return image;
    }

    private static SKBitmap Render(DenseTriangle[] triangles, DenseCamera camera, SKColor[] texture, CancellationToken token)
    {
        var depth = new float[Width * Height];
        var pixels = new SKColor[depth.Length];
        Array.Fill(pixels, new SKColor(20, 24, 31));
        var light = Vector3.Normalize(new(.35f, .8f, .42f));
        foreach (var face in triangles)
        {
            token.ThrowIfCancellationRequested();
            if (Projection(face.A) is not { } a || Projection(face.B) is not { } b || Projection(face.C) is not { } c) continue;
            var normal = VehicleUvSurfaceMatch.Face(face).Normal;
            if (!float.IsFinite(normal.X)) continue;
            var shade = .62f + .38f * MathF.Max(0, Vector3.Dot(normal, light));
            AutoMeshDenseQualification.Raster(a.Pixel, b.Pixel, c.Pixel, Width, Height, (x, y, u, v, w) =>
            {
                var index = y * Width + x;
                var z = a.Depth * u + b.Depth * v + c.Depth * w;
                if (z <= depth[index]) return;
                depth[index] = z;
                var color = new SKColor(112, 121, 134);
                if (face.Ua is { } p && face.Ub is { } q && face.Uc is { } r)
                {
                    var uv = (p * (u * a.Depth) + q * (v * b.Depth) + r * (w * c.Depth)) / z * Atlas;
                    color = texture[Math.Clamp((int)uv.Y, 0, Atlas - 1) * Atlas + Math.Clamp((int)uv.X, 0, Atlas - 1)];
                }
                pixels[index] = new((byte)(color.Red * shade), (byte)(color.Green * shade), (byte)(color.Blue * shade));
            });
        }
        return new SKBitmap(Width, Height, SKColorType.Bgra8888, SKAlphaType.Opaque) { Pixels = pixels };

        (Vector2 Pixel, float Depth)? Projection(Vector3 point)
        {
            if (camera.Project(point) is not { } p) return null;
            return (p, 1 / (Vector3.Transform(point, camera.Rotation) + camera.Translation).Z);
        }
    }
}
