// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;

namespace OpenDarkLivery.Candidate.Services;

internal static class AutoMeshParametricFit
{
    internal static ParametricPanel? FromObservations(int face, IReadOnlyList<(Vector2 Uv, Vector3 Point, Vector3 Normal)> points,
        Vector2 min, Vector2 max, IEnumerable<Vector2> contour, CancellationToken token)
    {
        const int n = 16;
        if (points.Count < 4 * n) return null;
        var size = max - min;
        var samples = points.Select(point => ((point.Uv - min) / size, point.Point, point.Normal)).ToArray();
        var coverage = new bool[n];
        foreach (var (uv, _, _) in samples)
            coverage[Math.Clamp((int)(uv.Y * 4), 0, 3) * 4 + Math.Clamp((int)(uv.X * 4), 0, 3)] = true;
        if (coverage.Count(covered => covered) < 12) return null;
        foreach (var vertex in contour)
        {
            token.ThrowIfCancellationRequested();
            var uv = (vertex - min) / size;
            if (!samples.Any(sample => Vector2.DistanceSquared(sample.Item1, uv) <= .0289f)) return null;
        }

        var matrix = new float[n * n];
        var rhs = new Vector3[n];
        Span<float> basis = stackalloc float[n];
        for (var index = 0; index < samples.Length; index++)
        {
            if (index % 256 == 0) token.ThrowIfCancellationRequested();
            if (index % 5 == 0) continue;
            var (uv, point, _) = samples[index];
            var (u, _, _) = AutoMeshParametricPanel.Bernstein(uv.X);
            var (v, _, _) = AutoMeshParametricPanel.Bernstein(uv.Y);
            for (var row = 0; row < 4; row++)
            for (var col = 0; col < 4; col++) basis[4 * row + col] = u[col] * v[row];
            for (var i = 0; i < n; i++)
            {
                rhs[i] += basis[i] * point;
                for (var j = 0; j < n; j++) matrix[i * n + j] += basis[i] * basis[j];
            }
        }
        if (!Solve(matrix, rhs, n)) return null;
        var flip = Vector3.Dot(Vector3.Cross(rhs[3] - rhs[0], rhs[12] - rhs[0]),
            samples.Aggregate(Vector3.Zero, (sum, point) => sum + point.Normal)) < 0;
        return new(face, "Carrosserie mesurée", "Réseau ajusté aux observations UV triangulées, avec sondes UV réservées",
            rhs.Select(PanelControl.From).ToArray(), flip);
    }

    // The local fit used by 012 and the tensor-product fit have the same normal equations.
    internal static bool Solve(Span<float> matrix, Span<Vector3> rhs, int n)
    {
        for (var k = 0; k < n; k++)
        {
            var pivot = matrix[k * n + k];
            if (!(pivot > 1e-7f)) return false;
            for (var j = k; j < n; j++) matrix[k * n + j] /= pivot;
            rhs[k] /= pivot;
            for (var i = 0; i < n; i++)
            {
                if (i == k) continue;
                var factor = matrix[i * n + k];
                for (var j = k; j < n; j++) matrix[i * n + j] -= factor * matrix[k * n + j];
                rhs[i] -= factor * rhs[k];
            }
        }
        return true;
    }
}
