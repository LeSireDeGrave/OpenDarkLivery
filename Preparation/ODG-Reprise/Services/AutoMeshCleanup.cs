// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record AutoMeshCleanupCount(int Input, int Degenerate, int Duplicate, int Competing, int PaintConflict,
    int HiddenShell, int NormalCorrections, int Output, int? RemeshedFrom = null, double? ProposedExteriorCoverage = null);
internal sealed record AutoMeshCleanupResult(AutoMeshPart[] Parts, Dictionary<string, AutoMeshSurfaceInfo> Evidence,
    Dictionary<string, AutoMeshCleanupCount> Changes);
internal sealed record AutoMeshTopologyAudit(int Triangles, int Degenerate, int Duplicate, int CoincidentVertices,
    int BoundaryEdges, int InconsistentEdges, int NonManifoldEdges, int Components, int OpposedNormals,
    int CrossesPaint, int NearPaint);

internal static class AutoMeshCleanup
{
    private readonly record struct FaceKey(Vector3 A, Vector3 B, Vector3 C);
    private sealed record Layer(AutoMeshSurfaceIndex Index, Vector3 Low, Vector3 High, AutoMeshSurfaceInfo Evidence);

    internal static AutoMeshCleanupResult Repair(AutoMeshPart[] parts, IReadOnlyDictionary<string, AutoMeshSurfaceInfo> evidence,
        float spacing, CancellationToken token, AutoMeshMeasuredVisibility? visibility = null)
    {
        var measured = parts.Where(part => Protected(part, evidence[part.Name])).ToArray();
        var paint = Index(measured.SelectMany(AutoMeshSurfaceIndex.Faces));
        var retained = new List<AutoMeshPart>();
        var metadata = new Dictionary<string, AutoMeshSurfaceInfo>(StringComparer.Ordinal);
        var report = new Dictionary<string, AutoMeshCleanupCount>(StringComparer.Ordinal);
        var remeshed = new Dictionary<string, AutoMeshPart>(StringComparer.Ordinal);
        var exteriorCoverage = new Dictionary<string, double?>(StringComparer.Ordinal);
        foreach (var part in parts)
        {
            token.ThrowIfCancellationRequested();
            var source = evidence[part.Name];
            if (Protected(part, source) || source.Evidence != AutoMeshEvidence.SegmentedComponent
                || Outside(source.Part) is not { } direction) continue;
            var patch = AutoMeshGlassRemesh.Fit(part, direction, spacing, token,
                face => paint == null || !paint.Crosses(face) && (paint.Nearest(face.Center, .004f) == null
                    || visibility?.OccludesPaint(face, .0015f) != true), out var coverage);
            exteriorCoverage.Add(part.Name, coverage);
            if (patch != null) remeshed.Add(part.Name, patch);
        }
        var candidates = parts.Where(part => !Protected(part, evidence[part.Name])).Select(part =>
            (Part: part, Evidence: evidence[part.Name])).ToArray();
        var componentLayers = candidates.Where(item => Documented(item.Evidence)).Select(item =>
        {
            var faces = AutoMeshSurfaceIndex.Faces(remeshed.GetValueOrDefault(item.Part.Name, item.Part)).Where(Regular).ToArray();
            var index = Index(faces);
            if (index == null) return null;
            var vertices = faces.SelectMany(face => new[] { face.A, face.B, face.C }).ToArray();
            return new Layer(index, vertices.Aggregate(Vector3.Min), vertices.Aggregate(Vector3.Max), item.Evidence);
        }).OfType<Layer>().ToArray();

        foreach (var part in parts)
        {
            token.ThrowIfCancellationRequested();
            var source = evidence[part.Name];
            var total = part.Indices.Length / 3;
            if (Protected(part, source))
            {
                Add(part);
                report.Add(part.Name, new(total, 0, 0, 0, 0, 0, 0, total));
                continue;
            }

            var mesh = remeshed.GetValueOrDefault(part.Name, part);
            var replaced = mesh != part;
            var faces = AutoMeshSurfaceIndex.Faces(mesh).ToArray();
            var seen = new HashSet<FaceKey>();
            var indices = new List<uint>(mesh.Indices.Length);
            int degenerate = 0, duplicate = 0, competing = 0, paintConflict = 0, interior = 0;
            var related = Documented(source) ? [] : componentLayers.Where(layer => Related(source.Part, layer.Evidence.Part)).ToArray();
            var direction = !replaced && source.Evidence == AutoMeshEvidence.SegmentedComponent ? Outside(source.Part) : null;
            var shell = direction != null ? Index(faces) : null;
            for (var faceIndex = 0; faceIndex < faces.Length; faceIndex++)
            {
                if (faceIndex % 512 == 0) token.ThrowIfCancellationRequested();
                var face = faces[faceIndex];
                if (!Regular(face)) { degenerate++; continue; }
                if (!seen.Add(Key(face))) { duplicate++; continue; }
                if (paint != null && Covered(face, paint, spacing * .47f)
                    && (paint.Crosses(face) || visibility?.OccludesPaint(face, .0015f) == true))
                {
                    paintConflict++;
                    continue;
                }
                if (related.Any(layer => Competes(face, source.Part, layer, spacing)))
                {
                    competing++;
                    continue;
                }
                if (shell != null && direction is { } outward && Vector3.Dot(face.Normal, outward) <= .20f
                    && AllSamples(face, sample => shell.Occludes(sample + outward * .20f, sample, .002f)))
                {
                    interior++;
                    continue;
                }
                indices.Add(mesh.Indices[3 * faceIndex]);
                indices.Add(mesh.Indices[3 * faceIndex + 1]);
                indices.Add(mesh.Indices[3 * faceIndex + 2]);
            }
            if (indices.Count > 0)
            {
                var kept = mesh with { Indices = indices.ToArray() };
                var (normals, corrections) = RepairNormals(kept);
                Add(kept with { Normals = normals });
                report.Add(part.Name, new(total, degenerate, duplicate, competing, paintConflict, interior, corrections,
                    indices.Count / 3, replaced ? total : null, exteriorCoverage.GetValueOrDefault(part.Name)));
            }
            else report.Add(part.Name, new(total, degenerate, duplicate, competing, paintConflict, interior, 0, 0));

            void Add(AutoMeshPart mesh) { retained.Add(mesh); metadata.Add(mesh.Name, source); }
        }
        return new(retained.ToArray(), metadata, report);
    }

    internal static Dictionary<string, AutoMeshTopologyAudit> Audit(AutoMeshPart[] parts,
        IReadOnlyDictionary<string, AutoMeshSurfaceInfo> evidence, CancellationToken token)
    {
        var paint = Index(parts.Where(part => Protected(part, evidence[part.Name])).SelectMany(AutoMeshSurfaceIndex.Faces));
        return parts.GroupBy(part => evidence[part.Name].Evidence).ToDictionary(group => group.Key.ToString(), group =>
        {
            var faces = group.SelectMany(AutoMeshSurfaceIndex.Faces).ToArray();
            var edges = new Dictionary<(Vector3, Vector3), (int First, int Uses, int Orientation)>();
            var points = group.SelectMany(part => part.Indices.Distinct().Select(i => part.Points[i])).ToArray();
            var keys = new HashSet<FaceKey>();
            var parents = Enumerable.Range(0, faces.Length).ToArray();
            int degenerate = 0, duplicate = 0, crossed = 0, near = 0, wrong = 0;
            foreach (var part in group)
            for (var i = 0; i < part.Indices.Length; i += 3)
            {
                var a = part.Indices[i]; var b = part.Indices[i + 1]; var c = part.Indices[i + 2];
                var normal = Vector3.Cross(part.Points[b] - part.Points[a], part.Points[c] - part.Points[a]);
                if (Vector3.Dot(normal, part.Normals[a] + part.Normals[b] + part.Normals[c]) < 0) wrong++;
            }
            var protectedGroup = group.All(part => Protected(part, evidence[part.Name]));
            for (var i = 0; i < faces.Length; i++)
            {
                if (i % 512 == 0) token.ThrowIfCancellationRequested();
                var face = faces[i];
                if (!Regular(face)) { degenerate++; continue; }
                if (!keys.Add(Key(face))) duplicate++;
                if (!protectedGroup && paint != null)
                {
                    if (paint.Crosses(face)) crossed++;
                    if (Covered(face, paint, .003f)) near++;
                }
                Edge(face.A, face.B, i);
                Edge(face.B, face.C, i);
                Edge(face.C, face.A, i);
            }
            return new AutoMeshTopologyAudit(faces.Length, degenerate, duplicate, points.Length - points.Distinct().Count(),
                edges.Values.Count(edge => edge.Uses == 1), edges.Values.Count(edge => edge.Uses == 2 && edge.Orientation != 0),
                edges.Values.Count(edge => edge.Uses > 2), parents.Where((parent, i) => parent == i).Count() - degenerate,
                wrong, crossed, near);

            int Root(int node)
            {
                while (parents[node] != node) { parents[node] = parents[parents[node]]; node = parents[node]; }
                return node;
            }

            void Edge(Vector3 a, Vector3 b, int face)
            {
                var order = Before(a, b) ? 1 : -1;
                var key = order > 0 ? (a, b) : (b, a);
                if (edges.TryGetValue(key, out var previous))
                {
                    parents[Root(face)] = Root(previous.First);
                    edges[key] = (previous.First, previous.Uses + 1, previous.Orientation + order);
                }
                else edges.Add(key, (face, 1, order));
            }
        });
    }

    private static (Vector3[] Normals, int Changes) RepairNormals(AutoMeshPart part)
    {
        var normals = (Vector3[])part.Normals.Clone();
        var weights = new Vector3[normals.Length];
        for (var i = 0; i < part.Indices.Length; i += 3)
        {
            var (a, b, c) = (part.Indices[i], part.Indices[i + 1], part.Indices[i + 2]);
            var normal = Vector3.Cross(part.Points[b] - part.Points[a], part.Points[c] - part.Points[a]);
            weights[a] += normal;
            weights[b] += normal;
            weights[c] += normal;
        }
        var changes = 0;
        for (var i = 0; i < normals.Length; i++)
        {
            if (weights[i] == Vector3.Zero) continue;
            var length = normals[i].LengthSquared();
            if (float.IsFinite(length) && length > .5f && length < 1.5f && Vector3.Dot(normals[i], weights[i]) > 0) continue;
            normals[i] = Vector3.Normalize(weights[i]);
            changes++;
        }
        return (normals, changes);
    }

    private static bool Covered(AutoMeshSurfaceIndex.Face face, AutoMeshSurfaceIndex index, float distance)
    {
        var normal = face.Normal;
        return AllSamples(face, point => index.Nearest(point, distance, normal, .54f) != null
            || index.Nearest(point, distance, -normal, .54f) != null);
    }

    private static bool AllSamples(AutoMeshSurfaceIndex.Face face, Func<Vector3, bool> predicate)
    {
        var center = face.Center;
        return predicate(center) && predicate(Vector3.Lerp(center, face.A, .68f))
            && predicate(Vector3.Lerp(center, face.B, .68f)) && predicate(Vector3.Lerp(center, face.C, .68f));
    }

    private static bool Protected(AutoMeshPart part, AutoMeshSurfaceInfo source) => part.Uvs != null || source.VerifiedUv;
    private static bool Documented(AutoMeshSurfaceInfo source) =>
        source.Evidence is AutoMeshEvidence.DimensionalComponent or AutoMeshEvidence.SegmentedComponent;
    private static bool Within(Vector3 point, Layer layer, float margin) =>
        Vector3.DistanceSquared(point, Vector3.Clamp(point, layer.Low, layer.High)) <= margin * margin;
    private static bool Competes(AutoMeshSurfaceIndex.Face face, AutoMeshVehiclePart part, Layer layer, float spacing)
    {
        if (!Within(face.Center, layer, spacing * 1.4f)) return false;
        if (Covered(face, layer.Index, spacing * (part == AutoMeshVehiclePart.Wheel ? 1.35f : .8f))) return true;
        var outward = part == AutoMeshVehiclePart.Wheel
            ? Vector3.UnitX * MathF.Sign(layer.Low.X + layer.High.X) : Outside(layer.Evidence.Part);
        return outward is { } axis && Vector3.Dot(face.Normal, axis) > .25f && AllSamples(face, point =>
            layer.Index.FirstHit(point + axis * spacing * 2.4f, -axis, spacing * 4.8f) is { } hit
                && Vector3.Dot(hit.Normal, axis) > .25f);
    }
    private static bool Related(AutoMeshVehiclePart old, AutoMeshVehiclePart current) => old == current
        || old == AutoMeshVehiclePart.Window && current is AutoMeshVehiclePart.Windscreen or AutoMeshVehiclePart.SideWindow or AutoMeshVehiclePart.RearWindow;
    private static Vector3? Outside(AutoMeshVehiclePart part) => part switch
    {
        AutoMeshVehiclePart.Windscreen => Vector3.Normalize(new(0, 1, 1)),
        AutoMeshVehiclePart.RearWindow => Vector3.Normalize(new(0, 1, -1)),
        _ => null
    };

    private static AutoMeshSurfaceIndex? Index(IEnumerable<AutoMeshSurfaceIndex.Face> source)
    {
        var faces = source.Where(Regular).ToArray();
        return faces.Length == 0 ? null : new(faces);
    }

    private static bool Regular(AutoMeshSurfaceIndex.Face triangle)
    {
        var a = triangle.B - triangle.A;
        var b = triangle.C - triangle.A;
        var areaSquared = Vector3.Cross(a, b).LengthSquared();
        var longest = Math.Max(Math.Max(a.LengthSquared(), b.LengthSquared()), (triangle.C - triangle.B).LengthSquared());
        return float.IsFinite(areaSquared) && areaSquared > longest * longest * 1e-12f;
    }

    private static FaceKey Key(AutoMeshSurfaceIndex.Face triangle)
    {
        var (a, b, c) = triangle;
        if (Before(b, a)) (a, b) = (b, a);
        if (Before(c, b)) (b, c) = (c, b);
        if (Before(b, a)) (a, b) = (b, a);
        return new(a, b, c);
    }

    private static bool Before(Vector3 a, Vector3 b) =>
        a.X < b.X || a.X == b.X && (a.Y < b.Y || a.Y == b.Y && a.Z < b.Z);
}
