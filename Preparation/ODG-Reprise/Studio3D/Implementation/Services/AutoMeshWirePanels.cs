// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record AutoMeshWireReport(int Charts, int ClosedFaces, int Junctions, int OpenEnds, int RejectedContours, int Anchors,
    int AcceptedWholeFaces, int UnsupportedFaces, int OverlappingFaces, int Triangles, string GeometryEvidence, int AnchoredSeamVertices = 0,
    int PartialFaces = 0, int OccludingTriangles = 0, int CurvedVertices = 0, int RefinedTriangles = 0,
    int MissingSupportTriangles = 0, int IntersectingTriangles = 0);
internal sealed record AutoMeshWirePanelsResult(AutoMeshPart Flat, AutoMeshPart? Estimated, AutoMeshWireReport Report,
    IReadOnlyList<(AutoMeshPart Mesh, ParametricPanelReport Report)>? Native = null,
    ParametricPanelReport[]? ConstructionReport = null);

internal static class AutoMeshWirePanels
{
    private readonly record struct Anchor(Vector2 Pixel, Vector3 Position, Vector3 Evidence);
    private readonly record struct Located(Vector3 Position, Vector3 Evidence, bool Joined = false, bool Curved = false);

    internal static AutoMeshPart Flat(AutoMeshRasterWire wire)
    {
        var uvs = wire.Uvs();
        var points = uvs.Select(uv => new Vector3(uv.X, -uv.Y * wire.Height / wire.Width, 0)).ToArray();
        return new("Panneaux plats du filaire en pixels", 0, points, Enumerable.Repeat(-Vector3.UnitZ, uvs.Length).ToArray(),
            uvs, wire.Faces.SelectMany(x => x.Triangles).Select(i => (uint)i).ToArray());
    }

    internal static AutoMeshSurfaceInfo EstimateEvidence(string basis) => new(AutoMeshEvidence.PanelInterpolation, AutoMeshVehiclePart.Unknown,
        AutoMeshMaterialFamily.BodyPaint, 0, basis, false, false);

    internal static byte[] Assemble(DenseFit fit, AutoMeshWirePanelsResult panels, string? attribution = null)
    {
        var (parts, evidence) = PaintedParts(fit, panels);
        return StudioModel.WriteAutoMesh(parts, attribution, evidence, compact:true);
    }

    internal static (List<AutoMeshPart> Parts, Dictionary<string, AutoMeshSurfaceInfo> Evidence) PaintedParts(
        DenseFit fit, AutoMeshWirePanelsResult panels)
    {
        var observed = fit.Surface;
        var parts = new List<AutoMeshPart> { observed };
        var evidence = new Dictionary<string,AutoMeshSurfaceInfo>
        {
            [observed.Name] = new(AutoMeshEvidence.ObservedUv, AutoMeshVehiclePart.Unknown,
                AutoMeshMaterialFamily.BodyPaint, 1, "UV et points triangulés", true, false)
        };
        if (panels.Estimated is { } estimate)
        {
            parts.Add(estimate);
            evidence.Add(estimate.Name, EstimateEvidence(panels.Report.GeometryEvidence));
        }
        foreach (var (mesh, report) in panels.Native ?? [])
        {
            parts.Add(mesh);
            evidence.Add(mesh.Name, EstimateEvidence(report.Source));
        }
        return (parts, evidence);
    }

    internal static AutoMeshWirePanelsResult Fit(AutoMeshRasterWire wire, DenseFit fit, CancellationToken token,
        bool alignSeams = false, bool refinePanels = false, AutoMeshMeasuredVisibility? visibility = null,
        bool parametric = false, ParametricConstruction? construction = null)
    {
        var target = fit.Report.Target;
        if (target.Width != wire.Width || target.Height != wire.Height)
            throw new InvalidDataException("Le filaire doit avoir les dimensions originales de l’atlas.");
        var flat = Flat(wire);
        var tile = target.CellSize * 6;
        if (refinePanels) wire = AutoMeshPanelTopology.Refine(wire, tile, token);
        var pixels = wire.Vertices;
        var uvs = wire.Uvs();
        var size = new Vector2(wire.Width, wire.Height);
        using var budget = refinePanels
            ? RasterMemoryBudget.Reserve(wire.Faces.Sum(face => face.Triangles.LongLength * 32) + pixels.LongLength * 128)
            : null;
        var borders = refinePanels ? ChartBorders(wire) : null;
        var bindings = new Dictionary<(int,int), List<(int Chart, int Face, int A, int B, int C)>>();
        for (var faceIndex = 0; faceIndex < wire.Faces.Length; faceIndex++)
        {
            var face = wire.Faces[faceIndex];
            token.ThrowIfCancellationRequested();
            for (var i = 0; i < face.Triangles.Length; i += 3)
            {
                var (a,b,c) = (face.Triangles[i], face.Triangles[i+1], face.Triangles[i+2]);
                var low = Vector2.Min(pixels[a], Vector2.Min(pixels[b],pixels[c]));
                var high = Vector2.Max(pixels[a], Vector2.Max(pixels[b],pixels[c]));
                for (var y = (int)low.Y / tile; y <= (int)high.Y / tile; y++)
                for (var x = (int)low.X / tile; x <= (int)high.X / tile; x++)
                {
                    if (!bindings.TryGetValue((x,y), out var list)) bindings.Add((x,y), list = []);
                    list.Add((face.Chart,faceIndex,a,b,c));
                }
            }
        }
        var anchors = new Dictionary<(int Chart, int X, int Y), List<Anchor>>();
        var observations = new Dictionary<int, List<(Vector2 Uv, Vector3 Point, Vector3 Normal)>>();
        var used = 0;
        for (var i = 0; i < fit.Points.Length; i++)
        {
            if ((i & 4095) == 0) token.ThrowIfCancellationRequested();
            if (fit.Points[i] is not { } point) continue;
            var p = target.Uv(i) * size;
            var (x,y) = ((int)p.X / tile, (int)p.Y / tile);
            if (!bindings.TryGetValue((x,y), out var nearby)) continue;
            var chosen = -1;
            var chosenFace = -1;
            foreach (var (chart,faceIndex,a,b,c) in nearby)
            {
                if (!AutoMeshRasterWire.Inside(p,pixels[a],pixels[b],pixels[c])) continue;
                if (chosen >= 0 && chosen != chart) { chosen = -1; break; }
                chosen = chart;
                chosenFace = faceIndex;
            }
            if (chosen < 0) continue;
            if (!anchors.TryGetValue((chosen,x,y), out var row)) anchors.Add((chosen,x,y), row = []);
            row.Add(new(p,point.Position,point.Evidence));
            if (parametric)
            {
                if (!observations.TryGetValue(chosenFace, out var samples)) observations.Add(chosenFace, samples = []);
                samples.Add((target.Uv(i), point.Position, point.Evidence));
            }
            used++;
        }
        var measured = new AutoMeshSurfaceIndex(AutoMeshSurfaceIndex.Faces(fit.Surface));
        var assembly = parametric ? new AutoMeshParametricAssembly(fit, measured, visibility, token) : null;
        var authored = construction?.Panels.ToDictionary(panel => panel.Face);
        var native = new List<(AutoMeshPart Mesh, ParametricPanelReport Report)>();
        var constructionReport = new List<ParametricPanelReport>();
        var seams = alignSeams ? Boundaries(fit.Surface).ToLookup(i => SeamCell(fit.Surface.Points[i])) : null;
        var mapping = new Dictionary<(int Chart,int Vertex), Located?>();
        var outPositions = new List<Vector3>();
        var outUv = new List<Vector2>();
        var outNormals = new List<Vector3>();
        var outFaces = new List<uint>();
        var outIndices = new Dictionary<(int,int), uint>();
        var unsupported = 0;
        var overlapping = 0;
        var placed = 0;
        var partial = 0;
        var occlusions = 0;
        var missingSupport = 0;
        var intersections = 0;
        for (var faceIndex = 0; faceIndex < wire.Faces.Length; faceIndex++)
        {
            var face = wire.Faces[faceIndex];
            token.ThrowIfCancellationRequested();
            if (!refinePanels && face.Boundary.Any(v => !Get(face.Chart,v).HasValue)) { unsupported++; continue; }
            var propose = new List<(int A,int B,int C,Vector3 Cross)>();
            var support = false;
            for (var i = 0; i < face.Triangles.Length; i += 3)
            {
                var (a,b,c) = (face.Triangles[i],face.Triangles[i+1],face.Triangles[i+2]);
                if (Get(face.Chart,a) is not { } pa || Get(face.Chart,b) is not { } pb || Get(face.Chart,c) is not { } pc)
                {
                    if (!refinePanels) break;
                    missingSupport++;
                    continue;
                }
                support = true;
                var cross = Vector3.Cross(pb.Position-pa.Position,pc.Position-pa.Position);
                var evidence = pa.Evidence + pb.Evidence + pc.Evidence;
                if (cross.LengthSquared() < 1e-14f || !float.IsFinite(cross.LengthSquared()) || evidence.LengthSquared() < .001f
                    || Math.Abs(Vector3.Dot(Vector3.Normalize(cross), Vector3.Normalize(evidence))) < (refinePanels ? .35f : .12f))
                {
                    if (!refinePanels) break;
                    continue;
                }
                if (Vector3.Dot(cross,evidence) < 0) { (b,c) = (c,b); cross = -cross; }
                var query = new AutoMeshSurfaceIndex.Face(pa.Position,pb.Position,pc.Position);
                var normal = Vector3.Normalize(cross);
                if (measured.Nearest(query.Center,refinePanels ? .003f : .008f,normal,.6f) != null || measured.Crosses(query))
                {
                    if (!refinePanels) break;
                    intersections++;
                    continue;
                }
                if (visibility?.Conflicts(query.Center,normal,.025f,protectPaint:true) == true)
                {
                    occlusions++;
                    continue;
                }
                propose.Add((a,b,c,cross));
            }
            if (assembly != null)
            {
                var samples = observations.GetValueOrDefault(faceIndex) ?? [];
                var boundary = face.Boundary.Select(index => uvs[index]).ToArray();
                var panel = authored?.GetValueOrDefault(faceIndex) ?? AutoMeshParametricFit.FromObservations(faceIndex,
                    samples, boundary.Aggregate(Vector2.Min), boundary.Aggregate(Vector2.Max), boundary, token);
                if (panel != null)
                {
                    var baseline = propose.Select(triangle =>
                        (Get(face.Chart, triangle.A)!.Value.Position + Get(face.Chart, triangle.B)!.Value.Position
                            + Get(face.Chart, triangle.C)!.Value.Position) / 3);
                    var built = assembly.Build(panel, wire, samples, baseline, token);
                    if (built.Mesh is { } mesh)
                    {
                        var intersects = native.Any(part =>
                        {
                            var surface = new AutoMeshSurfaceIndex(AutoMeshSurfaceIndex.Faces(part.Mesh));
                            return AutoMeshSurfaceIndex.Faces(mesh).Any(surface.Crosses);
                        });
                        if (!intersects)
                        {
                            constructionReport.Add(built.Report);
                            native.Add((mesh, built.Report));
                            continue;
                        }
                        built.Report = built.Report with { AcceptedTriangles = 0, Reason = "Le panneau coupe un panneau déjà assemblé." };
                    }
                    constructionReport.Add(built.Report);
                }
                else constructionReport.Add(new(faceIndex, "", "", samples.Count, null, 0, 0,
                    "Les observations ne couvrent pas le contour et les sections."));
            }
            if (propose.Count * 3 != face.Triangles.Length)
            {
                if (!refinePanels || propose.Count == 0)
                {
                    if (support) overlapping++;
                    else unsupported++;
                    continue;
                }
                partial++;
            }
            else placed++;
            foreach (var (a,b,c,cross) in propose)
            {
                Add(face.Chart,a,cross); Add(face.Chart,b,cross); Add(face.Chart,c,cross);
            }
        }
        var estimated = outFaces.Count == 0 ? null : new AutoMeshPart("Panneaux filaire · profondeurs estimées", 0, outPositions.ToArray(),
            outNormals.Select(n => n.LengthSquared() > 0 ? Vector3.Normalize(n) : Vector3.UnitY).ToArray(), outUv.ToArray(), outFaces.ToArray());
        return new(flat, estimated, new(wire.Faces.Select(f => f.Chart).Distinct().Count(), wire.Faces.Length, wire.Junctions.Length,
            wire.OpenEnds, wire.RejectedContours, used, placed, unsupported, overlapping, outFaces.Count / 3,
            "Coordonnées UV du filaire. Position calculée sous contraintes UV/3D locales.",
            outIndices.Keys.Count(key => mapping[key]?.Joined == true), partial, occlusions,
            outIndices.Keys.Count(key => mapping[key]?.Curved == true),
            refinePanels ? wire.Faces.Sum(face => face.Triangles.Length / 3) : 0, missingSupport, intersections),
            native, parametric ? constructionReport.ToArray() : null);

        Located? Get(int chart, int id)
        {
            if (!mapping.TryGetValue((chart,id), out var point))
            {
                var p = pixels[id];
                var x = (int)p.X / tile;
                var y = (int)p.Y / tile;
                var near = new List<Anchor>();
                var limit = Math.Max(1, (int)Math.Ceiling(.035 * Math.Sqrt(wire.Width * (double)wire.Height) / tile));
                for (var dy = -limit; dy <= limit; dy++)
                for (var dx = -limit; dx <= limit; dx++)
                    if (anchors.TryGetValue((chart,x+dx,y+dy), out var bucket)) near.AddRange(bucket);
                var ordered = near.OrderBy(a => Vector2.DistanceSquared(a.Pixel,p)).Take(refinePanels ? 28 : 22).ToArray();
                point = Deform(p,ordered,tile,target.CellSize);
                if (refinePanels && point is { } initial && Curve(p,ordered,tile,initial.Position) is { } curve)
                    point = initial with { Position = curve, Curved = true };
                if (seams != null && point is { } placed && (borders == null || borders.Contains((chart,id))))
                {
                    var (gx,gy,gz) = SeamCell(placed.Position);
                    var best = .0032f * .0032f;
                    for (var dx = -1; dx <= 1; dx++)
                    for (var dy = -1; dy <= 1; dy++)
                    for (var dz = -1; dz <= 1; dz++)
                    foreach (var vertex in seams[(gx+dx,gy+dy,gz+dz)])
                    {
                        var d = Vector3.DistanceSquared(placed.Position,fit.Surface.Points[vertex]);
                        if (d >= best || Vector2.DistanceSquared(p,fit.Surface.Uvs![vertex]*size) < tile*tile
                            || Vector3.Dot(Vector3.Normalize(placed.Evidence),fit.Surface.Normals[vertex]) < .47f) continue;
                        best = d;
                        point = placed with { Position = fit.Surface.Points[vertex], Joined = true };
                    }
                }
                mapping.Add((chart,id),point);
            }
            return point;
        }

        void Add(int chart,int i,Vector3 cross)
        {
            if (!outIndices.TryGetValue((chart,i), out var id))
            {
                id = (uint)outPositions.Count;
                outPositions.Add(Get(chart,i)!.Value.Position);
                outUv.Add(uvs[i]);
                outNormals.Add(Vector3.Zero);
                outIndices.Add((chart,i),id);
            }
            outNormals[(int)id] += cross;
            outFaces.Add(id);
        }
    }

    private static HashSet<(int Chart,int Vertex)> ChartBorders(AutoMeshRasterWire wire)
    {
        var edges = new Dictionary<(int Chart,int A,int B),int>();
        foreach (var face in wire.Faces)
        for (var i = 0; i < face.Boundary.Length; i++)
        {
            var a = face.Boundary[i];
            var b = face.Boundary[(i+1)%face.Boundary.Length];
            var key = (face.Chart,Math.Min(a,b),Math.Max(a,b));
            edges[key] = edges.GetValueOrDefault(key)+1;
        }
        return edges.Where(edge => edge.Value == 1)
            .SelectMany(edge => new[] { (edge.Key.Chart,edge.Key.A), (edge.Key.Chart,edge.Key.B) }).ToHashSet();
    }

    private static Vector3? Curve(Vector2 pixel, Anchor[] anchors, float radius, Vector3 initial)
    {
        if (anchors.Length < 18) return null;
        var affine = Fit(3, reserve:true);
        var curve = Fit(6, reserve:true);
        if (affine == null || curve == null) return null;
        var before = 0f;
        var after = 0f;
        for (var i = 0; i < anchors.Length; i += 4)
        {
            var anchor = anchors[i];
            before += Vector3.DistanceSquared(anchor.Position, Evaluate(affine,anchor.Pixel));
            after += Vector3.DistanceSquared(anchor.Position, Evaluate(curve,anchor.Pixel));
        }
        if (after >= .78f*before || after > .000144f * ((anchors.Length+3)/4)) return null;
        var all = Fit(6, reserve:false);
        if (all == null || Vector3.DistanceSquared(initial,all[0]) > .000625f) return null;
        return all[0];

        Vector3 Evaluate(Vector3[] model,Vector2 p)
        {
            Span<float> t = stackalloc float[6];
            Features(p,t);
            var result = Vector3.Zero;
            for (var i = 0; i < model.Length; i++) result += t[i]*model[i];
            return result;
        }

        void Features(Vector2 p, Span<float> basis)
        {
            var d = (p-pixel)/radius;
            basis[0]=1; basis[1]=d.X; basis[2]=d.Y; basis[3]=d.X*d.X; basis[4]=d.X*d.Y; basis[5]=d.Y*d.Y;
        }

        Vector3[]? Fit(int n,bool reserve)
        {
            Span<float> matrix = stackalloc float[36];
            Span<Vector3> rhs = stackalloc Vector3[6];
            Span<float> t = stackalloc float[6];
            for (var i = 0; i < anchors.Length; i++)
            {
                if (reserve && i%4 == 0) continue;
                var anchor = anchors[i];
                Features(anchor.Pixel,t);
                var w = 1/(1+12*(t[1]*t[1]+t[2]*t[2]));
                for (var k = 0; k < n; k++)
                {
                    rhs[k] += w*t[k]*anchor.Position;
                    for (var j = 0; j < n; j++) matrix[k*n+j] += w*t[k]*t[j];
                }
            }
            for (var k = 3; k < n; k++) matrix[k*n+k] += .0002f;
            return AutoMeshParametricFit.Solve(matrix, rhs, n) ? rhs[..n].ToArray() : null;
        }
    }

    private static (int,int,int) SeamCell(Vector3 p) =>
        ((int)MathF.Floor(p.X/.0032f),(int)MathF.Floor(p.Y/.0032f),(int)MathF.Floor(p.Z/.0032f));

    private static IEnumerable<uint> Boundaries(AutoMeshPart part)
    {
        var edges = new Dictionary<(uint,uint),int>();
        for (var i = 0; i < part.Indices.Length; i += 3)
        {
            var (a,b,c) = (part.Indices[i],part.Indices[i+1],part.Indices[i+2]);
            Add(a,b); Add(b,c); Add(c,a);
        }
        return edges.Where(pair => pair.Value == 1).SelectMany(pair => new[] { pair.Key.Item1,pair.Key.Item2 }).Distinct();

        void Add(uint a,uint b)
        {
            var key = a < b ? (a,b) : (b,a);
            edges[key] = edges.GetValueOrDefault(key)+1;
        }
    }

    private static Located? Deform(Vector2 p, Anchor[] anchors, float radius, float cell)
    {
        if (anchors.Length < 4 || Vector2.DistanceSquared(anchors[0].Pixel,p) > radius * radius) return null;
        var meanUv = Vector2.Zero;
        var mean = Vector3.Zero;
        var evidence = Vector3.Zero;
        var total = 0f;
        var width = Math.Max(cell * 2, Vector2.Distance(anchors[Math.Min(5,anchors.Length-1)].Pixel,p));
        foreach (var a in anchors)
        {
            var w = Weight(a.Pixel);
            total += w;
            meanUv += a.Pixel * w;
            mean += a.Position * w;
            evidence += a.Evidence * w;
        }
        meanUv /= total;
        mean /= total;
        var xx = 0f; var yy = 0f; var xy = 0f;
        var bx = Vector3.Zero; var by = Vector3.Zero;
        foreach (var a in anchors)
        {
            var u = a.Pixel - meanUv;
            var v = a.Position - mean;
            var w = Weight(a.Pixel);
            xx += u.X*u.X*w; yy += u.Y*u.Y*w; xy += u.X*u.Y*w;
            bx += v*(u.X*w); by += v*(u.Y*w);
        }
        var determinant = xx*yy - xy*xy;
        var span = xx+yy;
        if (!(determinant > .012f * span * span)) return null;
        var ax = (yy*bx - xy*by) / determinant;
        var ay = (xx*by - xy*bx) / determinant;
        var squared = anchors.Sum(a => Weight(a.Pixel) * Vector3.DistanceSquared(Map(a.Pixel),a.Position)) / total;
        var displacement = p-meanUv;
        if (squared > .000225f || Math.Abs(displacement.X) > 2.4f*MathF.Sqrt(xx/total)
            || Math.Abs(displacement.Y) > 2.4f*MathF.Sqrt(yy/total)) return null;
        return new(Map(p),evidence / total);

        Vector3 Map(Vector2 q) => mean + ax * (q.X-meanUv.X) + ay*(q.Y-meanUv.Y);
        float Weight(Vector2 q) => 1 / (1 + Vector2.DistanceSquared(p,q)/(width*width));
    }
}
