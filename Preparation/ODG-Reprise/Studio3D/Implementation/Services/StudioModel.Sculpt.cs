// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json.Nodes;
using System.Threading;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal enum StudioSculptTool { Smooth, Raise, Lower, Flatten }
internal readonly record struct StudioSculptDab(int Face, Vector3 Position);
internal sealed record StudioSculptStroke(StudioSculptDab[] Dabs, StudioSculptTool Tool, float Radius, float Strength);
internal sealed record StudioSculptResult(byte[] Bytes, int Vertices);

internal sealed partial class StudioModel
{
    internal bool CanSculpt => _gltf is { } geometry && geometry["animations"] == null && geometry["skins"] == null
        && !Array(geometry,"meshes").Any(m => Array(m,"primitives").Any(p => p?["targets"] != null))
        && _primitiveOrigins.Count > 0;

    internal StudioSculptResult? Sculpt(IReadOnlyList<StudioSculptStroke> strokes, CancellationToken token)
    {
        if (!CanSculpt || _gltf == null) throw new InvalidDataException("La sculpture requiert un glTF statique sans morphing.");
        if (strokes.Any(s => !(s.Radius > 0 && float.IsFinite(s.Radius) && s.Strength is > 0 and <= 1 && Enum.IsDefined(s.Tool))))
            throw new InvalidDataException("Rayon et intensité de sculpture invalides.");
        if (strokes.Count == 0) return null;
        using var budget = RasterMemoryBudget.Reserve(checked(_positions.Count * 160L + _triangles.Count * 28L));
        var known = new Dictionary<Vector3,int>();
        var originals = new List<Vector3>();
        var welded = _positions.Select(p =>
        {
            if (known.TryGetValue(p,out var index)) return index;
            known.Add(p,index = originals.Count);
            originals.Add(p);
            return index;
        }).ToArray();
        var positions = originals.ToArray();
        var neighbours = new HashSet<int>?[positions.Length];
        var normals = new Vector3[positions.Length];
        foreach (var t in _triangles)
        {
            var (a,b,c) = (welded[t.A.Position],welded[t.B.Position],welded[t.C.Position]);
            Link(a,b); Link(b,c); Link(c,a);
            var n = Vector3.Cross(positions[b]-positions[a],positions[c]-positions[a]);
            normals[a]+=n; normals[b]+=n; normals[c]+=n;
        }
        var locked = new bool[positions.Length];
        var sourceNodes = Array(_gltf,"nodes");
        var sourceMeshes = Array(_gltf,"meshes");
        foreach (var o in _primitiveOrigins)
        {
            var primitive = At(Array(At(sourceMeshes,I(At(sourceNodes,o.Node)["mesh"])),"primitives"),o.Primitive);
            var evidence = primitive["extras"];
            if (evidence is JsonObject extras && extras["odlVerifiedUv"] is JsonValue value
                && value.TryGetValue<bool>(out var verified) && verified)
                for (var i = 0; i < o.Vertices; i++) locked[welded[o.FirstVertex+i]] = true;
        }
        var changed = new HashSet<int>();
        var distance = new Dictionary<int,float>();
        var open = new PriorityQueue<int,float>();
        var updates = new List<(int Index,Vector3 Position)>();
        foreach (var (dabs,tool,radius,strength) in strokes)
        foreach (var dab in dabs)
        {
            token.ThrowIfCancellationRequested();
            if ((uint)dab.Face >= _triangles.Count || !float.IsFinite(dab.Position.LengthSquared())) continue;
            var face = _triangles[dab.Face];
            var plane = Vector3.Zero;
            if (tool == StudioSculptTool.Flatten)
            {
                var a = positions[welded[face.A.Position]];
                var b = positions[welded[face.B.Position]];
                var c = positions[welded[face.C.Position]];
                plane = Vector3.Cross(b-a,c-a);
                if (plane.LengthSquared() <= 1e-14f) continue;
                plane = Vector3.Normalize(plane);
            }
            distance.Clear();
            open.Clear();
            foreach (var v in new[] { face.A,face.B,face.C })
                Offer(welded[v.Position],Vector3.Distance(dab.Position,positions[welded[v.Position]]));
            while (open.TryDequeue(out var i,out var cost))
            {
                if (cost != distance[i] || neighbours[i] == null) continue;
                foreach (var j in neighbours[i]!) Offer(j,cost+Vector3.Distance(positions[i],positions[j]));
            }
            updates.Clear();
            foreach (var (i,cost) in distance)
            {
                if (locked[i] || neighbours[i] is not { Count: > 0 } links || normals[i].LengthSquared() < 1e-14f) continue;
                var weight = 1 - cost/radius;
                weight = strength * weight * weight * (3 - 2*weight);
                var n = Vector3.Normalize(normals[i]);
                Vector3 change;
                if (tool == StudioSculptTool.Smooth)
                {
                    var mean = links.Aggregate(Vector3.Zero,(sum,j) => sum + positions[j]) / links.Count;
                    change = n * (Vector3.Dot(mean-positions[i],n)*weight);
                }
                else if (tool == StudioSculptTool.Flatten)
                {
                    if (Vector3.Dot(n,plane) < .45f) continue;
                    var relief = Vector3.Dot(dab.Position-positions[i],plane);
                    change = plane * (Math.Clamp(relief,-.25f*radius,.25f*radius)*weight);
                }
                else change = n * (radius * .15f * weight * (tool == StudioSculptTool.Raise ? 1 : -1));
                if (change.LengthSquared() > 1e-14f) updates.Add((i,positions[i]+change));
            }
            foreach (var (i,p) in updates) { positions[i] = p; changed.Add(i); }

            void Offer(int i,float d)
            {
                if (d >= radius || distance.TryGetValue(i,out var old) && d >= old) return;
                distance[i] = d;
                open.Enqueue(i,d);
            }
        }
        if (changed.Count == 0) return null;
        var localNormals = new Vector3[_positions.Count];
        var dirtyNormals = new HashSet<int>();
        foreach (var t in _triangles)
        {
            var (a,b,c) = (t.A.Position,t.B.Position,t.C.Position);
            var (x,y,z) = (welded[a],welded[b],welded[c]);
            var n = Vector3.Cross(positions[y]-positions[x],positions[z]-positions[x]);
            if (changed.Contains(x) || changed.Contains(y) || changed.Contains(z))
            {
                var old = Vector3.Cross(originals[y]-originals[x],originals[z]-originals[x]);
                if (!float.IsFinite(n.LengthSquared()) || Vector3.Dot(old,n) <= .05f*old.LengthSquared() && old.LengthSquared() > 1e-14f)
                    throw new InvalidDataException("La passe replierait des faces. Réduisez le rayon ou l’intensité.");
                dirtyNormals.Add(a); dirtyNormals.Add(b); dirtyNormals.Add(c);
            }
            localNormals[a]+=n; localNormals[b]+=n; localNormals[c]+=n;
        }
        var root = _gltf.DeepClone().AsObject();
        var nodes = Array(root,"nodes");
        var meshes = Array(root,"meshes");
        var views = EnsureArray(root,"bufferViews");
        var accessors = EnsureArray(root,"accessors");
        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer);
        var affected = _primitiveOrigins.Where(o => Enumerable.Range(o.FirstVertex,o.Vertices).Any(i => changed.Contains(welded[i])))
            .GroupBy(o => o.Node);
        foreach (var group in affected)
        {
            token.ThrowIfCancellationRequested();
            if (group.Select(o => o.Primitive).Distinct().Count() != group.Count())
                throw new InvalidDataException("Le nœud du modèle apparaît dans plusieurs branches.");
            var node = At(nodes,group.Key);
            var mesh = At(meshes,I(node["mesh"])).DeepClone();
            node["mesh"] = meshes.Count;
            meshes.Add(mesh);
            foreach (var o in group)
            {
                if (!Matrix4x4.Invert(o.Transform,out var inverse))
                    throw new InvalidDataException("Le repère du panneau n’est pas inversible.");
                var primitive = At(Array(mesh,"primitives"),o.Primitive);
                var attrs = primitive["attributes"]!.AsObject();
                var original = Access(I(attrs["POSITION"]),3);
                var priorNormals = attrs["NORMAL"] is { } normal ? Access(I(normal),3) : null;
                var normalTransform = Matrix4x4.Transpose(o.Transform);
                attrs["POSITION"] = AddBuffer(o.Vertices,true,i =>
                {
                    var raw = o.FirstVertex+i;
                    return changed.Contains(welded[raw]) ? Vector3.Transform(positions[welded[raw]],inverse)
                        : new(original.Value(i,0),original.Value(i,1),original.Value(i,2));
                });
                attrs["NORMAL"] = AddBuffer(o.Vertices,false,i =>
                {
                    var raw = o.FirstVertex+i;
                    if (priorNormals != null && !dirtyNormals.Contains(raw))
                        return new(priorNormals.Value(i,0),priorNormals.Value(i,1),priorNormals.Value(i,2));
                    var n = Vector3.TransformNormal(localNormals[raw],normalTransform);
                    return n.LengthSquared() > 1e-14f ? Vector3.Normalize(n) : Vector3.UnitY;
                });
                attrs.Remove("TANGENT");
            }
        }
        const string filename = "sculpture.glb";
        return new(ExportGltf(filename,[],binary:true,root,[.._buffers,buffer.ToArray()])[filename],changed.Count);

        void Link(int a,int b)
        {
            if (a == b) return;
            (neighbours[a] ??= []).Add(b);
            (neighbours[b] ??= []).Add(a);
        }

        int AddBuffer(int count,bool position,Func<int,Vector3> value)
        {
            var offset = checked((int)buffer.Position);
            var low = new Vector3(float.PositiveInfinity);
            var high = new Vector3(float.NegativeInfinity);
            for (var i = 0; i < count; i++)
            {
                var p = value(i);
                writer.Write(p.X); writer.Write(p.Y); writer.Write(p.Z);
                low = Vector3.Min(low,p); high = Vector3.Max(high,p);
            }
            var row = new JsonObject { ["bufferView"] = views.Count,["componentType"] = 5126,["count"] = count,["type"] = "VEC3" };
            if (position) { row["min"] = new JsonArray(low.X,low.Y,low.Z); row["max"] = new JsonArray(high.X,high.Y,high.Z); }
            views.Add(new JsonObject { ["buffer"] = _buffers.Length,["byteOffset"] = offset,["byteLength"] = checked(count*12),["target"] = 34962 });
            accessors.Add(row);
            return accessors.Count - 1;
        }
    }
}
