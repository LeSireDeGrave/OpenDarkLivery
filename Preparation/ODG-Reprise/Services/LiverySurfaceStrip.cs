// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Clipper2Lib;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

/// <summary>Develops a narrow strip of adjacent triangles, keeping each triangle's intrinsic metric.</summary>
internal static class LiverySurfaceStrip
{
    private const int Precision = 7;
    private const int FaceLimit = 12_000;
    private readonly record struct Neighbour(int Face, int Side);
    private readonly record struct EdgeUse(int Face, int Side, int Count);
    private readonly record struct Triangle(Vector2 A, Vector2 B, Vector2 C)
    {
        internal Vector2 this[int corner] => corner == 0 ? A : corner == 1 ? B : C;
        internal Vector2 At(LiverySurfaceAnchor anchor) =>
            A + (B - A) * (float)anchor.B + (C - A) * (float)anchor.C;
        internal PathD Path()
        {
            var triangle = new PathD { Point(A), Point(B), Point(C) };
            if (Clipper.Area(triangle) < 0) triangle.Reverse();
            return triangle;
        }
    }

    internal static LiveryUvContinuity.Projection Project(LiveryObjMesh mesh, LiveryFrame frame,
        IReadOnlyList<LiveryRoutePoint> points, double width, bool curve, int textureWidth, int textureHeight)
    {
        // OBJ import normalizes the bounding-box diagonal to two. The width
        // parameter is a fraction of that diagonal, not of any camera view.
        var halfWidth = width;
        if (points.Count < 2 || halfWidth is < .005 or > .2) throw new ArgumentException("Parcours ou largeur invalide.");
        var rotation = LiveryPreviewRenderer.Rotation(mesh, frame.Camera);
        var screenVertices = mesh.Positions.Select(position =>
            LiveryPreviewRenderer.Project(Vector3.Transform(position, rotation), frame.Camera, frame.Width, frame.Height)).ToArray();
        var controls = points.Select(p => Pick(p.X * frame.Width, p.Y * frame.Height)).ToArray();
        var stroke = LiveryUvContinuity.Sample(points, frame.Width, frame.Height, curve);
        var samples = new List<LiverySurfaceAnchor> { controls[0] };
        for (var i = 1; i < stroke.Count; i++)
        {
            var previous = stroke[i - 1];
            var next = stroke[i];
            var steps = Math.Max(1, (int)Math.Ceiling(Math.Max(Math.Abs(next.x - previous.x), Math.Abs(next.y - previous.y)) * 2));
            if (samples.Count + steps > FaceLimit)
                throw new InvalidOperationException("Le parcours est trop long pour le calcul de largeur. Tracez des sections plus courtes.");
            for (var step = 1; step <= steps; step++)
            {
                var t = (double)step / steps;
                var anchor = Pick(previous.x + (next.x - previous.x) * t, previous.y + (next.y - previous.y) * t);
                if (samples[^1] != anchor) samples.Add(anchor);
            }
        }
        if (samples.Count < 2) throw new ArgumentException("Éloignez les points du parcours.");

        var vertices = WeldedVertices(mesh);
        var links = BuildNeighbours(mesh, vertices);
        var chart = new Dictionary<int, Triangle>();
        var first = samples[0].Triangle;
        var initial = mesh.Faces[first];
        var ab = Vector3.Distance(mesh.Positions[initial.A.Position], mesh.Positions[initial.B.Position]);
        chart.Add(first, new(Vector2.Zero, new(ab, 0), PlaceThird(Vector2.Zero, new(ab, 0),
            Vector3.Distance(mesh.Positions[initial.A.Position], mesh.Positions[initial.C.Position]),
            Vector3.Distance(mesh.Positions[initial.B.Position], mesh.Positions[initial.C.Position]), 1)));
        var center = new PathD { Point(chart[first].At(samples[0])) };
        var centerFaces = new HashSet<int> { first };
        var last = first;
        var distortion = new HashSet<(int From, int To)>();
        foreach (var anchor in samples.Skip(1))
        {
            if (anchor.Triangle != last)
            {
                foreach (var (from, side) in Bridge(links, last, anchor.Triangle))
                {
                    var neighbour = links[from * 3 + side]!.Value;
                    Place(from, side, neighbour);
                    centerFaces.Add(neighbour.Face);
                }
                last = anchor.Triangle;
            }
            center.Add(Point(chart[last].At(anchor)));
        }

        var band = Clipper.InflatePaths(new PathsD { center }, halfWidth, JoinType.Round, EndType.Round,
            2, Precision, halfWidth * .02);
        if (band.Count == 0) throw new InvalidOperationException("Le parcours ne produit pas de bande sur le maillage.");
        var projected = new Dictionary<int, PathsD>();
        var used = new HashSet<int>();
        var visited = new HashSet<int>();
        var chartPieces = new PathsD();
        var pending = new Queue<int>(centerFaces);
        bool irregularBoundary = false;
        while (pending.TryDequeue(out var index))
        {
            if (!visited.Add(index)) continue;
            if (visited.Count > FaceLimit) throw new InvalidOperationException("Trop de triangles touchés par la bande. Réduisez sa largeur.");
            var triangle = chart[index];
            var pieces = Clipper.Intersect(band, new PathsD { triangle.Path() }, FillRule.NonZero, Precision);
            if (pieces.Count == 0) continue;
            used.Add(index);
            chartPieces.AddRange(pieces);
            var face = mesh.Faces[index];
            var uv = new Triangle(mesh.Uvs[face.A.Uv], mesh.Uvs[face.B.Uv], mesh.Uvs[face.C.Uv]);
            if (Math.Abs(Cross(uv.B - uv.A, uv.C - uv.A)) < 1e-12)
                throw new InvalidOperationException("Un des triangles de la bande a des UV dégénérés.");
            var island = mesh.Islands[index];
            if (!projected.TryGetValue(island, out var paths)) projected.Add(island, paths = new());
            foreach (var piece in pieces)
            {
                var mapped = new PathD(piece.Select(point =>
                {
                    var weight = Barycentric(triangle, point);
                    var b = Math.Clamp(weight.X, 0, 1);
                    var c = Math.Clamp(weight.Y, 0, 1 - b);
                    return Point(uv.A + (uv.B - uv.A) * b + (uv.C - uv.A) * c);
                }));
                if (Math.Sign(Clipper.Area(mapped)) != Math.Sign(Clipper.Area(piece))) mapped.Reverse();
                paths.Add(mapped);
            }
            for (var side = 0; side < 3; side++)
            {
                if (links[index * 3 + side] is not { Face: >= 0 } neighbour)
                {
                    if (links[index * 3 + side] is { Face: -1 }) irregularBoundary = true;
                    continue;
                }
                Place(index, side, neighbour);
                if (!visited.Contains(neighbour.Face)) pending.Enqueue(neighbour.Face);
            }
        }

        var union = Clipper.Union(chartPieces, new PathsD(), FillRule.NonZero, Precision);
        var area = Clipper.Area(union);
        if (Clipper.Area(chartPieces) - area > halfWidth * halfWidth * .03)
            throw new InvalidOperationException("Le développé se recouvre. Déplacez les points ou réduisez la largeur autour du pli.");
        var warnings = new List<string>();
        if (area < Clipper.Area(band) * .98 || irregularBoundary)
            warnings.Add("Une partie de la bande est tronquée par une frontière ouverte ou non-manifold.");
        if (distortion.Any(edge => used.Contains(edge.From) && used.Contains(edge.To)))
            warnings.Add("La courbure crée plusieurs développés possibles. La largeur peut varier au raccord.");
        var seams = used.Sum(face => Enumerable.Range(0, 3).Count(side => links[face * 3 + side] is { Face: >= 0 } edge
            && edge.Face > face && used.Contains(edge.Face) && mesh.Islands[face] != mesh.Islands[edge.Face]));
        var result = LiveryUvContinuity.FinalizeCharts(mesh, projected, used, samples.Select(anchor => anchor.Triangle),
            seams, warnings.ToArray(), textureWidth, textureHeight);
        return result with { SurfaceAnchors = controls };

        LiverySurfaceAnchor Pick(double x, double y)
        {
            var px = (int)Math.Floor(x);
            var py = (int)Math.Floor(y);
            Span<int> seen = stackalloc int[9];
            var count = 0;
            var depth = 0f;
            LiverySurfaceAnchor? nearest = null;
            // A sampled pixel belongs to the triangle visible at its centre.
            // Near a seam the subpixel path can already be on the next triangle.
            for (var row = Math.Max(0, py - 1); row <= Math.Min(frame.Height - 1, py + 1); row++)
            for (var col = Math.Max(0, px - 1); col <= Math.Min(frame.Width - 1, px + 1); col++)
            {
                var index = frame.FaceIndices[row * frame.Width + col];
                if (index < 0 || seen[..count].Contains(index)) continue;
                seen[count++] = index;
                var face = mesh.Faces[index];
                if (!face.ActiveUv) continue;
                var a = screenVertices[face.A.Position];
                var b = screenVertices[face.B.Position];
                var c = screenVertices[face.C.Position];
                var basis = Barycentric(new(a.Screen, b.Screen, c.Screen), new(x, y));
                var opposite = 1 - basis.X - basis.Y;
                const float tolerance = .00001f;
                if (basis.X < -tolerance || basis.Y < -tolerance || opposite < -tolerance) continue;
                var wb = Math.Max(0, basis.X) * b.ReciprocalDepth;
                var wc = Math.Max(0, basis.Y) * c.ReciprocalDepth;
                var total = Math.Max(0, opposite) * a.ReciprocalDepth + wb + wc;
                if (total <= depth) continue;
                depth = total;
                nearest = new(index, (double)wb / total, (double)wc / total);
            }
            return nearest ?? throw new InvalidOperationException("L'axe quitte la surface visible. Déplacez un point ou utilisez le raccord visuel.");
        }

        void Place(int from, int side, Neighbour neighbour)
        {
            var before = chart[from];
            var a = before[side];
            var b = before[(side + 1) % 3];
            var previousThird = before[(side + 2) % 3];
            var afterFace = mesh.Faces[neighbour.Face];
            var same = vertices[Corner(mesh.Faces[from], side).Position] == vertices[Corner(afterFace, neighbour.Side).Position];
            var fromPoint = same ? a : b;
            var toPoint = same ? b : a;
            var end = mesh.Positions[Corner(afterFace, (neighbour.Side + 2) % 3).Position];
            var third = PlaceThird(fromPoint, toPoint,
                Vector3.Distance(end, mesh.Positions[Corner(afterFace, neighbour.Side).Position]),
                Vector3.Distance(end, mesh.Positions[Corner(afterFace, (neighbour.Side + 1) % 3).Position]),
                Cross(toPoint - fromPoint, previousThird - fromPoint) > 0 ? -1 : 1);
            var candidate = neighbour.Side switch
            {
                0 => new Triangle(fromPoint, toPoint, third),
                1 => new Triangle(third, fromPoint, toPoint),
                _ => new Triangle(toPoint, third, fromPoint)
            };
            if (!chart.TryGetValue(neighbour.Face, out var existing))
                chart.Add(neighbour.Face, candidate);
            else if (Vector2.Distance(existing.A, candidate.A) > halfWidth * .08
                || Vector2.Distance(existing.B, candidate.B) > halfWidth * .08
                || Vector2.Distance(existing.C, candidate.C) > halfWidth * .08)
                distortion.Add((from, neighbour.Face));
        }
    }

    private static IEnumerable<(int Face, int Side)> Bridge(Neighbour?[] links, int start, int end)
    {
        var seen = new Dictionary<int, (int Face, int Side)> { [start] = (-1, -1) };
        var pending = new Queue<int>();
        pending.Enqueue(start);
        while (pending.TryDequeue(out var face) && seen.Count <= 64)
        {
            for (var side = 0; side < 3; side++)
            {
                if (links[face * 3 + side] is not { Face: >= 0 } edge || !seen.TryAdd(edge.Face, (face, side))) continue;
                if (edge.Face == end)
                {
                    var path = new Stack<(int Face, int Side)>();
                    for (var i = end; i != start; i = seen[i].Face) path.Push(seen[i]);
                    return path;
                }
                pending.Enqueue(edge.Face);
            }
        }
        throw new InvalidOperationException("Les triangles du tracé ne se raccordent pas. Scindez la bande ou choisissez le raccord visuel.");
    }

    private static int[] WeldedVertices(LiveryObjMesh mesh)
    {
        var index = new Dictionary<Vector3, int>();
        return mesh.Positions.Select(position =>
        {
            if (!index.TryGetValue(position, out var id)) index.Add(position, id = index.Count);
            return id;
        }).ToArray();
    }

    private static Neighbour?[] BuildNeighbours(LiveryObjMesh mesh, int[] vertices)
    {
        var links = new Neighbour?[mesh.Faces.Length * 3];
        var edges = new Dictionary<(int, int), EdgeUse>();
        for (var index = 0; index < mesh.Faces.Length; index++)
        {
            var face = mesh.Faces[index];
            if (!face.ActiveUv) continue;
            for (var side = 0; side < 3; side++)
            {
                var a = vertices[Corner(face, side).Position];
                var b = vertices[Corner(face, (side + 1) % 3).Position];
                var key = (Math.Min(a, b), Math.Max(a, b));
                if (!edges.TryGetValue(key, out var first)) { edges.Add(key, new(index, side, 1)); continue; }
                if (first.Count == 1)
                {
                    links[first.Face * 3 + first.Side] = new(index, side);
                    links[index * 3 + side] = new(first.Face, first.Side);
                }
                else
                {
                    const int ambiguous = -1;
                    if (links[first.Face * 3 + first.Side] is { Face: >= 0 } second)
                        links[second.Face * 3 + second.Side] = new(ambiguous, 0);
                    links[first.Face * 3 + first.Side] = links[index * 3 + side] = new(ambiguous, 0);
                }
                edges[key] = first with { Count = 2 };
            }
        }
        return links;
    }

    private static MeshCorner Corner(MeshFace face, int corner) => corner == 0 ? face.A : corner == 1 ? face.B : face.C;
    private static PointD Point(Vector2 point) => new(point.X, point.Y);
    private static double Cross(Vector2 a, Vector2 b) => (double)a.X * b.Y - (double)a.Y * b.X;

    private static Vector2 Barycentric(Triangle triangle, PointD point)
    {
        var b = triangle.B - triangle.A;
        var c = triangle.C - triangle.A;
        var x = point.x - triangle.A.X;
        var y = point.y - triangle.A.Y;
        var area = Cross(b, c);
        if (Math.Abs(area) < 1e-12) throw new InvalidOperationException("Triangle trop mince pour calculer le raccord.");
        return new((float)((x * c.Y - y * c.X) / area), (float)((b.X * y - b.Y * x) / area));
    }

    private static Vector2 PlaceThird(Vector2 a, Vector2 b, float distanceA, float distanceB, int sign)
    {
        var length = Vector2.Distance(a, b);
        if (length < 1e-8) throw new InvalidOperationException("Arête trop courte pour développer la bande.");
        var x = ((double)distanceA * distanceA + (double)length * length - (double)distanceB * distanceB) / (2 * length);
        var y = Math.Sqrt(Math.Max(0, (double)distanceA * distanceA - x * x));
        var unit = (b - a) / length;
        return a + unit * (float)x + new Vector2(-unit.Y, unit.X) * (sign * (float)y);
    }
}
