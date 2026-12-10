// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal static class AutoMeshGlassRemesh
{
    internal static AutoMeshPart? Fit(AutoMeshPart source, Vector3 outward, float spacing, CancellationToken token,
        Func<AutoMeshSurfaceIndex.Face, bool> preservesPaint, out double? coverage)
    {
        coverage = null;
        var index = new AutoMeshSurfaceIndex(AutoMeshSurfaceIndex.Faces(source));
        var u = Vector3.UnitX;
        var v = Vector3.Cross(outward, u);
        var size = spacing * .80f;
        var positions = source.Indices.Distinct().Select(i => source.Points[i]).ToArray();
        var min = positions.Select(Plane).Aggregate(Vector2.Min);
        var max = positions.Select(Plane).Aggregate(Vector2.Max);
        var extent = max - min;
        if (extent.X < size * 4 || extent.Y < size * 4) return null;
        var center = (max + min) / 2;
        var elevation = positions.Max(point => Vector3.Dot(point, outward)) + spacing;
        var depth = elevation - positions.Min(point => Vector3.Dot(point, outward)) + spacing;
        var width = checked((int)MathF.Ceiling(extent.X / size) + 1);
        var height = checked((int)MathF.Ceiling(extent.Y / size) + 1);
        using var budget = RasterMemoryBudget.Reserve(checked(width * (long)height * 140));
        var points = new Vector3[checked(width * height)];
        var samples = new bool[points.Length];
        var normals = new Vector3[points.Length];
        var indices = new List<uint>();
        var supported = 0;
        for (var y = 0; y < height; y++)
        {
            token.ThrowIfCancellationRequested();
            for (var x = 0; x < width; x++)
            {
                var location = min + extent * new Vector2((float)x / (width - 1), (float)y / (height - 1));
                if (Hit(location) is not { } found) continue;
                var i = y * width + x;
                points[i] = found.Point;
                samples[i] = true;
                supported++;
            }
        }
        if (supported < 32) return null;
        var model = FitTrend();
        if (model == null) return null;
        var before = (Vector3[])points.Clone();
        var residuals = new List<float>(supported);
        for (var i = 0; i < points.Length; i++)
        {
            if (!samples[i]) continue;
            var delta = Trend(points[i], model) - Vector3.Dot(points[i], outward);
            residuals.Add(MathF.Abs(delta));
            points[i] += Math.Clamp(delta, -spacing * .85f, spacing * .85f) * outward;
        }
        residuals.Sort();
        // A single-valued pane is appropriate only where the existing evidence supports it.
        if (residuals[(int)(.9 * residuals.Count)] > spacing * 1.65f) return null;

        var attempted = 0;
        for (var y = 0; y < height - 1; y++)
        for (var x = 0; x < width - 1; x++)
        {
            var a = y * width + x;
            var b = a + 1;
            var c = a + width;
            var d = c + 1;
            if (samples[a] && samples[d]) { Add(a, b, d); Add(a, d, c); }
            else { Add(a, b, c); Add(b, d, c); }
        }
        if (attempted == 0 || indices.Count / 3 < .83 * attempted) return null;
        for (var i = 0; i < normals.Length; i++)
            normals[i] = normals[i] == Vector3.Zero ? outward : Vector3.Normalize(normals[i]);
        var proposed = source with { Points = points, Normals = normals, Indices = indices.ToArray() };
        var exterior = new AutoMeshSurfaceIndex(AutoMeshSurfaceIndex.Faces(proposed));
        double retained = 0, visible = 0;
        foreach (var face in AutoMeshSurfaceIndex.Faces(source))
        {
            token.ThrowIfCancellationRequested();
            var area = Vector3.Dot(Vector3.Cross(face.B - face.A, face.C - face.A), outward) * .5f;
            if (area <= 0 || index.Occludes(face.Center + depth * outward, face.Center, .0015f)) continue;
            visible += area;
            if (exterior.Nearest(face.Center, spacing * .50f) != null) retained += area;
        }
        coverage = visible > 0 ? retained / visible : 0;
        return coverage >= .98 ? proposed : null;

        Vector2 Plane(Vector3 p) => new(Vector3.Dot(p, u), Vector3.Dot(p, v));
        (Vector3 Point, Vector3 Normal)? Hit(Vector2 p) => index.FirstHit(u * p.X + v * p.Y + outward * elevation, -outward, depth);

        void Add(int a, int b, int c)
        {
            if (!samples[a] || !samples[b] || !samples[c]) return;
            var raw = (before[a] + before[b] + before[c]) / 3;
            if (Hit(Plane(raw)) is not { } surface || MathF.Abs(Vector3.Dot(surface.Point - raw, outward)) > spacing * 1.4f)
                return;
            attempted++;
            var face = new AutoMeshSurfaceIndex.Face(points[a], points[b], points[c]);
            if (!(Vector3.Dot(face.Normal, outward) > .3f) || !preservesPaint(face)) return;
            var weight = Vector3.Cross(face.B - face.A, face.C - face.A);
            normals[a] += weight;
            normals[b] += weight;
            normals[c] += weight;
            indices.Add((uint)a); indices.Add((uint)b); indices.Add((uint)c);
        }

        Vector3[]? FitTrend()
        {
            const int count = 6;
            var matrix = new float[count * count];
            var rhs = new Vector3[count];
            Span<float> basis = stackalloc float[count];
            Vector3[]? model = null;
            for (var pass = 0; pass < 3; pass++)
            {
                token.ThrowIfCancellationRequested();
                Array.Clear(matrix);
                Array.Clear(rhs);
                for (var i = 0; i < points.Length; i++)
                {
                    if (!samples[i]) continue;
                    var point = points[i];
                    var h = Vector3.Dot(point, outward);
                    var weight = model == null ? 1f : MathF.Min(1, spacing * .4f / MathF.Max(1e-8f, MathF.Abs(h - Trend(point, model))));
                    Basis(point, basis);
                    for (var a = 0; a < count; a++)
                    {
                        rhs[a].X += weight * basis[a] * h;
                        for (var b = 0; b < count; b++) matrix[a * count + b] += weight * basis[a] * basis[b];
                    }
                }
                if (!AutoMeshParametricFit.Solve(matrix, rhs, count)) return null;
                model = (Vector3[])rhs.Clone();
            }
            return model;
        }

        float Trend(Vector3 point, Vector3[] model)
        {
            Span<float> basis = stackalloc float[6];
            Basis(point, basis);
            var value = 0f;
            for (var i = 0; i < model.Length; i++) value += model[i].X * basis[i];
            return value;
        }

        void Basis(Vector3 point, Span<float> basis)
        {
            var p = (Plane(point) - center) / extent;
            basis[0] = 1; basis[1] = p.X; basis[2] = p.Y;
            basis[3] = p.X * p.X; basis[4] = p.X * p.Y; basis[5] = p.Y * p.Y;
        }
    }
}
