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
internal sealed record VehicleUvSurfaceResult(byte[] Glb, int UvSet, int ExactFaces, int ProjectedFaces,
    int SeamFaces, VehicleUvCoverage Coverage);

internal static class VehicleUvReferenceMatch
{
    private const float Tolerance = .00008f;
    private sealed record Reference(Vector3[] Positions,Vector2[] Uvs,int Island);
    private static readonly (int A, int B, int C)[] Permutations =
        [(0, 1, 2), (0, 2, 1), (1, 0, 2), (1, 2, 0), (2, 0, 1), (2, 1, 0)];

    internal static VehicleUvReferenceResult Apply(StudioModel source,StudioModel reference,int uv,int material,CancellationToken token)
    {
        var exact = FindExact(source, reference, uv, material, token);
        if (exact.Matches.Count == 0)
            throw new InvalidDataException("Aucune face du modèle ne coïncide avec l’atlas de référence dans le même repère.");
        var saved = source.ExportAdaptedUv(source.UvSets.FirstOrDefault(), exact.Matches, allowMissingOriginal: true);
        return new(saved.Bytes, saved.UvSet, exact.Matches.Count, exact.ReferenceFaces, exact.Ambiguous, exact.Materials);
    }

    internal static VehicleUvSurfaceResult ApplySurface(StudioModel source, StudioModel reference, int uv, int? material,
        CancellationToken token, Vector2? atlasSize = null)
    {
        var target = reference.GeometryForQualification(uv, material, 0).ToArray();
        var candidate = source.GeometryForQualification(0, -2, 0).ToArray();
        var charts = VehicleUvSurfaceMatch.Charts(reference, uv, material, target.Length);
        var exact = FindExact(candidate, target, charts, token);
        var transfer = new VehicleUvSurfaceMatch(target, charts, SurfaceUvOptions.Default)
            .Transfer(candidate, token, exact.Matches.Keys.ToHashSet());
        var projected = new Dictionary<int, AdaptedUvTriangle>();
        var seams = new Dictionary<int, SurfaceUvPatch[]>();
        var anchoredSeams = new HashSet<int>();
        var splittable = source.SurfaceUvSplittableFaces();
        for (var i = 0; i < transfer.Faces.Length; i++)
        {
            var face = transfer.Faces[i];
            if (exact.Matches.TryGetValue(i, out var original)) transfer.Faces[i] = new(SurfaceUvStatus.Projected, original);
            if (face.Uvs is { } mapped) projected.Add(i, mapped);
            if (face.Status == SurfaceUvStatus.AnchoredSeam) anchoredSeams.Add(i);
            if (face.Patches is { } patches && splittable[i]) seams.Add(i, patches);
            if (face.Patches != null && !splittable[i]) transfer.Faces[i] = new(SurfaceUvStatus.Seam);
        }
        if (exact.Matches.Count + projected.Count + seams.Count == 0)
            throw new InvalidDataException("Aucune correspondance UV établie dans le repère du modèle de référence.");
        var size = atlasSize ?? new Vector2(1024);
        var coverage = VehicleUvCoverageCheck.Measure(target, charts, transfer.Geometry(candidate),
            size, SurfaceUvOptions.Default, token);
        var saved = source.ExportAdaptedUv(source.UvSets.FirstOrDefault(), exact.Matches, allowMissingOriginal: true,
            projected: projected, seams: seams, reference: new(reference.Sha256, uv, material, reference.GltfAttribution, coverage, size),
            anchoredSeams: anchoredSeams);
        return new(saved.Bytes, saved.UvSet, exact.Matches.Count, projected.Count, seams.Count, coverage);
    }

    private static (Dictionary<int, AdaptedUvTriangle> Matches, int ReferenceFaces, int Ambiguous, Dictionary<int, int> Materials)
        FindExact(StudioModel source, StudioModel reference, int uv, int material, CancellationToken token)
    {
        var target = reference.GeometryForQualification(uv,material,0).ToArray();
        var charts = VehicleUvSurfaceMatch.Charts(reference, uv, material, target.Length);
        return FindExact(source.GeometryForQualification(0, -2, 0), target, charts, token);
    }

    internal static (Dictionary<int, AdaptedUvTriangle> Matches, int ReferenceFaces, int Ambiguous, Dictionary<int, int> Materials)
        FindExact(IEnumerable<DenseTriangle> candidateMesh, DenseTriangle[] target, int[] charts, CancellationToken token)
    {
        var baselines = new Dictionary<(long X, long Y, long Z), List<Reference>>();
        var referenceFaces = 0;
        for (var i = 0; i < target.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var t = target[i];
            if (charts[i] < 0 || t.Ua is not { } a || t.Ub is not { } b || t.Uc is not { } c) continue;
            var face = new Reference([t.A, t.B, t.C], [a, b, c], charts[i]);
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
        foreach (var t in candidateMesh)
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
        return (replacements, referenceFaces, ambiguous, materials);
    }

    private static bool Close(Vector3 point, Vector3 reference) =>
        Vector3.DistanceSquared(point, reference) < Tolerance * Tolerance;

    private static (long,long,long) KeyOf(Vector3 p) =>
        ((long)Math.Floor(p.X / (double)Tolerance), (long)Math.Floor(p.Y / (double)Tolerance), (long)Math.Floor(p.Z / (double)Tolerance));
}
