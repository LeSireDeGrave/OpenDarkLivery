// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json.Nodes;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal sealed partial class StudioModel
{
    internal (byte[] Bytes, int UvSet) ExportAdaptedUv(int originalUv,
        IReadOnlyDictionary<int, AdaptedUvTriangle> adapted, bool allowMissingOriginal = false)
    {
        if (_gltf == null || adapted.Count == 0) throw new InvalidDataException("L’adaptation exige un atlas glTF et au moins un îlot.");
        var root = _gltf.DeepClone().AsObject();
        var nodes = Array(root, "nodes");
        var meshes = Array(root, "meshes");
        var views = EnsureArray(root, "bufferViews");
        var accessors = EnsureArray(root, "accessors");
        var uvSet = checked(UvSets.DefaultIfEmpty(-1).Max() + 1);
        var affected = _primitiveOrigins.Where(origin => Enumerable.Range(origin.FirstTriangle, origin.Triangles)
            .Any(adapted.ContainsKey)).GroupBy(origin => origin.Node);
        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer);
        using var memory = RasterMemoryBudget.Reserve(checked(_positions.Count * 32L));
        foreach (var group in affected)
        {
            if (group.Select(origin => origin.Primitive).Distinct().Count() != group.Count())
                throw new InvalidDataException("Le même nœud glTF apparaît dans plusieurs branches de la scène active.");
            var node = At(nodes, group.Key);
            var mesh = At(meshes, I(node["mesh"])).DeepClone();
            node["mesh"] = meshes.Count;
            meshes.Add(mesh);
            var primitives = Array(mesh, "primitives");
            foreach (var origin in group.OrderByDescending(item => item.Primitive))
            {
                var primitive = At(primitives, origin.Primitive);
                var subset = Enumerable.Range(origin.FirstTriangle, origin.Triangles).ToArray();
                if (Gather(subset, origin) is { } target)
                {
                    AddChannel(primitive, target);
                    continue;
                }
                // One original vertex can be used by multiple islands. Split the triangle index lists
                // at that seam while keeping the original mesh attribute buffers and node hierarchy.
                primitives.RemoveAt(origin.Primitive);
                var insertion = origin.Primitive;
                foreach (var partition in subset.GroupBy(index => adapted.GetValueOrDefault(index)?.Island ?? -1))
                {
                    var child = primitive.DeepClone();
                    var indices = partition.ToArray();
                    AddIndices(child, indices, origin);
                    if (partition.Key >= 0)
                    {
                        var coordinates = Gather(indices, origin)
                            ?? throw new InvalidDataException("Un îlot produit des coordonnées incompatibles sur le même sommet.");
                        AddChannel(child, coordinates);
                    }
                    primitives.Insert(insertion++, child);
                }
            }
        }
        const string filename = "modele-adapte.glb";
        return (ExportGltf(filename, [], binary: true, root, [.. _buffers, buffer.ToArray()])[filename], uvSet);

        Vector2[]? Gather(int[] indices, PrimitiveOrigin origin)
        {
            var target = new Vector2[origin.Vertices];
            var assigned = new bool[origin.Vertices];
            foreach (var index in indices)
            {
                if (!adapted.TryGetValue(index, out var uv)) continue;
                var face = _triangles[index];
                if (!Assign(face.A.Position, uv.A) || !Assign(face.B.Position, uv.B) || !Assign(face.C.Position, uv.C))
                    return null;
            }
            return indices.Any(index => !adapted.ContainsKey(index)
                && _triangles[index].Corners.Any(corner => assigned[corner.Position - origin.FirstVertex])) ? null : target;

            bool Assign(int position, Vector2 point)
            {
                var index = position - origin.FirstVertex;
                if (assigned[index] && Vector2.DistanceSquared(target[index], point) > 1e-12f) return false;
                assigned[index] = true;
                target[index] = point;
                return true;
            }
        }

        void AddChannel(JsonNode primitive, Vector2[] coordinates)
        {
            (primitive["extensions"] as JsonObject)?.Remove("KHR_draco_mesh_compression");
            var attributes = primitive["attributes"]!.AsObject();
            var original = attributes[$"TEXCOORD_{originalUv}"];
            if (original == null && !allowMissingOriginal) throw new InvalidDataException("Carte UV source absente.");
            var blank = -1;
            for (var set = 0; set < uvSet; set++)
                if (attributes[$"TEXCOORD_{set}"] == null)
                {
                    if (original != null) attributes[$"TEXCOORD_{set}"] = original.DeepClone();
                    else
                    {
                        if (blank < 0)
                        {
                            blank = NewAccessor(5126,coordinates.Length,"VEC2",checked(coordinates.Length*8),34962);
                            foreach (var _ in coordinates) { writer.Write(0f); writer.Write(0f); }
                        }
                        attributes[$"TEXCOORD_{set}"] = blank;
                    }
                }
            attributes[$"TEXCOORD_{uvSet}"] = NewAccessor(5126, coordinates.Length, "VEC2", checked(coordinates.Length * 8), 34962);
            if (primitive["extras"] is JsonObject extras && (extras["odlObservedUvSet"] != null
                || extras["odlTransferredUvSet"] != null || extras["odlInterpolatedUvSet"] != null))
                extras["odlUvMatchSet"] = uvSet;
            if (allowMissingOriginal)
            {
                if (primitive["extras"] is not JsonObject) primitive["extras"] = new JsonObject();
                primitive["extras"]!["odlReferenceUvSet"] = uvSet;
            }
            foreach (var point in coordinates) { writer.Write(point.X); writer.Write(point.Y); }
        }

        void AddIndices(JsonNode primitive, int[] triangles, PrimitiveOrigin origin)
        {
            (primitive["extensions"] as JsonObject)?.Remove("KHR_draco_mesh_compression");
            primitive["mode"] = 4;
            primitive["indices"] = NewAccessor(5125, checked(triangles.Length * 3), "SCALAR", checked(triangles.Length * 12), 34963);
            foreach (var index in triangles)
            {
                var face = _triangles[index];
                writer.Write((uint)(face.A.Position - origin.FirstVertex));
                writer.Write((uint)((origin.Mirrored ? face.C : face.B).Position - origin.FirstVertex));
                writer.Write((uint)((origin.Mirrored ? face.B : face.C).Position - origin.FirstVertex));
            }
        }

        int NewAccessor(int component, int count, string type, int bytes, int target)
        {
            var index = accessors.Count;
            accessors.Add(new JsonObject { ["bufferView"] = views.Count, ["componentType"] = component,
                ["count"] = count, ["type"] = type });
            views.Add(new JsonObject { ["buffer"] = _buffers.Length, ["byteOffset"] = checked((int)buffer.Position),
                ["byteLength"] = bytes, ["target"] = target });
            return index;
        }
    }
}
