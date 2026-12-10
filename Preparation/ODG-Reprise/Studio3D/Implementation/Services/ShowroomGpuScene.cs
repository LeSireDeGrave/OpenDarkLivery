// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using Avalonia;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record GpuPaint(byte[] Pixels, int Width, int Height, byte[]? Previous = null, PixelRect? Dirty = null);
internal sealed record GpuShowroomFrame(LiveryCamera Camera, ShowroomScene Scene, LiveryPreviewMode Mode,
    GpuPaint? Active, StudioAtlasTexture[] Other, PixelSelection? Selection, Vector4? VectorSelection,
    WorkshopSurfaceHit? Hover, int[]? Islands, PixelSize Size, bool Antialias, bool PreserveAspect = false);

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct GpuShowroomVertex(Vector3 Position, Vector3 Normal, Vector2 Paint, Vector2 Base,
    Vector2 Metal, Vector2 NormalUv, Vector2 Ao, Vector2 Emission, Vector3 Corner, float Island, float Surface,
    Vector2 Coat, Vector2 CoatRoughness);
internal sealed record GpuBatch(int Material, bool Painted, bool LibreCorsa, int First, int Count, Vector3 Center);
internal sealed record GpuShowroomMesh(GpuShowroomVertex[] Vertices, int[] Indices, GpuBatch[] Batches,
    IReadOnlyDictionary<string, int> Surfaces)
{
    internal static GpuShowroomMesh Create(LiveryObjMesh mesh, StudioAtlasTexture[] other, System.Threading.CancellationToken token)
    {
        var atlasMaps = other.ToDictionary(atlas => atlas.Material, atlas => atlas.Uv);
        var vertices = new List<GpuShowroomVertex>();
        var indices = new List<int>(checked(mesh.Faces.Length * 3));
        var unique = new Dictionary<GpuShowroomVertex, int>();
        var batches = new List<GpuBatch>();
        var surfaces = new Dictionary<string, int>(StringComparer.Ordinal);
        using var budget = RasterMemoryBudget.Reserve(checked(mesh.Faces.LongLength * 3 * (Marshal.SizeOf<GpuShowroomVertex>() * 4L + 12)));
        var groups = Enumerable.Range(0, mesh.Faces.Length).GroupBy(i =>
        {
            var face = mesh.Faces[i];
            var libreCorsa = mesh.LibreCorsaFaces is { } projected && i < projected.Length && projected[i].HasValue;
            var painted = libreCorsa || face.ActiveUv || face.SourceTriangle >= 0
                && atlasMaps.TryGetValue(face.Material, out var map)
                && mesh.Source?.PaintTriangleUvs(face.SourceTriangle, map) != null;
            return (face.Material, Painted: painted, LibreCorsa: libreCorsa);
        });
        foreach (var group in groups)
        {
            var first = indices.Count;
            var center = Vector3.Zero;
            foreach (var index in group)
            {
                if ((index & 255) == 0) token.ThrowIfCancellationRequested();
                var face = mesh.Faces[index];
                if (!surfaces.TryGetValue(face.Surface, out var surface)) surfaces.Add(face.Surface, surface = surfaces.Count);
                var source = mesh.Source;
                var a = mesh.Positions[face.A.Position];
                var b = mesh.Positions[face.B.Position];
                var c = mesh.Positions[face.C.Position];
                var normal = Vector3.Normalize(Vector3.Cross(b - a, c - a));
                var material = mesh.Material(face.Material);
                var pbr = material?.Pbr;
                var triangle = face.SourceTriangle;
                var paint = !face.ActiveUv && group.Key.Painted && !group.Key.LibreCorsa
                    ? source!.PaintTriangleUvs(triangle, atlasMaps[face.Material]) : null;
                var metal = Map(pbr?.MetalRoughness);
                var normals = Map(pbr?.Normal);
                var ao = Map(pbr?.Occlusion);
                var emissive = Map(pbr?.Emissive);
                var coat = Map(pbr?.Coat);
                var coatRoughness = Map(pbr?.CoatRoughness);
                Add(face.A, a, Vector3.UnitX, paint?.A, metal.A, normals.A, ao.A, emissive.A, coat.A, coatRoughness.A);
                Add(face.B, b, Vector3.UnitY, paint?.B, metal.B, normals.B, ao.B, emissive.B, coat.B, coatRoughness.B);
                Add(face.C, c, Vector3.UnitZ, paint?.C, metal.C, normals.C, ao.C, emissive.C, coat.C, coatRoughness.C);
                center += a + b + c;

                (Vector2 A, Vector2 B, Vector2 C) Map(ModelPbrMap? binding)
                {
                    if (binding == null || triangle < 0 || source?.TriangleUvs(triangle, binding.Uv) is not { } uv) return default;
                    return uv;
                }
                void Add(MeshCorner corner, Vector3 position, Vector3 barycentric, Vector2? secondary,
                    Vector2 metallic, Vector2 normalMap, Vector2 occlusion, Vector2 emission, Vector2 coatUv, Vector2 coatRoughnessUv)
                {
                    var vertex = new GpuShowroomVertex(position, corner.Normal >= 0 && source != null ? source.Normal(corner.Normal) : normal,
                        secondary ?? mesh.Uvs[corner.Uv], corner.MaterialUv >= 0 ? mesh.Uvs[corner.MaterialUv] : mesh.Uvs[corner.Uv],
                        metallic, normalMap, occlusion, emission, barycentric, mesh.Islands[index], surface, coatUv, coatRoughnessUv);
                    if (!unique.TryGetValue(vertex, out var id))
                    {
                        id = vertices.Count;
                        unique.Add(vertex, id);
                        vertices.Add(vertex);
                    }
                    indices.Add(id);
                }
            }
            var count = indices.Count - first;
            batches.Add(new(group.Key.Material, group.Key.Painted, group.Key.LibreCorsa, first, count, center / count));
        }
        return new(vertices.ToArray(), indices.ToArray(), batches.ToArray(), surfaces);
    }
}
