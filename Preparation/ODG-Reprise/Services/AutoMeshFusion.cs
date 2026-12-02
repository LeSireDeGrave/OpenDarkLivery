// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record AutoMeshContinuity(int BoundaryEdges, double BoundaryMetres, int NonManifoldEdges);
internal sealed record AutoMeshFusionReport(int ObservedTriangles, int ReconstructedTriangles, int ApproximationTriangles,
    int HullTrianglesRemoved, int SnappedVertices, int BridgedBoundaryPairs, int RemovedDegeneracies,
    int VisibilityConflicts, int VisibilityViews, int AppearanceViews,
    double VoxelMetres,
    AutoMeshContinuity ObservedContinuity, AutoMeshContinuity FusedContinuity,
    IReadOnlyDictionary<string, AutoMeshSurfaceInfo> Surfaces,
    AutoMeshDepthReport? Depth = null, AutoMeshBoundaryReport? Boundary = null, int DepthTriangles = 0, int IntersectionsRemoved = 0,
    int DetachedTrianglesRemoved = 0);
internal sealed record AutoMeshFusionResult(AutoMeshPart[] Parts, AutoMeshFusionReport Report);

internal static partial class AutoMeshFusion
{
    private readonly record struct Triangle(int A, int B, int C, bool Join, bool Depth = false);
    private readonly record struct ApproxVertex(Vector3 Position, Vector3 Normal, bool Snapped);
    private readonly record struct Group(AutoMeshEvidence Evidence, AutoMeshPartLabel Label);

    internal static AutoMeshFusionResult Fuse(DenseFit fit, AutoMeshHullResult hull, IReadOnlyList<DenseCapture> captures,
        IReadOnlyDictionary<string, DenseCamera> cameras, CancellationToken token, AutoMeshDepthResult? depth = null)
    {
        if (depth is { Report.SupportedVertices: > 0 })
            return ContinueWithDepth(fit, hull, captures, cameras, token, depth);
        var observed = fit.Surface;
        var envelope = depth?.Hull.Surface ?? hull.Surface;
        var spacing = (float)hull.VoxelMetres;
        var band = spacing * (depth == null ? .78f : .93f);
        var snapDistance = spacing * 1.65f;
        var surface = new AutoMeshSurfaceIndex(AutoMeshSurfaceIndex.Faces(observed));
        var boundary = BoundaryVertices(observed).ToLookup(i => Bin(observed.Points[i]));
        var scraps = envelope.Points.Select((p, i) => new ApproxVertex(p, envelope.Normals[i], false)).ToList();
        var signed = new float[envelope.Points.Length];
        using var visibility = AutoMeshMeasuredVisibility.Raster(fit, captures, cameras, token);
        var conflicts = 0;
        Parallel.For(0, signed.Length, new ParallelOptions { CancellationToken = token }, i =>
        {
            var sample = envelope.Points[i];
            var nearest = surface.Nearest(sample, 2 * band, envelope.Normals[i]);
            signed[i] = (nearest?.Distance ?? 2 * band) - band;
            if (signed[i] > 0 && visibility.Conflicts(sample, envelope.Normals[i], spacing, protectPaint: depth != null))
            {
                signed[i] = -band;
                Interlocked.Increment(ref conflicts);
            }
        });

        var clipVertices = new Dictionary<(int, int), int>();
        var kept = new List<Triangle>();
        var removed = 0;
        var degenerate = 0;
        var proposed = new Dictionary<int, int>();
        Span<int> polygon = stackalloc int[4];
        for (var i = 0; i < envelope.Indices.Length; i += 3)
        {
            if ((i & 4095) == 0) token.ThrowIfCancellationRequested();
            var a = (int)envelope.Indices[i];
            var b = (int)envelope.Indices[i + 1];
            var c = (int)envelope.Indices[i + 2];
            var face = new AutoMeshSurfaceIndex.Face(envelope.Points[a], envelope.Points[b], envelope.Points[c]);
            if (signed[a] < 0 && signed[b] < 0 && signed[c] < 0
                || signed[a] >= 0 && signed[b] >= 0 && signed[c] >= 0
                    && (surface.Nearest(face.Center, band * .42f, face.Normal) != null
                        || depth != null && visibility.Conflicts(face.Center, face.Normal, spacing, protectPaint: true)))
            {
                removed++;
                continue;
            }
            var count = 0;
            AddEdge(c, a, polygon, ref count);
            AddEdge(a, b, polygon, ref count);
            AddEdge(b, c, polygon, ref count);
            for (var j = 1; j + 1 < count; j++)
            {
                var (x, y, z) = (polygon[0], polygon[j], polygon[j + 1]);
                var normal = Vector3.Cross(scraps[y].Position - scraps[x].Position, scraps[z].Position - scraps[x].Position);
                if (!(Vector3.Dot(normal, face.Normal) > spacing * spacing * .00005f))
                {
                    degenerate++;
                    continue;
                }
                kept.Add(new(x, y, z, false, depth != null && depth.Supported[a] && depth.Supported[b] && depth.Supported[c]));
            }
        }
        var (snapped, bridged) = Attach(observed, scraps, kept, proposed, spacing, token);
        for (var i = 0; i < kept.Count; i++)
        {
            var face = kept[i];
            kept[i] = face with { Join = face.Join || scraps[face.A].Snapped || scraps[face.B].Snapped || scraps[face.C].Snapped };
        }
        var intersections = depth == null ? 0 : kept.RemoveAll(face => surface.Crosses(
            new(scraps[face.A].Position, scraps[face.B].Position, scraps[face.C].Position)));
        var detached = depth == null ? 0 : RemoveDetachedFragments(kept, scraps, spacing, surface);

        // Blend only the collar normals. Observed triangle positions, normals and UVs are copied exactly.
        var normals = new Vector3[scraps.Count];
        foreach (var face in kept)
        {
            var weighted = Vector3.Cross(scraps[face.B].Position - scraps[face.A].Position, scraps[face.C].Position - scraps[face.A].Position);
            normals[face.A] += weighted; normals[face.B] += weighted; normals[face.C] += weighted;
        }
        for (var i = 0; i < normals.Length; i++)
            normals[i] = Vector3.Normalize(normals[i].LengthSquared() > 0
                ? Vector3.Normalize(normals[i]) + scraps[i].Normal * (scraps[i].Snapped ? 2 : .38f)
                : scraps[i].Normal);
        var approxPoints = scraps.Select(x => x.Position).ToArray();
        var semantics = new AutoMeshSemantics(envelope.Points.Aggregate(Vector3.Min), envelope.Points.Aggregate(Vector3.Max),
            (float)fit.Report.WheelbaseMetres);
        using var colors = AutoMeshColorStudy.Read(fit, captures, cameras, observed, envelope, token);
        var groups = new Dictionary<Group, List<int>>();
        for (var i = 0; i < observed.Indices.Length; i += 3)
            GroupFace(AutoMeshEvidence.ObservedUv, observed.Points, (int)observed.Indices[i], (int)observed.Indices[i + 1], (int)observed.Indices[i + 2]);
        var labels = depth == null ? null : SmoothLabels();
        for (var i = 0; i < kept.Count; i++)
        {
            var face = kept[i];
            GroupFace(face.Join ? AutoMeshEvidence.ReconstructedJoin : face.Depth ? AutoMeshEvidence.MultiviewDepth : AutoMeshEvidence.ApproximateEnvelope,
                approxPoints, face.A, face.B, face.C, labels?[i]);
        }

        var info = new Dictionary<string, AutoMeshSurfaceInfo>(StringComparer.Ordinal);
        var parts = new List<AutoMeshPart>();
        foreach (var (group, indices) in groups.OrderBy(p => p.Key.Evidence).ThenBy(p => p.Key.Label.Part).ThenBy(p => p.Key.Label.Material))
        {
            var withUv = group.Evidence == AutoMeshEvidence.ObservedUv;
            var quality = group.Evidence switch
            {
                AutoMeshEvidence.ObservedUv => "UV observés", AutoMeshEvidence.ReconstructedJoin => "Raccord reconstruit",
                AutoMeshEvidence.MultiviewDepth => "Profondeur multivue",
                _ => "Enveloppe approximative"
            };
            var label = group.Label;
            var name = $"{AutoMeshSemantics.Name(label.Part)} · {quality}";
            if (info.ContainsKey(name)) name += $" · {label.Material} · {label.Indicator}";
            info.Add(name, new(group.Evidence, label.Part, label.Material, label.Confidence, label.Indicator, withUv, false));
            var material = withUv ? 0 : PresentationMaterial(label, group.Evidence);
            parts.Add(Compact(name, material, indices, withUv ? observed.Points : approxPoints,
                withUv ? observed.Normals : normals, withUv ? observed.Uvs : null));
        }
        AutoMeshBoundaryReport? boundaryReport = null;
        var repaired = 0;
        if (depth != null)
        {
            var patch = AutoMeshBoundaryRepair.Repair(parts, info, spacing, (float)fit.Report.WheelbaseMetres,
                visibility, surface, token);
            boundaryReport = patch.Report;
            if (patch.Patches is { } geometry)
            {
                repaired = geometry.Indices.Length / 3;
                parts.Add(geometry);
                info.Add(geometry.Name, new(AutoMeshEvidence.ReconstructedJoin, AutoMeshVehiclePart.Unknown,
                    AutoMeshMaterialFamily.Unspecified, 0, "micro-boucle plane, contrôlée contre les observations UV", false, false));
            }
        }
        var joins = kept.Count(face => face.Join);
        var stereo = kept.Count(face => face.Depth && !face.Join);
        var report = new AutoMeshFusionReport(observed.Indices.Length / 3, joins + repaired, kept.Count - joins - stereo, removed, snapped, bridged,
            degenerate, conflicts, visibility.Views, colors.Views, spacing, Continuity([observed]), Continuity(parts), info,
            depth?.Report, boundaryReport, stereo, intersections, detached);
        return new(parts.ToArray(), report);

        (int, int, int) Bin(Vector3 p) => ((int)MathF.Floor(p.X / snapDistance), (int)MathF.Floor(p.Y / snapDistance),
            (int)MathF.Floor(p.Z / snapDistance));

        void AddEdge(int from, int to, Span<int> output, ref int length)
        {
            if ((signed[from] >= 0) != (signed[to] >= 0)) output[length++] = CutVertex(from, to);
            if (signed[to] >= 0) output[length++] = to;
        }

        int CutVertex(int a, int b)
        {
            var key = Edge(a, b);
            if (clipVertices.TryGetValue(key, out var index)) return index;
            var t = signed[a] / (signed[a] - signed[b]);
            var point = Vector3.Lerp(envelope.Points[a], envelope.Points[b], t);
            var normal = Vector3.Normalize(Vector3.Lerp(envelope.Normals[a], envelope.Normals[b], t));
            var (gx, gy, gz) = Bin(point);
            var best = snapDistance * snapDistance;
            var match = -1;
            for (var x = -1; x <= 1; x++)
            for (var y = -1; y <= 1; y++)
            for (var z = -1; z <= 1; z++)
            foreach (var candidate in boundary[(gx + x, gy + y, gz + z)])
            {
                var d = Vector3.DistanceSquared(observed.Points[candidate], point);
                if (d >= best || Vector3.Dot(observed.Normals[candidate], normal) < .24f) continue;
                best = d;
                match = candidate;
            }
            index = scraps.Count;
            scraps.Add(new(point, normal, false));
            if (match >= 0) proposed.Add(index, match);
            clipVertices.Add(key, index);
            return index;
        }

        void GroupFace(AutoMeshEvidence evidence, Vector3[] source, int a, int b, int c, AutoMeshPartLabel? assigned = null)
        {
            var triangle = new AutoMeshSurfaceIndex.Face(source[a], source[b], source[c]);
            var observedUv = evidence == AutoMeshEvidence.ObservedUv;
            var label = assigned ?? semantics.Classify(triangle.Center, triangle.Normal, observedUv,
                observedUv ? default : colors.At(triangle.Center, triangle.Normal, spacing));
            var key = new Group(evidence, label);
            if (!groups.TryGetValue(key, out var list)) groups.Add(key, list = []);
            list.Add(a); list.Add(b); list.Add(c);
        }

        AutoMeshPartLabel[] SmoothLabels()
        {
            var current = new AutoMeshPartLabel[kept.Count];
            var borders = new Dictionary<(int, int), (int First, int Second)>();
            for (var i = 0; i < kept.Count; i++)
            {
                if ((i & 4095) == 0) token.ThrowIfCancellationRequested();
                var face = kept[i];
                var triangle = new AutoMeshSurfaceIndex.Face(approxPoints[face.A], approxPoints[face.B], approxPoints[face.C]);
                current[i] = semantics.Classify(triangle.Center, triangle.Normal, false,
                    colors.At(triangle.Center, triangle.Normal, spacing));
                Add(face.A, face.B, i); Add(face.B, face.C, i); Add(face.C, face.A, i);
            }
            var output = (AutoMeshPartLabel[])current.Clone();
            Span<int> neighbors = stackalloc int[3];
            for (var i = 0; i < kept.Count; i++)
            {
                if (current[i].Confidence >= .6f) continue;
                var f = kept[i];
                neighbors[0] = Other(f.A, f.B, i); neighbors[1] = Other(f.B, f.C, i); neighbors[2] = Other(f.C, f.A, i);
                for (var a = 0; a < neighbors.Length; a++)
                for (var b = a + 1; b < neighbors.Length; b++)
                {
                    if (neighbors[a] < 0 || neighbors[b] < 0) continue;
                    var first = current[neighbors[a]];
                    var second = current[neighbors[b]];
                    if (first.Part == AutoMeshVehiclePart.Unknown || first.Part == current[i].Part || first.Part != second.Part
                        || first.Material != second.Material || Math.Min(first.Confidence, second.Confidence) <= current[i].Confidence)
                        continue;
                    output[i] = first with { Confidence = .46f, Indicator = "pièces voisines sur des arêtes communes" };
                }
            }
            return output;

            void Add(int a, int b, int i)
            {
                var key = Edge(a, b);
                if (borders.TryGetValue(key, out var pair)) borders[key] = (pair.First, i);
                else borders.Add(key, (i, -1));
            }
            int Other(int a, int b, int i)
            {
                var (first, second) = borders[Edge(a, b)];
                return first == i ? second : first;
            }
        }
    }

    private static int RemoveDetachedFragments(List<Triangle> triangles, List<ApproxVertex> vertices, float spacing,
        AutoMeshSurfaceIndex measured)
    {
        var owner = new Dictionary<(int, int), int>();
        var parent = Enumerable.Range(0, triangles.Count).ToArray();
        for (var i = 0; i < triangles.Count; i++)
        {
            var t = triangles[i];
            Link(t.A, t.B, i); Link(t.B, t.C, i); Link(t.C, t.A, i);
        }
        var area = new double[triangles.Count];
        var uncertain = new bool[triangles.Count];
        for (var i = 0; i < triangles.Count; i++)
        {
            var t = triangles[i];
            var group = Root(i);
            var face = new AutoMeshSurfaceIndex.Face(vertices[t.A].Position, vertices[t.B].Position, vertices[t.C].Position);
            area[group] += Vector3.Cross(face.B - face.A, face.C - face.A).Length() / 2d;
            uncertain[group] |= t.Join || t.Depth;
        }
        for (var i = 0; i < triangles.Count; i++)
        {
            var id = Root(i);
            if (uncertain[id] || area[id] > 1.8d * spacing * spacing) continue;
            var t = triangles[i];
            var face = new AutoMeshSurfaceIndex.Face(vertices[t.A].Position, vertices[t.B].Position, vertices[t.C].Position);
            uncertain[id] = measured.Nearest(face.Center, 2 * spacing, face.Normal) == null;
        }
        var cursor = 0;
        return triangles.RemoveAll(_ =>
        {
            var id = Root(cursor++);
            return !uncertain[id] && area[id] <= 1.8d * spacing * spacing;
        });

        void Link(int a, int b, int i)
        {
            if (!owner.TryAdd(Edge(a, b), i)) parent[Root(i)] = Root(owner[Edge(a, b)]);
        }
        int Root(int i)
        {
            while (i != parent[i]) { parent[i] = parent[parent[i]]; i = parent[i]; }
            return i;
        }
    }

    private static (int Snapped, int Bridged) Attach(AutoMeshPart observed, List<ApproxVertex> vertices, List<Triangle> triangles,
        Dictionary<int, int> proposed, float spacing, CancellationToken token)
    {
        var (_, points, observedEdges) = PhysicalEdges([observed]);
        var counts = observedEdges.ToDictionary(pair => Key(points[pair.Key.Item1], points[pair.Key.Item2]), pair => pair.Value);
        var incident = new Dictionary<int, List<Triangle>>();
        foreach (var t in triangles)
        {
            Track(t.A, t); Track(t.B, t); Track(t.C, t);
            CountEdges(t, counts, 1);
        }
        var attached = 0;
        foreach (var (index, match) in proposed.OrderBy(pair => Vector3.DistanceSquared(
            vertices[pair.Key].Position, observed.Points[pair.Value])))
        {
            token.ThrowIfCancellationRequested();
            if (!incident.TryGetValue(index, out var faces)) continue;
            var initial = vertices[index];
            var replacement = observed.Points[match];
            if (faces.Any(t =>
            {
                var (a, b, c) = (vertices[t.A].Position, vertices[t.B].Position, vertices[t.C].Position);
                var old = Vector3.Cross(b - a, c - a);
                if (t.A == index) a = replacement;
                if (t.B == index) b = replacement;
                if (t.C == index) c = replacement;
                var normal = Vector3.Cross(b - a, c - a);
                return normal.LengthSquared() < MathF.Pow(spacing * spacing * .00005f, 2)
                    || Vector3.Dot(old, normal) < .24f * old.Length() * normal.Length();
            })) continue;
            var change = new Dictionary<(Vector3, Vector3), int>();
            foreach (var t in faces) CountEdges(t, change, -1);
            vertices[index] = new(replacement, observed.Normals[match], true);
            foreach (var t in faces) CountEdges(t, change, 1);
            if (change.Any(pair => pair.Value > 0 && counts.GetValueOrDefault(pair.Key) + pair.Value > 2))
            {
                vertices[index] = initial;
                continue;
            }
            foreach (var (edge, delta) in change) counts[edge] = counts.GetValueOrDefault(edge) + delta;
            attached++;
        }
        var bridged = Bridge(observed, vertices, triangles, counts, spacing, token);
        return (attached, bridged);

        void Track(int index, Triangle t)
        {
            if (!proposed.ContainsKey(index)) return;
            if (!incident.TryGetValue(index, out var list)) incident.Add(index, list = []);
            list.Add(t);
        }

        void CountEdges(Triangle t, Dictionary<(Vector3, Vector3), int> target, int delta)
        {
            var (a, b, c) = (vertices[t.A].Position, vertices[t.B].Position, vertices[t.C].Position);
            Update(Key(a, b)); Update(Key(b, c)); Update(Key(c, a));
            void Update((Vector3, Vector3) edge) => target[edge] = target.GetValueOrDefault(edge) + delta;
        }

    }

    private static int Bridge(AutoMeshPart observed, List<ApproxVertex> vertices, List<Triangle> triangles,
        Dictionary<(Vector3, Vector3), int> counts, float spacing, CancellationToken token)
    {
        var range = 1.65f * spacing;
        var open = new List<(int A, int B)>();
        foreach (var t in triangles)
        {
            Candidate(t.A, t.B); Candidate(t.B, t.C); Candidate(t.C, t.A);
        }
        var spatial = open.ToLookup(e => Bucket((vertices[e.A].Position + vertices[e.B].Position) / 2));
        var measured = new Dictionary<int, int>();
        var bridged = 0;
        for (var i = 0; i < observed.Indices.Length; i += 3)
        {
            if ((i & 4095) == 0) token.ThrowIfCancellationRequested();
            var (a, b, c) = ((int)observed.Indices[i], (int)observed.Indices[i + 1], (int)observed.Indices[i + 2]);
            Join(a,b); Join(b,c); Join(c,a);
        }
        return bridged;

        void Candidate(int a, int b)
        {
            if (counts.GetValueOrDefault(Key(vertices[a].Position, vertices[b].Position)) == 1) open.Add((a, b));
        }

        void Join(int a, int b)
        {
            var (p, q) = (observed.Points[a], observed.Points[b]);
            var length = Vector3.Distance(p, q);
            if (counts.GetValueOrDefault(Key(p, q)) != 1 || length > 2 * range) return;
            var normal = Vector3.Normalize(observed.Normals[a] + observed.Normals[b]);
            var (ox, oy, oz) = Bucket((p + q) / 2);
            var best = float.PositiveInfinity;
            var pair = (-1, -1);
            for (var z = -1; z <= 1; z++)
            for (var y = -1; y <= 1; y++)
            for (var x = -1; x <= 1; x++)
            foreach (var (c, d) in spatial[(ox + x, oy + y, oz + z)])
            {
                var (r, s) = (vertices[c].Position, vertices[d].Position);
                var side = Vector3.Distance(p, s) + Vector3.Distance(q, r);
                if (side >= best || side > .92f * (length + Vector3.Distance(r, s))
                    || Vector3.Distance(p, s) > range || Vector3.Distance(q, r) > range
                    || counts.GetValueOrDefault(Key(r, s)) != 1
                    || Vector3.Dot(normal, vertices[c].Normal) < .25f || Vector3.Dot(normal, vertices[d].Normal) < .25f
                    || Vector3.Dot(Vector3.Normalize(q - p), Vector3.Normalize(s - r)) > -.4f)
                    continue;
                var first = Vector3.Cross(p - q, s - q);
                var second = Vector3.Cross(s - q, r - q);
                if (!Valid(first, normal) || !Valid(second, normal)) continue;
                var edges = new[] { Key(p, s), Key(q, s), Key(q, r) };
                if (edges.Distinct().Count() != 3 || counts.GetValueOrDefault(edges[1]) != 0
                    || counts.GetValueOrDefault(edges[0]) >= 2 || counts.GetValueOrDefault(edges[2]) >= 2) continue;
                best = side;
                pair = (c, d);
            }
            if (pair.Item1 < 0) return;
            var (firstIndex, secondIndex) = (Measured(a), Measured(b));
            Add(new(secondIndex, firstIndex, pair.Item2, true));
            Add(new(secondIndex, pair.Item2, pair.Item1, true));
            bridged++;
        }

        bool Valid(Vector3 cross, Vector3 normal) => cross.LengthSquared() > spacing * spacing * spacing * spacing * 1e-8f
            && Vector3.Dot(Vector3.Normalize(cross), normal) > .35f;

        (int, int, int) Bucket(Vector3 p) => ((int)MathF.Floor(p.X / range), (int)MathF.Floor(p.Y / range),
            (int)MathF.Floor(p.Z / range));

        int Measured(int index)
        {
            if (measured.TryGetValue(index, out var vertex)) return vertex;
            measured.Add(index, vertex = vertices.Count);
            vertices.Add(new(observed.Points[index], observed.Normals[index], true));
            return vertex;
        }

        void Add(Triangle t)
        {
            triangles.Add(t);
            var (p, q, r) = (vertices[t.A].Position, vertices[t.B].Position, vertices[t.C].Position);
            Increment(Key(p, q)); Increment(Key(q, r)); Increment(Key(r, p));
            void Increment((Vector3, Vector3) edge) => counts[edge] = counts.GetValueOrDefault(edge) + 1;
        }
    }

    private static (Vector3, Vector3) Key(Vector3 a, Vector3 b) =>
        (a.X, a.Y, a.Z).CompareTo((b.X, b.Y, b.Z)) <= 0 ? (a, b) : (b, a);

    private static int PresentationMaterial(AutoMeshPartLabel label, AutoMeshEvidence evidence) => label.Material switch
    {
        AutoMeshMaterialFamily.Rubber => 3, AutoMeshMaterialFamily.Metal => 4, AutoMeshMaterialFamily.Carbon => 1,
        AutoMeshMaterialFamily.Glass => 10, AutoMeshMaterialFamily.Plastic => 9,
        AutoMeshMaterialFamily.Light => label.Part == AutoMeshVehiclePart.TailLight ? 7 : 6,
        _ => evidence == AutoMeshEvidence.ReconstructedJoin ? 11 : 8
    };

    private static AutoMeshPart Compact(string name, int material, List<int> indices, Vector3[] points, Vector3[] normals, Vector2[]? uv)
    {
        var remap = new Dictionary<int, uint>();
        var positions = new List<Vector3>();
        var outputNormals = new List<Vector3>();
        var texture = uv == null ? null : new List<Vector2>();
        var elements = new uint[indices.Count];
        for (var i = 0; i < indices.Count; i++)
        {
            var id = indices[i];
            if (!remap.TryGetValue(id, out var index))
            {
                index = (uint)positions.Count;
                remap.Add(id, index);
                positions.Add(points[id]);
                outputNormals.Add(normals[id]);
                if (uv != null) texture!.Add(uv[id]);
            }
            elements[i] = index;
        }
        return new(name, material, positions.ToArray(), outputNormals.ToArray(), texture?.ToArray(), elements);
    }

    private static IEnumerable<int> BoundaryVertices(AutoMeshPart part)
    {
        var (_, positions, edges) = PhysicalEdges([part]);
        var boundary = edges.Where(p => p.Value == 1).SelectMany(p => new[] { positions[p.Key.Item1], positions[p.Key.Item2] }).ToHashSet();
        return Enumerable.Range(0, part.Points.Length).Where(i => boundary.Contains(part.Points[i])).DistinctBy(i => part.Points[i]);
    }

    internal static AutoMeshContinuity Continuity(IReadOnlyList<AutoMeshPart> parts)
    {
        var (_, points, edges) = PhysicalEdges(parts);
        var naked = 0;
        double length = 0;
        var multiple = 0;
        foreach (var ((a, b), count) in edges)
        {
            if (count == 1) { naked++; length += Vector3.Distance(points[a], points[b]); }
            else if (count > 2) multiple++;
        }
        return new(naked, length, multiple);
    }

    private static (Dictionary<Vector3, int> Map, List<Vector3> Points, Dictionary<(int, int), int> Edges) PhysicalEdges(IReadOnlyList<AutoMeshPart> parts)
    {
        var map = new Dictionary<Vector3, int>();
        var points = new List<Vector3>();
        var edges = new Dictionary<(int, int), int>();
        foreach (var part in parts)
        {
            var local = new int[part.Points.Length];
            for (var i = 0; i < local.Length; i++)
            {
                var p = part.Points[i];
                if (!map.TryGetValue(p, out var n)) { n = points.Count; map.Add(p, n); points.Add(p); }
                local[i] = n;
            }
            for (var i = 0; i < part.Indices.Length; i += 3)
            {
                var a = local[part.Indices[i]];
                var b = local[part.Indices[i + 1]];
                var c = local[part.Indices[i + 2]];
                Count(a, b); Count(b, c); Count(c, a);
            }
        }
        return (map, points, edges);

        void Count(int a, int b)
        {
            var key = Edge(a, b);
            edges[key] = edges.GetValueOrDefault(key) + 1;
        }
    }

    private static (int, int) Edge(int a, int b) => a < b ? (a, b) : (b, a);
}
