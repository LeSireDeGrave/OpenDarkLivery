// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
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
    private static readonly float[] Linear = Enumerable.Range(0, 256).Select(channel =>
    {
        var value = channel / 255f;
        return value <= .04045f ? value / 12.92f : MathF.Pow((value + .055f) / 1.055f, 2.4f);
    }).ToArray();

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

        var rotation = Rotation(mesh, camera);
        var positions = new Vector3[mesh.Positions.Length];
        var projected = new Projected[mesh.Positions.Length];
        for (var i = 0; i < positions.Length; i++)
        {
            var position = Vector3.Transform(mesh.Positions[i], rotation);
            positions[i] = position;
            projected[i] = Project(position, camera, width, height);
        }

        long samples = 0;
        var source = mesh.Source;
        var order = Enumerable.Range(0, mesh.Faces.Length);
        if (source != null && mode == LiveryPreviewMode.Paint && source.Materials.Any(material => material.Alpha == "BLEND"))
        {
            bool Blends(int i) => source.Material(mesh.Faces[i].Material).Alpha == "BLEND";
            order = order.Where(i => !Blends(i)).Concat(order.Where(Blends)
                .OrderByDescending(i => positions[mesh.Faces[i].A.Position].Z + positions[mesh.Faces[i].B.Position].Z
                    + positions[mesh.Faces[i].C.Position].Z));
        }
        foreach (var index in order)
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
            if (samples > (source == null ? 24_000_000 : 48_000_000))
                throw new InvalidOperationException("Trop de faces superposées. Réduisez le zoom ou simplifiez le modèle.");

            var normal = Vector3.Normalize(Vector3.Cross(positions[face.B.Position] - positions[face.A.Position],
                positions[face.C.Position] - positions[face.A.Position]));
            if (normal.Z > 0) normal = -normal;
            var light = .45f + .43f * Math.Max(0, Vector3.Dot(normal, Key)) + .12f * Math.Max(0, Vector3.Dot(normal, Fill));
            var uvA = mesh.Uvs[face.A.Uv] * a.ReciprocalDepth;
            var uvB = mesh.Uvs[face.B.Uv] * b.ReciprocalDepth;
            var uvC = mesh.Uvs[face.C.Uv] * c.ReciprocalDepth;
            var material = source?.Material(face.Material);
            var painted = face.ActiveUv && texture != null;
            var importedTexture = !painted && mode == LiveryPreviewMode.Paint && material?.Image is { } image
                ? source?.PreviewImage(image) : null;
            var opacityTexture = mode == LiveryPreviewMode.Paint && material?.OpacityImage is { } opacityImage
                ? source?.PreviewImage(opacityImage) : null;
            var hasOriginalMap = importedTexture != null || opacityTexture != null;
            var originalA = hasOriginalMap ? mesh.Uvs[face.A.MaterialUv] * a.ReciprocalDepth : Vector2.Zero;
            var originalB = hasOriginalMap ? mesh.Uvs[face.B.MaterialUv] * b.ReciprocalDepth : Vector2.Zero;
            var originalC = hasOriginalMap ? mesh.Uvs[face.C.MaterialUv] * c.ReciprocalDepth : Vector2.Zero;
            var smooth = source != null && face.A.Normal >= 0 && face.B.Normal >= 0 && face.C.Normal >= 0;
            var nA = smooth ? Vector3.Transform(source!.Normal(face.A.Normal), rotation) * a.ReciprocalDepth : Vector3.Zero;
            var nB = smooth ? Vector3.Transform(source!.Normal(face.B.Normal), rotation) * b.ReciprocalDepth : Vector3.Zero;
            var nC = smooth ? Vector3.Transform(source!.Normal(face.C.Normal), rotation) * c.ReciprocalDepth : Vector3.Zero;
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
                var luminance = light;
                if (smooth && mode == LiveryPreviewMode.Paint)
                {
                    var n = wa * nA + wb * nB + wc * nC;
                    if (n.LengthSquared() > 0) n = Vector3.Normalize(n.Z > 0 ? -n : n);
                    luminance = .45f + .43f * Math.Max(0, Vector3.Dot(n, Key)) + .12f * Math.Max(0, Vector3.Dot(n, Fill));
                }
                if (material != null && mode == LiveryPreviewMode.Paint)
                {
                    var color = material.Color;
                    var original = hasOriginalMap ? (material.Placement ?? ModelTexturePlacement.Default).
                        Map((wa * originalA + wb * originalB + wc * originalC) / z) : Vector2.Zero;
                    if (painted)
                    {
                        var offset = Offset(textureWidth, textureHeight, uv);
                        color = new(Linear[texture![offset]], Linear[texture[offset + 1]], Linear[texture[offset + 2]],
                            color.W * texture[offset + 3] / 255f);
                    }
                    else if (importedTexture != null)
                    {
                        var offset = Offset(importedTexture.Width, importedTexture.Height, original);
                        var rgba = importedTexture.Rgba;
                        color *= new Vector4(Linear[rgba[offset]], Linear[rgba[offset + 1]], Linear[rgba[offset + 2]], rgba[offset + 3] / 255f);
                    }
                    if (opacityTexture != null)
                        color.W *= opacityTexture.Rgba[Offset(opacityTexture.Width, opacityTexture.Height, original)] / 255f;
                    if (material.Alpha == "MASK" && color.W < material.Cutoff || material.Alpha == "BLEND" && color.W <= 0) continue;
                    faceIndices[at] = index;
                    sampledUvs[at] = uv;
                    var highlight = material.Metallic * (1 - material.Roughness) * MathF.Pow(Math.Max(0, MathF.Abs(normal.Z)), 6) * .17f;
                    var shaded = Vector3.Clamp(new Vector3(color.X, color.Y, color.Z) * luminance + new Vector3(highlight), Vector3.Zero, Vector3.One);
                    if (material.Alpha == "BLEND")
                    {
                        var behind = pixels[at];
                        shaded = Vector3.Lerp(new(Linear[(behind >> 16) & 255], Linear[(behind >> 8) & 255],
                            Linear[behind & 255]), shaded, Math.Clamp(color.W, 0, 1));
                    }
                    else depth[at] = z;
                    pixels[at] = Argb(DisplayChannel(shaded.X), DisplayChannel(shaded.Y), DisplayChannel(shaded.Z));
                    if (face.ActiveUv && selection is { } selected && uv.X >= selected.X && uv.X <= selected.Z
                        && uv.Y >= selected.Y && uv.Y <= selected.W) pixels[at] = TintSelection(pixels[at]);
                    continue;
                }
                depth[at] = z;
                faceIndices[at] = index;
                sampledUvs[at] = uv;
                pixels[at] = mode switch
                {
                    LiveryPreviewMode.Wireframe => wa < edgeA || wb < edgeB || wc < edgeC
                        ? Argb(140, 215, 255) : Argb(32, 40, 51),
                    LiveryPreviewMode.Uv when face.ActiveUv => Checker(uv, light),
                    LiveryPreviewMode.Zones => ShadeZone(zones, uv, face.Surface, light),
                    LiveryPreviewMode.Islands when face.ActiveUv => ShadeIsland(mesh.Islands[index], light),
                    _ => Sample(texture, textureWidth, textureHeight, uv, light)
                };
                if (selection is { } box && uv.X >= box.X && uv.X <= box.Z && uv.Y >= box.Y && uv.Y <= box.W)
                    pixels[at] = TintSelection(pixels[at]);
            }
        }
        return new(width, height, pixels, faceIndices, sampledUvs, camera);
    }

    internal static Quaternion Rotation(LiveryObjMesh mesh, LiveryCamera camera) => mesh.Source == null
        ? Quaternion.CreateFromYawPitchRoll(camera.Yaw, camera.Pitch, 0)
        : Quaternion.CreateFromAxisAngle(Vector3.UnitX, camera.Pitch) * Quaternion.CreateFromAxisAngle(Vector3.UnitY, camera.Yaw);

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
        var at = Offset(width, height, uv);
        return Shade(texture[at], texture[at + 1], texture[at + 2], light);
    }

    private static int Offset(int width, int height, Vector2 uv) =>
        (Math.Clamp((int)(uv.Y * height), 0, height - 1) * width + Math.Clamp((int)(uv.X * width), 0, width - 1)) * 4;

    private static int DisplayChannel(float linear) =>
        (int)(255 * (linear <= .0031308f ? 12.92f * linear : 1.055f * MathF.Pow(linear, 1 / 2.4f) - .055f));
}
