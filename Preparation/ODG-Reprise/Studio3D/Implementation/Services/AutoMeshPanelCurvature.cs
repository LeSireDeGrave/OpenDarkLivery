// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record AutoMeshPanelCurveReport(int MovedVertices, int AnchoredVertices, float MaxDisplacementMetres);

internal static class AutoMeshPanelCurvature
{
    private readonly record struct Edge(Vector3 FirstNormal, int Count, bool Crease);

    internal static (AutoMeshPart Mesh, AutoMeshPanelCurveReport Report) Fit(AutoMeshPart mesh, float spacing, CancellationToken token,
        Func<Vector3, bool>? nearPaint = null, Func<AutoMeshSurfaceIndex.Face, bool>? validFace = null)
    {
        if (mesh.Uvs != null || mesh.Indices.Length == 0) return (mesh, new(0, 0, 0));
        token.ThrowIfCancellationRequested();
        var points = mesh.Points;
        var normals = new Vector3[points.Length];
        var edges = new Dictionary<(uint A, uint B), Edge>();
        var indices = mesh.Indices;
        for (var i = 0; i < indices.Length; i += 3)
        {
            if ((i & 4095) == 0) token.ThrowIfCancellationRequested();
            var (a, b, c) = (indices[i], indices[i + 1], indices[i + 2]);
            var normal = Vector3.Cross(points[b] - points[a], points[c] - points[a]);
            normals[a] += normal;
            normals[b] += normal;
            normals[c] += normal;
            var unit = Unit(normal);
            AddEdge(a, b, unit);
            AddEdge(b, c, unit);
            AddEdge(c, a, unit);
        }

        var locked = new bool[points.Length];
        var sums = new Vector3[points.Length];
        var weights = new float[points.Length];
        foreach (var ((a, b), edge) in edges)
        {
            if (edge.Count != 2 || edge.Crease) locked[a] = locked[b] = true;
            var delta = points[b] - points[a];
            var weight = 1 / (spacing * .25f + delta.Length());
            sums[a] += weight * delta;
            sums[b] -= weight * delta;
            weights[a] += weight;
            weights[b] += weight;
        }
        // Preserve the planes on each side of a crease, including their third vertices.
        for (var i = 0; i < indices.Length; i += 3)
        {
            if ((i & 4095) == 0) token.ThrowIfCancellationRequested();
            var (a, b, c) = (indices[i], indices[i + 1], indices[i + 2]);
            if (edges[EdgeKey(a, b)].Crease || edges[EdgeKey(b, c)].Crease || edges[EdgeKey(c, a)].Crease)
                locked[a] = locked[b] = locked[c] = true;
        }
        var moves = new Vector3[points.Length];
        var limit = spacing * .20f;
        for (var i = 0; i < points.Length; i++)
        {
            if ((i & 4095) == 0) token.ThrowIfCancellationRequested();
            if (locked[i] || weights[i] <= 0) continue;
            var normal = Unit(normals[i]);
            var distance = .60f * Vector3.Dot(normal, sums[i] / weights[i]);
            if (MathF.Abs(distance) < 1e-6f) continue;
            if (nearPaint?.Invoke(points[i]) == true)
            {
                locked[i] = true;
                continue;
            }
            moves[i] = Math.Clamp(distance, -limit, limit) * normal;
        }
        var candidate = new Vector3[points.Length];
        // Rollback is by vertex, so neighbouring faces retain a shared edge.
        // If a remaining constraint cannot be satisfied, keep the input panel.
        for (var pass = 0; pass < 3; pass++)
        {
            for (var i = 0; i < points.Length; i++) candidate[i] = locked[i] ? points[i] : points[i] + moves[i];
            if (CheckFaces()) return Accepted();
        }
        return (mesh, new(0, locked.Count(value => value), 0));

        void AddEdge(uint a, uint b, Vector3 normal)
        {
            var edge = EdgeKey(a, b);
            if (edges.TryGetValue(edge, out var first))
                edges[edge] = first with { Count = first.Count + 1,
                    Crease = first.Crease || Vector3.Dot(first.FirstNormal, normal) < .5f };
            else edges.Add(edge, new(normal, 1, normal == Vector3.Zero));
        }

        bool CheckFaces()
        {
            var accepted = true;
            for (var i = 0; i < indices.Length; i += 3)
            {
                if ((i & 4095) == 0) token.ThrowIfCancellationRequested();
                var (a, b, c) = (indices[i], indices[i + 1], indices[i + 2]);
                if (candidate[a] == points[a] && candidate[b] == points[b] && candidate[c] == points[c]) continue;
                var was = Vector3.Cross(points[b] - points[a], points[c] - points[a]);
                var current = Vector3.Cross(candidate[b] - candidate[a], candidate[c] - candidate[a]);
                if (Vector3.Dot(was, current) > .25f * was.LengthSquared()
                    && (validFace == null || validFace(new(candidate[a], candidate[b], candidate[c])))) continue;
                locked[a] = locked[b] = locked[c] = true;
                accepted = false;
            }
            return accepted;
        }

        (AutoMeshPart Mesh, AutoMeshPanelCurveReport Report) Accepted()
        {
            var count = 0;
            var maximum = 0f;
            var anchors = 0;
            for (var i = 0; i < points.Length; i++)
            {
                if (locked[i]) anchors++;
                if (candidate[i] == points[i]) continue;
                count++;
                maximum = Math.Max(maximum, Vector3.Distance(candidate[i], points[i]));
            }
            var report = new AutoMeshPanelCurveReport(count, anchors, maximum);
            if (count == 0) return (mesh, report);
            Array.Clear(normals);
            for (var i = 0; i < indices.Length; i += 3)
            {
                var (a, b, c) = (indices[i], indices[i + 1], indices[i + 2]);
                var normal = Vector3.Cross(candidate[b] - candidate[a], candidate[c] - candidate[a]);
                normals[a] += normal;
                normals[b] += normal;
                normals[c] += normal;
            }
            for (var i = 0; i < normals.Length; i++)
                normals[i] = normals[i] == Vector3.Zero ? mesh.Normals[i] : Unit(normals[i]);
            return (mesh with { Points = candidate, Normals = normals }, report);
        }

        static Vector3 Unit(Vector3 normal) => normal.LengthSquared() > 0 ? Vector3.Normalize(normal) : Vector3.Zero;
        static (uint, uint) EdgeKey(uint a, uint b) => a < b ? (a, b) : (b, a);
    }
}
