// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal enum LiveryPreviewMode { Paint, Uv, Zones, Islands, Wireframe, Neutral }
internal readonly record struct LiveryCamera(float Yaw, float Pitch, float Distance, Vector2 Pan, bool Orthographic = false,
    float FramingScale = 1, float Roll = 0, Vector2 OpticalOffset = default, float FocusDepth = 1, Vector2 Translation = default);
internal sealed record LiveryFrame(int Width, int Height, int[] Pixels, int[] FaceIndices, Vector2[] Uvs, LiveryCamera Camera);

internal static class LiveryPreviewRenderer
{
    internal readonly record struct Projected(Vector2 Screen, float ReciprocalDepth, float Weight);
    private readonly record struct SurfaceMap(ImagePixels Image, ModelPbrMap Binding, Vector2 A, Vector2 B, Vector2 C, bool Filtered)
    {
        internal Vector3 Sample(float a, float b, float c, float weight, bool srgb = false)
        {
            var uv = Binding.Placement.Map((a * A + b * B + c * C) / weight);
            var point = TextureColor(Image.Rgba, Image.Width, Image.Height, uv, Filtered, srgb);
            return new(point.X, point.Y, point.Z);
        }
    }
    private static readonly Vector3 Key = Vector3.Normalize(new(-.45f, .75f, -.65f));
    private static readonly Vector3 Fill = Vector3.Normalize(new(.9f, .2f, .55f));
    private static readonly float[] Linear = Enumerable.Range(0, 256).Select(channel =>
    {
        var value = channel / 255f;
        return value <= .04045f ? value / 12.92f : MathF.Pow((value + .055f) / 1.055f, 2.4f);
    }).ToArray();

    internal static LiveryFrame Render(LiveryObjMesh mesh, byte[]? texture, int textureWidth, int textureHeight,
        LiveryZone[] zones, LiveryCamera camera, LiveryPreviewMode mode, int width, int height, CancellationToken token,
        Vector4? selection = null, ShowroomScene? scene = null, bool capture = false, bool opaque = false,
        StudioAtlasTexture[]? otherAtlases = null, bool filteredTextures = false)
    {
        mesh = StudioScenery.ClipForSoftware(mesh, camera);
        var pixelCount = checked(width * height);
        var pixels = new int[pixelCount];
        var faceIndices = capture ? [] : new int[pixelCount];
        var sampledUvs = capture ? [] : new Vector2[pixelCount];
        var depth = new float[pixelCount];
        Array.Fill(faceIndices, -1);
        var rotation = Rotation(mesh, camera);
        var positions = new Vector3[mesh.Positions.Length];
        var projected = new Projected[mesh.Positions.Length];
        for (var i = 0; i < positions.Length; i++)
        {
            var position = Vector3.Transform(mesh.Positions[i], rotation);
            positions[i] = position;
            projected[i] = Project(position, camera, width, height);
        }
        DrawBackground(pixels, width, height, projected, scene, opaque, token);
        var lightRotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, scene?.LightAngle ?? 0);
        var environmentRotation = Quaternion.Conjugate(lightRotation) * Quaternion.Conjugate(rotation);
        var key = scene?.KeyDirection is { } primary ? Vector3.Transform(primary, rotation) : Vector3.Transform(Key, lightRotation);
        var fill = scene?.FillDirection is { } secondary ? Vector3.Transform(secondary, rotation) : Vector3.Transform(Fill, lightRotation);

        var source = mesh.Source;
        var atlases = otherAtlases?.ToDictionary(atlas => atlas.Material);
        var originalFinish = scene is { Finish: not ShowroomFinish.Original }
            ? scene with { Finish = ShowroomFinish.Original } : scene;
        var order = Enumerable.Range(0, mesh.Faces.Length);
        var glass = scene?.Finish == ShowroomFinish.Glass;
        if (source != null && mode == LiveryPreviewMode.Paint && (glass || source.Materials.Any(material => material.Alpha == "BLEND")))
        {
            bool Blends(int i) => source.Material(mesh.Faces[i].Material).Alpha == "BLEND" || glass && mesh.Faces[i].ActiveUv;
            order = order.Where(i => !Blends(i)).Concat(order.Where(Blends)
                .OrderByDescending(i => positions[mesh.Faces[i].A.Position].Z + positions[mesh.Faces[i].B.Position].Z
                    + positions[mesh.Faces[i].C.Position].Z));
        }
        var bandCount = Math.Min(Environment.ProcessorCount, Math.Max(1, pixelCount / 1_500_000));
        if (bandCount == 1) DrawBand(order, 0, height);
        else
        {
            var ordered = order.ToArray();
            Parallel.For(0, bandCount, new ParallelOptions { CancellationToken = token }, band =>
                DrawBand(ordered, (int)((long)band * height / bandCount), (int)((long)(band + 1) * height / bandCount)));
        }
        return new(width, height, pixels, faceIndices, sampledUvs, camera);

        void DrawBand(System.Collections.Generic.IEnumerable<int> sequence, int firstRow, int endRow)
        {
        foreach (var index in sequence)
        {
            if ((index & 127) == 0) token.ThrowIfCancellationRequested();
            var face = mesh.Faces[index];
            if (scene?.Environment == ShowroomEnvironment.Transparent && mesh.IsScenery(face.Material)) continue;
            var a = projected[face.A.Position];
            var b = projected[face.B.Position];
            var c = projected[face.C.Position];
            var area = Edge(a.Screen, b.Screen, c.Screen);
            if (Math.Abs(area) < .0001f) continue;
            var left = Math.Max(0, (int)MathF.Floor(Math.Min(a.Screen.X, Math.Min(b.Screen.X, c.Screen.X))));
            var right = Math.Min(width - 1, (int)MathF.Ceiling(Math.Max(a.Screen.X, Math.Max(b.Screen.X, c.Screen.X))));
            var top = Math.Max(firstRow, (int)MathF.Floor(Math.Min(a.Screen.Y, Math.Min(b.Screen.Y, c.Screen.Y))));
            var bottom = Math.Min(endRow - 1, (int)MathF.Ceiling(Math.Max(a.Screen.Y, Math.Max(b.Screen.Y, c.Screen.Y))));
            if (left > right || top > bottom) continue;

            var normal = Vector3.Normalize(Vector3.Cross(positions[face.B.Position] - positions[face.A.Position],
                positions[face.C.Position] - positions[face.A.Position]));
            if (normal.Z > 0) normal = -normal;
            var light = .45f + .43f * Math.Max(0, Vector3.Dot(normal, Key)) + .12f * Math.Max(0, Vector3.Dot(normal, Fill));
            var uvA = mesh.Uvs[face.A.Uv] * a.Weight;
            var uvB = mesh.Uvs[face.B.Uv] * b.Weight;
            var uvC = mesh.Uvs[face.C.Uv] * c.Weight;
            var material = mesh.Material(face.Material);
            var libreCorsa = mesh.LibreCorsaFaces is { } projections && index < projections.Length ? projections[index] : null;
            var painted = (face.ActiveUv || libreCorsa != null) && texture != null;
            var other = atlases?.GetValueOrDefault(face.Material);
            var otherUv = other != null && face.SourceTriangle >= 0 ? source?.PaintTriangleUvs(face.SourceTriangle, other.Uv) : null;
            var importedTexture = !painted && otherUv == null && mode == LiveryPreviewMode.Paint && material?.Image is { } image
                ? source?.PreviewImage(image) : null;
            var opacityTexture = mode == LiveryPreviewMode.Paint && material?.OpacityImage is { } opacityImage
                ? source?.PreviewImage(opacityImage) : null;
            var hasOriginalMap = importedTexture != null || opacityTexture != null;
            var originalA = hasOriginalMap ? mesh.Uvs[face.A.MaterialUv] * a.Weight : Vector2.Zero;
            var originalB = hasOriginalMap ? mesh.Uvs[face.B.MaterialUv] * b.Weight : Vector2.Zero;
            var originalC = hasOriginalMap ? mesh.Uvs[face.C.MaterialUv] * c.Weight : Vector2.Zero;
            var smooth = source != null && face.A.Normal >= 0 && face.B.Normal >= 0 && face.C.Normal >= 0;
            var nA = smooth ? Vector3.Transform(source!.Normal(face.A.Normal), rotation) * a.Weight : Vector3.Zero;
            var nB = smooth ? Vector3.Transform(source!.Normal(face.B.Normal), rotation) * b.Weight : Vector3.Zero;
            var nC = smooth ? Vector3.Transform(source!.Normal(face.C.Normal), rotation) * c.Weight : Vector3.Zero;
            var pbr = scene != null && mode == LiveryPreviewMode.Paint ? material?.Pbr : null;
            var tintedFinish = face.ActiveUv ? scene : originalFinish;
            var metalMap = Map(pbr?.MetalRoughness);
            var normalMap = Map(pbr?.Normal);
            var aoMap = Map(pbr?.Occlusion);
            var emissiveMap = Map(pbr?.Emissive);
            var coatMap = Map(pbr?.Coat);
            var coatRoughnessMap = Map(pbr?.CoatRoughness);
            var tangent = Vector3.Zero;
            var handedness = 1f;
            if (normalMap is { } mapped)
            {
                var du = mapped.B / b.Weight - mapped.A / a.Weight;
                var dv = mapped.C / c.Weight - mapped.A / a.Weight;
                var determinant = du.X * dv.Y - du.Y * dv.X;
                if (MathF.Abs(determinant) > 1e-10f)
                {
                    handedness = MathF.Sign(determinant);
                    tangent = Vector3.Normalize((dv.Y * (positions[face.B.Position] - positions[face.A.Position])
                        - du.Y * (positions[face.C.Position] - positions[face.A.Position])) * handedness);
                }
            }
            var edgeA = 1.2f * Vector2.Distance(b.Screen, c.Screen) / Math.Abs(area);
            var edgeB = 1.2f * Vector2.Distance(c.Screen, a.Screen) / Math.Abs(area);
            var edgeC = 1.2f * Vector2.Distance(a.Screen, b.Screen) / Math.Abs(area);
            var carbon = tintedFinish?.Finish == ShowroomFinish.Carbon
                || pbr?.ProceduralCarbon == true && tintedFinish?.Finish == ShowroomFinish.Original;
            var (modelA, modelB, modelC) = (mesh.Positions[face.A.Position], mesh.Positions[face.B.Position], mesh.Positions[face.C.Position]);
            var carbonNormal = carbon ? Vector3.Normalize(Vector3.Cross(modelB - modelA, modelC - modelA)) : default;
            var carbonFootprint = carbon ? Math.Max(Vector3.Distance(modelA, modelB) / Math.Max(.5f, Vector2.Distance(a.Screen, b.Screen)),
                Vector3.Distance(modelA, modelC) / Math.Max(.5f, Vector2.Distance(a.Screen, c.Screen))) : 0;
            for (var y = top; y <= bottom; y++)
            {
            if ((y & 31) == 0) token.ThrowIfCancellationRequested();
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
                var weight = camera.Orthographic ? 1 : z;
                var uv = (wa * uvA + wb * uvB + wc * uvC) / weight;
                var luminance = light;
                var pixelNormal = normal;
                if (smooth && mode == LiveryPreviewMode.Paint)
                {
                    var n = wa * nA + wb * nB + wc * nC;
                    if (n.LengthSquared() > 0) n = Vector3.Normalize(n.Z > 0 ? -n : n);
                    if (n != Vector3.Zero) pixelNormal = n;
                    luminance = .45f + .43f * Math.Max(0, Vector3.Dot(n, Key)) + .12f * Math.Max(0, Vector3.Dot(n, Fill));
                }
                if (material != null && mode == LiveryPreviewMode.Paint)
                {
                    var color = material.Color;
                    var original = hasOriginalMap ? (material.Placement ?? ModelTexturePlacement.Default).
                        Map((wa * originalA + wb * originalB + wc * originalC) / weight) : Vector2.Zero;
                    if (painted)
                    {
                        var texel = libreCorsa is { } projectedFace
                            ? LibreCorsaColor(projectedFace.At(new Vector3(wa * a.Weight, wb * b.Weight, wc * c.Weight) / weight, area < 0),
                                texture!, textureWidth, textureHeight, filteredTextures)
                            : TextureColor(texture!, textureWidth, textureHeight, uv, filteredTextures);
                        color = texel with { W = color.W * texel.W };
                    }
                    else if (otherUv is { } map && other != null)
                    {
                        var coordinate = (wa * a.Weight * map.A + wb * b.Weight * map.B + wc * c.Weight * map.C) / weight;
                        var texel = TextureColor(other.Pixels, other.Width, other.Height, coordinate, filteredTextures);
                        color = texel with { W = color.W * texel.W };
                    }
                    else if (importedTexture != null)
                    {
                        color *= TextureColor(importedTexture.Rgba, importedTexture.Width, importedTexture.Height, original, filteredTextures);
                    }
                    if (opacityTexture != null)
                        color.W *= opacityTexture.Rgba[Offset(opacityTexture.Width, opacityTexture.Height, original)] / 255f;
                    if (material.Alpha == "MASK" && color.W < material.Cutoff || material.Alpha == "BLEND" && color.W <= 0) continue;
                    if (!capture) { faceIndices[at] = index; sampledUvs[at] = uv; }
                    var highlight = material.Metallic * (1 - material.Roughness) * MathF.Pow(Math.Max(0, MathF.Abs(normal.Z)), 6) * .17f;
                    var rgb = new Vector3(color.X, color.Y, color.Z);
                    var shaded = Vector3.Clamp(rgb * luminance + new Vector3(highlight), Vector3.Zero, Vector3.One);
                    if (tintedFinish != null)
                    {
                        var mr = metalMap?.Sample(wa, wb, wc, weight) ?? Vector3.One;
                        var occlusion = aoMap is { } ao ? 1 + ao.Binding.Strength * (ao.Sample(wa, wb, wc, weight).X - 1) : 1;
                        var emission = (pbr?.Emission ?? Vector3.Zero) * (emissiveMap?.Sample(wa, wb, wc, weight, srgb: true) ?? Vector3.One);
                        if (normalMap is { } nm && tangent != Vector3.Zero)
                        {
                            var texel = 2 * nm.Sample(wa, wb, wc, weight) - Vector3.One;
                            var t = tangent - Vector3.Dot(pixelNormal, tangent) * pixelNormal;
                            if (t.LengthSquared() > 1e-8f)
                            {
                                t = Vector3.Normalize(t);
                                var perturbation = nm.Binding.Strength * (texel.X * t + texel.Y * handedness * Vector3.Cross(pixelNormal, t))
                                    + texel.Z * pixelNormal;
                                if (perturbation.LengthSquared() > 1e-8f) pixelNormal = Vector3.Normalize(perturbation);
                            }
                        }
                        if (carbon && float.IsFinite(carbonNormal.X))
                            rgb *= ShowroomScene.CarbonWeave((wa * a.Weight * modelA + wb * b.Weight * modelB
                                + wc * c.Weight * modelC) / weight, carbonNormal, carbonFootprint);
                        shaded = pbr?.Unlit == true && tintedFinish.Finish == ShowroomFinish.Original
                            ? Vector3.Clamp(rgb * (tintedFinish.WhiteGain ?? Vector3.One) * MathF.Pow(2, tintedFinish.Exposure), Vector3.Zero, Vector3.One)
                            : tintedFinish.Shade(rgb, pixelNormal, -Vector3.UnitZ, key, fill,
                                Math.Clamp(material.Metallic * mr.Z, 0, 1), Math.Clamp(material.Roughness * mr.Y, 0, 1),
                                Math.Clamp(occlusion, 0, 1), emission, (pbr?.Clearcoat ?? 0) * (coatMap?.Sample(wa, wb, wc, weight).X ?? 1),
                                tintedFinish.KeyDistance > 0 || tintedFinish.FillDistance > 0
                                    ? (positions[face.A.Position] * wa + positions[face.B.Position] * wb + positions[face.C.Position] * wc) / weight
                                    : default, environmentRotation, (pbr?.ClearcoatRoughness ?? .15f)
                                        * (coatRoughnessMap?.Sample(wa, wb, wc, weight).Y ?? 1));
                    }
                    if (scene?.Shadow == true && mesh.ContactShadow is { } contact && mesh.IsScenery(face.Material))
                        shaded *= contact.At((mesh.Positions[face.A.Position] * wa + mesh.Positions[face.B.Position] * wb
                            + mesh.Positions[face.C.Position] * wc) / weight);
                    var alpha = 1f;
                    if (material.Alpha == "BLEND" || glass && face.ActiveUv)
                    {
                        var behind = pixels[at];
                        alpha = Math.Clamp(glass && face.ActiveUv
                            ? color.W * ShowroomScene.GlassOpacity(pixelNormal,scene!.Reflections) : color.W, 0, 1);
                        var under = (uint)behind >> 24;
                        var combined = alpha + under / 255f * (1 - alpha);
                        shaded = Vector3.Lerp(new(Linear[(behind >> 16) & 255], Linear[(behind >> 8) & 255],
                            Linear[behind & 255]), shaded, combined > 0 ? alpha / combined : 0);
                        alpha = combined;
                    }
                    else depth[at] = z;
                    pixels[at] = (int)(alpha * 255 + .5f) << 24 | DisplayChannel(shaded.X) << 16
                        | DisplayChannel(shaded.Y) << 8 | DisplayChannel(shaded.Z);
                    if (face.ActiveUv && selection is { } selected && uv.X >= selected.X && uv.X <= selected.Z
                        && uv.Y >= selected.Y && uv.Y <= selected.W) pixels[at] = TintSelection(pixels[at]);
                    continue;
                }
                depth[at] = z;
                if (!capture) { faceIndices[at] = index; sampledUvs[at] = uv; }
                pixels[at] = mode switch
                {
                    LiveryPreviewMode.Wireframe => wa < edgeA || wb < edgeB || wc < edgeC
                        ? Argb(140, 215, 255) : Argb(32, 40, 51),
                    LiveryPreviewMode.Uv when face.ActiveUv => Checker(uv, light),
                    LiveryPreviewMode.Zones => ShadeZone(zones, uv, face.Surface, light),
                    LiveryPreviewMode.Islands when face.ActiveUv => ShadeIsland(mesh.Islands[index], light),
                    LiveryPreviewMode.Neutral when scene != null => Shade(196, 198, 203,
                        Math.Clamp((.36f + .46f * scene.Key * Math.Max(0, Vector3.Dot(normal, key))
                            + .17f * scene.Fill * Math.Max(0, Vector3.Dot(normal, fill))) * MathF.Pow(2, scene.Exposure), 0, 1)),
                    LiveryPreviewMode.Neutral => Shade(196, 198, 203, light),
                    _ => Sample(texture, textureWidth, textureHeight, uv, light)
                };
                if (selection is { } box && uv.X >= box.X && uv.X <= box.Z && uv.Y >= box.Y && uv.Y <= box.W)
                    pixels[at] = TintSelection(pixels[at]);
            }
            }

            SurfaceMap? Map(ModelPbrMap? binding)
            {
                if (binding == null || face.SourceTriangle < 0 || source?.TriangleUvs(face.SourceTriangle, binding.Uv) is not { } uvs
                    || source.PreviewImage(binding.Image) is not { } mappedTexture) return null;
                return new(mappedTexture, binding, uvs.A * a.Weight, uvs.B * b.Weight, uvs.C * c.Weight, filteredTextures);
            }
        }
        }
    }

    internal static Quaternion Rotation(LiveryObjMesh mesh, LiveryCamera camera) =>
        Quaternion.CreateFromAxisAngle(Vector3.UnitZ, camera.Roll) * (mesh.Source == null
            ? Quaternion.CreateFromYawPitchRoll(camera.Yaw, camera.Pitch, 0)
            : Quaternion.CreateFromAxisAngle(Vector3.UnitX, camera.Pitch) * Quaternion.CreateFromAxisAngle(Vector3.UnitY, camera.Yaw));

    internal static Projected Project(Vector3 rotated, LiveryCamera camera, int width, int height)
    {
        var focal = FocalLength(camera, width, height);
        var inverse = 1 / (camera.Distance + rotated.Z);
        var scale = camera.Orthographic ? 1 / camera.Distance : inverse;
        var offset = camera.OpticalOffset * ((camera.Distance + rotated.Z) / camera.FocusDepth - 1) - camera.Translation;
        return new(new(width * (.5f + camera.Pan.X) + focal * (rotated.X + offset.X) * scale,
            height * (.5f + camera.Pan.Y) - focal * (rotated.Y + offset.Y) * scale), camera.Orthographic ? 20 - rotated.Z : inverse,
            camera.Orthographic ? 1 : inverse);
    }

    internal static float FocalLength(LiveryCamera camera, int width, int height) =>
        Math.Min(width, height) * 1.05f * camera.FramingScale;

    internal static LiveryCamera FrameModel(LiveryObjMesh mesh, LiveryCamera camera, int width, int height)
    {
        var centered = camera with { Pan = Vector2.Zero, FramingScale = 1 };
        var rotation = Rotation(mesh, centered);
        var low = new Vector2(float.PositiveInfinity);
        var high = new Vector2(float.NegativeInfinity);
        foreach (var point in mesh.Positions)
        {
            var screen = Project(Vector3.Transform(point, rotation), centered, width, height).Screen;
            low = Vector2.Min(low, screen);
            high = Vector2.Max(high, screen);
        }
        var span = Vector2.Max(high - low, Vector2.One);
        var scale = Math.Min(.88f * width / span.X, .84f * height / span.Y);
        var center = (low + high) / 2;
        return centered with
        {
            Pan = new((.5f - center.X / width) * scale, (.5f - center.Y / height) * scale - .01f),
            FramingScale = scale
        };
    }

    private static void DrawBackground(int[] pixels, int width, int height, Projected[] projected,
        ShowroomScene? scene, bool opaque, CancellationToken token)
    {
        var environment = scene?.Environment ?? ShowroomEnvironment.Dark;
        if (environment == ShowroomEnvironment.Transparent && !opaque) return;
        var floor = scene?.Floor == true;
        var shadow = floor && scene?.Shadow == true;
        var center = shadow ? (projected.Min(p => p.Screen.X) + projected.Max(p => p.Screen.X)) / 2 : 0;
        var bottom = shadow ? (float)projected.Max(p => p.Screen.Y) : 0;
        for (var y = 0; y < height; y++)
        {
            if ((y & 31) == 0) token.ThrowIfCancellationRequested();
            var t = (float)y / height;
            var color = environment switch
            {
                ShowroomEnvironment.Light => new Vector3(238, 241, 245) - t * new Vector3(55, 55, 51),
                ShowroomEnvironment.Outdoor => Vector3.Lerp(new(145, 180, 218), new(229, 228, 213), Math.Min(1, t * 1.6f)),
                _ => new Vector3(37, 40, 45) - new Vector3(16 * t)
            };
            if (floor && t > .56f)
            {
                var gradient = Math.Clamp((t - .56f) / .32f, 0, 1);
                color *= 1 - .16f * gradient;
            }
            for (var x = 0; x < width; x++)
            {
                var rgb = color;
                if (environment == ShowroomEnvironment.Image && scene?.Background is { } image)
                {
                    var scale = Math.Max((float)width / image.Width, (float)height / image.Height);
                    var uv = new Vector2(.5f + (x - width / 2f) / (image.Width * scale),
                        .5f + (y - height / 2f) / (image.Height * scale));
                    var at = Offset(image.Width, image.Height, uv);
                    var rgba = image.Rgba;
                    rgb = Vector3.Lerp(rgb, new(rgba[at], rgba[at + 1], rgba[at + 2]), rgba[at + 3] / 255f);
                }
                if (shadow)
                {
                    var dx = (x - center) / (Math.Min(width, height) * .34f);
                    var dy = (y - bottom) / (height * .055f);
                    rgb *= 1 - .51f * MathF.Exp(-2 * (dx * dx + dy * dy));
                }
                pixels[y * width + x] = Argb((int)rgb.X, (int)rgb.Y, (int)rgb.Z);
            }
        }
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

    private static Vector4 LibreCorsaColor(LibreCorsaProjection projection, byte[] rgba, int width, int height, bool filtered)
    {
        var weight = projection.Weights;
        var color = Vector4.Zero;
        if (weight.X > 0) color += weight.X * TextureColor(rgba, width, height, projection.Atlas(projection.Side), filtered);
        if (weight.Y > 0) color += weight.Y * TextureColor(rgba, width, height, projection.Atlas(LibreCorsaView.Top), filtered);
        if (weight.Z > 0) color += weight.Z * TextureColor(rgba, width, height, projection.Atlas(projection.End), filtered);
        return color;
    }

    private static Vector4 TextureColor(ReadOnlySpan<byte> rgba, int width, int height, Vector2 uv, bool filtered, bool srgb = true)
    {
        if (!filtered) return Texel(rgba, Offset(width, height, uv), srgb);
        var x = Math.Clamp(uv.X * width - .5f, 0, width - 1);
        var y = Math.Clamp(uv.Y * height - .5f, 0, height - 1);
        var left = (int)x;
        var top = (int)y;
        var right = Math.Min(left + 1, width - 1);
        var bottom = Math.Min(top + 1, height - 1);
        var a = Vector4.Lerp(Texel(rgba, (top * width + left) * 4, srgb), Texel(rgba, (top * width + right) * 4, srgb), x - left);
        var b = Vector4.Lerp(Texel(rgba, (bottom * width + left) * 4, srgb), Texel(rgba, (bottom * width + right) * 4, srgb), x - left);
        return Vector4.Lerp(a, b, y - top);
    }

    private static Vector4 Texel(ReadOnlySpan<byte> rgba, int offset, bool srgb) => srgb
        ? new(Linear[rgba[offset]], Linear[rgba[offset + 1]], Linear[rgba[offset + 2]], rgba[offset + 3] / 255f)
        : new Vector4(rgba[offset], rgba[offset + 1], rgba[offset + 2], rgba[offset + 3]) / 255;

    private static int DisplayChannel(float linear) =>
        (int)(255 * (linear <= .0031308f ? 12.92f * linear : 1.055f * MathF.Pow(linear, 1 / 2.4f) - .055f));
}
