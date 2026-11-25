// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Numerics;
using System.Threading;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal enum LiveryPreviewMode { Paint, Uv, Zones, Islands, Wireframe }
internal readonly record struct LiveryCamera(float Yaw, float Pitch, float Distance, Vector2 Pan);
internal sealed record LiveryFrame(int Width, int Height, int[] Pixels, int[] FaceIndices, Vector2[] Uvs, LiveryCamera Camera);

internal static class LiveryPreviewRenderer
{
    internal readonly record struct Projected(Vector2 Screen, float ReciprocalDepth);
    private static readonly Vector3 Key = Vector3.Normalize(new(-.45f, .75f, -.65f));
    private static readonly Vector3 Fill = Vector3.Normalize(new(.9f, .2f, .55f));

    internal static LiveryFrame Render(LiveryObjMesh mesh, byte[]? texture, int textureWidth, int textureHeight,
        LiveryZone[] zones, LiveryCamera camera, LiveryPreviewMode mode, int width, int height, CancellationToken token,
        Vector4? selection = null)
    {
        var pixelCount = width * height;
        var pixels = new int[pixelCount];
        var faceIndices = new int[pixelCount];
        var sampledUvs = new Vector2[pixelCount];
        var depth = new float[pixelCount];
        Array.Fill(faceIndices, -1);
        for (var y = 0; y < height; y++)
        {
            var shade = 37 - 16 * y / height;
            pixels.AsSpan(y * width, width).Fill(Argb(shade, shade + 3, shade + 8));
        }

        var rotation = Quaternion.CreateFromYawPitchRoll(camera.Yaw, camera.Pitch, 0);
        var positions = new Vector3[mesh.Positions.Length];
        var projected = new Projected[mesh.Positions.Length];
        for (var i = 0; i < positions.Length; i++)
        {
            var position = Vector3.Transform(mesh.Positions[i], rotation);
            positions[i] = position;
            projected[i] = Project(position, camera, width, height);
        }

        long samples = 0;
        for (var index = 0; index < mesh.Faces.Length; index++)
        {
            if ((index & 127) == 0) token.ThrowIfCancellationRequested();
            var face = mesh.Faces[index];
            var a = projected[face.A.Position];
            var b = projected[face.B.Position];
            var c = projected[face.C.Position];
            var area = Edge(a.Screen, b.Screen, c.Screen);
            if (Math.Abs(area) < .0001f) continue;
            var left = Math.Max(0, (int)MathF.Floor(Math.Min(a.Screen.X, Math.Min(b.Screen.X, c.Screen.X))));
            var right = Math.Min(width - 1, (int)MathF.Ceiling(Math.Max(a.Screen.X, Math.Max(b.Screen.X, c.Screen.X))));
            var top = Math.Max(0, (int)MathF.Floor(Math.Min(a.Screen.Y, Math.Min(b.Screen.Y, c.Screen.Y))));
            var bottom = Math.Min(height - 1, (int)MathF.Ceiling(Math.Max(a.Screen.Y, Math.Max(b.Screen.Y, c.Screen.Y))));
            if (left > right || top > bottom) continue;
            samples += (long)(right - left + 1) * (bottom - top + 1);
            if (samples > 24_000_000) throw new InvalidOperationException("Trop de faces superposées. Réduisez le zoom ou simplifiez le modèle.");

            var normal = Vector3.Normalize(Vector3.Cross(positions[face.B.Position] - positions[face.A.Position],
                positions[face.C.Position] - positions[face.A.Position]));
            if (normal.Z > 0) normal = -normal;
            var light = .45f + .43f * Math.Max(0, Vector3.Dot(normal, Key)) + .12f * Math.Max(0, Vector3.Dot(normal, Fill));
            var uvA = mesh.Uvs[face.A.Uv] * a.ReciprocalDepth;
            var uvB = mesh.Uvs[face.B.Uv] * b.ReciprocalDepth;
            var uvC = mesh.Uvs[face.C.Uv] * c.ReciprocalDepth;
            var edgeA = 1.2f * Vector2.Distance(b.Screen, c.Screen) / Math.Abs(area);
            var edgeB = 1.2f * Vector2.Distance(c.Screen, a.Screen) / Math.Abs(area);
            var edgeC = 1.2f * Vector2.Distance(a.Screen, b.Screen) / Math.Abs(area);
            for (var y = top; y <= bottom; y++)
            for (var x = left; x <= right; x++)
            {
                var p = new Vector2(x + .5f, y + .5f);
                var wa = Edge(b.Screen, c.Screen, p) / area;
                var wb = Edge(c.Screen, a.Screen, p) / area;
                var wc = 1 - wa - wb;
                if (wa < 0 || wb < 0 || wc < 0) continue;
                var z = wa * a.ReciprocalDepth + wb * b.ReciprocalDepth + wc * c.ReciprocalDepth;
                var at = y * width + x;
                if (z <= depth[at]) continue;
                var uv = (wa * uvA + wb * uvB + wc * uvC) / z;
                depth[at] = z;
                faceIndices[at] = index;
                sampledUvs[at] = uv;
                pixels[at] = mode switch
                {
                    LiveryPreviewMode.Wireframe => wa < edgeA || wb < edgeB || wc < edgeC
                        ? Argb(140, 215, 255) : Argb(32, 40, 51),
                    LiveryPreviewMode.Uv => Checker(uv, light),
                    LiveryPreviewMode.Zones => ShadeZone(zones, uv, face.Surface, light),
                    LiveryPreviewMode.Islands => ShadeIsland(mesh.Islands[index], light),
                    _ => Sample(texture, textureWidth, textureHeight, uv, light)
                };
                if (selection is { } box && uv.X >= box.X && uv.X <= box.Z && uv.Y >= box.Y && uv.Y <= box.W)
                    pixels[at] = TintSelection(pixels[at]);
            }
        }
        return new(width, height, pixels, faceIndices, sampledUvs, camera);
    }

    internal static Projected Project(Vector3 rotated, LiveryCamera camera, int width, int height)
    {
        var focal = Math.Min(width, height) * 1.05f;
        var inverse = 1 / (camera.Distance + rotated.Z);
        return new(new(width * (.5f + camera.Pan.X) + focal * rotated.X * inverse,
            height * (.5f + camera.Pan.Y) - focal * rotated.Y * inverse), inverse);
    }

    internal static LiveryZone? FindZone(LiveryZone[] zones, Vector2 uv, string surface)
    {
        foreach (var zone in zones)
            if ((string.IsNullOrEmpty(zone.Surface) || zone.Surface == surface)
                && uv.X >= zone.U && uv.X <= zone.U + zone.Width && uv.Y >= zone.V && uv.Y <= zone.V + zone.Height)
                return zone;
        return null;
    }

    private static float Edge(Vector2 a, Vector2 b, Vector2 p) => (p.X - a.X) * (b.Y - a.Y) - (p.Y - a.Y) * (b.X - a.X);
    private static int Argb(int r, int g, int b) => unchecked((int)0xff000000) | (r << 16) | (g << 8) | b;
    private static int Shade(int r, int g, int b, float light) => Argb((int)(r * light), (int)(g * light), (int)(b * light));
    private static int Checker(Vector2 uv, float light) =>
        (((int)(uv.X * 16) + (int)(uv.Y * 16)) & 1) == 0 ? Shade(71, 153, 229, light) : Shade(218, 230, 240, light);

    private static int ShadeIsland(int island, float light)
    {
        var value = unchecked((uint)island * 0x9e3779b9u + 0x6f8bf657u);
        return Shade(80 + (int)(value & 127), 80 + (int)((value >> 8) & 127), 80 + (int)((value >> 16) & 127), light);
    }

    private static int TintSelection(int color) =>
        Argb((((color >> 16) & 255) + 90) / 2, (((color >> 8) & 255) + 235) / 2, ((color & 255) + 255) / 2);

    private static int ShadeZone(LiveryZone[] zones, Vector2 uv, string surface, float light) =>
        FindZone(zones, uv, surface) switch
        {
            { Protected: true } => Shade(253, 115, 79, light),
            not null => Shade(82, 217, 185, light),
            _ => Shade(134, 146, 166, light)
        };

    private static int Sample(byte[]? texture, int width, int height, Vector2 uv, float light)
    {
        if (texture == null) return Shade(170, 183, 201, light);
        var x = Math.Clamp((int)(uv.X * width), 0, width - 1);
        var y = Math.Clamp((int)(uv.Y * height), 0, height - 1);
        var at = (y * width + x) * 4;
        return Shade(texture[at], texture[at + 1], texture[at + 2], light);
    }
}
