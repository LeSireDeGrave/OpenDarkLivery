// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Clipper2Lib;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal static class LiveryUvContinuity
{
    private const int Precision = 7;
    private const int MaxFaces = 12_000;

    internal sealed record Projection(IReadOnlyList<PathsD> Islands, string[] Surfaces, int Seams, string[] Warnings,
        LiverySurfaceAnchor[]? SurfaceAnchors = null);

    internal static Projection Project(LiveryObjMesh mesh, LiveryFrame frame, IReadOnlyList<LiveryRoutePoint> points,
        double width, bool curve, int textureWidth = 0, int textureHeight = 0)
    {
        var line = Sample(points, frame.Width, frame.Height, curve);
        var band = Clipper.InflatePaths(new PathsD { line }, width * Math.Min(frame.Width, frame.Height) / 2,
            JoinType.Round, EndType.Round, 2, Precision, .2);
        if (band.Count == 0) throw new ArgumentException("Éloignez les points du parcours.");
        var faces = VisibleFaces(frame, band);
        if (faces.Count is 0 or > MaxFaces)
            throw new InvalidOperationException("Aucune surface visible ou trop de triangles. Rapprochez la vue ou raccourcissez le parcours.");

        var camera = frame.Camera;
        var rotation = LiveryPreviewRenderer.Rotation(mesh, camera);
        var vertices = mesh.Positions.Select(position =>
            LiveryPreviewRenderer.Project(Vector3.Transform(position, rotation), camera, frame.Width, frame.Height)).ToArray();
        var projected = new Dictionary<int, PathsD>();
        var used = new HashSet<int>();
        var chartPieces = new PathsD();
        double coveredArea = 0;
        var invalidUv = false;
        foreach (var index in faces.Order())
        {
            var face = mesh.Faces[index];
            var a = vertices[face.A.Position];
            var b = vertices[face.B.Position];
            var c = vertices[face.C.Position];
            var area = Cross(b.Screen - a.Screen, c.Screen - a.Screen);
            if (Math.Abs(area) < 1e-7) continue;
            var triangle = new PathD { P(a.Screen), P(b.Screen), P(c.Screen) };
            if (Clipper.Area(triangle) < 0) triangle.Reverse();
            var pieces = Clipper.Intersect(band, new PathsD { triangle }, FillRule.NonZero, Precision);
            if (pieces.Count == 0) continue;
            if (!face.ActiveUv) { invalidUv = true; continue; }
            var ua = mesh.Uvs[face.A.Uv];
            var ub = mesh.Uvs[face.B.Uv];
            var uc = mesh.Uvs[face.C.Uv];
            if (Math.Abs(Cross(ub - ua, uc - ua)) < 1e-12) { invalidUv = true; continue; }
            used.Add(index);
            var island = mesh.Islands[index];
            if (!projected.TryGetValue(island, out var paths)) projected.Add(island, paths = new PathsD());
            foreach (var piece in pieces)
            {
                var screenArea = Clipper.Area(piece);
                chartPieces.Add(piece);
                coveredArea += screenArea;
                var mapped = new PathD(piece.Count);
                foreach (var point in piece)
                {
                    var dx = point.x - a.Screen.X;
                    var dy = point.y - a.Screen.Y;
                    var ab = b.Screen - a.Screen;
                    var ac = c.Screen - a.Screen;
                    var rb = Math.Clamp((dx * ac.Y - dy * ac.X) / area, 0, 1);
                    var rc = Math.Clamp((ab.X * dy - ab.Y * dx) / area, 0, 1);
                    var wa = Math.Max(0, 1 - rb - rc) * a.ReciprocalDepth;
                    var wb = rb * b.ReciprocalDepth;
                    var wc = rc * c.ReciprocalDepth;
                    var weight = wa + wb + wc;
                    mapped.Add(new(Math.Clamp((wa * ua.X + wb * ub.X + wc * uc.X) / weight, 0, 1),
                        Math.Clamp((wa * ua.Y + wb * ub.Y + wc * uc.Y) / weight, 0, 1)));
                }
                if (Math.Sign(Clipper.Area(mapped)) != Math.Sign(screenArea)) mapped.Reverse();
                paths.Add(mapped);
            }
        }
        if (used.Count == 0 || invalidUv)
            throw new InvalidOperationException("Le parcours rencontre des UV dégénérés ou aucune surface exploitable.");
        var joined = Union(chartPieces);
        if (coveredArea - Clipper.Area(joined) > Math.Max(.15, coveredArea * .0001))
            throw new InvalidOperationException("Des surfaces se recouvrent dans cette vue. Changez l’angle ou raccourcissez le parcours.");

        var (seams, connected, ambiguous) = CheckTopology(mesh, used);
        var warnings = new List<string>();
        if (!connected || ambiguous)
            warnings.Add("Des panneaux ne partagent pas une arête 3D unique. Le raccord dépend du placement visuel.");
        var trace = TraceCenter(frame, line);
        if (trace.HasGap || coveredArea < Clipper.Area(band) * .97)
            warnings.Add("Le trait traverse un vide ou la silhouette de la voiture.");
        return FinalizeCharts(mesh, projected, used, trace.Faces, seams, warnings.ToArray(), textureWidth, textureHeight);
    }

    internal static Projection FinalizeCharts(LiveryObjMesh mesh, Dictionary<int, PathsD> projected,
        HashSet<int> used, IEnumerable<int> order, int seams, string[] warnings, int textureWidth, int textureHeight)
    {
        var charts = projected.OrderBy(pair => pair.Key)
            .Select(pair => (Id: pair.Key, Paths: Union(pair.Value)))
            .Where(chart => chart.Paths.Count != 0).ToArray();
        var islands = charts.Select(chart => chart.Paths).ToArray();
        var total = islands.SelectMany(paths => paths).Sum(Clipper.Area);
        if (islands.Length > 1 && total - Clipper.Area(Union(new PathsD(islands.SelectMany(paths => paths)))) > 1e-8)
            throw new InvalidOperationException("Les îlots du parcours se recouvrent dans l’atlas UV.");
        if (islands.Length == 0) throw new InvalidOperationException("Le parcours ne produit aucun contour UV.");
        if (textureWidth > 0 && textureHeight > 0)
            islands = PadTextureEdges(mesh, charts, textureWidth, textureHeight);
        return new(islands, order.Concat(used.Order()).Where(used.Contains)
            .Select(i => mesh.Faces[i].Surface).Distinct().ToArray(), seams, warnings);
    }

    private static PathsD[] PadTextureEdges(LiveryObjMesh mesh, (int Id, PathsD Paths)[] islands, int width, int height)
    {
        if (islands.Length > 64) throw new InvalidOperationException("Raccourcissez le parcours. Trop d’îlots UV sont traversés.");
        var atlas = new PathsD { new PathD { new(0, 0), new(1, 0), new(1, 1), new(0, 1) } };
        var faceBounds = mesh.Faces.Select(face =>
        {
            var a = mesh.Uvs[face.A.Uv];
            var b = mesh.Uvs[face.B.Uv];
            var c = mesh.Uvs[face.C.Uv];
            return (Min: Vector2.Min(a, Vector2.Min(b, c)), Max: Vector2.Max(a, Vector2.Max(b, c)));
        }).ToArray();
        var output = new PathsD[islands.Length];
        for (var island = 0; island < islands.Length; island++)
        {
            var (id, paths) = islands[island];
            var pixelPaths = new PathsD(paths.Select(path => new PathD(path.Select(p => new PointD(p.x * width, p.y * height)))));
            var grown = Clipper.InflatePaths(pixelPaths, 2, JoinType.Round, EndType.Polygon, 2, Precision, .2);
            var padded = Clipper.Intersect(atlas,
                new PathsD(grown.Select(path => new PathD(path.Select(p => new PointD(p.x / width, p.y / height))))),
                FillRule.NonZero, Precision);
            var margin = Clipper.Difference(padded, paths, FillRule.NonZero, Precision);
            var corners = padded.Concat(paths).SelectMany(path => path).ToArray();
            var left = corners.Min(point => point.x);
            var right = corners.Max(point => point.x);
            var top = corners.Min(point => point.y);
            var bottom = corners.Max(point => point.y);
            var occupied = new PathsD();
            var otherIslands = new PathsD();
            for (var i = 0; i < faceBounds.Length; i++)
            {
                var (min, max) = faceBounds[i];
                if (max.X < left || min.X > right || max.Y < top || min.Y > bottom) continue;
                var face = mesh.Faces[i];
                if (!face.ActiveUv) continue;
                var triangle = new PathD { P(mesh.Uvs[face.A.Uv]), P(mesh.Uvs[face.B.Uv]), P(mesh.Uvs[face.C.Uv]) };
                if (Clipper.Area(triangle) < 0) triangle.Reverse();
                occupied.Add(triangle);
                if (mesh.Islands[i] != id) otherIslands.Add(triangle);
            }
            if (otherIslands.Count != 0 && Clipper.Area(Clipper.Intersect(paths, otherIslands, FillRule.NonZero, Precision)) > 1e-8)
                throw new InvalidOperationException("Un autre îlot occupe les mêmes UV. Choisissez un maillage ou un parcours sans superposition.");
            if (margin.Count == 0) { output[island] = paths; continue; }
            var free = Clipper.Difference(margin, occupied, FillRule.NonZero, Precision);
            output[island] = Union(new PathsD(paths.Concat(free)));
        }
        return output;
    }

    internal static PathD Sample(IReadOnlyList<LiveryRoutePoint> points, int width, int height, bool curve)
    {
        var controls = points.Select(p => new Vector2((float)(p.X * width), (float)(p.Y * height))).ToArray();
        if (!curve || controls.Length < 3) return new PathD(controls.Select(P));
        var line = new PathD { P(controls[0]) };
        for (var i = 0; i < controls.Length - 1; i++)
        {
            var a = controls[Math.Max(0, i - 1)];
            var b = controls[i];
            var c = controls[i + 1];
            var d = controls[Math.Min(controls.Length - 1, i + 2)];
            for (var step = 1; step <= 8; step++)
            {
                var t = step / 8f;
                line.Add(P(.5f * (2 * b + (c - a) * t + (2 * a - 5 * b + 4 * c - d) * t * t
                    + (-a + 3 * b - 3 * c + d) * t * t * t)));
            }
        }
        return line;
    }

    private static HashSet<int> VisibleFaces(LiveryFrame frame, PathsD band)
    {
        var hits = new HashSet<int>();
        var crossings = new List<double>();
        for (var row = 0; row < frame.Height; row++)
        {
            var y = row + .5;
            crossings.Clear();
            foreach (var path in band)
            {
                var previous = path[^1];
                foreach (var current in path)
                {
                    if ((current.y > y) != (previous.y > y))
                        crossings.Add(current.x + (y - current.y) * (previous.x - current.x) / (previous.y - current.y));
                    previous = current;
                }
            }
            crossings.Sort();
            for (var i = 0; i + 1 < crossings.Count; i += 2)
            {
                var start = Math.Max(0, (int)Math.Ceiling(crossings[i] - .5));
                var end = Math.Min(frame.Width - 1, (int)Math.Floor(crossings[i + 1] - .5));
                for (var x = start; x <= end; x++)
                {
                    var face = frame.FaceIndices[row * frame.Width + x];
                    if (face >= 0) hits.Add(face);
                }
            }
        }
        return hits;
    }

    private static (IReadOnlyList<int> Faces, bool HasGap) TraceCenter(LiveryFrame frame, PathD line)
    {
        var traversed = new List<int>();
        var seen = new HashSet<int>();
        var gap = false;
        for (var i = 1; i < line.Count; i++)
        {
            var a = line[i - 1];
            var b = line[i];
            var dx = b.x - a.x;
            var dy = b.y - a.y;
            var steps = Math.Max(1, (int)Math.Ceiling(Math.Max(Math.Abs(dx), Math.Abs(dy))));
            for (var j = 0; j <= steps; j++)
            {
                var x = (int)Math.Floor(a.x + dx * j / steps);
                var y = (int)Math.Floor(a.y + dy * j / steps);
                var face = x >= 0 && x < frame.Width && y >= 0 && y < frame.Height ? frame.FaceIndices[y * frame.Width + x] : -1;
                if (face < 0) gap = true;
                else if (seen.Add(face)) traversed.Add(face);
            }
        }
        return (traversed, gap);
    }

    private static (int Seams, bool Connected, bool Ambiguous) CheckTopology(LiveryObjMesh mesh, HashSet<int> used)
    {
        var keys = new Dictionary<Vector3, int>();
        var vertex = mesh.Positions.Select(position =>
        {
            if (!keys.TryGetValue(position, out var index)) keys.Add(position, index = keys.Count);
            return index;
        }).ToArray();
        var edges = new Dictionary<(int A, int B), List<int>>();
        foreach (var index in used)
            Visit(index, collect: false);
        for (var i = 0; i < mesh.Faces.Length; i++)
            Visit(i, collect: true);
        var parent = used.ToDictionary(id => id);
        var seams = 0;
        var ambiguous = false;
        foreach (var adjacent in edges.Values)
        {
            if (adjacent.Count > 2) ambiguous = true;
            if (adjacent.Count != 2 || !used.Contains(adjacent[0]) || !used.Contains(adjacent[1])) continue;
            parent[Root(adjacent[0])] = Root(adjacent[1]);
            if (mesh.Islands[adjacent[0]] != mesh.Islands[adjacent[1]]) seams++;
        }
        return (seams, used.Select(Root).Distinct().Count() == 1, ambiguous);

        int Root(int face)
        {
            while (parent[face] != face) face = parent[face] = parent[parent[face]];
            return face;
        }

        void Visit(int index, bool collect)
        {
            var face = mesh.Faces[index];
            var a = vertex[face.A.Position];
            var b = vertex[face.B.Position];
            var c = vertex[face.C.Position];
            Edge(a, b);
            Edge(b, c);
            Edge(c, a);
            void Edge(int first, int second)
            {
                var edge = (Math.Min(first, second), Math.Max(first, second));
                if (!collect) edges.TryAdd(edge, []);
                else if (edges.TryGetValue(edge, out var adjacent) && adjacent.Count < 3) adjacent.Add(index);
            }
        }
    }

    private static PointD P(Vector2 v) => new(v.X, v.Y);
    private static double Cross(Vector2 a, Vector2 b) => (double)a.X * b.Y - (double)a.Y * b.X;

    private static PathsD Union(PathsD paths)
    {
        var clipper = new ClipperD(Precision);
        clipper.AddSubject(paths);
        var output = new PathsD();
        if (!clipper.Execute(ClipType.Union, FillRule.NonZero, output))
            throw new InvalidOperationException("Impossible de réunir les contours UV.");
        return output;
    }
}
