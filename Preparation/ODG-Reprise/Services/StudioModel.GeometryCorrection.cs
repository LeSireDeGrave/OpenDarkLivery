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

internal enum AutoMeshEditSelection { Vertex, Edge, Face, Panel }
internal sealed record AutoMeshGeometryAnchor(int SourceFace, Vector3 Barycentric);
internal sealed record AutoMeshGeometryEdit(int SourceFace, Vector3 Barycentric, Vector3 OffsetMetres,
    float RadiusMetres, float Smoothing, string? Name, AutoMeshEditSelection Selection = AutoMeshEditSelection.Vertex,
    bool Symmetry = false, Vector3[]? CageOffsets = null, AutoMeshGeometryAnchor[]? Anchors = null);
internal sealed record AutoMeshGeometryEditResult(byte[] Glb, int Moved, string Part);

internal sealed partial class StudioModel
{
    internal AutoMeshGeometryEditResult CorrectAutoMesh(AutoMeshGeometryEdit edit)
    {
        if (_gltf == null || (uint)edit.SourceFace >= _triangles.Count
            || !float.IsFinite(edit.OffsetMetres.LengthSquared()) || !float.IsFinite(edit.RadiusMetres) || edit.RadiusMetres < 0
            || !float.IsFinite(edit.Smoothing) || edit.Smoothing is < 0 or > 1 || !Enum.IsDefined(edit.Selection)
            || !float.IsFinite(edit.Barycentric.LengthSquared())
            || edit.CageOffsets is { } cage && (edit.Selection != AutoMeshEditSelection.Panel || cage.Length != 8
                || cage.Any(offset => !float.IsFinite(offset.LengthSquared())))
            || edit.Anchors?.Any(anchor => (uint)anchor.SourceFace >= _triangles.Count
                || !float.IsFinite(anchor.Barycentric.LengthSquared())) == true)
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
        var changesGeometry = edit.OffsetMetres != Vector3.Zero || edit.Smoothing > 0
            || edit.CageOffsets?.Any(offset => offset != Vector3.Zero) == true;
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
            foreach (var anchor in edit.Anchors ?? [])
            {
                var vertex = Dominant(anchor.Barycentric);
                locked.Add(_positions[_triangles[anchor.SourceFace].Corners[vertex].Position]);
            }
            var corners = _triangles[edit.SourceFace].Corners;
            var weights = new[] { edit.Barycentric.X, edit.Barycentric.Y, edit.Barycentric.Z };
            var seeds = edit.Selection == AutoMeshEditSelection.Panel
                ? Enumerable.Range(selected.Origin.FirstVertex, selected.Origin.Vertices).Select(i => _positions[i])
                : Enumerable.Range(0, 3).OrderByDescending(i => weights[i]).Take(1 + (int)edit.Selection)
                    .Select(i => _positions[corners[i].Position]);
            var graph = new Dictionary<Vector3, HashSet<Vector3>>();
            var eligible = parts.Where(item => !Observed(item.Primitive)).ToArray();
            foreach (var item in eligible)
            foreach (var t in Faces(item.Origin))
            {
                var (a, b, c) = Points(t);
                Connect(a,b); Connect(b,c); Connect(c,a);
            }
            var cageVertices = edit.CageOffsets == null ? [] : seeds.ToArray();
            var cageMin = cageVertices.Length == 0 ? Vector3.Zero : cageVertices.Aggregate(Vector3.Min);
            var cageSpan = cageVertices.Length == 0 ? Vector3.Zero : cageVertices.Aggregate(Vector3.Max) - cageMin;
            var distance = new Dictionary<Vector3, float>();
            var remaining = new PriorityQueue<Vector3, float>();
            foreach (var seed in seeds.Distinct())
                if (!locked.Contains(seed) && graph.ContainsKey(seed))
                {
                    distance.Add(seed, 0);
                    remaining.Enqueue(seed, 0);
                }
            while (remaining.TryDequeue(out var point, out var from))
            {
                if (from != distance[point] || locked.Contains(point)) continue;
                var neighbours = graph[point];
                var taper = edit.RadiusMetres > 0 ? Math.Clamp(1 - from / edit.RadiusMetres, 0, 1) : 1;
                taper *= taper * (3 - 2 * taper);
                var centroid = neighbours.Aggregate(Vector3.Zero, (sum, p) => sum + p) / neighbours.Count;
                var position = point + taper * (edit.OffsetMetres + CageDisplacement(point) + edit.Smoothing * (centroid - point));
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
            if (edit.Symmetry && moves.Count != 0)
            {
                var coordinates = graph.Keys.ToLookup(SymmetryCell);
                foreach (var (point, updated) in moves.ToArray())
                {
                    if (MathF.Abs(point.X) < .002f) { moves[point] = updated with { X = point.X }; continue; }
                    var mirror = Mirror(point);
                    var (x, y, z) = SymmetryCell(mirror);
                    var best = .002f * .002f;
                    Vector3? match = null;
                    for (var dz = -1; dz <= 1; dz++)
                    for (var dy = -1; dy <= 1; dy++)
                    for (var dx = -1; dx <= 1; dx++)
                    foreach (var candidate in coordinates[(x + dx, y + dy, z + dz)])
                    {
                        var gap = Vector3.DistanceSquared(candidate, mirror);
                        if (gap >= best || locked.Contains(candidate) || moves.ContainsKey(candidate)) continue;
                        match = candidate;
                        best = gap;
                    }
                    if (match is { } partner) moves.Add(partner, partner + Mirror(updated - point));
                }
            }
            foreach (var point in moves.Where(move => move.Key == move.Value).Select(move => move.Key).ToArray())
                moves.Remove(point);
            if (moves.Count == 0) throw new InvalidDataException("Aucun point modifiable dans la sélection.");
            var current = new Dictionary<Vector3, Vector3>();
            var dirtyNormals = new HashSet<Vector3>();
            foreach (var item in eligible)
            foreach (var face in Faces(item.Origin))
            {
                var (a, b, c) = Points(face);
                if (!moves.ContainsKey(a) && !moves.ContainsKey(b) && !moves.ContainsKey(c)) continue;
                var before = Vector3.Cross(b - a, c - a);
                var after = Vector3.Cross(To(b) - To(a), To(c) - To(a));
                if (Vector3.Dot(before, after) <= .1f * before.LengthSquared())
                    throw new InvalidDataException("Le déplacement retourne ou écrase un triangle. Réduisez le déplacement ou augmentez le rayon.");
                dirtyNormals.Add(a); dirtyNormals.Add(b); dirtyNormals.Add(c);
            }
            foreach (var item in eligible)
            foreach (var face in Faces(item.Origin))
            {
                var (a, b, c) = Points(face);
                var normal = Vector3.Cross(To(b) - To(a), To(c) - To(a));
                Accumulate(a, normal); Accumulate(b, normal); Accumulate(c, normal);
            }
            using var memory = RasterMemoryBudget.Reserve(_buffers.Sum(buffer => (long)buffer.Length));
            foreach (var item in eligible)
            {
                var range = Enumerable.Range(item.Origin.FirstVertex, item.Origin.Vertices);
                if (!range.Any(i => dirtyNormals.Contains(_positions[i]))) continue;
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

            void Accumulate(Vector3 p, Vector3 n)
            {
                if (dirtyNormals.Contains(p)) current[p] = current.GetValueOrDefault(p) + n;
            }
            Vector3 CageDisplacement(Vector3 point)
            {
                if (edit.CageOffsets is not { } offsets) return Vector3.Zero;
                var relative = point - cageMin;
                var u = Ratio(relative.X, cageSpan.X);
                var v = Ratio(relative.Y, cageSpan.Y);
                var w = Ratio(relative.Z, cageSpan.Z);
                var near = Vector3.Lerp(Vector3.Lerp(offsets[0], offsets[1], u), Vector3.Lerp(offsets[2], offsets[3], u), v);
                var far = Vector3.Lerp(Vector3.Lerp(offsets[4], offsets[5], u), Vector3.Lerp(offsets[6], offsets[7], u), v);
                return Vector3.Lerp(near, far, w);

                static float Ratio(float value, float span) => span > 1e-6f ? Math.Clamp(value / span, 0, 1) : .5f;
            }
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
        static int Dominant(Vector3 w) => w.X >= w.Y && w.X >= w.Z ? 0 : w.Y >= w.Z ? 1 : 2;
        static Vector3 Mirror(Vector3 p) => new(-p.X, p.Y, p.Z);
        static (int, int, int) SymmetryCell(Vector3 p) => ((int)MathF.Floor(p.X / .002f),
            (int)MathF.Floor(p.Y / .002f), (int)MathF.Floor(p.Z / .002f));
        IEnumerable<ModelTriangle> Faces(PrimitiveOrigin origin) => _triangles.Skip(origin.FirstTriangle).Take(origin.Triangles);
        (Vector3, Vector3, Vector3) Points(ModelTriangle t) => (_positions[t.A.Position], _positions[t.B.Position], _positions[t.C.Position]);
    }
}
