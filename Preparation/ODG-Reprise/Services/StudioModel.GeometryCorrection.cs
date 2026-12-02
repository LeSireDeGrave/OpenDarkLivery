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

internal sealed record AutoMeshGeometryEdit(int SourceFace, Vector3 Barycentric, Vector3 OffsetMetres,
    float RadiusMetres, float Smoothing, string? Name);
internal sealed record AutoMeshGeometryEditResult(byte[] Glb, int Moved, string Part);

internal sealed partial class StudioModel
{
    internal AutoMeshGeometryEditResult CorrectAutoMesh(AutoMeshGeometryEdit edit)
    {
        if (_gltf == null || (uint)edit.SourceFace >= _triangles.Count
            || !float.IsFinite(edit.OffsetMetres.LengthSquared()) || !float.IsFinite(edit.RadiusMetres) || edit.RadiusMetres < 0
            || !float.IsFinite(edit.Smoothing) || edit.Smoothing is < 0 or > 1)
            throw new InvalidDataException("Correction de géométrie invalide.");
        var root = _gltf.DeepClone().AsObject();
        var nodes = Array(root, "nodes");
        var meshes = Array(root, "meshes");
        var accessors = Array(root, "accessors");
        var views = Array(root, "bufferViews");
        var origins = _primitiveOrigins.Select(origin => (Origin: origin, Node: At(nodes, origin.Node),
            Mesh: At(meshes, I(At(nodes, origin.Node)["mesh"])))).ToArray();
        var parts = origins.Select(value => (value.Origin, value.Node, value.Mesh,
            Primitive: At(Array(value.Mesh, "primitives"), value.Origin.Primitive)))
            .Where(item => item.Primitive["extras"] is JsonObject extras && extras["odlEvidence"] != null).ToArray();
        var selected = parts.SingleOrDefault(item =>
            edit.SourceFace >= item.Origin.FirstTriangle && edit.SourceFace < item.Origin.FirstTriangle + item.Origin.Triangles);
        if (selected.Origin == null) throw new InvalidDataException("Choisissez une pièce issue d’AutoMesh.");
        var partName = S(selected.Node["name"]);
        var changesGeometry = edit.OffsetMetres != Vector3.Zero || edit.Smoothing > 0;
        if (changesGeometry && Observed(selected.Primitive))
            throw new InvalidDataException("Les points UV mesurés sont verrouillés.");
        if (!changesGeometry && string.IsNullOrWhiteSpace(edit.Name))
            throw new InvalidDataException("Indiquez un déplacement, un lissage ou un nouveau nom.");
        if (!string.IsNullOrWhiteSpace(edit.Name))
        {
            partName = edit.Name.Trim();
            selected.Node["name"] = partName;
            selected.Mesh["name"] = partName;
            selected.Primitive["extras"]!["odlUserPartName"] = partName;
        }
        var buffers = (byte[][])_buffers.Clone();
        var moves = new Dictionary<Vector3, Vector3>();
        if (changesGeometry)
        {
            var locked = new HashSet<Vector3>();
            foreach (var item in parts.Where(item => Observed(item.Primitive)))
                for (var i = 0; i < item.Origin.Vertices; i++) locked.Add(_positions[item.Origin.FirstVertex + i]);
            var corners = _triangles[edit.SourceFace].Corners;
            var anchor = _positions[corners[edit.Barycentric.X >= edit.Barycentric.Y && edit.Barycentric.X >= edit.Barycentric.Z
                ? 0 : edit.Barycentric.Y >= edit.Barycentric.Z ? 1 : 2].Position];
            if (locked.Contains(anchor)) throw new InvalidDataException("Ce sommet rattache la surface à un UV mesuré.");
            var graph = new Dictionary<Vector3, HashSet<Vector3>>();
            var eligible = parts.Where(item => !Observed(item.Primitive)).ToArray();
            foreach (var item in eligible)
            foreach (var t in Faces(item.Origin))
            {
                var (a, b, c) = Points(t);
                Connect(a,b); Connect(b,c); Connect(c,a);
            }
            var distance = new Dictionary<Vector3, float> { [anchor] = 0 };
            var remaining = new PriorityQueue<Vector3, float>();
            remaining.Enqueue(anchor, 0);
            while (remaining.TryDequeue(out var point, out var from))
            {
                if (from != distance[point] || locked.Contains(point)) continue;
                var neighbours = graph[point];
                var taper = edit.RadiusMetres > 0 ? Math.Clamp(1 - from / edit.RadiusMetres, 0, 1) : 1;
                taper *= taper * (3 - 2 * taper);
                var centroid = neighbours.Aggregate(Vector3.Zero, (sum, p) => sum + p) / neighbours.Count;
                var position = point + taper * (edit.OffsetMetres + edit.Smoothing * (centroid - point));
                if (position != point) moves.Add(point, position);
                foreach (var neighbor in neighbours)
                {
                    if (locked.Contains(neighbor)) continue;
                    var d = from + Vector3.Distance(point, neighbor);
                    if (d >= edit.RadiusMetres || distance.TryGetValue(neighbor, out var previous) && previous <= d) continue;
                    distance[neighbor] = d;
                    remaining.Enqueue(neighbor, d);
                }
            }
            if (moves.Count == 0) throw new InvalidDataException("Aucun point modifiable dans la sélection.");
            var current = new Dictionary<Vector3, Vector3>();
            foreach (var item in eligible)
            foreach (var face in Faces(item.Origin))
            {
                var (a, b, c) = Points(face);
                if (!moves.ContainsKey(a) && !moves.ContainsKey(b) && !moves.ContainsKey(c)) continue;
                var before = Vector3.Cross(b - a, c - a);
                var after = Vector3.Cross(To(b) - To(a), To(c) - To(a));
                if (Vector3.Dot(before, after) <= .1f * before.LengthSquared())
                    throw new InvalidDataException("Le déplacement retourne ou écrase un triangle. Réduisez le déplacement ou augmentez le rayon.");
                Accumulate(a, after); Accumulate(b, after); Accumulate(c, after);
            }
            using var memory = RasterMemoryBudget.Reserve(_buffers.Sum(buffer => (long)buffer.Length));
            foreach (var item in eligible)
            {
                var range = Enumerable.Range(item.Origin.FirstVertex, item.Origin.Vertices);
                if (!range.Any(i => moves.ContainsKey(_positions[i]))) continue;
                if (item.Origin.Mirrored || new[] { "matrix", "scale", "rotation", "translation" }.Any(field => item.Node[field] != null))
                    throw new InvalidDataException("Les corrections métriques exigent le repère natif d’AutoMesh.");
                var attributes = item.Primitive["attributes"]!.AsObject();
                var pos = At(accessors, I(attributes["POSITION"]));
                var nor = At(accessors, I(attributes["NORMAL"], -1));
                var minimum = new Vector3(float.MaxValue);
                var maximum = -minimum;
                for (var i = 0; i < item.Origin.Vertices; i++)
                {
                    var original = _positions[item.Origin.FirstVertex + i];
                    var updated = To(original);
                    minimum = Vector3.Min(minimum, updated);
                    maximum = Vector3.Max(maximum, updated);
                    if (updated != original) Write(pos, i, updated);
                    if (current.TryGetValue(original, out var normal) && !locked.Contains(original) && normal.LengthSquared() > 0)
                        Write(nor, i, Vector3.Normalize(normal));
                }
                pos["min"] = new JsonArray(minimum.X, minimum.Y, minimum.Z);
                pos["max"] = new JsonArray(maximum.X, maximum.Y, maximum.Z);
            }

            void Accumulate(Vector3 p, Vector3 n) => current[p] = current.GetValueOrDefault(p) + n;
            Vector3 To(Vector3 p) => moves.GetValueOrDefault(p, p);
            void Connect(Vector3 a, Vector3 b)
            {
                if (!graph.TryGetValue(a, out var first)) graph.Add(a, first = []);
                if (!graph.TryGetValue(b, out var second)) graph.Add(b, second = []);
                first.Add(b); second.Add(a);
            }
            void Write(JsonNode accessor, int index, Vector3 value)
            {
                if (I(accessor["componentType"]) != 5126 || S(accessor["type"]) != "VEC3" || accessor["sparse"] != null)
                    throw new InvalidDataException("Les sommets doivent utiliser les tampons float32 d’AutoMesh.");
                var view = At(views, I(accessor["bufferView"]));
                var id = I(view["buffer"]);
                if (ReferenceEquals(buffers[id], _buffers[id])) buffers[id] = (byte[])_buffers[id].Clone();
                var start = checked(I(view["byteOffset"]) + I(accessor["byteOffset"]) + index * I(view["byteStride"], 12));
                BinaryPrimitives.WriteSingleLittleEndian(buffers[id].AsSpan(start), value.X);
                BinaryPrimitives.WriteSingleLittleEndian(buffers[id].AsSpan(start + 4), value.Y);
                BinaryPrimitives.WriteSingleLittleEndian(buffers[id].AsSpan(start + 8), value.Z);
            }
        }
        return new(ExportGltf("correction.glb", [], true, root, buffers)["correction.glb"], moves.Count, partName);

        static bool Observed(JsonNode primitive) => primitive["extras"]?["odlVerifiedUv"]?.GetValue<bool>() == true;
        IEnumerable<ModelTriangle> Faces(PrimitiveOrigin origin) => _triangles.Skip(origin.FirstTriangle).Take(origin.Triangles);
        (Vector3, Vector3, Vector3) Points(ModelTriangle t) => (_positions[t.A.Position], _positions[t.B.Position], _positions[t.C.Position]);
    }
}
