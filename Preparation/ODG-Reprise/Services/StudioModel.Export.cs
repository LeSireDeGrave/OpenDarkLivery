// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record ModelPaint(int Uv, int? Material, byte[] Png, StudioMaterialMaps? Maps = null);

internal sealed partial class StudioModel
{
    internal Dictionary<string, byte[]> Export(string fileName, int uv, int? paintMaterial, byte[]? paintPng)
        => Export(fileName, paintPng == null ? [] : [new(uv, paintMaterial, paintPng)]);

    internal Dictionary<string, byte[]> Export(string fileName, ModelPaint[] paints)
    {
        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        return extension switch
        {
            ".obj" => ExportObj(fileName, paints),
            ".gltf" or ".glb" => ExportGltf(fileName, paints, extension == ".glb"),
            _ => throw new InvalidDataException("Extension d’export attendue · OBJ, GLB ou glTF.")
        };
    }

    private Dictionary<string, byte[]> ExportObj(string fileName, ModelPaint[] paints)
    {
        var files = new Dictionary<string, byte[]>();
        var stem = Path.GetFileNameWithoutExtension(fileName);
        var safeStem = string.Concat(stem.Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : '_'));
        var lib = safeStem + ".mtl";
        var obj = new StringBuilder().AppendLine($"mtllib {lib}");
        var mtl = new StringBuilder();
        foreach (var p in _positions) obj.AppendLine(FormattableString.Invariant($"v {p.X:R} {p.Y:R} {p.Z:R}"));
        foreach (var coord in _uvs.Skip(1)) obj.AppendLine(FormattableString.Invariant($"vt {coord.X:R} {1 - coord.Y:R}"));
        foreach (var n in _normals) obj.AppendLine(FormattableString.Invariant($"vn {n.X:R} {n.Y:R} {n.Z:R}"));
        var bound = _triangles.Select(t => t.Material).Distinct()
            .ToDictionary(i => i, i => paints.FirstOrDefault(paint => paint.Material == null || paint.Material == i));
        var used = _triangles.Select(Binding).Distinct().OrderBy(item => item.Material).ToArray();
        var names = used.ToDictionary(item => item, item => SafeName(GetMaterial(item.Material).Name, "Material")
            + "_" + (item.Material + 1) + (item.Paint == null && bound[item.Material] != null ? "_original" : ""));
        var paintNames = new Dictionary<ModelPaint, string>();
        foreach (var paint in paints)
        {
            var name = paints.Length == 1 ? safeStem + "-odl.png" : $"{safeStem}-odl-{paint.Material}.png";
            paintNames.Add(paint, name);
            files.Add(name, paint.Png);
        }
        foreach (var (i, binding) in used)
        {
            var m = GetMaterial(i);
            var painted = binding != null;
            var color = painted ? Vector4.One with { W = m.Color.W } : m.Color;
            mtl.AppendLine($"newmtl {names[(i, binding)]}")
                .AppendLine(FormattableString.Invariant($"Kd {color.X:R} {color.Y:R} {color.Z:R}"))
                .AppendLine(FormattableString.Invariant($"d {color.W:R}"))
                .AppendLine(FormattableString.Invariant($"Pm {m.Metallic:R}"))
                .AppendLine(FormattableString.Invariant($"Ns {Math.Clamp(2 / Math.Max(.0001f, m.Roughness * m.Roughness) - 2, 0, 1000):R}"))
                .AppendLine(FormattableString.Invariant($"Pr {m.Roughness:R}"))
                .AppendLine("illum 2");
            if (binding != null) mtl.AppendLine($"map_Kd {paintNames[binding]}");
            if (_objMaps.TryGetValue(i, out var maps))
            {
                foreach (var (key, image) in maps.Where(pair => !painted || pair.Key != "map_Kd"))
                    AddMap(key, image);
            }
            else
            {
                if (!painted && m.Image is { } image) AddMap("map_Kd", image);
                if (_gltf != null && i >= 0)
                    AppendGltfMaps(i, binding?.Uv ?? m.TextureUv);
            }
            mtl.AppendLine();
        }
        string? lastObject = null, lastGroup = null;
        (int Material, ModelPaint? Paint)? lastMaterial = null;
        foreach (var t in _triangles)
        {
            if (t.Object != lastObject)
            {
                obj.AppendLine("o " + SafeName(t.Object, "ODL"));
                lastObject = t.Object;
                lastGroup = null;
            }
            if (t.Group != lastGroup) { obj.AppendLine("g " + SafeName(t.Group)); lastGroup = t.Group; }
            var binding = Binding(t);
            if (binding != lastMaterial) { obj.AppendLine("usemtl " + names[binding]); lastMaterial = binding; }
            var map = binding.Paint?.Uv ?? GetMaterial(t.Material).TextureUv;
            obj.AppendLine("f " + string.Join(" ", t.Corners.Select(c => Corner(c, map))));
        }
        files.Add(lib, Encoding.UTF8.GetBytes(mtl.ToString()));
        files.Add(fileName, Encoding.UTF8.GetBytes(obj.ToString()));
        return files;

        (int Material, ModelPaint? Paint) Binding(ModelTriangle triangle)
        {
            var paint = bound[triangle.Material];
            return (triangle.Material, paint != null && triangle.Corners.All(corner => Map(corner, paint.Uv) != 0) ? paint : null);
        }

        string Corner(ModelCorner corner, int map)
        {
            var texture = Map(corner, map);
            var position = (corner.Position + 1).ToString(CultureInfo.InvariantCulture);
            return (texture, corner.Normal) switch
            {
                (0, < 0) => position,
                (0, _) => $"{position}//{corner.Normal + 1}",
                (_, < 0) => $"{position}/{texture}",
                _ => $"{position}/{texture}/{corner.Normal + 1}"
            };
        }

        void AddMap(string kind, int index)
        {
            var asset = _images[index];
            var extension = asset.Mime == "image/jpeg" ? ".jpg" : ".png";
            var name = $"{safeStem}-image-{index}{extension}";
            files.TryAdd(name, asset.Mime is "image/png" or "image/jpeg" ? asset.Bytes : Png(asset));
            mtl.AppendLine($"{kind} {name}");
        }

        void AppendGltfMaps(int material, int uvMap)
        {
            var definition = At(Array(_gltf, "materials"), material);
            if (MatchingImage(definition["normalTexture"]) is { } normal) AddMap("norm", normal);
            if (MatchingImage(definition["emissiveTexture"]) is { } emissive) AddMap("map_Ke", emissive);
            if (MatchingImage(definition["pbrMetallicRoughness"]?["metallicRoughnessTexture"]) is not { } pbr) return;
            var data = _images[pbr].Decode();
            var m = _materials[material];
            Channel("Pr", 1, m.Roughness);
            Channel("Pm", 2, m.Metallic);
            return;

            int? MatchingImage(JsonNode? binding)
            {
                if (binding == null || I(binding["texCoord"]) != uvMap
                    || binding["extensions"]?["KHR_texture_transform"] != null) return null;
                var index = I(At(Array(_gltf, "textures"), I(binding["index"]))["source"], -1);
                return (uint)index < _gltfImages.Length && _images[_gltfImages[index]].Mime is "image/png" or "image/jpeg"
                    ? _gltfImages[index] : null;
            }

            void Channel(string kind, int component, float factor)
            {
                var name = $"{safeStem}-{kind}-{material}.png";
                var grayscale = data.CopyRgba();
                for (var offset = 0; offset < grayscale.Length; offset += 4)
                {
                    var value = (byte)Math.Clamp(MathF.Round(grayscale[offset + component] * factor), 0, 255);
                    grayscale[offset] = grayscale[offset + 1] = grayscale[offset + 2] = value;
                    grayscale[offset + 3] = 255;
                }
                files.TryAdd(name, LiveryTextures.EncodePng(data.Width, data.Height, grayscale));
                mtl.AppendLine($"map_{kind} {name}");
            }
        }
    }

    private Dictionary<string, byte[]> ExportGltf(string fileName, ModelPaint[] paints, bool binary,
        JsonObject? adapted = null, byte[][]? adaptedBuffers = null)
    {
        var buffers = adaptedBuffers ?? _buffers;
        var root = adapted ?? _gltf?.DeepClone().AsObject();
        if (root == null)
        {
            root = ObjToGltf(out var converted);
            buffers = [converted];
        }
        var data = new List<ModelImage>();
        if (_gltf != null) data.AddRange(_gltfImages.Select(i => _images[i]));
        else AttachObjTextures(root, data);

        foreach (var paint in paints)
        {
            var uv = paint.Uv;
            var texture = AddTexture(root, data, new("image/png", paint.Png));
            var metal = Texture(paint.Maps?.MetalRoughness);
            var normal = Texture(paint.Maps?.Normal);
            var occlusion = Texture(paint.Maps?.Occlusion);
            var clearcoat = Texture(paint.Maps?.Clearcoat);
            var materials = EnsureArray(root, "materials");
            var primitives = Array(root, "meshes").SelectMany(mesh => Array(mesh, "primitives")).OfType<JsonObject>();
            foreach (var group in primitives.Where(p => Paints(I(p["material"], -1)) && p["attributes"]?[$"TEXCOORD_{uv}"] != null)
                .GroupBy(p => I(p["material"], -1)))
            {
                var index = materials.Count;
                var material = group.Key >= 0 ? materials[group.Key]!.DeepClone()
                    : new JsonObject { ["pbrMetallicRoughness"] = new JsonObject { ["metallicFactor"] = 0 } };
                Paint(material);
                materials.Add(material);
                foreach (var primitive in group)
                    primitive["material"] = index;
            }

            bool Paints(int i) => paint.Material == null || paint.Material == i;
            void Paint(JsonNode material)
            {
                var pbr = material["pbrMetallicRoughness"] as JsonObject;
                if (pbr == null) material["pbrMetallicRoughness"] = pbr = new();
                var oldAlpha = F((pbr["baseColorFactor"] as JsonArray)?[3], 1);
                var oldSampler = I(Array(root, "textures").ElementAtOrDefault(I(pbr["baseColorTexture"]?["index"], -1))?["sampler"], -1);
                var selectedTexture = texture;
                if (oldSampler >= 0)
                {
                    var textures = EnsureArray(root, "textures");
                    selectedTexture = textures.Count;
                    textures.Add(new JsonObject { ["source"] = I(textures[texture]?["source"]), ["sampler"] = oldSampler });
                }
                pbr["baseColorFactor"] = new JsonArray(1, 1, 1, oldAlpha);
                pbr["baseColorTexture"] = new JsonObject { ["index"] = selectedTexture, ["texCoord"] = uv };
                if (paint.Maps?.Alpha == true)
                {
                    material["alphaMode"] = "BLEND";
                    pbr["baseColorFactor"]![3] = 1;
                }
                if (metal is { } mr)
                {
                    pbr["metallicRoughnessTexture"] = Slot(mr);
                    pbr["metallicFactor"] = 1;
                    pbr["roughnessFactor"] = 1;
                }
                if (normal is { } n) material["normalTexture"] = Slot(n);
                if (occlusion is { } ao) material["occlusionTexture"] = Slot(ao);
                if ((metal ?? normal ?? occlusion ?? clearcoat).HasValue && material["extensions"] is JsonObject materialModes)
                    materialModes.Remove("KHR_materials_unlit");
                if (clearcoat is { } coat)
                {
                    const string extension = "KHR_materials_clearcoat";
                    var used = EnsureArray(root, "extensionsUsed");
                    if (!used.Any(item => S(item) == extension)) used.Add(extension);
                    if (material["extensions"] is not JsonObject extensions) material["extensions"] = extensions = new();
                    if (extensions[extension] is not JsonObject varnish) extensions[extension] = varnish = new();
                    varnish["clearcoatFactor"] = 1;
                    varnish["clearcoatRoughnessFactor"] = 1;
                    varnish["clearcoatTexture"] = Slot(coat);
                    varnish["clearcoatRoughnessTexture"] = Slot(coat);
                }
            }
            int? Texture(byte[]? png) => png == null ? null : AddTexture(root, data, new("image/png", png));
            JsonObject Slot(int index) => new() { ["index"] = index, ["texCoord"] = uv };
        }

        var files = new Dictionary<string, byte[]>();
        var safeStem = string.Concat(Path.GetFileNameWithoutExtension(fileName)
            .Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : '_'));
        var images = EnsureArray(root, "images");
        if (binary)
        {
            var views = EnsureArray(root, "bufferViews");
            var starts = new int[buffers.Length];
            using var bin = new MemoryStream();
            for (var i = 0; i < buffers.Length; i++)
            {
                Align(bin);
                starts[i] = checked((int)bin.Position);
                bin.Write(buffers[i]);
            }
            foreach (var view in views)
            {
                view!["byteOffset"] = starts[I(view["buffer"])] + I(view["byteOffset"]);
                view["buffer"] = 0;
            }
            for (var i = 0; i < data.Count; i++)
            {
                var asset = data[i];
                var image = images[i]!.AsObject();
                if (image["bufferView"] != null && image["uri"] == null) continue;
                var encoded = asset.Mime.Length == 0 ? Png(asset) : asset.Bytes;
                Align(bin);
                var newView = views.Count;
                views.Add(new JsonObject { ["buffer"] = 0, ["byteOffset"] = bin.Position, ["byteLength"] = encoded.Length });
                bin.Write(encoded);
                image.Remove("uri");
                image["bufferView"] = newView;
                image["mimeType"] = asset.Mime.Length == 0 ? "image/png" : asset.Mime;
            }
            root["buffers"] = new JsonArray(new JsonObject { ["byteLength"] = bin.Length });
            Align(bin);
            RemoveEmptyCollections(root);
            files.Add(fileName, MakeGlb(JsonSerializer.SerializeToUtf8Bytes(root), bin.ToArray()));
        }
        else
        {
            var definitions = EnsureArray(root, "buffers");
            for (var i = 0; i < buffers.Length; i++)
            {
                var name = $"{safeStem}-{i}.bin";
                definitions[i]!["uri"] = name;
                files.Add(name, buffers[i]);
            }
            for (var i = 0; i < data.Count; i++)
            {
                var asset = data[i];
                var image = images[i]!.AsObject();
                if (image["bufferView"] != null && image["uri"] == null) continue;
                var name = $"{safeStem}-image-{i}" + (asset.Mime switch
                {
                    "image/jpeg" => ".jpg", "image/ktx2" => ".ktx2", "image/webp" => ".webp", _ => ".png"
                });
                files.Add(name, asset.Mime.Length == 0 ? Png(asset) : asset.Bytes);
                image["uri"] = name;
                image.Remove("bufferView");
                image.Remove("mimeType");
            }
            RemoveEmptyCollections(root);
            files.Add(fileName, JsonSerializer.SerializeToUtf8Bytes(root, new JsonSerializerOptions { WriteIndented = true }));
        }
        return files;
    }

    private JsonObject ObjToGltf(out byte[] buffer)
    {
        var views = new JsonArray();
        var accessors = new JsonArray();
        var meshes = new JsonArray();
        var nodes = new JsonArray();
        var scene = new JsonArray();
        var materials = new JsonArray();
        using var bufferStream = new MemoryStream();
        using var writer = new BinaryWriter(bufferStream);
        foreach (var material in _materials)
            materials.Add(new JsonObject { ["name"] = material.Name, ["alphaMode"] = material.Alpha,
                ["pbrMetallicRoughness"] = new JsonObject { ["baseColorFactor"] = Vector(material.Color),
                    ["metallicFactor"] = material.Metallic, ["roughnessFactor"] = material.Roughness } });
        foreach (var group in _triangles.GroupBy(t => (t.Object, t.Group)))
        {
            var primitives = new JsonArray();
            foreach (var subset in group.GroupBy(t => (t.Material, HasUv: t.Corners.All(c => Map(c, 0) != 0))))
            {
                var triangles = subset.ToArray();
                var corners = triangles.SelectMany(t => t.Corners).ToArray();
                var points = corners.Select(c => _positions[c.Position]).ToArray();
                var position = Accessor(points.SelectMany(p => new[] { p.X, p.Y, p.Z }), points.Length, "VEC3",
                    Vector(points.Aggregate(Vector3.Min)), Vector(points.Aggregate(Vector3.Max)));
                var attributes = new JsonObject { ["POSITION"] = position };
                var normals = triangles.SelectMany(t =>
                {
                    var normal = Vector3.Cross(_positions[t.B.Position] - _positions[t.A.Position],
                        _positions[t.C.Position] - _positions[t.A.Position]);
                    normal = normal.LengthSquared() > 0 ? Vector3.Normalize(normal) : Vector3.UnitY;
                    return t.Corners.Select(c => c.Normal >= 0 && _normals[c.Normal].LengthSquared() > 0
                        ? Vector3.Normalize(_normals[c.Normal]) : normal);
                });
                attributes["NORMAL"] = Accessor(normals.SelectMany(n => new[] { n.X, n.Y, n.Z }), points.Length, "VEC3");
                if (subset.Key.HasUv)
                    attributes["TEXCOORD_0"] = Accessor(corners.SelectMany(c => new[] { _uvs[Map(c, 0)].X, _uvs[Map(c, 0)].Y }),
                        points.Length, "VEC2");
                var primitive = new JsonObject { ["attributes"] = attributes };
                if (subset.Key.Material >= 0) primitive["material"] = subset.Key.Material;
                primitives.Add(primitive);
            }
            scene.Add(nodes.Count);
            nodes.Add(new JsonObject { ["name"] = group.Key.Object, ["mesh"] = meshes.Count });
            meshes.Add(new JsonObject { ["name"] = group.Key.Group, ["primitives"] = primitives });
        }
        buffer = bufferStream.ToArray();
        return new JsonObject
        {
            ["asset"] = new JsonObject { ["version"] = "2.0", ["generator"] = "OpenDarkLivery" },
            ["scenes"] = new JsonArray(new JsonObject { ["nodes"] = scene }), ["scene"] = 0,
            ["nodes"] = nodes, ["meshes"] = meshes, ["materials"] = materials, ["accessors"] = accessors,
            ["bufferViews"] = views, ["buffers"] = new JsonArray(new JsonObject { ["byteLength"] = buffer.Length })
        };

        int Accessor(IEnumerable<float> values, int count, string type, JsonArray? min = null, JsonArray? max = null)
        {
            var index = accessors.Count;
            var start = checked((int)bufferStream.Position);
            foreach (var value in values) writer.Write(value);
            var accessor = new JsonObject { ["bufferView"] = views.Count, ["componentType"] = 5126, ["count"] = count, ["type"] = type };
            if (min != null) { accessor["min"] = min; accessor["max"] = max; }
            accessors.Add(accessor);
            views.Add(new JsonObject { ["buffer"] = 0, ["byteOffset"] = start,
                ["byteLength"] = checked((int)bufferStream.Position) - start, ["target"] = 34962 });
            return index;
        }
    }

    private void AttachObjTextures(JsonObject root, List<ModelImage> images)
    {
        for (var i = 0; i < _materials.Count; i++)
        {
            if (!_objMaps.TryGetValue(i, out var maps)) continue;
            var material = At(Array(root, "materials"), i);
            var pbr = material["pbrMetallicRoughness"]!;
            if (maps.TryGetValue("map_Kd", out var color) || maps.ContainsKey("map_d"))
                pbr["baseColorTexture"] = new JsonObject { ["index"] = AddTexture(root, images, ColorTexture(maps)) };
            if (maps.TryGetValue("norm", out var normal))
                material["normalTexture"] = new JsonObject { ["index"] = AddTexture(root, images, _images[normal]) };
            if (maps.TryGetValue("map_Ke", out var emissive))
            {
                material["emissiveTexture"] = new JsonObject { ["index"] = AddTexture(root, images, _images[emissive]) };
                material["emissiveFactor"] = new JsonArray(1, 1, 1);
            }
            if (maps.ContainsKey("map_Pr") || maps.ContainsKey("map_Pm"))
            {
                pbr["metallicRoughnessTexture"] = new JsonObject { ["index"] = AddTexture(root, images, PbrTexture(maps, _materials[i])) };
                pbr["metallicFactor"] = 1;
                pbr["roughnessFactor"] = 1;
            }
        }
    }

    private ModelImage ColorTexture(Dictionary<string, int> maps)
    {
        if (!maps.ContainsKey("map_d")) return _images[maps["map_Kd"]];
        return PackMaps(maps, "map_Kd", "map_d", (a, b) => new(a?.Red ?? 255, a?.Green ?? 255, a?.Blue ?? 255,
            (byte)((a?.Alpha ?? 255) * (b?.Red ?? 255) / 255)));
    }

    private ModelImage PbrTexture(Dictionary<string, int> maps, ModelMaterial m) =>
        PackMaps(maps, "map_Pr", "map_Pm", (a, b) =>
            new(255, a?.Red ?? (byte)(255 * m.Roughness), b?.Red ?? (byte)(255 * m.Metallic)));

    private ModelImage PackMaps(Dictionary<string, int> maps, string first, string second,
        Func<SKColor?, SKColor?, SKColor> mix)
    {
        var a = maps.TryGetValue(first, out var i) ? _images[i].Decode() : null;
        var b = maps.TryGetValue(second, out var j) ? _images[j].Decode() : null;
        var width = Math.Max(a?.Width ?? 1, b?.Width ?? 1);
        var height = Math.Max(a?.Height ?? 1, b?.Height ?? 1);
        var packed = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var pixel = mix(Sample(a, x, y), Sample(b, x, y));
            var offset = (y * width + x) * 4;
            packed[offset] = pixel.Red; packed[offset + 1] = pixel.Green; packed[offset + 2] = pixel.Blue; packed[offset + 3] = pixel.Alpha;
        }
        return new("image/png", LiveryTextures.EncodePng(width, height, packed));

        SKColor? Sample(Core.ImagePixels? pixels, int x, int y)
        {
            if (pixels == null) return null;
            var offset = ((y * pixels.Height / height) * pixels.Width + x * pixels.Width / width) * 4;
            var rgba = pixels.Rgba;
            return new(rgba[offset], rgba[offset + 1], rgba[offset + 2], rgba[offset + 3]);
        }
    }

    private static int AddTexture(JsonObject root, List<ModelImage> images, ModelImage texture)
    {
        var imageList = EnsureArray(root, "images");
        var textures = EnsureArray(root, "textures");
        var index = textures.Count;
        textures.Add(new JsonObject { ["source"] = imageList.Count });
        imageList.Add(new JsonObject());
        images.Add(texture);
        return index;
    }

    private ModelMaterial GetMaterial(int index) => index >= 0 ? _materials[index]
        : new("", new(.65f, .68f, .73f, 1), 0, .6f, "OPAQUE", .5f, null);
    internal ModelMaterial Material(int index) => GetMaterial(index);
    private static string SafeName(string value, string fallback = "") =>
        string.IsNullOrWhiteSpace(value) ? fallback : value.Replace('\r', '_').Replace('\n', '_').Replace('#', '_');
    private static JsonArray Vector(Vector3 v) => new(v.X, v.Y, v.Z);
    private static JsonArray Vector(Vector4 v) => new(v.X, v.Y, v.Z, v.W);
    private static byte[] Png(ModelImage texture)
    {
        var pixels = texture.Decode();
        return LiveryTextures.EncodePng(pixels.Width, pixels.Height, pixels.Rgba);
    }
    private static JsonArray EnsureArray(JsonObject node, string key)
    {
        if (node[key] is JsonArray array) return array;
        var created = new JsonArray();
        node[key] = created;
        return created;
    }

    private static void RemoveEmptyCollections(JsonObject node)
    {
        foreach (var key in new[] { "images", "materials", "textures", "samplers" })
            if (node[key] is JsonArray { Count: 0 }) node.Remove(key);
    }
    private static void Align(Stream stream, byte padding = 0)
    {
        while (stream.Position % 4 != 0) stream.WriteByte(padding);
    }
    private static byte[] MakeGlb(byte[] json, byte[] bin)
    {
        var aligned = (json.Length + 3) & ~3;
        using var stream = new MemoryStream(28 + aligned + bin.Length);
        using var writer = new BinaryWriter(stream);
        writer.Write(0x46546C67);
        writer.Write(2);
        writer.Write(28 + aligned + bin.Length);
        writer.Write(aligned);
        writer.Write(0x4E4F534A);
        writer.Write(json);
        Align(stream, 0x20);
        writer.Write(bin.Length);
        writer.Write(0x004E4942);
        writer.Write(bin);
        return stream.ToArray();
    }
}
