// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json.Nodes;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record SurfaceUvReference(string Sha256, int UvSet, int? Material, string? Attribution,
    VehicleUvCoverage Coverage, Vector2 AtlasSize);

internal sealed partial class StudioModel
{
    internal string? GltfAttribution => _gltf?["asset"]?["copyright"]?.GetValue<string>();

    internal (byte[] Bytes, int UvSet) ExportAdaptedUv(int originalUv,
        IReadOnlyDictionary<int, AdaptedUvTriangle> adapted, bool allowMissingOriginal = false,
        IReadOnlyDictionary<int, AdaptedUvTriangle>? projected = null, IReadOnlyDictionary<int, SurfaceUvPatch[]>? seams = null,
        SurfaceUvReference? reference = null, IReadOnlySet<int>? anchoredSeams = null,
        IReadOnlyDictionary<int, VehicleAtlasPanel>? generatedRegions = null, IReadOnlySet<int>? hiddenDuplicates = null)
    {
        if (_gltf == null || adapted.Count + (projected?.Count ?? 0) + (seams?.Count ?? 0) == 0)
            throw new InvalidDataException("L'adaptation exige un atlas glTF et au moins un îlot.");
        var root = _gltf.DeepClone().AsObject();
        var nodes = Array(root, "nodes");
        var meshes = Array(root, "meshes");
        var views = EnsureArray(root, "bufferViews");
        var accessors = EnsureArray(root, "accessors");
        var uvSet = checked(UvSets.DefaultIfEmpty(-1).Max() + 1);
        if (reference != null)
        {
            var asset = root["asset"]!.AsObject();
            if (asset["extras"] is not JsonObject extras) asset["extras"] = extras = new JsonObject();
            extras["odlReferenceUv"] = new JsonObject
            {
                ["sha256"] = reference.Sha256, ["referenceUvSet"] = reference.UvSet, ["referenceMaterial"] = reference.Material,
                ["derivedUvSet"] = uvSet, ["referenceAttribution"] = reference.Attribution,
                ["usableReferenceArea"] = reference.Coverage.UsableArea, ["referencePaintArea"] = reference.Coverage.ReferenceArea,
                ["qualificationAtlasPixels"] = Math.Min(reference.AtlasSize.X, reference.AtlasSize.Y),
                ["qualificationAtlasWidth"] = reference.AtlasSize.X, ["qualificationAtlasHeight"] = reference.AtlasSize.Y
            };
        }
        var affected = _primitiveOrigins.Where(origin => Enumerable.Range(origin.FirstTriangle, origin.Triangles)
            .Any(index => Coordinates(index) != null || seams?.ContainsKey(index) == true || hiddenDuplicates?.Contains(index) == true))
            .GroupBy(origin => origin.Node);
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
                var homogeneous = subset.Length > 0 && subset.All(index => Coordinates(index) != null
                    && Provenance(index) == Provenance(subset[0]));
                if (generatedRegions == null && (!allowMissingOriginal || homogeneous) && Gather(subset, origin) is { } target)
                {
                    AddChannel(primitive, target, Provenance(subset[0]));
                    continue;
                }
                // One original vertex can be used by multiple islands. Split the triangle index lists
                // at that seam while keeping the original mesh attribute buffers and node hierarchy.
                primitives.RemoveAt(origin.Primitive);
                var insertion = origin.Primitive;
                var splitAttributes = generatedRegions != null || projected != null && CanSplitSurfaceUv(nodes[group.Key]!, primitive);
                foreach (var partition in subset.GroupBy(index => (Provenance: Provenance(index), Region: generatedRegions?.GetValueOrDefault(index),
                    Island: Coordinates(index) is { } uv ? splitAttributes ? 0 : uv.Island : -1,
                    HiddenDuplicate: hiddenDuplicates?.Contains(index) == true)))
                {
                    var child = primitive.DeepClone();
                    var indices = partition.ToArray();
                    if (partition.Key.Provenance == "interpolated-seam")
                        AddExpanded(child, origin, indices.SelectMany(index => seams![index].Select(patch => (index, patch))));
                    else if (partition.Key.Island < 0)
                        AddIndices(child, indices, origin);
                    else if (Gather(indices, origin) is { } coordinates)
                    {
                        AddIndices(child, indices, origin);
                        AddChannel(child, coordinates, partition.Key.Provenance);
                    }
                    else if (generatedRegions != null)
                        AddGeneratedCoordinates(child, origin, indices);
                    else if (splitAttributes)
                        AddExpanded(child, origin, indices.Select(index => (index,
                            new SurfaceUvPatch(Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, Coordinates(index)!))),
                            partition.Key.Provenance);
                    else
                        throw new InvalidDataException("Un îlot produit des coordonnées incompatibles sur le même sommet.");
                    if (partition.Key.Region is { } region)
                    {
                        if (child["extras"] is not JsonObject) child["extras"] = new JsonObject();
                        child["extras"]!["odlGeneratedUvSet"] = uvSet;
                        child["extras"]!["odlGeneratedUvRegion"] = region.Name;
                        child["extras"]!["odlVehiclePanelId"] = region.Id;
                        child["extras"]!["odlVehiclePanelEvidence"] = region.Evidence.ToString();
                    }
                    if (partition.Key.HiddenDuplicate)
                    {
                        if (child["extras"] is not JsonObject extras) child["extras"] = extras = new JsonObject();
                        if (extras["odlCoincidentUvSets"] is not JsonArray duplicateSets)
                            extras["odlCoincidentUvSets"] = duplicateSets = new JsonArray();
                        duplicateSets.Add(uvSet);
                    }
                    primitives.Insert(insertion++, child);
                }
            }
        }
        const string filename = "modele-adapte.glb";
        return (ExportGltf(filename, [], binary: true, root, [.. _buffers, buffer.ToArray()])[filename], uvSet);

        AdaptedUvTriangle? Coordinates(int index) => adapted.GetValueOrDefault(index) ?? projected?.GetValueOrDefault(index);
        string? Provenance(int index) => seams?.ContainsKey(index) == true ? "interpolated-seam"
            : anchoredSeams?.Contains(index) == true ? "projected-on-seam"
            : projected?.ContainsKey(index) == true ? "projected" : adapted.ContainsKey(index) && projected != null ? "coincident" : null;

        Vector2[]? Gather(int[] indices, PrimitiveOrigin origin)
        {
            var target = new Vector2[origin.Vertices];
            var assigned = new bool[origin.Vertices];
            foreach (var index in indices)
            {
                if (Coordinates(index) is not { } uv) continue;
                var face = _triangles[index];
                if (!Assign(face.A.Position, uv.A) || !Assign(face.B.Position, uv.B) || !Assign(face.C.Position, uv.C))
                    return null;
            }
            return indices.Any(index => Coordinates(index) == null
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

        void AddChannel(JsonNode primitive, Vector2[] coordinates, string? provenance = null)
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
            if (allowMissingOriginal && generatedRegions == null)
            {
                if (primitive["extras"] is not JsonObject) primitive["extras"] = new JsonObject();
                primitive["extras"]!["odlReferenceUvSet"] = uvSet;
                if (provenance != null) primitive["extras"]!["odlReferenceUvMethod"] = provenance;
            }
            foreach (var point in coordinates) { writer.Write(point.X); writer.Write(point.Y); }
        }

        void AddExpanded(JsonNode primitive, PrimitiveOrigin origin, IEnumerable<(int Index, SurfaceUvPatch Patch)> patches,
            string? provenance = "interpolated-seam")
        {
            var vertices = new List<(int A, int B, int C, Vector3 Weight, Vector2 Uv)>();
            foreach (var (index, patch) in patches)
            {
                var f = _triangles[index];
                var a = (f.A.Position - origin.FirstVertex, f.B.Position - origin.FirstVertex, f.C.Position - origin.FirstVertex);
                vertices.Add((a.Item1, a.Item2, a.Item3, patch.A, patch.Uvs.A));
                vertices.Add((a.Item1, a.Item2, a.Item3, origin.Mirrored ? patch.C : patch.B,
                    origin.Mirrored ? patch.Uvs.C : patch.Uvs.B));
                vertices.Add((a.Item1, a.Item2, a.Item3, origin.Mirrored ? patch.B : patch.C,
                    origin.Mirrored ? patch.Uvs.B : patch.Uvs.C));
            }
            using var storage = RasterMemoryBudget.Reserve(checked(vertices.Count * 64L));
            primitive["mode"] = 4;
            primitive.AsObject().Remove("indices");
            var attributes = primitive["attributes"]!.AsObject();
            foreach (var attribute in attributes.ToArray())
            {
                var definition = At(Array(_gltf, "accessors"), I(attribute.Value));
                var type = S(definition["type"]);
                var width = type[^1] - '0';
                var source = Access(I(attribute.Value), width);
                var next = NewAccessor(5126, vertices.Count, type, checked(vertices.Count * width * 4), 34962);
                attributes[attribute.Key] = next;
                var min = new Vector3(float.PositiveInfinity);
                var max = new Vector3(float.NegativeInfinity);
                foreach (var vertex in vertices)
                {
                    if (attribute.Key is "POSITION" or "NORMAL" or "TANGENT")
                    {
                        var vector = new Vector3(Value(0), Value(1), Value(2));
                        if (attribute.Key != "POSITION" && vector.LengthSquared() > 0) vector = Vector3.Normalize(vector);
                        min = Vector3.Min(min, vector);
                        max = Vector3.Max(max, vector);
                        writer.Write(vector.X);
                        writer.Write(vector.Y);
                        writer.Write(vector.Z);
                        if (width == 4) writer.Write(Value(3) >= 0 ? 1f : -1f);
                    }
                    else
                        for (var axis = 0; axis < width; axis++) writer.Write(Value(axis));

                    float Value(int axis)
                    {
                        var a = source.Value(vertex.A, axis);
                        return a + vertex.Weight.Y * (source.Value(vertex.B, axis) - a)
                            + vertex.Weight.Z * (source.Value(vertex.C, axis) - a);
                    }
                }
                if (attribute.Key == "POSITION")
                {
                    accessors[next]!["min"] = new JsonArray(min.X, min.Y, min.Z);
                    accessors[next]!["max"] = new JsonArray(max.X, max.Y, max.Z);
                }
            }
            AddChannel(primitive, vertices.Select(vertex => vertex.Uv).ToArray(), provenance);
        }

        void AddGeneratedCoordinates(JsonNode primitive, PrimitiveOrigin origin, int[] triangles)
        {
            var vertices = new List<(int Source, Vector2 Uv)>();
            var lookup = new Dictionary<(int Source, Vector2 Uv), int>();
            var indices = new List<int>(checked(triangles.Length * 3));
            foreach (var index in triangles)
            {
                var face = _triangles[index];
                var uv = Coordinates(index)!;
                Add(face.A, uv.A);
                Add(origin.Mirrored ? face.C : face.B, origin.Mirrored ? uv.C : uv.B);
                Add(origin.Mirrored ? face.B : face.C, origin.Mirrored ? uv.B : uv.C);
            }
            primitive["mode"] = 4;
            primitive["indices"] = NewAccessor(5125, indices.Count, "SCALAR", checked(indices.Count * 4), 34963);
            foreach (var index in indices) writer.Write((uint)index);
            Duplicate(primitive["attributes"]!.AsObject());
            foreach (var morph in Array(primitive, "targets").OfType<JsonObject>()) Duplicate(morph);
            AddChannel(primitive, vertices.Select(vertex => vertex.Uv).ToArray());

            void Add(ModelCorner corner, Vector2 uv)
            {
                var key = (corner.Position - origin.FirstVertex, uv);
                if (!lookup.TryGetValue(key, out var index))
                {
                    lookup.Add(key, index = vertices.Count);
                    vertices.Add(key);
                }
                indices.Add(index);
            }

            void Duplicate(JsonObject attributes)
            {
                foreach (var (name, value) in attributes.ToArray())
                {
                    var sourceIndex = I(value);
                    var sourceDefinition = At(Array(_gltf, "accessors"), sourceIndex);
                    var type = S(sourceDefinition["type"]);
                    var dimensions = type == "SCALAR" ? 1 : type is "VEC2" or "VEC3" or "VEC4" ? type[^1] - '0'
                        : throw new InvalidDataException("Attribut de sommet glTF non pris en charge.");
                    var source = Access(sourceIndex, dimensions);
                    var componentSize = source.ComponentSize;
                    var elementSize = componentSize * dimensions;
                    var stride = (elementSize + 3) & ~3;
                    var accessor = NewAccessor(I(sourceDefinition["componentType"]), vertices.Count, type,
                        checked(vertices.Count * stride), 34962);
                    var definition = accessors[accessor]!.AsObject();
                    if (source.Normalized) definition["normalized"] = true;
                    if (stride != elementSize) views[I(definition["bufferView"])]!["byteStride"] = stride;
                    if (sourceDefinition["min"] is { } min) definition["min"] = min.DeepClone();
                    if (sourceDefinition["max"] is { } max) definition["max"] = max.DeepClone();
                    attributes[name] = accessor;
                    foreach (var (vertex, _) in vertices)
                    {
                        for (var axis = 0; axis < dimensions; axis++) source.WriteComponent(writer, vertex, axis);
                        for (var pad = elementSize; pad < stride; pad++) writer.Write((byte)0);
                    }
                }
            }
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

    internal bool[] SurfaceUvSplittableFaces()
    {
        var supported = new bool[_triangles.Count];
        var nodes = Array(_gltf, "nodes");
        var meshes = Array(_gltf, "meshes");
        foreach (var origin in _primitiveOrigins)
        {
            var node = At(nodes, origin.Node);
            var primitive = At(Array(At(meshes, I(node["mesh"])), "primitives"), origin.Primitive);
            if (CanSplitSurfaceUv(node, primitive)) System.Array.Fill(supported, true, origin.FirstTriangle, origin.Triangles);
        }
        return supported;
    }

    private static bool CanSplitSurfaceUv(JsonNode node, JsonNode primitive) => node["skin"] == null
        && primitive["targets"] == null && primitive["extensions"] == null
        && primitive["attributes"] is JsonObject attributes && attributes.All(attribute =>
            attribute.Key is "POSITION" or "NORMAL" or "TANGENT" or "COLOR_0"
            || attribute.Key.StartsWith("TEXCOORD_", StringComparison.Ordinal));
}
