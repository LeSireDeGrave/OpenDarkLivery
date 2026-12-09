// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace OpenDarkLivery.Candidate.Services;

internal sealed class AutoMeshSurfaceIndex
{
    internal readonly record struct Face(Vector3 A, Vector3 B, Vector3 C)
    {
        internal Vector3 Center => (A + B + C) / 3;
        internal Vector3 Normal => Vector3.Normalize(Vector3.Cross(B - A, C - A));
    }

    internal readonly record struct Hit(Vector3 Point, float Distance, int Triangle);
    internal Vector3 Normal(int triangle) => _normals[triangle];
    private readonly record struct Bounds(Vector3 Low, Vector3 High)
    {
        internal float DistanceSquared(Vector3 point)
        {
            var delta = point - Vector3.Clamp(point, Low, High);
            return delta.LengthSquared();
        }
    }
    private sealed record Node(Bounds Bounds, int Start, int Count, Node? Left = null, Node? Right = null);
    private readonly Face[] _faces;
    private readonly Vector3[] _normals;
    private readonly int[] _order;
    private readonly Node _root;

    internal AutoMeshSurfaceIndex(IEnumerable<Face> faces)
    {
        _faces = faces.ToArray();
        if (_faces.Length == 0) throw new ArgumentException("Surface triangulée vide.", nameof(faces));
        _normals = _faces.Select(face => face.Normal).ToArray();
        _order = Enumerable.Range(0, _faces.Length).ToArray();
        _root = Build(0, _faces.Length);
    }

    internal static IEnumerable<Face> Faces(AutoMeshPart part)
    {
        for (var i = 0; i < part.Indices.Length; i += 3)
            yield return new(part.Points[part.Indices[i]], part.Points[part.Indices[i + 1]], part.Points[part.Indices[i + 2]]);
    }

    internal Hit? Nearest(Vector3 point, float radius = float.PositiveInfinity, Vector3? normal = null,
        float minimumNormalDot = .12f, Predicate<int>? eligible = null)
    {
        var maximum = radius * radius;
        var nearest = Vector3.Zero;
        var id = -1;
        Visit(_root);
        return id < 0 ? null : new(nearest, MathF.Sqrt(maximum), id);

        void Visit(Node node)
        {
            if (node.Bounds.DistanceSquared(point) > maximum) return;
            if (node.Left is { } left && node.Right is { } right)
            {
                if (left.Bounds.DistanceSquared(point) > right.Bounds.DistanceSquared(point)) (left, right) = (right, left);
                Visit(left);
                Visit(right);
                return;
            }
            for (var i = node.Start; i < node.Start + node.Count; i++)
            {
                var which = _order[i];
                if (eligible != null && !eligible(which)) continue;
                if (normal is { } n && !(Vector3.Dot(n, _normals[which]) > minimumNormalDot)) continue;
                var p = Closest(_faces[which], point);
                var distance = Vector3.DistanceSquared(p, point);
                if (distance > maximum) continue;
                id = which;
                maximum = distance;
                nearest = p;
            }
        }
    }

    internal bool Crosses(Face query)
    {
        var low = Vector3.Min(query.A, Vector3.Min(query.B, query.C));
        var high = Vector3.Max(query.A, Vector3.Max(query.B, query.C));
        return Visit(_root);

        bool Visit(Node node)
        {
            var a = node.Bounds.Low;
            var b = node.Bounds.High;
            if (low.X > b.X || high.X < a.X || low.Y > b.Y || high.Y < a.Y || low.Z > b.Z || high.Z < a.Z) return false;
            if (node.Left is { } left && node.Right is { } right) return Visit(left) || Visit(right);
            for (var i = node.Start; i < node.Start + node.Count; i++)
            {
                var refFace = _faces[_order[i]];
                if (Through(query.A, query.B, refFace) || Through(query.B, query.C, refFace) || Through(query.C, query.A, refFace)
                    || Through(refFace.A, refFace.B, query) || Through(refFace.B, refFace.C, query) || Through(refFace.C, refFace.A, query))
                    return true;
            }
            return false;
        }

        static bool Through(Vector3 a, Vector3 b, Face triangle)
        {
            const float edge = .00002f;
            return WorkshopSurfacePicking.Intersect(a, b - a, triangle.A, triangle.B, triangle.C, out var barycentric, out var t)
                && t is > edge and < (1 - edge) && barycentric.X > edge && barycentric.Y > edge && barycentric.Z > edge;
        }
    }

    internal bool Occludes(Vector3 eye, Vector3 point, float margin)
    {
        var ray = point - eye;
        var limit = 1 - margin / ray.Length();
        return limit > 0 && Visit(_root);

        bool Visit(Node node)
        {
            double first = 0, last = limit;
            for (var axis = 0; axis < 3; axis++)
            {
                var lo = node.Bounds.Low[axis] - eye[axis];
                var hi = node.Bounds.High[axis] - eye[axis];
                var d = ray[axis];
                if (Math.Abs(d) < 1e-10)
                {
                    if (lo > 0 || hi < 0) return false;
                    continue;
                }
                var a = lo / d; var b = hi / d;
                first = Math.Max(first, Math.Min(a, b));
                last = Math.Min(last, Math.Max(a, b));
                if (last < first) return false;
            }
            if (node.Left is { } left && node.Right is { } right) return Visit(left) || Visit(right);
            for (var i = node.Start; i < node.Start + node.Count; i++)
            {
                var f = _faces[_order[i]];
                if (WorkshopSurfacePicking.Intersect(eye, ray, f.A, f.B, f.C, out _, out var t) && t < limit) return true;
            }
            return false;
        }
    }

    internal (Vector3 Point, Vector3 Normal)? FirstHit(Vector3 eye, Vector3 direction, float maximum)
    {
        var hit = FirstSurfaceHit(eye, direction, maximum);
        return hit is { } h ? (h.Point, _normals[h.Triangle]) : null;
    }

    internal Hit? FirstSurfaceHit(Vector3 eye, Vector3 direction, float maximum)
    {
        var best = maximum;
        var found = -1;
        Trace(_root);
        return found < 0 ? null : new(eye + direction * best, best, found);

        void Trace(Node node)
        {
            double first = 0, last = best;
            for (var axis = 0; axis < 3; axis++)
            {
                var lo = node.Bounds.Low[axis] - eye[axis];
                var hi = node.Bounds.High[axis] - eye[axis];
                var d = direction[axis];
                if (Math.Abs(d) < 1e-10)
                {
                    if (lo > 0 || hi < 0) return;
                    continue;
                }
                first = Math.Max(first, Math.Min(lo / d, hi / d));
                last = Math.Min(last, Math.Max(lo / d, hi / d));
                if (last < first) return;
            }
            if (node.Left is { } left && node.Right is { } right)
            {
                Trace(left); Trace(right);
                return;
            }
            for (var i = node.Start; i < node.Start + node.Count; i++)
            {
                var index = _order[i];
                var f = _faces[index];
                if (!WorkshopSurfacePicking.Intersect(eye, direction, f.A, f.B, f.C, out _, out var t) || t >= best) continue;
                found = index;
                best = t;
            }
        }
    }

    internal void Nearby(Vector3 point, float radius, List<int> results)
    {
        var squared = radius * radius;
        Visit(_root);

        void Visit(Node node)
        {
            if (node.Bounds.DistanceSquared(point) > squared) return;
            if (node.Left is { } left && node.Right is { } right)
            {
                Visit(left);
                Visit(right);
                return;
            }
            for (var i = node.Start; i < node.Start + node.Count; i++)
            {
                var which = _order[i];
                if (Vector3.DistanceSquared(Closest(_faces[which], point), point) <= squared) results.Add(which);
            }
        }
    }

    private Node Build(int start, int count)
    {
        var min = new Vector3(float.PositiveInfinity);
        var max = new Vector3(float.NegativeInfinity);
        for (var i = start; i < start + count; i++)
        {
            var f = _faces[_order[i]];
            min = Vector3.Min(min, Vector3.Min(f.A, Vector3.Min(f.B, f.C)));
            max = Vector3.Max(max, Vector3.Max(f.A, Vector3.Max(f.B, f.C)));
        }
        var bounds = new Bounds(min, max);
        if (count <= 12) return new(bounds, start, count);
        var extent = max - min;
        var axis = extent.X >= Math.Max(extent.Y, extent.Z) ? 0 : extent.Y >= extent.Z ? 1 : 2;
        Array.Sort(_order, start, count, Comparer<int>.Create((x, y) => _faces[x].Center[axis].CompareTo(_faces[y].Center[axis])));
        var middle = count / 2;
        return new(bounds, start, count, Build(start, middle), Build(start + middle, count - middle));
    }

    private static Vector3 Closest(Face face, Vector3 p)
    {
        var ab = face.B - face.A;
        var ac = face.C - face.A;
        var ap = p - face.A;
        var d1 = Vector3.Dot(ab, ap);
        var d2 = Vector3.Dot(ac, ap);
        if (d1 <= 0 && d2 <= 0) return face.A;
        var bp = p - face.B;
        var d3 = Vector3.Dot(ab, bp);
        var d4 = Vector3.Dot(ac, bp);
        if (d3 >= 0 && d4 <= d3) return face.B;
        var vc = d1 * d4 - d3 * d2;
        if (vc <= 0 && d1 >= 0 && d3 <= 0) return face.A + ab * (d1 / (d1 - d3));
        var cp = p - face.C;
        var d5 = Vector3.Dot(ab, cp);
        var d6 = Vector3.Dot(ac, cp);
        if (d6 >= 0 && d5 <= d6) return face.C;
        var vb = d5 * d2 - d1 * d6;
        if (vb <= 0 && d2 >= 0 && d6 <= 0) return face.A + ac * (d2 / (d2 - d6));
        var va = d3 * d6 - d5 * d4;
        if (va <= 0 && d4 >= d3 && d5 >= d6)
            return face.B + (face.C - face.B) * ((d4 - d3) / (d4 - d3 + d5 - d6));
        var total = va + vb + vc;
        return total == 0 ? face.A : face.A + (ab * vb + ac * vc) / total;
    }
}
