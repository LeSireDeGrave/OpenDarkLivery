// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;

namespace OpenDarkLivery.Candidate.Services;

internal static partial class AutoMeshFusion
{
    private readonly record struct RefinementFace(Vector3 A, Vector3 B, Vector3 C);

    private static AutoMeshFusionResult ContinueWithDepth(DenseFit fit, AutoMeshHullResult initial,
        IReadOnlyList<DenseCapture> captures, IReadOnlyDictionary<string, DenseCamera> cameras,
        CancellationToken token, AutoMeshDepthResult depth)
    {
        // Establish the fitted collar before moving its interior so disconnected atlas charts retain their edges.
        var joined = Fuse(fit, initial, captures, cameras, token);
        var (_, positions, edges) = PhysicalEdges(joined.Parts);
        var fixedPoints = edges.Where(pair => pair.Value != 2)
            .SelectMany(pair => new[] { positions[pair.Key.Item1], positions[pair.Key.Item2] }).ToHashSet();
        foreach (var part in joined.Parts.Where(p => joined.Report.Surfaces[p.Name].Evidence != AutoMeshEvidence.ApproximateEnvelope))
            fixedPoints.UnionWith(part.Points);
        var existingPoints = positions.ToHashSet();
        var options = new Dictionary<Vector3, Vector3>();
        for (var i = 0; i < initial.Surface.Points.Length; i++)
        {
            var p = initial.Surface.Points[i];
            if (depth.Supported[i] && !fixedPoints.Contains(p) && !existingPoints.Contains(depth.Hull.Surface.Points[i]))
                options.TryAdd(p, depth.Hull.Surface.Points[i]);
        }
        var measured = new AutoMeshSurfaceIndex(AutoMeshSurfaceIndex.Faces(fit.Surface));
        using var visibility = AutoMeshMeasuredVisibility.Raster(fit, captures, cameras, token);
        var spacing = (float)initial.VoxelMetres;
        var incidence = new Dictionary<Vector3, List<int>>();
        var queue = new Queue<int>();
        var faces = new List<RefinementFace>();
        foreach (var part in joined.Parts.Where(p => joined.Report.Surfaces[p.Name].Evidence == AutoMeshEvidence.ApproximateEnvelope))
        foreach (var triangle in AutoMeshSurfaceIndex.Faces(part))
        {
            if (!options.ContainsKey(triangle.A) && !options.ContainsKey(triangle.B) && !options.ContainsKey(triangle.C)) continue;
            var id = faces.Count;
            faces.Add(new(triangle.A, triangle.B, triangle.C));
            Track(triangle.A, id); Track(triangle.B, id); Track(triangle.C, id);
            queue.Enqueue(id);
        }
        foreach (var unused in options.Keys.Where(p => !incidence.ContainsKey(p)).ToArray()) options.Remove(unused);
        var rejected = 0;
        while (queue.TryDequeue(out var i))
        {
            if ((i & 4095) == 0) token.ThrowIfCancellationRequested();
            var f = faces[i];
            var a = Current(f.A); var b = Current(f.B); var c = Current(f.C);
            if (a == f.A && b == f.B && c == f.C) continue;
            var before = new AutoMeshSurfaceIndex.Face(f.A, f.B, f.C);
            var after = new AutoMeshSurfaceIndex.Face(a, b, c);
            if (Vector3.Dot(before.Normal, after.Normal) > .40f
                && Vector3.Cross(b - a, c - a).LengthSquared() >= .09f * Vector3.Cross(f.B - f.A, f.C - f.A).LengthSquared()
                && (!visibility.Conflicts(after.Center, after.Normal, spacing, protectPaint: true)
                    || visibility.Conflicts(before.Center, before.Normal, spacing, protectPaint: true))
                && (!measured.Crosses(after) || measured.Crosses(before)))
                continue;
            var point = f.A;
            if (Vector3.DistanceSquared(b, f.B) > Vector3.DistanceSquared(a, f.A)) point = f.B;
            if (Vector3.DistanceSquared(c, f.C) > Vector3.DistanceSquared(Current(point), point)) point = f.C;
            if (!options.Remove(point)) continue;
            rejected++;
            foreach (var face in incidence[point]) queue.Enqueue(face);
        }

        var parts = new List<AutoMeshPart>();
        var provenance = new Dictionary<string, AutoMeshSurfaceInfo>(StringComparer.Ordinal);
        var stereo = 0;
        foreach (var part in joined.Parts)
        {
            token.ThrowIfCancellationRequested();
            var label = joined.Report.Surfaces[part.Name];
            if (label.Evidence != AutoMeshEvidence.ApproximateEnvelope)
            {
                parts.Add(part);
                provenance.Add(part.Name, label);
                continue;
            }
            var updated = part.Points.Select(Current).ToArray();
            var normals = new Vector3[part.Points.Length];
            var plain = new List<int>();
            var recovered = new List<int>();
            for (var i = 0; i < part.Indices.Length; i += 3)
            {
                var (a, b, c) = ((int)part.Indices[i], (int)part.Indices[i + 1], (int)part.Indices[i + 2]);
                var list = options.ContainsKey(part.Points[a]) && options.ContainsKey(part.Points[b])
                    && options.ContainsKey(part.Points[c]) ? recovered : plain;
                list.Add(a); list.Add(b); list.Add(c);
                var area = Vector3.Cross(updated[b] - updated[a], updated[c] - updated[a]);
                normals[a] += area; normals[b] += area; normals[c] += area;
            }
            for (var i = 0; i < normals.Length; i++)
                normals[i] = normals[i].LengthSquared() > 0 && !fixedPoints.Contains(part.Points[i])
                    ? Vector3.Normalize(Vector3.Normalize(normals[i]) + .42f * part.Normals[i]) : part.Normals[i];
            if (plain.Count > 0)
            {
                parts.Add(Compact(part.Name, part.Material, plain, updated, normals, null));
                provenance.Add(part.Name, label);
            }
            if (recovered.Count == 0) continue;
            var name = part.Name.Replace("Enveloppe approximative", "Profondeur multivue", StringComparison.Ordinal);
            parts.Add(Compact(name, part.Material, recovered, updated, normals, null));
            provenance.Add(name, label with { Evidence = AutoMeshEvidence.MultiviewDepth });
            stereo += recovered.Count / 3;
        }
        var repair = AutoMeshBoundaryRepair.Repair(parts, provenance, spacing, (float)fit.Report.WheelbaseMetres,
            visibility, measured, token);
        var added = 0;
        if (repair.Patches is { } patch)
        {
            parts.Add(patch);
            provenance.Add(patch.Name, new(AutoMeshEvidence.ReconstructedJoin, AutoMeshVehiclePart.Unknown,
                AutoMeshMaterialFamily.Unspecified, 0, "continuité locale contrôlée contre les observations UV", false, false));
            added = patch.Indices.Length / 3;
        }
        var report = joined.Report with
        {
            ReconstructedTriangles = joined.Report.ReconstructedTriangles + added,
            ApproximationTriangles = joined.Report.ApproximationTriangles - stereo,
            DepthTriangles = stereo,
            FusedContinuity = Continuity(parts),
            Surfaces = provenance,
            Depth = depth.Report with { MovedVertices = options.Count, RejectedForContinuity = depth.Report.RejectedForContinuity + rejected },
            Boundary = repair.Report
        };
        return new(parts.ToArray(), report);

        Vector3 Current(Vector3 point) => options.GetValueOrDefault(point, point);
        void Track(Vector3 point, int face)
        {
            if (!options.ContainsKey(point)) return;
            if (!incidence.TryGetValue(point, out var groups)) incidence.Add(point, groups = []);
            groups.Add(face);
        }
    }
}
