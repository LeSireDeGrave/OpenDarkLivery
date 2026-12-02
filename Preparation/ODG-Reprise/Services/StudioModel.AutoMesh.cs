// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal sealed partial class StudioModel
{
    internal static byte[] WriteAutoMesh(IReadOnlyList<AutoMeshPart> parts, string? attribution = null)
    {
        var meshes = new JsonArray();
        var nodes = new JsonArray();
        var scene = new JsonArray();
        var views = new JsonArray();
        var accessors = new JsonArray();
        var materials = new JsonArray(
            Material("Carrosserie AutoMesh", .60f,.62f,.65f,.2f,.34f),
            Material("Fibre noire", .028f,.033f,.038f,.26f,.57f),
            Material("Vitrage fumé", .039f,.070f,.100f,.54f,.18f),
            Material("Pneumatique", .023f,.024f,.027f,.0f,.88f),
            Material("Alliage", .49f,.52f,.56f,.85f,.28f),
            Material("Frein", .18f,.18f,.19f,.67f,.55f),
            Material("Optique avant", .52f,.65f,.77f,.60f,.17f),
            Material("Feu rouge", .48f,.009f,.018f,.31f,.23f));
        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer);
        foreach (var group in parts.GroupBy(part => part.Name, StringComparer.Ordinal))
        {
            var primitives = new JsonArray();
            foreach (var part in group)
            {
                var minimum = part.Points.Aggregate(Vector3.Min);
                var maximum = part.Points.Aggregate(Vector3.Max);
                var position = Access(5126, part.Points.Length, "VEC3", checked(part.Points.Length * 12), 34962);
                var positionInfo = accessors[position]!;
                positionInfo["min"] = Vector(minimum);
                positionInfo["max"] = Vector(maximum);
                foreach (var point in part.Points) Write(point);
                var normal = Access(5126, part.Normals.Length, "VEC3", checked(part.Normals.Length * 12), 34962);
                foreach (var point in part.Normals) Write(point);
                var attrs = new JsonObject { ["POSITION"] = position, ["NORMAL"] = normal };
                if (part.Uvs is { } uv)
                {
                    attrs["TEXCOORD_0"] = Access(5126, uv.Length, "VEC2", checked(uv.Length * 8), 34962);
                    foreach (var point in uv) { writer.Write(point.X); writer.Write(point.Y); }
                }
                var indices = Access(5125, part.Indices.Length, "SCALAR", checked(part.Indices.Length * 4), 34963);
                foreach (var index in part.Indices) writer.Write(index);
                primitives.Add(new JsonObject { ["attributes"] = attrs, ["indices"] = indices, ["material"] = part.Material });
            }
            scene.Add(nodes.Count);
            nodes.Add(new JsonObject { ["name"] = group.Key, ["mesh"] = meshes.Count });
            meshes.Add(new JsonObject { ["name"] = group.Key, ["primitives"] = primitives });
        }
        var asset = new JsonObject { ["version"] = "2.0", ["generator"] = "OpenDarkLivery AutoMesh" };
        if (!string.IsNullOrWhiteSpace(attribution)) asset["copyright"] = attribution;
        var root = new JsonObject
        {
            ["asset"] = asset,
            ["scene"] = 0, ["scenes"] = new JsonArray(new JsonObject { ["name"] = "AutoMesh", ["nodes"] = scene }),
            ["nodes"] = nodes, ["meshes"] = meshes, ["materials"] = materials, ["accessors"] = accessors,
            ["bufferViews"] = views, ["buffers"] = new JsonArray(new JsonObject { ["byteLength"] = buffer.Length })
        };
        return MakeGlb(JsonSerializer.SerializeToUtf8Bytes(root), buffer.ToArray());

        int Access(int component, int count, string type, int length, int target)
        {
            var index = accessors.Count;
            accessors.Add(new JsonObject { ["componentType"] = component, ["count"] = count, ["type"] = type,
                ["bufferView"] = views.Count });
            views.Add(new JsonObject { ["buffer"] = 0, ["byteOffset"] = checked((int)buffer.Position),
                ["byteLength"] = length, ["target"] = target });
            return index;
        }
        void Write(Vector3 point) { writer.Write(point.X); writer.Write(point.Y); writer.Write(point.Z); }
        static JsonObject Material(string name, float r, float g, float b, float metal, float rough) =>
            new() { ["name"] = name, ["doubleSided"] = true, ["pbrMetallicRoughness"] = new JsonObject
                { ["baseColorFactor"] = new JsonArray(r,g,b,1), ["metallicFactor"] = metal, ["roughnessFactor"] = rough } };
    }
}
