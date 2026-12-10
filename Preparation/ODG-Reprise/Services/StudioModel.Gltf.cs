// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json.Nodes;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal sealed partial class StudioModel
{
    private JsonObject? _gltf;
    private byte[][] _buffers = [];
    private int[] _gltfImages = [];
    private readonly List<PrimitiveOrigin> _primitiveOrigins = [];
    private sealed record PrimitiveOrigin(int Node, int Primitive, int FirstVertex, int Vertices,
        int FirstTriangle, int Triangles, bool Mirrored, Matrix4x4 Transform);

    private void ReadGltf(string path, byte[] bytes)
    {
        byte[]? binary = null;
        if (Path.GetExtension(path).Equals(".glb", StringComparison.OrdinalIgnoreCase))
        {
            using var reader = new BinaryReader(new MemoryStream(bytes, false));
            if (reader.ReadUInt32() != 0x46546C67 || reader.ReadUInt32() != 2 || reader.ReadUInt32() != bytes.Length)
                throw new InvalidDataException("En-tête GLB 2.0 invalide.");
            bytes = Chunk(0x4E4F534A);
            if (reader.BaseStream.Position < reader.BaseStream.Length) binary = Chunk(0x004E4942);

            byte[] Chunk(uint type)
            {
                var length = reader.ReadInt32();
                if (reader.ReadUInt32() != type || length < 0 || length % 4 != 0
                    || length > reader.BaseStream.Length - reader.BaseStream.Position)
                    throw new InvalidDataException("Bloc GLB invalide.");
                return reader.ReadBytes(length);
            }
        }
        var root = JsonNode.Parse(bytes.AsSpan())?.AsObject() ?? throw new InvalidDataException("JSON glTF absent.");
        _gltf = root;
        if (S(root["asset"]?["version"]) != "2.0") throw new InvalidDataException("Seul glTF 2.0 est pris en charge.");
        foreach (var extension in Array(root, "extensionsRequired"))
            if (S(extension) is not ("KHR_materials_unlit" or "KHR_texture_transform"
                or "KHR_materials_clearcoat" or "KHR_materials_emissive_strength" or MeshoptExtension))
                throw new InvalidDataException($"Extension glTF requise non prise en charge · {S(extension)}");
        var extensions = Array(root, "extensionsUsed").Select(extension => S(extension))
            .Where(extension => extension is not ("KHR_texture_transform" or MeshoptExtension)).ToArray();
        if (extensions.Length != 0)
            _warnings.Add("Extensions conservées à l’export glTF. L’aperçu peut différer · " + string.Join(", ", extensions));
        if (root["animations"] != null || root["skins"] != null)
            _warnings.Add("Aperçu de la géométrie statique. Animations et squelettes conservés en glTF.");

        _buffers = Array(root, "buffers").Select((definition, index) =>
        {
            var uri = definition!["uri"];
            var data = uri != null ? ReadReference(path, S(uri)) : index == 0 ? binary : null;
            var length = I(definition["byteLength"], -1);
            if (data == null && definition["extensions"]?[MeshoptExtension]?["fallback"]?.GetValue<bool>() == true)
                return [];
            if (data == null || length < 0 || length > data.Length)
                throw new InvalidDataException("Buffer glTF absent ou tronqué.");
            return data.Length == length ? data : data[..length];
        }).ToArray();
        DecodeMeshoptViews(root);
        _gltfImages = Array(root, "images").Select(image =>
        {
            var uri = image!["uri"];
            return AddImage(uri != null ? ReadReference(path, S(uri)) : View(I(image["bufferView"], -1)).Data.ToArray());
        }).ToArray();

        foreach (var material in Array(root, "materials"))
        {
            var pbr = material!["pbrMetallicRoughness"];
            var baseTexture = pbr?["baseColorTexture"];
            var color = Floats(pbr?["baseColorFactor"], [1, 1, 1, 1]);
            int? image = null;
            ModelTexturePlacement? placement = null;
            var uvTransform = baseTexture?["extensions"]?["KHR_texture_transform"];
            if (baseTexture != null)
            {
                var binding = Binding(baseTexture)!;
                image = binding?.Image;
                placement = binding?.Placement;
            }
            ModelPbrMap? Binding(JsonNode? slot, float strength = 1)
            {
                if (slot == null) return null;
                var index = I(slot["index"], -1);
                var transform = slot["extensions"]?["KHR_texture_transform"];
                var samplerIndex = I(At(Array(root, "textures"), index)["sampler"], -1);
                var sampler = samplerIndex >= 0 ? At(Array(root, "samplers"), samplerIndex) : null;
                var offset = Floats(transform?["offset"], [0, 0]);
                var scale = Floats(transform?["scale"], [1, 1]);
                if (TextureImage(index) is not { } found) return null;
                return new(found, I(transform?["texCoord"], I(slot["texCoord"])),
                    new(new(offset[0], offset[1]), new(scale[0], scale[1]), F(transform?["rotation"]),
                        I(sampler?["wrapS"], 10497), I(sampler?["wrapT"], 10497)), strength);
            }
            var emission = Floats(material["emissiveFactor"], [0, 0, 0]);
            var ext = material["extensions"];
            var pbrPreview = new ModelPbr(Binding(pbr?["metallicRoughnessTexture"]),
                Binding(material["normalTexture"], F(material["normalTexture"]?["scale"], 1)),
                Binding(material["occlusionTexture"], F(material["occlusionTexture"]?["strength"], 1)),
                Binding(material["emissiveTexture"]), new Vector3(emission[0], emission[1], emission[2])
                    * F(ext?["KHR_materials_emissive_strength"]?["emissiveStrength"], 1),
                Math.Clamp(F(ext?["KHR_materials_clearcoat"]?["clearcoatFactor"]), 0, 1),
                ext?["KHR_materials_unlit"] != null,
                Math.Clamp(F(ext?["KHR_materials_clearcoat"]?["clearcoatRoughnessFactor"]), 0, 1),
                material["extras"] is JsonObject extras && S(extras["odlProceduralFinish"]) == "carbon",
                Binding(ext?["KHR_materials_clearcoat"]?["clearcoatTexture"]),
                Binding(ext?["KHR_materials_clearcoat"]?["clearcoatRoughnessTexture"]));
            var transmission = Math.Clamp(F(material["extensions"]?["KHR_materials_transmission"]?["transmissionFactor"]), 0, 1);
            var alphaMode = S(material["alphaMode"], "OPAQUE");
            if (transmission > 0 && alphaMode == "OPAQUE")
            {
                alphaMode = "BLEND";
                color[3] = 1 - .8f * transmission;
            }
            _materials.Add(new(S(material["name"]), new(color[0], color[1], color[2], color[3]),
                F(pbr?["metallicFactor"], 1), F(pbr?["roughnessFactor"], 1), alphaMode,
                F(material["alphaCutoff"], .5f), image,
                I(uvTransform?["texCoord"], I(baseTexture?["texCoord"])), placement, Pbr: pbrPreview));
        }

        var nodes = Array(root, "nodes");
        var scenes = Array(root, "scenes");
        if (scenes.Count > 1) _warnings.Add("Aperçu de la scène glTF active. Les autres scènes restent présentes à l’export glTF.");
        var roots = scenes.Count != 0
            ? Array(At(scenes, I(root["scene"])), "nodes").Select(node => I(node)).ToArray()
            : Enumerable.Range(0, nodes.Count).Except(nodes.SelectMany(node => Array(node, "children").Select(child => I(child)))).ToArray();
        var stack = new HashSet<int>();
        foreach (var index in roots) Visit(index, Matrix4x4.Identity);
        return;

        void Visit(int index, Matrix4x4 parent)
        {
            if (stack.Count > 128 || !stack.Add(index)) throw new InvalidDataException("Hiérarchie glTF cyclique ou trop profonde.");
            var node = At(nodes, index);
            var local = Matrix4x4.Identity;
            if (node["matrix"] != null)
            {
                var m = Floats(node["matrix"], new float[16]);
                local = new(m[0], m[1], m[2], m[3], m[4], m[5], m[6], m[7],
                    m[8], m[9], m[10], m[11], m[12], m[13], m[14], m[15]);
            }
            else
            {
                var s = Floats(node["scale"], [1, 1, 1]);
                var r = Floats(node["rotation"], [0, 0, 0, 1]);
                var t = Floats(node["translation"], [0, 0, 0]);
                local = Matrix4x4.CreateScale(s[0], s[1], s[2])
                    * Matrix4x4.CreateFromQuaternion(new(r[0], r[1], r[2], r[3]))
                    * Matrix4x4.CreateTranslation(t[0], t[1], t[2]);
            }
            var world = local * parent;
            if (node["mesh"] != null)
            {
                var mesh = At(Array(root, "meshes"), I(node["mesh"]));
                if (mesh["weights"] != null || node["weights"] != null)
                    _warnings.Add("Déformations morphologiques conservées en glTF. L’aperçu utilise la forme de base.");
                var primitives = Array(mesh, "primitives");
                for (var p = 0; p < primitives.Count; p++)
                    ReadPrimitive(primitives[p]!, world, S(node["name"], S(mesh["name"])), S(mesh["name"]), index, p);
            }
            foreach (var child in Array(node, "children")) Visit(I(child), world);
            stack.Remove(index);
        }
    }

    private void ReadPrimitive(JsonNode primitive, Matrix4x4 transform, string name, string group, int node, int primitiveIndex)
    {
        var mode = I(primitive["mode"], 4);
        if (mode is not (4 or 5 or 6)) { _warnings.Add("Points et lignes glTF exclus de l’aperçu."); return; }
        var attributes = primitive["attributes"]?.AsObject() ?? throw new InvalidDataException("Attributs glTF absents.");
        var position = Access(I(attributes["POSITION"], -1), 3);
        var normal = attributes["NORMAL"] is { } normalIndex ? Access(I(normalIndex), 3) : null;
        var maps = new Dictionary<int, ModelAccessor>();
        foreach (var (key, value) in attributes)
        {
            if (!key.StartsWith("TEXCOORD_", StringComparison.Ordinal)) continue;
            if (!int.TryParse(key.AsSpan(9), out var set) || set < 0 || !maps.TryAdd(set, Access(I(value), 2)))
                throw new InvalidDataException("Indice de carte UV glTF invalide ou dupliqué.");
        }
        if (normal != null && normal.Count != position.Count || maps.Values.Any(map => map.Count != position.Count))
            throw new InvalidDataException("Nombre d’attributs glTF incohérent.");
        var maximumSet = maps.Keys.DefaultIfEmpty(-1).Max();
        if (maximumSet >= System.Array.MaxLength)
            throw new InvalidDataException("Indice de carte UV au-delà de la capacité des tableaux .NET.");
        var mapCount = maximumSet + 1;
        RasterMemoryBudget.Ensure(checked(96L * (position.Count + (long)_positions.Count)
            + 24L * ((long)position.Count * mapCount + _uvs.Count)));
        var firstVertex = _positions.Count;
        var firstTriangle = _triangles.Count;
        var vertices = new ModelCorner[position.Count];
        var invertible = Matrix4x4.Invert(transform, out var inverse);
        var normalMatrix = Matrix4x4.Transpose(inverse);
        for (var i = 0; i < vertices.Length; i++)
        {
            var point = Vector3.Transform(new(position.Value(i, 0), position.Value(i, 1), position.Value(i, 2)), transform);
            if (!float.IsFinite(point.LengthSquared()) || Vector3.Abs(point).LengthSquared() > 1e18f)
                throw new InvalidDataException("Position glTF transformée hors limites.");
            var normalId = -1;
            if (normal != null && invertible)
            {
                var n = Vector3.TransformNormal(new(normal.Value(i, 0), normal.Value(i, 1), normal.Value(i, 2)), normalMatrix);
                if (float.IsFinite(n.LengthSquared()) && n.LengthSquared() > 0) { normalId = _normals.Count; _normals.Add(Vector3.Normalize(n)); }
            }
            var coords = new int[mapCount];
            for (var set = 0; set < mapCount; set++)
            {
                if (!maps.TryGetValue(set, out var map)) continue;
                coords[set] = _uvs.Count;
                _uvs.Add(new(map.Value(i, 0), map.Value(i, 1)));
            }
            vertices[i] = new(_positions.Count, normalId, coords);
            _positions.Add(point);
        }
        var indices = primitive["indices"] is { } index ? Access(I(index), 1) : null;
        var count = indices?.Count ?? vertices.Length;
        if (mode == 4 && count % 3 != 0) throw new InvalidDataException("Indices de triangles glTF incomplets.");
        var material = I(primitive["material"], -1);
        var extras = primitive["extras"] as JsonObject;
        var generatedUv = I(extras?["odlGeneratedUvSet"], -1);
        var coincidentSets = (extras?["odlCoincidentUvSets"] as JsonArray)?.Select(value => I(value, -1))
            .Where(set => set >= 0).ToArray();
        var generatedRegion = S(extras?["odlGeneratedUvRegion"]);
        var panelId = I(extras?["odlVehiclePanelId"], -1);
        var panel = panelId >= 0 && generatedUv >= 0 && generatedRegion.Length is > 0 and <= 100
            && Enum.TryParse<PanelEvidence>(S(extras?["odlVehiclePanelEvidence"]), out var evidence) && Enum.IsDefined(evidence)
            ? new VehicleAtlasPanel(panelId, generatedRegion, evidence) : null;
        if (material < -1 || material >= _materials.Count) throw new InvalidDataException("Indice de matériau glTF invalide.");
        var mirror = transform.GetDeterminant() < 0;
        for (var i = 2; i < count; i += mode == 4 ? 3 : 1)
        {
            var a = Vertex(mode == 6 ? 0 : i - 2);
            var b = Vertex(i - 1);
            var c = Vertex(i);
            if (mirror ^ (mode == 5 && (i & 1) != 0)) (b, c) = (c, b);
            if (a.Position != b.Position && a.Position != c.Position && b.Position != c.Position)
                AddTriangle(new(a, b, c, name, group, material, generatedUv, generatedRegion, panel, coincidentSets));
        }
        _primitiveOrigins.Add(new(node, primitiveIndex, firstVertex, position.Count, firstTriangle,
            _triangles.Count - firstTriangle, mirror, transform));
        return;

        ModelCorner Vertex(int index)
        {
            var at = indices?.Index(index) ?? index;
            if ((uint)at >= vertices.Length) throw new InvalidDataException("Indice de sommet glTF invalide.");
            return vertices[at];
        }
    }

    private int? TextureImage(int index)
    {
        var texture = At(Array(_gltf, "textures"), index);
        var source = I(texture["source"], -1);
        if (source < 0)
        {
            _warnings.Add("Texture glTF avec encodage d’extension indisponible dans l’aperçu ODL.");
            return null;
        }
        if (source >= _gltfImages.Length) throw new InvalidDataException("Image glTF introuvable.");
        return _gltfImages[source];
    }

    private (ReadOnlyMemory<byte> Data, int Stride) View(int index)
    {
        var view = At(Array(_gltf, "bufferViews"), index);
        var buffer = I(view["buffer"], -1);
        var offset = I(view["byteOffset"]);
        var length = I(view["byteLength"], -1);
        if ((uint)buffer >= _buffers.Length || offset < 0 || length < 0 || offset > _buffers[buffer].Length - length)
            throw new InvalidDataException("Segment de buffer glTF invalide.");
        return (_buffers[buffer].AsMemory(offset, length), I(view["byteStride"]));
    }

    private ModelAccessor Access(int index, int dimensions)
    {
        var access = At(Array(_gltf, "accessors"), index);
        var type = dimensions == 1 ? "SCALAR" : $"VEC{dimensions}";
        if (S(access["type"]) != type) throw new InvalidDataException($"Attribut glTF attendu · {type}");
        var count = I(access["count"], -1);
        if (count < 1 || count > System.Array.MaxLength) throw new InvalidDataException("Nombre de valeurs glTF invalide.");
        var component = I(access["componentType"]);
        var data = access["bufferView"] != null ? View(I(access["bufferView"])) : default;
        var result = new ModelAccessor(data.Data, data.Stride, I(access["byteOffset"]), component,
            dimensions, count, access["normalized"]?.GetValue<bool>() == true);
        if (access["sparse"] is { } sparse)
        {
            var size = I(sparse["count"], -1);
            if (size < 1 || size > count) throw new InvalidDataException("Table creuse glTF invalide.");
            var indexes = sparse["indices"] ?? throw new InvalidDataException("Indices creux glTF manquants.");
            var values = sparse["values"] ?? throw new InvalidDataException("Valeurs creuses glTF manquantes.");
            var offsets = new ModelAccessor(View(I(indexes["bufferView"], -1)).Data, 0, I(indexes["byteOffset"]),
                I(indexes["componentType"]), 1, size, false);
            result.Sparse = new(View(I(values["bufferView"], -1)).Data, 0, I(values["byteOffset"]),
                component, dimensions, size, result.Normalized);
            RasterMemoryBudget.Ensure(checked(32L * size));
            result.SparseOffsets = new(size);
            for (var i = 0; i < size; i++)
            {
                var key = offsets.Index(i);
                if (key >= count || !result.SparseOffsets.TryAdd(key, i))
                    throw new InvalidDataException("Indice creux glTF invalide.");
            }
        }
        return result;
    }

    private sealed class ModelAccessor
    {
        private readonly ReadOnlyMemory<byte> _data;
        private readonly int _stride, _offset, _type, _size;
        internal int Count { get; }
        internal int ComponentSize => _size;
        internal bool Normalized { get; }
        internal ModelAccessor? Sparse { get; set; }
        internal Dictionary<int, int>? SparseOffsets { get; set; }

        internal ModelAccessor(ReadOnlyMemory<byte> data, int stride, int offset, int type, int dimensions, int count, bool normalized)
        {
            _data = data; _offset = offset; _type = type; Count = count; Normalized = normalized;
            _size = type switch { 5120 or 5121 => 1, 5122 or 5123 => 2, 5125 or 5126 => 4,
                _ => throw new InvalidDataException("Type de composant glTF inconnu.") };
            _stride = stride == 0 ? _size * dimensions : stride;
            if (offset < 0 || _stride < dimensions * _size || !data.IsEmpty
                && (long)offset + (count - 1L) * _stride + dimensions * _size > data.Length)
                throw new InvalidDataException("Accesseur glTF hors du buffer.");
        }

        private ReadOnlySpan<byte> Bytes(int index, int axis) => _data.Span.Slice(_offset + index * _stride + axis * _size, _size);

        internal void WriteComponent(BinaryWriter writer, int index, int axis)
        {
            if (SparseOffsets?.TryGetValue(index, out var sparse) == true)
                Sparse!.WriteComponent(writer, sparse, axis);
            else if (!_data.IsEmpty)
                writer.Write(Bytes(index, axis));
            else
                for (var i = 0; i < _size; i++) writer.Write((byte)0);
        }

        internal int Index(int index)
        {
            if (SparseOffsets?.TryGetValue(index, out var sparse) == true) return Sparse!.Index(sparse);
            if (_data.IsEmpty) return 0;
            var bytes = Bytes(index, 0);
            return _type switch
            {
                5121 => bytes[0], 5123 => BinaryPrimitives.ReadUInt16LittleEndian(bytes),
                5125 => checked((int)BinaryPrimitives.ReadUInt32LittleEndian(bytes)),
                _ => throw new InvalidDataException("Type d’indice glTF invalide.")
            };
        }

        internal float Value(int index, int axis)
        {
            if (SparseOffsets?.TryGetValue(index, out var sparse) == true) return Sparse!.Value(sparse, axis);
            if (_data.IsEmpty) return 0;
            var bytes = Bytes(index, axis);
            var value = _type switch
            {
                5120 => Normalized ? Math.Max(-1, (sbyte)bytes[0] / 127f) : (sbyte)bytes[0],
                5121 => Normalized ? bytes[0] / 255f : bytes[0],
                5122 => Normalized ? Math.Max(-1, BinaryPrimitives.ReadInt16LittleEndian(bytes) / 32767f)
                    : BinaryPrimitives.ReadInt16LittleEndian(bytes),
                5123 => Normalized ? BinaryPrimitives.ReadUInt16LittleEndian(bytes) / 65535f
                    : BinaryPrimitives.ReadUInt16LittleEndian(bytes),
                5125 => BinaryPrimitives.ReadUInt32LittleEndian(bytes),
                _ => BinaryPrimitives.ReadSingleLittleEndian(bytes)
            };
            if (!float.IsFinite(value)) throw new InvalidDataException("Attribut glTF non fini.");
            return value;
        }
    }

    private static JsonArray Array(JsonNode? node, string key) => node?[key] as JsonArray ?? [];
    private static JsonNode At(JsonArray array, int index) => (uint)index < array.Count && array[index] is { } item
        ? item : throw new InvalidDataException("Indice de ressource glTF invalide.");
    private static string S(JsonNode? node, string fallback = "") => node?.GetValue<string>() ?? fallback;
    private static int I(JsonNode? node, int fallback = 0) => node?.GetValue<int>() ?? fallback;
    private static float F(JsonNode? node, float fallback = 0)
    {
        var value = node?.GetValue<float>() ?? fallback;
        return float.IsFinite(value) ? value : throw new InvalidDataException("Nombre glTF non fini.");
    }
    private static float[] Floats(JsonNode? array, float[] defaults) => array == null ? defaults : array.AsArray().Count == defaults.Length
        ? array.AsArray().Select(value => F(value)).ToArray() : throw new InvalidDataException("Vecteur glTF invalide.");
}
