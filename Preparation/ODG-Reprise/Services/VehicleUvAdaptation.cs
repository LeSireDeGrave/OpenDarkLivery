// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record VehicleUvPoint(double X, double Y)
{
    internal Vector2 Vector => new((float)X, (float)Y);
    internal bool InAtlas => X is >= 0 and <= 1 && Y is >= 0 and <= 1;
    internal static VehicleUvPoint From(Vector2 point) => new(point.X, point.Y);
}

internal sealed record VehicleUvLandmark(VehicleUvPoint Source, VehicleUvPoint Target);
internal sealed record VehicleUvIsland(int Island, VehicleUvLandmark[] Landmarks);
internal sealed record VehicleUvPlan(int Version, UvProfileKey Atlas, string SourceHash, int UvSet, int Material,
    VehicleUvIsland[] Islands)
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    internal byte[] Encode() => JsonSerializer.SerializeToUtf8Bytes(this, Json);
    internal static VehicleUvPlan Read(string path)
    {
        using var stream = File.OpenRead(path);
        return JsonSerializer.Deserialize<VehicleUvPlan>(stream, Json) ?? throw new InvalidDataException("Recette UV vide.");
    }
}

internal sealed record VehicleUvResult(byte[] Glb, int UvSet, int MappedIslands, int TotalIslands, int Reflections,
    double MaxDistortion, double? MaxCheckError, int Seams, double MaxSeamGap, int MissingMaterialFaces, int ControlledIslands);
internal sealed record VehicleUvQualification(VehicleUvPlan Plan, int ControlledIslands, int TotalIslands, int Reflections,
    double MaxDistortion, double? MaxCheckError, int Seams, double MaxSeamGap, bool SharedUvReviewed);
internal sealed record AdaptedUvTriangle(int Island, Vector2 A, Vector2 B, Vector2 C);

#if ODL_STUDIO_3D
internal static class VehicleUvAdaptation
{
    internal static VehicleUvResult Apply(StudioModel source, LiveryObjMesh original, UvProfileKey expected, VehicleUvPlan plan)
    {
        if (plan.Version != 1 || plan.Atlas == null || !expected.Matches(plan.Atlas)
            || plan.SourceHash != source.Sha256 || original.Source != source
            || original.PaintMaterial != plan.Material || original.Sha256 != source.BindingHash(plan.UvSet, plan.Material, true))
            throw new InvalidDataException("Cette recette vise un autre modèle, matériau, canal UV ou gabarit.");
        var known = original.Islands.Where(island => island >= 0).ToHashSet();
        if (plan.Islands is not { Length: > 0 } || plan.Islands.Any(item => item == null || !known.Contains(item.Island))
            || plan.Islands.Select(item => item.Island).Distinct().Count() != plan.Islands.Length)
            throw new InvalidDataException("Sélectionnez des îlots présents et distincts dans l’atlas source.");

        var fits = plan.Islands.ToDictionary(island => island.Island, island => Fit(island.Landmarks, expected));
        var target = new Dictionary<int, AdaptedUvTriangle>();
        var edges = new Dictionary<(Vector3 A, Vector3 B), (int Island, Vector2 A, Vector2 B)>();
        var seams = new HashSet<(Vector3 A, Vector3 B)>();
        var maxGap = 0d;
        var missing = 0;
        for (var i = 0; i < original.Faces.Length; i++)
        {
            var face = original.Faces[i];
            if (face.Material == plan.Material && !face.ActiveUv) missing++;
            var island = original.Islands[i];
            if (!fits.TryGetValue(island, out var fit)) continue;
            var a = Destination(face.A); var b = Destination(face.B); var c = Destination(face.C);
            if (!UsableTriangle(a, b, c))
                throw new InvalidDataException($"L’îlot {island + 1} contient un triangle UV dégénéré après adaptation.");
            target.Add(face.SourceTriangle, new(island, a, b, c));
            Edge(face.A.Position, face.B.Position, a, b);
            Edge(face.B.Position, face.C.Position, b, c);
            Edge(face.C.Position, face.A.Position, c, a);

            Vector2 Destination(MeshCorner corner)
            {
                var point = Vector2.Transform(original.Uvs[corner.Uv], fit.Matrix);
                if (!(point.X is >= -0.000001f and <= 1.000001f && point.Y is >= -0.000001f and <= 1.000001f))
                    throw new InvalidDataException($"L’îlot {island + 1} sort du gabarit. Rapprochez ses repères de destination.");
                return Vector2.Clamp(point, Vector2.Zero, Vector2.One);
            }

            void Edge(int u, int v, Vector2 start, Vector2 end)
            {
                var p = original.Positions[u];
                var q = original.Positions[v];
                if ((p.X, p.Y, p.Z).CompareTo((q.X, q.Y, q.Z)) > 0) { (p, q) = (q, p); (start, end) = (end, start); }
                if (edges.TryAdd((p, q), (island, start, end))) return;
                var previous = edges[(p, q)];
                if (previous.Island == island) return;
                var gap = Math.Max(Pixels(previous.A - start, expected), Pixels(previous.B - end, expected));
                if (gap <= .5) return;
                seams.Add((p, q));
                maxGap = Math.Max(maxGap, gap);
            }
        }
        var (bytes, set) = source.ExportAdaptedUv(plan.UvSet, target);
        return new(bytes, set, fits.Count, known.Count, fits.Values.Count(fit => fit.Mirrored),
            fits.Values.Max(fit => fit.Distortion), fits.Values.Where(fit => fit.Check.HasValue).Select(fit => fit.Check)
                .DefaultIfEmpty().Max(), seams.Count, maxGap, missing, fits.Values.Count(fit => fit.Check.HasValue));
    }

    internal static string StoreGlb(byte[] bytes)
    {
        var key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
        var folder = Path.Combine(CandidatePaths.DataDirectory, "vehicle-adaptations");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, key + ".glb");
        if (File.Exists(path) && WorkshopAsset.Read(path, "Atlas adapté").Sha256 == key) return path;
        var temp = path + "." + Guid.NewGuid().ToString("N");
        try { File.WriteAllBytes(temp, bytes); File.Move(temp, path, overwrite: true); }
        finally { File.Delete(temp); }
        return path;
    }

    internal static bool UsableTriangle(Vector2 a, Vector2 b, Vector2 c) =>
        Math.Abs(StudioModel.Cross(a, b, c)) > 1e-12f;

    private static (Matrix3x2 Matrix, bool Mirrored, double Distortion, double? Check) Fit(VehicleUvLandmark[] points,
        UvProfileKey atlas)
    {
        if (points is not { Length: >= 3 } || points.Any(p => p == null || p.Source?.InAtlas != true || p.Target?.InAtlas != true))
            throw new InvalidDataException("Placez au moins trois repères valides de part et d’autre.");
        var start = points[0].Source.Vector;
        var x = points[1].Source.Vector - start;
        var y = points[2].Source.Vector - start;
        var anchor = points[0].Target.Vector;
        var targetX = points[1].Target.Vector - anchor;
        var targetY = points[2].Target.Vector - anchor;
        var det = x.X * y.Y - x.Y * y.X;
        var targetDet = targetX.X * targetY.Y - targetX.Y * targetY.X;
        if (Math.Abs(det) < 1e-9f || Math.Abs(targetDet) < 1e-9f)
            throw new InvalidDataException("Les trois premiers repères doivent former un triangle visible sur chacun des atlas.");
        var u = (targetX * y.Y - targetY * x.Y) / det;
        var v = (-targetX * y.X + targetY * x.X) / det;
        var offset = anchor - start.X * u - start.Y * v;
        var matrix = new Matrix3x2(u.X, u.Y, v.X, v.Y, offset.X, offset.Y);
        var ratio = (double)targetDet / det;
        var trace = (double)u.LengthSquared() + v.LengthSquared();
        var stretch = (trace + Math.Sqrt(Math.Max(0, trace * trace - 4 * ratio * ratio))) / (2 * Math.Abs(ratio));
        var independent = points.Skip(3).Where(point => points.Take(3).All(reference =>
            Pixels(reference.Source.Vector - point.Source.Vector,atlas) >= 1
            && Pixels(reference.Target.Vector - point.Target.Vector,atlas) >= 1)).ToArray();
        double? check = independent.Length == 0 ? null
            : independent.Max(point => Pixels(Vector2.Transform(point.Source.Vector, matrix) - point.Target.Vector, atlas));
        return (matrix, ratio < 0, stretch, check);
    }

    private static double Pixels(Vector2 delta, UvProfileKey atlas) => double.Hypot(delta.X * atlas.Width, delta.Y * atlas.Height);
}
#endif
