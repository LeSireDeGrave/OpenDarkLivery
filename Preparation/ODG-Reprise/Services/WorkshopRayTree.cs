// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;

namespace OpenDarkLivery.Candidate.Services;

internal sealed class WorkshopRayTree
{
    private readonly LiveryObjMesh _mesh;
    private readonly record struct Node(Vector3 Min, Vector3 Max, int First, int Count, int Left, int Right);
    private readonly Node[] _nodes;
    private readonly int[] _faces;

    internal WorkshopRayTree(LiveryObjMesh mesh, CancellationToken token)
    {
        _mesh = mesh;
        _faces = Enumerable.Range(0, mesh.Faces.Length).ToArray();
        var points = mesh.Positions;
        var mins = new Vector3[_faces.Length];
        var maxs = new Vector3[_faces.Length];
        var centers = new Vector3[_faces.Length];
        for (var i = 0; i < _faces.Length; i++)
        {
            var face = mesh.Faces[i];
            var (a, b, c) = (points[face.A.Position], points[face.B.Position], points[face.C.Position]);
            mins[i] = Vector3.Min(a, Vector3.Min(b, c));
            maxs[i] = Vector3.Max(a, Vector3.Max(b, c));
            centers[i] = (mins[i] + maxs[i]) / 2;
        }
        var nodes = new List<Node>();
        Split(0, _faces.Length);
        _nodes = nodes.ToArray();

        int Split(int first, int count)
        {
            token.ThrowIfCancellationRequested();
            var min = new Vector3(float.PositiveInfinity);
            var max = new Vector3(float.NegativeInfinity);
            for (var i = first; i < first + count; i++)
            {
                min = Vector3.Min(min, mins[_faces[i]]);
                max = Vector3.Max(max, maxs[_faces[i]]);
            }
            var node = nodes.Count;
            nodes.Add(new(min, max, first, count, 0, 0));
            if (count <= 12) return node;
            var extent = max - min;
            var axis = extent.X >= extent.Y && extent.X >= extent.Z ? 0 : extent.Y >= extent.Z ? 1 : 2;
            Array.Sort(_faces, first, count, Comparer<int>.Create((a, b) => centers[a][axis].CompareTo(centers[b][axis])));
            var left = Split(first, count / 2);
            var right = Split(first + count / 2, count - count / 2);
            nodes[node] = new(min, max, first, 0, left, right);
            return node;
        }
    }

    internal WorkshopSurfaceHit? At(Vector3 origin, Vector3 direction, Func<int, Vector3, bool>? visible = null)
    {
        var distance = float.PositiveInfinity;
        var faceIndex = -1;
        var barycentric = Vector3.Zero;
        Visit(0);
        return faceIndex >= 0 ? WorkshopSurfacePicking.Hit(_mesh, faceIndex, barycentric, origin + direction * distance) : null;

        void Visit(int index)
        {
            var node = _nodes[index];
            if (!Box(node, origin, direction, distance)) return;
            if (node.Count == 0) { Visit(node.Left); Visit(node.Right); return; }
            for (var i = node.First; i < node.First + node.Count; i++)
            {
                var face = _mesh.Faces[_faces[i]];
                if (!WorkshopSurfacePicking.Intersect(origin, direction, _mesh.Positions[face.A.Position],
                    _mesh.Positions[face.B.Position], _mesh.Positions[face.C.Position],
                    out var weights, out var depth) || depth >= distance || visible?.Invoke(_faces[i], weights) == false) continue;
                distance = depth;
                faceIndex = _faces[i];
                barycentric = weights;
            }
        }
    }

    private static bool Box(Node node, Vector3 origin, Vector3 direction, float far)
    {
        var near = 0f;
        for (var axis = 0; axis < 3; axis++)
        {
            var delta = direction[axis];
            var min = node.Min[axis] - origin[axis];
            var max = node.Max[axis] - origin[axis];
            if (MathF.Abs(delta) < 1e-12f)
            {
                if (min > 0 || max < 0) return false;
                continue;
            }
            var a = min / delta;
            var b = max / delta;
            near = MathF.Max(near, MathF.Min(a, b));
            far = MathF.Min(far, MathF.Max(a, b));
            if (near > far) return false;
        }
        return true;
    }
}
