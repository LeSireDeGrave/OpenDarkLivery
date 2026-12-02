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
    private readonly record struct Key((long,long,long) A,(long,long,long) B,(long,long,long) C);
    private sealed record Reference(Vector3[] Positions,Vector2[] Uvs,int Island);

    internal static VehicleUvReferenceResult Apply(StudioModel source,StudioModel reference,int uv,int material,CancellationToken token)
    {
        var target = reference.GeometryForQualification(uv,material,0).ToArray();
        var guideMesh = reference.Mesh(uv,material);
        var baselines = new Dictionary<Key,List<Reference>>();
        for (var i = 0; i < target.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var t = target[i];
            if (t.Ua is not { } a || t.Ub is not { } b || t.Uc is not { } c || !VehicleUvAdaptation.UsableTriangle(a,b,c)) continue;
            if (!baselines.TryGetValue(Signature(t),out var same)) baselines.Add(Signature(t),same = []);
            same.Add(new([t.A,t.B,t.C],[a,b,c],guideMesh.Islands[i]));
        }
        var replacements = new Dictionary<int,AdaptedUvTriangle>();
        var materials = new Dictionary<int,int>();
        var ambiguous = 0;
        var cursor = 0;
        foreach (var t in source.GeometryForQualification(0,-2,0))
        {
            token.ThrowIfCancellationRequested();
            var index = cursor++;
            if (!baselines.TryGetValue(Signature(t),out var found)) continue;
            var valid = found.Select(item => Match(t,item)).OfType<AdaptedUvTriangle>().Distinct().ToArray();
            if (valid.Length > 1) { ambiguous++; continue; }
            if (valid.Length == 0) continue;
            replacements.Add(index,valid[0]);
            materials[t.Material] = materials.GetValueOrDefault(t.Material)+1;
        }
        if (replacements.Count == 0)
            throw new InvalidDataException("Aucune face du modèle ne coïncide avec l’atlas de référence dans le même repère.");
        var saved = source.ExportAdaptedUv(source.UvSets.FirstOrDefault(),replacements,allowMissingOriginal:true);
        return new(saved.Bytes,saved.UvSet,replacements.Count,baselines.Values.Sum(x => x.Count),ambiguous,materials);
    }

    private static AdaptedUvTriangle? Match(DenseTriangle source,Reference reference)
    {
        var a = Corner(source.A);
        var b = Corner(source.B);
        var c = Corner(source.C);
        if (a < 0 || b < 0 || c < 0 || a == b || a == c || b == c) return null;
        return new(reference.Island,reference.Uvs[a],reference.Uvs[b],reference.Uvs[c]);

        int Corner(Vector3 p)
        {
            var winner = -1;
            var min = Tolerance*Tolerance;
            for (var i = 0; i < reference.Positions.Length; i++)
            {
                var d = Vector3.DistanceSquared(p,reference.Positions[i]);
                if (d >= min) continue;
                winner = i; min = d;
            }
            return winner;
        }
    }

    private static Key Signature(DenseTriangle t)
    {
        Span<(long,long,long)> keys = stackalloc (long,long,long)[3] { KeyOf(t.A),KeyOf(t.B),KeyOf(t.C) };
        keys.Sort();
        return new(keys[0],keys[1],keys[2]);
    }

    private static (long,long,long) KeyOf(Vector3 p) =>
        ((long)Math.Round(p.X/Tolerance),(long)Math.Round(p.Y/Tolerance),(long)Math.Round(p.Z/Tolerance));
}
