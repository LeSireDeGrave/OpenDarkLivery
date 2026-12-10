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
    internal static byte[] WriteAutoMesh(IReadOnlyList<AutoMeshPart> parts, string? attribution = null,
        IReadOnlyDictionary<string, AutoMeshSurfaceInfo>? provenance = null, bool compact = false, bool neutralDiagnostic = false)
    {
        var meshes = new JsonArray();
        var nodes = new JsonArray();
        var scene = new JsonArray();
        var views = new JsonArray();
        var accessors = new JsonArray();
        var refinedOptics = parts.Any(part => part.Material is 12 or 13);
        var materials = new JsonArray(
            Material("Carrosserie AutoMesh", .60f,.62f,.65f,.2f,.34f),
            Material("Fibre noire", .028f,.033f,.038f,.26f,.57f),
            Material("Vitrage fumé", .039f,.070f,.100f,.54f,.18f),
            Material("Pneumatique", .023f,.024f,.027f,.0f,.88f),
            Material("Alliage", .49f,.52f,.56f,.85f,.28f),
            Material("Frein", .18f,.18f,.19f,.67f,.55f),
            Material("Optique avant", .52f,.65f,.77f,.60f,.17f),
            Material("Feu rouge", .48f,.009f,.018f,.31f,.23f));
        if (provenance != null || refinedOptics)
        {
            materials[1]!["extras"] = new JsonObject { ["odlProceduralFinish"] = "carbon" };
            materials.Add(Material("Carrosserie estimée", .36f,.39f,.42f,.18f,.43f));
            materials.Add(Material("Plastique estimé", .055f,.061f,.067f,.03f,.67f));
            var glass = Material("Vitrage estimé", .027f,.051f,.074f,.15f,.23f);
            glass["alphaMode"] = "BLEND";
            glass["pbrMetallicRoughness"]!["baseColorFactor"] = new JsonArray(.027f,.051f,.074f,.78f);
            materials.Add(glass);
            materials.Add(Material("Raccord géométrique", .34f,.37f,.40f,.16f,.48f));
        }
        if (refinedOptics)
        {
            materials.Add(Optic("Optique avant · polycarbonate", .27f, .34f, .40f));
            materials.Add(Optic("Feu arrière · lentille rouge", .48f, .016f, .022f));
        }
        if (neutralDiagnostic)
            for (var i = 0; i < materials.Count; i++)
                materials[i] = Material($"Gris diagnostic {i}", .61f, .61f, .61f, 0, .74f);
        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer);
        foreach (var group in parts.GroupBy(part => part.Name, StringComparer.Ordinal))
        {
            var primitives = new JsonArray();
            foreach (var original in group)
            {
                var part = compact ? UseReferencedVertices(original) : original;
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
                var primitive = new JsonObject { ["attributes"] = attrs, ["indices"] = indices, ["material"] = part.Material };
                if (provenance != null && provenance.TryGetValue(part.Name, out var surface))
                {
                    var evidence = new JsonObject
                    {
                        ["odlEvidence"] = surface.Evidence.ToString(), ["odlVehiclePart"] = surface.Part.ToString(),
                        ["odlMaterialFamily"] = surface.MaterialFamily.ToString(), ["odlConfidence"] = surface.Confidence,
                        ["odlConfidenceKind"] = "heuristic",
                        ["odlRecognitionBasis"] = surface.Indicator, ["odlVerifiedUv"] = surface.VerifiedUv,
                        ["odlVerifiedMaterial"] = surface.VerifiedMaterial
                    };
                    if (surface.VerifiedUv) evidence["odlObservedUvSet"] = 0;
                    if (surface.Evidence == AutoMeshEvidence.TransferredUv) evidence["odlTransferredUvSet"] = 0;
                    if (surface.Evidence == AutoMeshEvidence.PanelInterpolation) evidence["odlInterpolatedUvSet"] = 0;
                    primitive["extras"] = evidence;
                }
                primitives.Add(primitive);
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
        if (refinedOptics && !neutralDiagnostic) root["extensionsUsed"] = new JsonArray("KHR_materials_clearcoat");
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
        static JsonObject Optic(string name, float red, float green, float blue)
        {
            var material = Material(name, red, green, blue, 0, .24f);
            material["extensions"] = new JsonObject
            {
                ["KHR_materials_clearcoat"] = new JsonObject { ["clearcoatFactor"] = 1, ["clearcoatRoughnessFactor"] = .085f }
            };
            return material;
        }
    }

    private static AutoMeshPart UseReferencedVertices(AutoMeshPart part)
    {
        var remap = new Dictionary<uint,uint>();
        var points = new List<Vector3>();
        var normals = new List<Vector3>();
        var uvs = part.Uvs != null ? new List<Vector2>() : null;
        var indices = new uint[part.Indices.Length];
        for (var i = 0; i < indices.Length; i++)
        {
            var old = part.Indices[i];
            if (!remap.TryGetValue(old,out var index))
            {
                remap.Add(old,index = (uint)points.Count);
                points.Add(part.Points[old]);
                normals.Add(part.Normals[old]);
                if (uvs != null) uvs.Add(part.Uvs![old]);
            }
            indices[i] = index;
        }
        return part with { Points = points.ToArray(), Normals = normals.ToArray(), Uvs = uvs?.ToArray(), Indices = indices };
    }
}
