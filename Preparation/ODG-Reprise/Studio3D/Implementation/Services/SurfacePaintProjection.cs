// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Numerics;
using OpenDarkLivery.Candidate.Core;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Services;

internal sealed class SurfacePaintProjection
{
    private const int Cell = 64;
    private readonly LiveryObjMesh _mesh;
    private readonly int _width, _height;
    private readonly Vector2[] _screen;
    private readonly Dictionary<(int X, int Y), List<int>> _grid = [];
    internal SurfacePaintProjection(LiveryObjMesh mesh, LiveryCamera camera, int width, int height)
    {
        (_mesh, _width, _height) = (mesh, width, height);
        RasterMemoryBudget.Ensure(16L * mesh.Positions.Length + 32L * mesh.Faces.Length);
        _screen = new Vector2[mesh.Positions.Length];
        var rotation = LiveryPreviewRenderer.Rotation(mesh, camera);
        var weights = new float[_screen.Length];
        for (var i = 0; i < _screen.Length; i++)
        {
            var projection = LiveryPreviewRenderer.Project(Vector3.Transform(mesh.Positions[i], rotation), camera, width, height);
            _screen[i] = projection.Screen;
            weights[i] = 1 / projection.Weight;
        }
        _weights = weights;
        long cells = 0;
        for (var i = 0; i < mesh.Faces.Length; i++)
        {
            var f = mesh.Faces[i];
            var a = _screen[f.A.Position];
            var b = _screen[f.B.Position];
            var c = _screen[f.C.Position];
            var min = Vector2.Min(a, Vector2.Min(b, c));
            var max = Vector2.Max(a, Vector2.Max(b, c));
            if (max.X < 0 || max.Y < 0 || min.X >= width || min.Y >= height) continue;
            for (var y = Grid(min.Y, height); y <= Grid(max.Y, height); y++)
            for (var x = Grid(min.X, width); x <= Grid(max.X, width); x++)
            {
                if (!_grid.TryGetValue((x, y), out var faces)) _grid.Add((x, y), faces = []);
                if ((++cells & 65535) == 0) RasterMemoryBudget.Ensure(16L * mesh.Positions.Length + 16 * cells);
                faces.Add(i);
            }
        }
    }

    private readonly float[] _weights;

    internal IEnumerable<(int X, int Y, SKPoint Screen)> Pixels(SKRect area, int width, int height,
        Func<int, (Vector2 A, Vector2 B, Vector2 C)?> coordinates, Func<SKPoint, WorkshopSurfaceHit?> visible)
    {
        var encountered = new HashSet<int>();
        for (var gy = Grid(area.Top, _height); gy <= Grid(area.Bottom, _height); gy++)
        for (var gx = Grid(area.Left, _width); gx <= Grid(area.Right, _width); gx++)
        {
            if (!_grid.TryGetValue((gx, gy), out var faces)) continue;
            foreach (var face in faces)
            {
                if (!encountered.Add(face) || coordinates(face) is not { } uv) continue;
                var f = _mesh.Faces[face];
                var a = _screen[f.A.Position];
                var b = _screen[f.B.Position];
                var c = _screen[f.C.Position];
                var weights = new Vector3(_weights[f.A.Position], _weights[f.B.Position], _weights[f.C.Position]);
                var bounds = UvBounds(area, a, b, c, weights, uv);
                if (bounds == null) continue;
                var (min, max) = bounds.Value;
                var ab = uv.B - uv.A;
                var ac = uv.C - uv.A;
                var determinant = Cross(ab, ac);
                if (Math.Abs(determinant) < 1e-12f) continue;
                var left = Math.Clamp((int)Math.Floor(min.X * width), 0, width - 1);
                var right = Math.Clamp((int)Math.Ceiling(max.X * width), 0, width - 1);
                var top = Math.Clamp((int)Math.Floor(min.Y * height), 0, height - 1);
                var bottom = Math.Clamp((int)Math.Ceiling(max.Y * height), 0, height - 1);
                for (var y = top; y <= bottom; y++)
                for (var x = left; x <= right; x++)
                {
                    var p = new Vector2((x + .5f) / width, (y + .5f) / height) - uv.A;
                    var v = Cross(p, ac) / determinant;
                    var w = Cross(ab, p) / determinant;
                    var u = 1 - v - w;
                    if (Math.Min(u, Math.Min(v, w)) < -1e-6f) continue;
                    var projected = (a * u * weights.X + b * v * weights.Y + c * w * weights.Z)
                        / (u * weights.X + v * weights.Y + w * weights.Z);
                    var screen = new SKPoint(projected.X, projected.Y);
                    if (area.Contains(screen.X, screen.Y) && visible(screen)?.Face == face)
                        yield return (x, y, screen);
                }
            }
        }
    }

    private static (Vector2 Min, Vector2 Max)? UvBounds(SKRect area, Vector2 a, Vector2 b, Vector2 c,
        Vector3 depth, (Vector2 A, Vector2 B, Vector2 C) uv)
    {
        var ab = b - a;
        var ac = c - a;
        var determinant = Cross(ab, ac);
        if (Math.Abs(determinant) < 1e-6f || Math.Min(depth.X, Math.Min(depth.Y, depth.Z)) <= 0) return null;
        Span<Vector2> polygon = stackalloc Vector2[8];
        Span<Vector2> output = stackalloc Vector2[8];
        polygon[0] = a; polygon[1] = b; polygon[2] = c;
        var length = 3;
        for (var edge = 0; edge < 4; edge++)
        {
            var next = 0;
            var previous = polygon[length - 1];
            var old = Distance(previous, edge, area);
            for (var j = 0; j < length; j++)
            {
                var point = polygon[j];
                var distance = Distance(point, edge, area);
                if ((distance >= 0) != (old >= 0)) output[next++] = Vector2.Lerp(previous, point, old / (old - distance));
                if (distance >= 0) output[next++] = point;
                (previous, old) = (point, distance);
            }
            if (next == 0) return null;
            output[..next].CopyTo(polygon);
            length = next;
        }
        var min = new Vector2(float.PositiveInfinity);
        var max = new Vector2(float.NegativeInfinity);
        foreach (var point in polygon[..length])
        {
            var v = Cross(point - a, ac) / determinant;
            var w = Cross(ab, point - a) / determinant;
            var weights = new Vector3((1 - v - w) / depth.X, v / depth.Y, w / depth.Z);
            weights /= weights.X + weights.Y + weights.Z;
            var mapped = WorkshopSurfacePicking.Blend(uv.A, uv.B, uv.C, weights);
            min = Vector2.Min(min, mapped);
            max = Vector2.Max(max, mapped);
        }
        return (min, max);
    }

    private static float Distance(Vector2 p, int edge, SKRect a) => edge switch
    {
        0 => p.X - a.Left, 1 => a.Right - p.X, 2 => p.Y - a.Top, _ => a.Bottom - p.Y
    };

    private static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;
    private static int Grid(float value, int size) => (int)Math.Clamp(value, 0, size - 1) / Cell;
}
