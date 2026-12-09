// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using System.Threading;
using OpenDarkLivery.Candidate.Services;
using SkiaSharp;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class VehicleUvSurfaceMatchTests
{
    private static readonly CancellationToken TestToken = CancellationToken.None;

    [Fact]
    public void RebuildsPlanarSeamAndLeavesUnverifiedPrimitiveWithoutTheNewChannel()
    {
        var a = Vector3.Zero;
        var b = Vector3.UnitX;
        var c = new Vector3(1, 1, 0);
        var d = Vector3.UnitY;
        AutoMeshPart[] reference = [Part("A", a, b, c, [new(.1f, .1f), new(.4f, .1f), new(.4f, .4f)]),
            Part("B", a, c, d, [new(.6f, .6f), new(.9f, .9f), new(.6f, .9f)])];
        var grid = StudioModel.ReadAdaptation(StudioModel.WriteAutoMesh(reference));
        var sourceUvs = new Vector2[] { new(0, 0), new(1, 0), new(0, 1) };
        var candidate = StudioModel.ReadAdaptation(StudioModel.WriteAutoMesh(
            [Part("Source A", a, b, d, sourceUvs), Part("Source B", b, c, d, sourceUvs),
                Part("Non vérifié", a + 2 * b, b + 2 * b, d + 2 * b, sourceUvs)]));

        Assert.Throws<InvalidDataException>(() => VehicleUvReferenceMatch.Apply(candidate, grid, 0, 0, TestToken));
        var result = VehicleUvReferenceMatch.ApplySurface(candidate, grid, 0, 0, TestToken);
        Assert.Equal(2, result.SeamFaces);
        Assert.InRange(result.Coverage.UsableArea, .99999, 1.00001);
        var output = StudioModel.ReadAdaptation(result.Glb);
        var faces = output.GeometryForQualification(result.UvSet, 0, 0).ToArray();
        Assert.Equal(4, faces.Count(t => t.Ua.HasValue));
        Assert.Single(faces, t => t.Ua == null);
        Assert.Equal(5, output.GeometryForQualification(0, 0, 0).Count(t => t.Ua.HasValue));
        Assert.InRange(faces.Sum(VehicleUvSurfaceMatch.Area), 1.49999, 1.50001);
        Assert.Contains(faces, t => t.Ua is { X: < .5f } && t.Ub is { X: < .5f } && t.Uc is { X: < .5f });
        Assert.Contains(faces, t => t.Ua is { X: > .5f } && t.Ub is { X: > .5f } && t.Uc is { X: > .5f });
        using var root = JsonDocument.Parse(result.Glb.AsMemory(20, BinaryPrimitives.ReadInt32LittleEndian(result.Glb.AsSpan(12))));
        Assert.Equal(grid.Sha256, root.RootElement.GetProperty("asset").GetProperty("extras").GetProperty("odlReferenceUv")
            .GetProperty("sha256").GetString());
        var png = LiveryTextures.EncodePng(1, 1, [245, 100, 25, 255]);
        var directory = TestOutput.WorkDirectory("uv-transfer-018-export");
        foreach (var name in new[] { "cover.glb", "cover.obj" })
        {
            foreach (var item in output.Export(name, result.UvSet, null, png))
                File.WriteAllBytes(Path.Combine(directory, item.Key), item.Value);
            var painted = StudioModel.Read(Path.Combine(directory, name));
            var geometry = painted.GeometryForQualification(0, -2, 0).ToArray();
            Assert.Equal(4, geometry.Count(t => painted.Material(t.Material).Image.HasValue));
            Assert.Single(geometry, t => !painted.Material(t.Material).Image.HasValue);
        }
    }

    [Fact]
    public void DistinguishesDistanceNormalAmbiguityAndVisibility()
    {
        var face = new DenseTriangle(Vector3.Zero, Vector3.UnitX, Vector3.UnitY, new(.1f, .1f), new(.4f, .1f), new(.1f, .4f));
        var duplicate = face with { Ua = new(.6f, .6f), Ub = new(.9f, .6f), Uc = new(.6f, .9f) };
        var moved = Vector3.UnitZ * .02f;
        var matcher = new VehicleUvSurfaceMatch([face], [0], SurfaceUvOptions.Default);
        var outcomes = matcher.Transfer([face with { A = face.A + moved, B = face.B + moved, C = face.C + moved },
            face with { C = face.B, B = face.C }, face], TestToken).Faces;
        Assert.Equal(SurfaceUvStatus.Distance, outcomes[0].Status);
        Assert.Equal(SurfaceUvStatus.Normal, outcomes[1].Status);
        Assert.Equal(SurfaceUvStatus.Projected, outcomes[2].Status);
        var ambiguous = new VehicleUvSurfaceMatch([face, duplicate], [0, 1], SurfaceUvOptions.Default);
        Assert.Equal(SurfaceUvStatus.Ambiguous, ambiguous.Transfer([face], TestToken).Faces[0].Status);

        var rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI);
        DenseCamera View(float x) => new(512, 512, 300, 300, 256, 256, rotation,
            Vector3.Transform(new Vector3(-x, -.3f, -2f), rotation));
        var cameras = new[] { View(.2f), View(.65f) };
        var visible = new VehicleUvSurfaceMatch([face], [0], SurfaceUvOptions.Default with { Cameras = cameras });
        Assert.Equal(SurfaceUvStatus.Projected, visible.Transfer([face], TestToken).Faces[0].Status);
        var screen = face with { A = new(-1, -1, .05f), B = new(3, -1, .05f), C = new(-1, 3, .05f) };
        Assert.Equal(SurfaceUvStatus.Occluded, visible.Transfer([face, screen], TestToken).Faces[0].Status);
    }

    [Fact]
    public void SeamAnchorsRequireTwoOppositeFacesAndKeepTheCandidateGeometry()
    {
        var a = Vector3.Zero;
        var b = Vector3.UnitX;
        var left = new DenseTriangle(a, b, Vector3.UnitY, new(.1f, .1f), new(.4f, .1f), new(.1f, .4f));
        var right = new DenseTriangle(b, a, -Vector3.UnitY, new(.6f, .9f), new(.9f, .9f), new(.6f, .6f));
        var candidate = Map(left, point => point + new Vector3(.003f, -.002f, .002f));
        var anchors = new VehicleUvSeamAnchors([left, right], [0, 1], SurfaceUvOptions.Default.DistanceMetres, .00002f);
        var alignment = Assert.IsType<VehicleUvSeamAnchors.Alignment>(anchors.Find(candidate));
        Assert.Equal(a, alignment.Convert(candidate.A));
        Assert.Equal(b, alignment.Convert(candidate.B));
        Assert.NotEqual(a, candidate.A);
        Assert.Null(anchors.Find(Map(candidate, point => point + .02f * Vector3.UnitZ)));
        var nonManifold = new VehicleUvSeamAnchors([left, right, right with { C = -Vector3.UnitY + Vector3.UnitZ }],
            [0, 1, 2], SurfaceUvOptions.Default.DistanceMetres, .00002f);
        Assert.Null(nonManifold.Find(candidate));
    }

    [Fact]
    public void QualifyAuthorizedVehicleStage018()
    {
        var stage = Environment.GetEnvironmentVariable("ODL_UV_TRANSFER_STAGE");
        if (stage == null) return;
        Assert.Contains(stage, new[] { "A", "B", "C", "D" });
        var lab = Environment.GetEnvironmentVariable("ODL_UV_TRANSFER_LAB")!;
        var output = Environment.GetEnvironmentVariable("ODL_UV_TRANSFER_OUTPUT")!;
        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(8));
        var token = limit.Token;
        foreach (var (tag, folder) in new[] { ("gt", "gt-race-car-ff04e5c7"), ("sedan", "executive-sedan-9ebe1895") })
        {
            var input = Path.Combine(lab, "verified", folder);
            var path = Path.Combine(input, "reference-atlas.glb");
            using var metadata = JsonDocument.Parse(File.ReadAllBytes(Path.ChangeExtension(path, ".json")));
            var info = metadata.RootElement;
            var material = info.GetProperty("material").GetInt32();
            var anchor = info.GetProperty("wheels").EnumerateObject().Select(wheel =>
                new Vector3(wheel.Value[0].GetSingle(), wheel.Value[1].GetSingle(), wheel.Value[2].GetSingle()))
                .Aggregate(Vector3.Zero, (sum, point) => sum + point) / 4;
            var original = StudioModel.Read(path);
            var world = original.GeometryForQualification(0, material, 0).ToArray();
            var truth = world.Select(t => Map(t, p => p - anchor)).ToArray();
            var charts = VehicleUvSurfaceMatch.Charts(original, 0, material, truth.Length);
            var cameras = AutoMeshDenseCameras.ReadColmap(Path.Combine(input, "cameras-verite"))
                .ToDictionary(pair => pair.Key, pair => pair.Value with
                {
                    Translation = pair.Value.Translation + Vector3.Transform(anchor, pair.Value.Rotation)
                });
            var kit = Directory.EnumerateDirectories(input, "Mire-*").Single();
            var session = JsonSerializer.Deserialize<DenseSession>(File.ReadAllBytes(Path.Combine(kit, "session.json")))!;
            var fitting = session.Poses.Where(pose => !pose.Holdout && !pose.CloseUp).Select(pose => cameras[pose.Name]).ToArray();
            var destination = Directory.CreateDirectory(Path.Combine(output, stage, tag)).FullName;
            Func<Vector3, Vector3> warp = stage switch
            {
                "B" => p => p + new Vector3(0, .0006f * MathF.Sin(p.Z * 2), 0),
                "C" => p => p + new Vector3(.001f * MathF.Sin(p.Y * 3), .004f * MathF.Cos(p.Z), .0015f * MathF.Sin(p.X * 2)),
                _ => p => p
            };
            if (stage == "D")
            {
                foreach (var variant in new[] { "one", "multi" })
                {
                    var generated = StudioModel.Read(Path.Combine(lab, "results", $"{tag}-{variant}-recalé.glb"));
                    var geometry = generated.GeometryForQualification(0, -2, 0).ToArray();
                    Evaluate(variant, geometry, SurfaceUvOptions.Default, render: true);
                    Evaluate(variant + "-multivue", geometry, SurfaceUvOptions.Default with { Cameras = fitting }, render: false);
                }
            }
            else
            {
                var (geometry, flips) = Retriangulate(truth, charts, warp);
                Assert.True(flips > 0);
                var (score, seams) = Evaluate("surfacique", geometry, SurfaceUvOptions.Default, render: true, flips);
                var minimum = stage == "A" ? .98 : stage == "B" ? .97 : .94;
                Assert.True(score.UsableArea / score.ReferenceArea >= minimum,
                    $"{tag} {stage}: {score.UsableArea / score.ReferenceArea:P3}");
                Assert.InRange(score.InvertedArea / score.ReferenceArea, 0, .000001);
                Assert.InRange(score.P95AtlasPixels!.Value, 0, 2);
                var previous = (stage, tag) switch
                {
                    ("A", "gt") => 1208,
                    ("A", _) => 2510,
                    ("B", "gt") => 1157,
                    ("B", _) => 2345,
                    ("C", "gt") => 760,
                    _ => 1739
                };
                Assert.True(seams.MatchedPairs >= previous, $"{tag} {stage}: {seams.MatchedPairs} raccords contre {previous} en 018.");
            }

            (VehicleUvCoverage Coverage, DenseSeamBenchmark Seams) Evaluate(string name, DenseTriangle[] candidate,
                SurfaceUvOptions options, bool render, int flips = 0)
            {
                var transfer = new VehicleUvSurfaceMatch(truth, charts, options).Transfer(candidate, token);
                var after = transfer.Geometry(candidate).ToArray();
                var coverage = VehicleUvCoverageCheck.Measure(truth, charts, after, new Vector2(1024), options, token, warp);
                var target = new DenseTarget("qualification", tag, new string('A', 64), 1024, 1024, 2);
                var decoration = after.Select(x => x.Triangle).ToArray();
                var seams = AutoMeshDecorationSeams.Compare(target, truth,
                    new Dictionary<string, DenseTriangle[]> { [name] = decoration }, token)[name];
                var legacy = options.Cameras == null ? VehicleUvReferenceMatch.FindExact(candidate, truth, charts, token) : default;
                var (expectedCells, expectedOverlaps) = AutoMeshDenseQualification.SampleAtlas(target, truth, token);
                var (mappedCells, mappedOverlaps) = AutoMeshDenseQualification.SampleAtlas(target, decoration, token);
                var atlasCells = Enumerable.Range(0, expectedCells.Length).Where(i => expectedCells[i].HasValue && !expectedOverlaps[i]).ToArray();
                File.WriteAllBytes(Path.Combine(destination, name + ".json"), JsonSerializer.SerializeToUtf8Bytes(new
                {
                    Stage = stage, Credit = info.GetProperty("credit").GetString(), CandidateTriangles = candidate.Length,
                    PlanarDiagonalFlips = flips,
                    Counts = transfer.Faces.GroupBy(face => face.Status).ToDictionary(group => group.Key, group => group.Count()),
                    AreaByStatus = transfer.Area, transfer.TransferredArea, coverage,
                    UsableFraction = coverage.UsableArea / coverage.ReferenceArea, Seams = seams,
                    AtlasCells = atlasCells.Length, MappedAtlasCells = atlasCells.Count(i => mappedCells[i].HasValue && !mappedOverlaps[i]),
                    ExactMatchFaces = legacy.Matches?.Count, ExactAmbiguities = options.Cameras == null ? (int?)legacy.Ambiguous : null,
                    ConstrainedPanelAlignment = stage == "C" ? CheckLocalAlignment(truth, charts, warp) : null,
                    ReferenceSpanMetres = Values(transfer.ReferenceSpan), CandidateSpanMetres = Values(transfer.CandidateSpan),
                    CentreOffsetMetres = Values(transfer.CentreOffset), options.DistanceMetres, options.MinimumNormalDot,
                    options.MaximumUvResidual, CalibratedViews = options.Cameras?.Count ?? 0
                }, new JsonSerializerOptions { WriteIndented = true }));
                if (render) VehicleUvTransferPlates.Write(destination, name, truth, decoration, cameras, token);
                return (coverage, seams);
            }
        }
    }

    private static float[] Values(Vector3 value) => [value.X, value.Y, value.Z];

    private static object CheckLocalAlignment(DenseTriangle[] reference, int[] charts, Func<Vector3, Vector3> warp)
    {
        var panel = reference.Select((t, i) => (Face: t, Chart: charts[i]))
            .Where(item => item.Chart >= 0 && Math.Abs(VehicleUvSurfaceMatch.Face(item.Face).Normal.Y) > .85f)
            .GroupBy(item => item.Chart).MaxBy(group => group.Sum(item => VehicleUvSurfaceMatch.Area(item.Face)))!
            .Select(item => item.Face).OrderByDescending(VehicleUvSurfaceMatch.Area).Take(100).ToArray();
        var centre = new Vector3(1f / 3);
        var landmarks = panel.Where((_, i) => i % 20 == 0).Select(t => SurfaceUvTransfer.Point(t, centre)).ToArray();
        var shift = landmarks.Select(p => p - warp(p)).Aggregate(Vector3.Zero, (sum, p) => sum + p) / landmarks.Length;
        const float maximum = .006f;
        var accepted = shift.Length() <= maximum
            && landmarks.All(p => Vector3.Distance(warp(p) + shift, p) <= maximum * .5f);
        var before = new List<float>();
        var after = new List<float>();
        for (var i = 0; i < panel.Length; i++)
        {
            if (i % 20 == 0) continue;
            var t = panel[i];
            var p = SurfaceUvTransfer.Point(t, centre);
            var expected = VehicleUvSurfaceMatch.Uv(t, p);
            before.Add(Vector2.Distance(expected, VehicleUvSurfaceMatch.Uv(t, warp(p))) * 1024);
            after.Add(Vector2.Distance(expected, VehicleUvSurfaceMatch.Uv(t, warp(p) + (accepted ? shift : Vector3.Zero))) * 1024);
        }
        return new { Landmarks = landmarks.Length, IndependentSamples = before.Count, Accepted = accepted,
            TranslationMillimetres = Values(shift * 1000), BeforeP95Pixels = P95(before), AfterP95Pixels = P95(after) };

        static float P95(List<float> items)
        {
            items.Sort();
            return items[(int)Math.Ceiling(items.Count * .95) - 1];
        }
    }

    private static (DenseTriangle[] Faces, int Flips) Retriangulate(DenseTriangle[] reference, int[] charts, Func<Vector3, Vector3> warp)
    {
        var output = new List<DenseTriangle>();
        var edges = new Dictionary<(Vector3 Start, Vector3 End), (int Face, Vector3 Opposite)>();
        var used = new HashSet<int>();
        for (var i = 0; i < reference.Length; i++)
        {
            if (charts[i] < 0) continue;
            var t = reference[i];
            Join(t.A, t.B, t.C);
            Join(t.B, t.C, t.A);
            Join(t.C, t.A, t.B);

            void Join(Vector3 a, Vector3 b, Vector3 opposite)
            {
                var key = (a.X, a.Y, a.Z).CompareTo((b.X, b.Y, b.Z)) < 0 ? (a, b) : (b, a);
                if (used.Contains(i) || edges.TryAdd(key, (i, opposite))) return;
                var previous = edges[key];
                if (used.Contains(previous.Face) || opposite == previous.Opposite) return;
                var first = Triangle(opposite, a, previous.Opposite);
                var second = Triangle(previous.Opposite, b, opposite);
                var normal = VehicleUvSurfaceMatch.Face(t).Normal;
                if (Math.Abs(Vector3.Dot(previous.Opposite - a, normal)) > .000002f
                    || Vector3.Dot(normal, VehicleUvSurfaceMatch.Face(first).Normal) < .99999f
                    || Vector3.Dot(normal, VehicleUvSurfaceMatch.Face(second).Normal) < .99999f) return;
                var area = VehicleUvSurfaceMatch.Area(t) + VehicleUvSurfaceMatch.Area(reference[previous.Face]);
                if (Math.Abs(VehicleUvSurfaceMatch.Area(first) + VehicleUvSurfaceMatch.Area(second) - area) > area * .0001) return;
                used.Add(i);
                used.Add(previous.Face);
                output.Add(Map(first, warp));
                output.Add(Map(second, warp));
            }

            DenseTriangle Triangle(Vector3 a, Vector3 b, Vector3 c) => new(a, b, c, null, null, null, t.Material);
        }
        for (var i = 0; i < reference.Length; i++)
        {
            if (used.Contains(i)) continue;
            var t = Map(reference[i] with { Ua = null, Ub = null, Uc = null }, warp);
            if (charts[i] < 0) { output.Add(t); continue; }
            var middle = warp((reference[i].A + reference[i].B + reference[i].C) / 3);
            output.Add(t with { C = middle });
            output.Add(t with { A = t.B, B = t.C, C = middle });
            output.Add(t with { A = t.C, B = t.A, C = middle });
        }
        return (output.ToArray(), used.Count / 2);
    }

    private static DenseTriangle Map(DenseTriangle face, Func<Vector3, Vector3> map) =>
        face with { A = map(face.A), B = map(face.B), C = map(face.C) };

    private static AutoMeshPart Part(string name, Vector3 a, Vector3 b, Vector3 c, Vector2[] uvs) =>
        new(name, 0, [a, b, c], [Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ], uvs, [0, 1, 2]);
}
