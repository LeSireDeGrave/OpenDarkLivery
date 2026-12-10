// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record AutoMeshTransferReport(int InputTriangles, int TransferredTriangles, int MissingSupport, int ChartConflicts,
    int FoldedOrDistorted, double PaintedAreaSquareMetres, double MedianDistanceMillimetres, double MedianAtlasPixels);
internal sealed record AutoMeshSurfaceResult(AutoMeshPart[] Parts, IReadOnlyDictionary<string, AutoMeshSurfaceInfo> Provenance, AutoMeshTransferReport Transfer);

internal static class AutoMeshSurfaceTransfer
{
    private readonly record struct Anchor(int Triangle, int Chart, Vector2 Uv, float Distance);

    internal static AutoMeshFusionResult Compose(AutoMeshPart candidate, DenseFit measured,
        IReadOnlyList<DenseCapture> captures, IReadOnlyDictionary<string, DenseCamera> cameras, CancellationToken token)
    {
        var elements = AutoMeshSurfaceIndex.Faces(candidate)
            .Select(f => Math.Min(Vector3.Distance(f.A, f.B), Math.Min(Vector3.Distance(f.B, f.C), Vector3.Distance(f.C, f.A)))).ToArray();
        var scale = Math.Clamp(Median(elements) * 2.2f, .008f, .026f);
        var result = AutoMeshFusion.Fuse(measured, new(candidate, scale, captures.Where(c => !c.Holdout).Select(c => c.Name).ToArray()),
            captures, cameras, token);
        var labels = new Dictionary<string, AutoMeshSurfaceInfo>(StringComparer.Ordinal);
        var parts = result.Parts.Select(part =>
        {
            var proof = result.Report.Surfaces[part.Name];
            var name = part.Name;
            if (proof.Evidence == AutoMeshEvidence.ApproximateEnvelope)
            {
                name = name.Replace("Enveloppe approximative", "Surface reconstruite", StringComparison.Ordinal);
                proof = proof with { Evidence = AutoMeshEvidence.ReconstructedSurface };
            }
            labels.Add(name, proof);
            return part with { Name = name };
        }).ToArray();
        return new(parts, result.Report with { Surfaces = labels });
    }

    internal static AutoMeshSurfaceResult Transfer(AutoMeshPart candidate, DenseFit measured, CancellationToken token)
    {
        var source = measured.Surface;
        var uv = source.Uvs ?? throw new InvalidOperationException("La carte UV mesurée est absente.");
        var faces = AutoMeshSurfaceIndex.Faces(source).ToArray();
        var search = new AutoMeshSurfaceIndex(faces);
        var chart = Charts(source);
        var tolerance = Math.Clamp(Median(faces.Select(f => Math.Min(Vector3.Distance(f.A, f.B),
            Math.Min(Vector3.Distance(f.B, f.C), Vector3.Distance(f.C, f.A)))).ToArray()) * .37f, .0025f, .010f);
        var scale = new Vector2(measured.Report.Target.Width, measured.Report.Target.Height);
        var anchors = new Anchor?[candidate.Points.Length];
        Parallel.For(0, anchors.Length, new ParallelOptions { CancellationToken = token }, i =>
        {
            anchors[i] = Project(candidate.Points[i], candidate.Normals[i]);
        });

        var paint = new List<uint>();
        var other = new List<uint>();
        var distances = new List<float>();
        var deviations = new List<float>();
        var missing = 0;
        var conflicts = 0;
        var warped = 0;
        double paintedArea = 0;
        for (var i = 0; i < candidate.Indices.Length; i += 3)
        {
            if ((i & 4095) == 0) token.ThrowIfCancellationRequested();
            var ia = candidate.Indices[i]; var ib = candidate.Indices[i + 1]; var ic = candidate.Indices[i + 2];
            var f = new AutoMeshSurfaceIndex.Face(candidate.Points[ia], candidate.Points[ib], candidate.Points[ic]);
            if (anchors[ia] is not { } a || anchors[ib] is not { } b || anchors[ic] is not { } c
                || Project(f.Center, f.Normal) is not { } center)
            {
                missing++;
                Add(other);
                continue;
            }
            if (a.Chart != center.Chart || b.Chart != center.Chart || c.Chart != center.Chart)
            {
                conflicts++;
                Add(other);
                continue;
            }
            var first = center.Triangle * 3;
            var ua = uv[source.Indices[first]];
            var ub = uv[source.Indices[first + 1]];
            var uc = uv[source.Indices[first + 2]];
            var expected = faces[center.Triangle];
            var atlasCross = StudioModel.Cross(a.Uv * scale, b.Uv * scale, c.Uv * scale);
            var reference = StudioModel.Cross(ua * scale, ub * scale, uc * scale);
            var area = Vector3.Cross(f.B - f.A, f.C - f.A).Length();
            var referenceArea = Vector3.Cross(expected.B - expected.A, expected.C - expected.A).Length();
            var ratio = Math.Abs(atlasCross / reference) * (referenceArea / area);
            var atlasError = Vector2.Distance(((a.Uv + b.Uv + c.Uv) / 3) * scale, center.Uv * scale);
            if (!(atlasCross * reference > 0) || !VehicleUvAdaptation.UsableTriangle(a.Uv, b.Uv, c.Uv)
                || ratio is < .35f or > 2.85f || !float.IsFinite(ratio)
                || atlasError > measured.Report.Target.CellSize * .80f)
            {
                warped++;
                Add(other);
                continue;
            }
            Add(paint);
            paintedArea += area / 2;
            distances.Add(center.Distance * 1000);
            deviations.Add(atlasError);
            void Add(List<uint> indices) { indices.Add(ia); indices.Add(ib); indices.Add(ic); }
        }

        var parts = new List<AutoMeshPart>();
        var labels = new Dictionary<string, AutoMeshSurfaceInfo>(StringComparer.Ordinal);
        if (paint.Count > 0)
        {
            var coords = anchors.Select(anchor => anchor?.Uv ?? Vector2.Zero).ToArray();
            Part("Carrosserie · UV transférés", 0, paint, coords, AutoMeshEvidence.TransferredUv,
                "coordonnées interpolées à partir des triangles mesurés, avec contrôle d’îlot et de déformation");
        }
        if (other.Count > 0)
            Part("Complément surfacique · sans UV attribués", 8, other, null, AutoMeshEvidence.ReconstructedSurface,
                "surface reconstruite à partir de la profondeur, sans transfert UV suffisamment établi");
        return new(parts.ToArray(), labels, new(candidate.Indices.Length / 3, paint.Count / 3, missing, conflicts, warped,
            paintedArea, Median(distances.ToArray()), Median(deviations.ToArray())));

        Anchor? Project(Vector3 point, Vector3 normal)
        {
            if (search.Nearest(point, tolerance, normal, minimumNormalDot: .68f) is not { } hit) return null;
            var f = faces[hit.Triangle];
            var ab = f.B - f.A; var ac = f.C - f.A; var p = hit.Point - f.A;
            var d00 = Vector3.Dot(ab, ab); var d11 = Vector3.Dot(ac, ac); var d01 = Vector3.Dot(ab, ac);
            var denominator = d00 * d11 - d01 * d01;
            if (!(denominator > 0)) return null;
            var u = Vector3.Dot(p, ab); var v = Vector3.Dot(p, ac);
            var b = (d11 * u - d01 * v) / denominator;
            var c = (d00 * v - d01 * u) / denominator;
            var i = hit.Triangle * 3;
            var at = (1 - b - c) * uv[source.Indices[i]] + b * uv[source.Indices[i + 1]] + c * uv[source.Indices[i + 2]];
            return new(hit.Triangle, chart[hit.Triangle], at, hit.Distance);
        }

        void Part(string name, int material, List<uint> indices, Vector2[]? coords, AutoMeshEvidence evidence, string proof)
        {
            var remap = new Dictionary<uint, uint>();
            var points = new List<Vector3>();
            var normals = new List<Vector3>();
            var painted = coords == null ? null : new List<Vector2>();
            for (var i = 0; i < indices.Count; i++)
            {
                var previous = indices[i];
                if (!remap.TryGetValue(previous, out var next))
                {
                    remap.Add(previous, next = (uint)points.Count);
                    points.Add(candidate.Points[previous]);
                    normals.Add(candidate.Normals[previous]);
                    if (coords != null) painted!.Add(coords[previous]);
                }
                indices[i] = next;
            }
            parts.Add(new(name, material, points.ToArray(), normals.ToArray(), painted?.ToArray(), indices.ToArray()));
            labels.Add(name, new(evidence, AutoMeshVehiclePart.Unknown,
                coords == null ? AutoMeshMaterialFamily.Unspecified : AutoMeshMaterialFamily.BodyPaint, 0, proof, false, false));
        }
    }

    private static float Median(float[] values)
    {
        if (values.Length == 0) return 0;
        Array.Sort(values);
        return values[values.Length / 2];
    }

    internal static int[] Charts(AutoMeshPart source)
    {
        var count = source.Indices.Length / 3;
        var parent = Enumerable.Range(0, count).ToArray();
        var edges = new Dictionary<(uint, uint), int>();
        for (var i = 0; i < count; i++)
        {
            var a = source.Indices[3 * i]; var b = source.Indices[3 * i + 1]; var c = source.Indices[3 * i + 2];
            Join(a,b,i); Join(b,c,i); Join(c,a,i);
        }
        return parent.Select((_, i) => Root(i)).ToArray();

        int Root(int n)
        {
            while (parent[n] != n) { parent[n] = parent[parent[n]]; n = parent[n]; }
            return n;
        }
        void Join(uint a, uint b, int i)
        {
            var edge = a < b ? (a,b) : (b,a);
            if (!edges.TryAdd(edge, i)) parent[Root(i)] = Root(edges[edge]);
        }
    }
}
