// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record VehicleUvReferenceResult(byte[] Glb,int UvSet,int MatchedSourceFaces,int ReferenceFaces,int Ambiguous,
    IReadOnlyDictionary<int,int> SourceMaterials);

internal static class VehicleUvReferenceMatch
{
    private const float Tolerance = .00008f;
    private sealed record Reference(Vector3[] Positions,Vector2[] Uvs,int Island);
    private static readonly (int A, int B, int C)[] Permutations =
        [(0, 1, 2), (0, 2, 1), (1, 0, 2), (1, 2, 0), (2, 0, 1), (2, 1, 0)];

    internal static VehicleUvReferenceResult Apply(StudioModel source,StudioModel reference,int uv,int material,CancellationToken token)
    {
        var target = reference.GeometryForQualification(uv,material,0).ToArray();
        var guideMesh = reference.Mesh(uv,material);
        var baselines = new Dictionary<(long X, long Y, long Z), List<Reference>>();
        var referenceFaces = 0;
        for (var i = 0; i < target.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var t = target[i];
            if (t.Ua is not { } a || t.Ub is not { } b || t.Uc is not { } c || !VehicleUvAdaptation.UsableTriangle(a,b,c)) continue;
            var face = new Reference([t.A, t.B, t.C], [a, b, c], guideMesh.Islands[i]);
            foreach (var key in face.Positions.Select(KeyOf).Distinct())
            {
                if (!baselines.TryGetValue(key, out var same)) baselines.Add(key, same = []);
                same.Add(face);
            }
            referenceFaces++;
        }
        var replacements = new Dictionary<int,AdaptedUvTriangle>();
        var materials = new Dictionary<int,int>();
        var ambiguous = 0;
        var cursor = 0;
        var candidates = new HashSet<Reference>();
        var matches = new HashSet<AdaptedUvTriangle>();
        foreach (var t in source.GeometryForQualification(0,-2,0))
        {
            token.ThrowIfCancellationRequested();
            var index = cursor++;
            candidates.Clear();
            matches.Clear();
            var (x, y, z) = KeyOf(t.A);
            // A corner within tolerance can be on the other side of a cell boundary.
            for (var dx = -1; dx <= 1; dx++)
            for (var dy = -1; dy <= 1; dy++)
            for (var dz = -1; dz <= 1; dz++)
                if (baselines.TryGetValue((x + dx, y + dy, z + dz), out var nearby))
                    candidates.UnionWith(nearby);
            foreach (var candidate in candidates)
            {
                foreach (var (a, b, c) in Permutations)
                    if (Close(t.A, candidate.Positions[a]) && Close(t.B, candidate.Positions[b]) && Close(t.C, candidate.Positions[c]))
                        matches.Add(new(candidate.Island, candidate.Uvs[a], candidate.Uvs[b], candidate.Uvs[c]));
                if (matches.Count > 1) break;
            }
            if (matches.Count > 1) { ambiguous++; continue; }
            if (matches.Count == 0) continue;
            replacements.Add(index, matches.Single());
            materials[t.Material] = materials.GetValueOrDefault(t.Material)+1;
        }
        if (replacements.Count == 0)
            throw new InvalidDataException("Aucune face du modèle ne coïncide avec l’atlas de référence dans le même repère.");
        var saved = source.ExportAdaptedUv(source.UvSets.FirstOrDefault(),replacements,allowMissingOriginal:true);
        return new(saved.Bytes,saved.UvSet,replacements.Count,referenceFaces,ambiguous,materials);
    }

    private static bool Close(Vector3 point, Vector3 reference) =>
        Vector3.DistanceSquared(point, reference) < Tolerance * Tolerance;

    private static (long,long,long) KeyOf(Vector3 p) =>
        ((long)Math.Floor(p.X / (double)Tolerance), (long)Math.Floor(p.Y / (double)Tolerance), (long)Math.Floor(p.Z / (double)Tolerance));
}
