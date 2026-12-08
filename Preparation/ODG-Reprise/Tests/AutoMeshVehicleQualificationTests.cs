// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Services;
using SkiaSharp;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class AutoMeshVehicleQualificationTests
{
    private const int ImageWidth = 1100;
    private const int ImageHeight = 760;
    private const int Atlas = 1024;
    private readonly record struct RenderPixel(float Depth, Vector2 Uv, bool CanPaint, byte Neutral, int Material);
    private readonly record struct TexturePixel(int TopLeft, int TopRight, int BottomLeft, int BottomRight, float X, float Y);
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    [Fact]
    public void QualifyLocalTrellisAgainstIndependentVehicleViews()
    {
        var assets = Environment.GetEnvironmentVariable("ODL_DENSE_BENCHMARK_ASSETS");
        var output = Environment.GetEnvironmentVariable("ODL_TRELLIS_QUALIFICATION");
        if (assets == null || output == null) return;
        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(12));
        var token = limit.Token;
        foreach (var (tag, vehicle) in new[] { ("gt", "gt-race-car"), ("sedan", "executive-sedan") })
        {
            var root = Directory.EnumerateDirectories(assets, vehicle + "-*").Single();
            var folder = Directory.CreateDirectory(Path.Combine(output, tag)).FullName;
            var source = Path.Combine(root, "reference-atlas.glb");
            using var metadata = JsonDocument.Parse(File.ReadAllBytes(Path.ChangeExtension(source, ".json")));
            var meta = metadata.RootElement;
            var origin = new[] { "Wheel_FL", "Wheel_FR", "Wheel_RL", "Wheel_RR" }.Select(key =>
            {
                var p = meta.GetProperty("wheels").GetProperty(key);
                return new Vector3(p[0].GetSingle(), p[1].GetSingle(), p[2].GetSingle());
            }).Aggregate(Vector3.Zero, (sum, p) => sum + p) / 4;
            var material = meta.GetProperty("material").GetInt32();
            var target = new DenseTarget("qualification", vehicle, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(source))), Atlas, Atlas, 4);
            var kit = Directory.EnumerateDirectories(root, "Mire-*").Single();
            var session = JsonSerializer.Deserialize<DenseSession>(File.ReadAllBytes(Path.Combine(kit, "session.json")))!;
            var captures = session.Poses.Select(pose => AutoMeshDensePattern.Read(
                AutoMeshDenseSession.PoseDirectory(kit, pose.Name), target, pose.Holdout, token)).ToArray();
            var cameras = AutoMeshDenseCameras.ReadColmap(Path.Combine(root, "cameras-verite"));
            var measured = AutoMeshDense.Reconstruct(target, captures, cameras, session.Marks, session.Wheelbase,
                session.ScaleSource, "Caméras de la recette 016", null, token);
            var normalized = measured with { Frame = new(origin, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, 1) };
            var original = StudioModel.Read(source).GeometryForQualification(0, material, 0)
                .Select(t => t with { A = t.A - origin, B = t.B - origin, C = t.C - origin }).ToArray();
            var sm016 = StudioModel.ReadAdaptation(File.ReadAllBytes(Path.Combine(root, "pare-brise-016", "reconstruction-016.glb")));
            var tiles = new Dictionary<string, DenseTriangle[]>
            {
                ["Référence"] = original, ["AutoMesh 016"] = sm016.GeometryForQualification(0, 0, 0).ToArray()
            };
            var transfer = new Dictionary<string, object>();
            foreach (var variant in new[] { "one", "multi" })
            {
                var path = Path.Combine(output, $"{tag}-{variant}-recalé.glb");
                if (!File.Exists(path)) continue;
                var model = StudioModel.Read(path);
                var triangles = model.GeometryForQualification(0, 0, 0).ToArray();
                Assert.NotEmpty(triangles);
                tiles.Add(variant == "one" ? "TRELLIS · 1 vue" : "TRELLIS · 3 vues", triangles);
                var mesh = AsPart(triangles);
                string exactMatch;
                try
                {
                    var exact = VehicleUvReferenceMatch.Apply(model, sm016, 0, 0, token);
                    exactMatch = $"{exact.MatchedSourceFaces}/{exact.ReferenceFaces}";
                }
                catch (InvalidDataException error) { exactMatch = error.Message; }
                var adapted = AutoMeshSurfaceTransfer.Transfer(mesh, normalized, token);
                transfer.Add(variant, new { Exact = exactMatch, Projection = adapted.Transfer });
                if (adapted.Transfer.TransferredTriangles > 0)
                    File.WriteAllBytes(Path.Combine(folder, $"candidat-{variant}-uv-projetes.glb"),
                        StudioModel.WriteAutoMesh(adapted.Parts, meta.GetProperty("credit").GetString(),
                            adapted.Provenance, compact: true));
                if (variant != "one") continue;
                var composed = AutoMeshFusion.Fuse(normalized, new(mesh, .025f,
                    captures.Where(c => !c.Holdout).Select(c => c.Name).ToArray()), captures, cameras, token);
                var parts = composed.Parts;
                var evidence = composed.Report.Surfaces.ToDictionary(pair => pair.Key, pair => pair.Value);
                var pane = AutoMeshWindscreen.Build(normalized, captures, cameras,
                    parts.Where(part => part.Uvs != null).ToArray(), null, .025f, token);
                if (pane.Accepted && pane.Candidate is { } windscreen)
                    (parts, evidence, _) = AutoMeshWindscreen.Assemble(parts, evidence, windscreen, .025f, token);
                foreach (var name in evidence.Keys.ToArray())
                    if (evidence[name] is { Evidence: AutoMeshEvidence.ApproximateEnvelope } estimate)
                        evidence[name] = estimate with { Evidence = AutoMeshEvidence.EstimatedAi,
                            Indicator = "Volume TRELLIS soumis aux observations calibrées" };
                var assembled = StudioModel.WriteAutoMesh(parts, meta.GetProperty("credit").GetString(), evidence, compact: true);
                var hybrid = StudioModel.ReadAdaptation(assembled).GeometryForQualification(0, 0, 0).ToArray();
                var unmodified = StudioModel.ReadAdaptation(StudioModel.WriteAutoMesh([measured.Surface], compact: true))
                    .GeometryForQualification(0, 0, 0).ToHashSet();
                Assert.True(unmodified.SetEquals(hybrid.Where(t => t.Ua.HasValue)));
                File.WriteAllBytes(Path.Combine(folder, "candidat-hybride-017.glb"), assembled);
                tiles.Add("Hybride expérimental", hybrid);
            }
            Assert.True(tiles.Count > 2, vehicle);
            var referenceIndex = new AutoMeshSurfaceIndex(original.Select(Face));
            var measurements = tiles.Skip(1).ToDictionary(pair => pair.Key, pair =>
            {
                var triangles = pair.Value;
                var index = new AutoMeshSurfaceIndex(triangles.Select(Face));
                var vertices = triangles.SelectMany(t => new[] { t.A, t.B, t.C }).ToArray();
                var span = vertices.Aggregate(Vector3.Max) - vertices.Aggregate(Vector3.Min);
                return new
                {
                    Triangles = triangles.Length, DimensionsMetres = new[] { span.X, span.Y, span.Z },
                    ReferenceToMesh = AreaDistances(original.Select(Face), index, token),
                    MeshToReference = AreaDistances(triangles.Select(Face), referenceIndex, token),
                    Continuity = AutoMeshFusion.Continuity([AsPart(triangles)]),
                    Views = AutoMeshDenseQualification.Compare(pair.Key, triangles, normalized,
                        captures.Where(capture => capture.Holdout).ToArray(), cameras, token)
                };
            });
            Write(Path.Combine(folder, "qualification-ia.json"), new { Measurements = measurements, UvMatch = transfer });
            (string Name, int Azimuth, int Elevation)[] angles =
            [
                ("avant",0,2), ("arriere",180,2), ("gauche",90,2), ("droite",270,2),
                ("dessus",0,89), ("trois-quarts-avant",38,18), ("trois-quarts-arriere",218,18),
                ("detail-avant",38,23), ("detail-arriere",218,23)
            ];
            foreach (var (name, azimuth, elevation) in angles)
            {
                const int width = 576, height = 416;
                var close = name.StartsWith("detail", StringComparison.Ordinal);
                var camera = Camera(azimuth, elevation, close ? origin + Vector3.UnitZ * (azimuth < 90 ? .8f : -.8f) : origin,
                    close ? 3f : 7.5f) with { Width = width, Height = height, Fx = 485, Fy = 485, Cx = width / 2, Cy = height / 2 };
                using var sheet = new SKBitmap(tiles.Count * width, height + 32);
                using var canvas = new SKCanvas(sheet);
                using var label = new SKPaint { Color = SKColors.White, IsAntialias = true };
                using var font = new SKFont(SKTypeface.Default, 16);
                canvas.Clear(new SKColor(20, 23, 31));
                var column = 0;
                foreach (var (method, triangles) in tiles)
                {
                    using var frame = FormView(triangles, camera, origin, mask: false, token, neutral: true);
                    canvas.DrawBitmap(frame, column * width, 0);
                    canvas.DrawText(method, column * width + 10, height + 22, SKTextAlign.Left, font, label);
                    column++;
                }
                File.WriteAllBytes(Path.Combine(folder, name + ".png"), StudioMediaRenderer.Encode(sheet, false));
            }
        }

        static AutoMeshSurfaceIndex.Face Face(DenseTriangle t) => new(t.A, t.B, t.C);
        static AutoMeshPart AsPart(DenseTriangle[] triangles)
        {
            var points = new List<Vector3>();
            var normals = new List<Vector3>();
            var indices = new List<uint>();
            var map = new Dictionary<Vector3, uint>();
            foreach (var t in triangles)
            {
                var normal = Vector3.Cross(t.B - t.A, t.C - t.A);
                foreach (var p in new[] { t.A, t.B, t.C })
                {
                    if (!map.TryGetValue(p, out var index))
                    {
                        index = (uint)points.Count;
                        map.Add(p, index);
                        points.Add(p);
                        normals.Add(Vector3.Zero);
                    }
                    normals[(int)index] += normal;
                    indices.Add(index);
                }
            }
            return new("Qualification", 8, points.ToArray(), normals.Select(n => n.LengthSquared() > 0
                ? Vector3.Normalize(n) : Vector3.UnitY).ToArray(), null, indices.ToArray());
        }
    }

    [Fact]
    public void MeasureDecorationSeamsOnSaved010Benchmark()
    {
        var root = Environment.GetEnvironmentVariable("ODL_SEAM_BENCHMARK");
        if (root == null) return;
        var count = 0;
        foreach (var vehicle in Directory.EnumerateDirectories(root))
        {
            var input = Path.Combine(vehicle, "cameras-connues", "adaptatif-007");
            if (!File.Exists(Path.Combine(input, "reconstruction-010.glb"))) continue;
            using var metadata = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(vehicle, "reference-atlas.json")));
            var material = metadata.RootElement.GetProperty("material").GetInt32();
            var target = new DenseTarget("qualification", "raccords", new string('A', 64), Atlas, Atlas, 4);
            var reference = StudioModel.Read(Path.Combine(vehicle, "reference-atlas.glb")).GeometryForQualification(0, material, 0).ToArray();
            var models = new Dictionary<string, DenseTriangle[]>
            {
                ["007"] = Read("reconstruction-007-brute.glb"),
                ["009"] = Read(Path.Combine("panneaux-009", "reconstruction-009.glb")),
                ["010"] = Read("reconstruction-010.glb")
            };
            var result = AutoMeshDecorationSeams.Compare(target, reference, models, CancellationToken.None);
            Assert.True(result["010"].ReferencePairs > 0);
            Assert.True(result["010"].MatchedPairs > 0);
            Assert.Equal(result["009"], result["010"]);
            Write(Path.Combine(input, "raccords-decorations-010.json"), result);
            count++;

            DenseTriangle[] Read(string path)
            {
                var model = StudioModel.Read(Path.Combine(input, path));
                return model.GeometryForQualification(0, model.QualificationPaintMaterial(0), 0).ToArray();
            }
        }
        Assert.Equal(3, count);
    }

    [Theory]
    [InlineData("executive-sedan")]
    [InlineData("boxy-off-roader")]
    [InlineData("gt-race-car")]
    public async Task ReconstructIndependentVehicleFromRenderedCalibrationOnly(string name)
    {
        var assets = Environment.GetEnvironmentVariable("ODL_DENSE_BENCHMARK_ASSETS");
        var output = Environment.GetEnvironmentVariable("ODL_DENSE_BENCHMARK_OUTPUT");
        if (assets == null || output == null) return;
        if (Environment.GetEnvironmentVariable("ODL_DENSE_BENCHMARK_VEHICLE") is { } vehicle && vehicle != name) return;
        var stereo = Environment.GetEnvironmentVariable("ODL_DENSE_BENCHMARK_STEREO");
        var surfaceExe = Environment.GetEnvironmentVariable("ODL_SURFACE_BENCHMARK_COLMAP");
        var reuse = Environment.GetEnvironmentVariable("ODL_DENSE_BENCHMARK_KNOWN_DEPTH");
        var advanced = Environment.GetEnvironmentVariable("ODL_DENSE_BENCHMARK_ADVANCED") == "1" || stereo != null || reuse != null;
        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(24));
        var token = limit.Token;
        var root = Directory.CreateDirectory(Path.Combine(output, name + "-" + Guid.NewGuid().ToString("N")[..8])).FullName;
        var savedAssets = Directory.EnumerateDirectories(assets, name + "-*")
            .FirstOrDefault(path => File.Exists(Path.Combine(path, "reference-atlas.glb")));
        var original = savedAssets == null ? Path.Combine(assets, name + ".glb") : Path.Combine(savedAssets, "original.glb");
        var source = savedAssets == null ? Path.Combine(assets, name + "-reference.glb") : Path.Combine(savedAssets, "reference-atlas.glb");
        if (name == "gt-race-car" && !File.Exists(source)) return;
        using var metadata = JsonDocument.Parse(File.ReadAllBytes(Path.ChangeExtension(source, ".json")));
        var meta = metadata.RootElement;
        var material = meta.GetProperty("material").GetInt32();
        File.Copy(original, Path.Combine(root, "original.glb"));
        File.Copy(source, Path.Combine(root, "reference-atlas.glb"));
        File.Copy(Path.ChangeExtension(source, ".json"), Path.Combine(root, "reference-atlas.json"));
        var target = new DenseTarget("qualification", name, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(source))), Atlas, Atlas, 4);
        var kit = AutoMeshDensePattern.Export(root, target, token);
        var frames = AutoMeshDensePattern.Frames(target).ToDictionary(frame => frame,
            frame => File.ReadAllBytes(Path.Combine(kit, frame, "customskin.tga")));
        var sourceModel = StudioModel.Read(source);
        var geometry = sourceModel.GeometryForQualification(0, material, 0).ToArray();
        var colors = sourceModel.Materials.Select(value => value.Color).ToArray();
        var wheels = new Dictionary<DenseWheel, Vector3>
        {
            [DenseWheel.FrontLeft] = Wheel("Wheel_FL"), [DenseWheel.FrontRight] = Wheel("Wheel_FR"),
            [DenseWheel.RearLeft] = Wheel("Wheel_RL"), [DenseWheel.RearRight] = Wheel("Wheel_RR")
        };
        var rear = (wheels[DenseWheel.RearLeft] + wheels[DenseWheel.RearRight]) / 2;
        var front = (wheels[DenseWheel.FrontLeft] + wheels[DenseWheel.FrontRight]) / 2;
        var origin = (front + rear) / 2;
        var wheelbase = Vector3.Distance(front, rear);
        var definitions = Poses().ToArray();
        var truth = definitions.ToDictionary(p => p.Name, p => Camera(p.Azimuth, p.Elevation), StringComparer.OrdinalIgnoreCase);
        var captures = new DenseCapture[definitions.Length];
        Parallel.For(0, definitions.Length, new ParallelOptions { CancellationToken = token, MaxDegreeOfParallelism = 4 }, i =>
        {
            var pose = definitions[i];
            var directory = Directory.CreateDirectory(AutoMeshDenseSession.PoseDirectory(kit, pose.Name)).FullName;
            Render(geometry, truth[pose.Name], frames, directory, colors, stereo != null || reuse != null, token);
            captures[i] = AutoMeshDensePattern.Read(directory, target, pose.Holdout, token);
        });

        var marks = definitions.Where(p => !p.Holdout).SelectMany(p =>
        {
            var camera = truth[p.Name];
            return wheels.Where(w => Math.Abs(camera.Center.X) > .25f && Math.Sign(w.Value.X) == Math.Sign(camera.Center.X))
                .Select(w => (w.Key, Point: camera.Project(w.Value)!.Value))
                .Select(w => new DenseWheelMark(p.Name, w.Key, w.Point.X, w.Point.Y)).ToArray();
        }).ToArray();
        const string scaleSource = "Centres des roues du GLB indépendant · positions auteur";
        Write(Path.Combine(kit, "session.json"), new DenseSession(definitions.Select(p => new DensePose(p.Name, p.Holdout)).ToArray(),
            marks, wheelbase, scaleSource));
        var calibration = Directory.CreateDirectory(Path.Combine(root, "cameras-verite")).FullName;
        WriteCameras(calibration, truth);
        truth = AutoMeshDenseCameras.ReadColmap(calibration);
        var alignedGeometry = geometry.Select(t => t with { A = t.A - origin, B = t.B - origin, C = t.C - origin }).ToArray();
        var (atlas, ambiguous) = AutoMeshDenseQualification.SampleAtlas(target, alignedGeometry, token);
        var exact = AutoMeshDense.Reconstruct(target, captures, truth, marks, wheelbase, scaleSource, "Caméras de rendu connues", null, token);
        var exactErrors = Record("cameras-connues", exact);
        Assert.True(exact.Report.AcceptedPoints > 3000);
        Assert.True(exact.Report.Triangles > 2500);
        Assert.InRange(exactErrors.MedianMillimetres, 0, 12);
        Assert.InRange(exactErrors.PaintedIoU, .50, 1);
        Assert.Equal(definitions.Count(p => p.Holdout), exact.Report.Views.Count(v => v.Holdout && v.RmsPixels != null));
        var hybridBenchmark = Environment.GetEnvironmentVariable("ODL_HYBRID_BENCHMARK") == "1";
        var windscreenBenchmark = hybridBenchmark || Environment.GetEnvironmentVariable("ODL_WINDSCREEN_BENCHMARK") == "1";
        var cleanupBenchmark = windscreenBenchmark || Environment.GetEnvironmentVariable("ODL_CLEANUP_BENCHMARK") == "1";
        if (cleanupBenchmark || Environment.GetEnvironmentVariable("ODL_PARAMETRIC_BENCHMARK") == "1")
        {
            var destination = Directory.CreateDirectory(Path.Combine(root, hybridBenchmark ? "composants-017" : windscreenBenchmark ? "pare-brise-016"
                : cleanupBenchmark ? "maillage-015" : "forme-014")).FullName;
            var normalized = exact with { Frame = new(origin, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, 1) };
            var assessment = new AutoMeshLossQualification(alignedGeometry, target,
                truth.Values.Select(camera => normalized.Frame.Convert(camera.Center)).ToArray(),
                Enumerable.Range(0, 8).Select(a => normalized.Frame.Convert(Camera(45 * a, 34).Center)).ToArray(), token);
            RecordRasterWire(destination, exact, out var wire, onlyContours: true);
            using var visibility = AutoMeshMeasuredVisibility.Raster(exact, captures, truth, token);
            var panels = AutoMeshWirePanels.Fit(wire, exact, token, alignSeams: true, refinePanels: true, visibility: visibility);
            var hull = AutoMeshPerspectiveHull.Reconstruct(exact, captures, truth, .025f, token);
            var fusion = AutoMeshFusion.Fuse(exact, hull, captures, truth, token);
            var baseline = AutoMeshPanelsAndSurfaces.Combine(exact, panels, fusion, captures, truth, token);
            var triangles009 = StudioModel.ReadAdaptation(AutoMeshWirePanels.Assemble(exact, panels))
                .GeometryForQualification(0, 0, 0).ToArray();
            var triangles010 = StudioModel.ReadAdaptation(StudioModel.WriteAutoMesh(baseline.Parts, provenance: baseline.Evidence))
                .GeometryForQualification(0, 0, 0).ToArray();
            RecordFormComparison(destination, exact, normalized, captures, truth, assessment, triangles009,
                triangles010, baseline.Parts, baseline.Evidence, wire, fusion);
            return;
        }
        if (Environment.GetEnvironmentVariable("ODL_DENSE_BENCHMARK_HULL") == "1")
        {
            var elapsed = System.Diagnostics.Stopwatch.StartNew();
            var hull = AutoMeshPerspectiveHull.Reconstruct(exact, captures, truth, .025f, token);
            var hullMilliseconds = elapsed.Elapsed.TotalMilliseconds;
            Assert.Null(hull.Surface.Uvs);
            Assert.Equal(definitions.Count(p => !p.Holdout), hull.FittingViews.Length);
            Assert.DoesNotContain(hull.FittingViews, name => name.StartsWith("controle", StringComparison.Ordinal));
            var folder = Path.Combine(root, "cameras-connues");
            var hullPath = Path.Combine(folder, "enveloppe-approximative.glb");
            File.WriteAllBytes(hullPath, StudioModel.WriteAutoMesh([hull.Surface],
                $"{meta.GetProperty("credit").GetString()}. Enveloppe approximative calculée par AutoMesh depuis les silhouettes."));
            var pose = StudioModel.Read(hullPath).GeometryForQualification(0, 0, 0).ToArray();
            var evaluation = exact with { Frame = new(origin, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, 1) };
            var measurements = AutoMeshDenseQualification.Compare("Enveloppe approximée", pose, evaluation, captures, truth, token);
            var control = measurements.Where(m => m.Independent).ToArray();
            Assert.Equal(4, control.Length);
            Assert.InRange(control.Average(m => m.SilhouetteIoU!.Value), .8, 1);
            Write(Path.Combine(folder, "enveloppe-approximative.json"), new
            {
                hull.VoxelMetres, hull.FittingViews, Triangles = hull.Surface.Indices.Length / 3, Views = measurements
            });
            elapsed.Restart();
            var fusion = AutoMeshFusion.Fuse(exact, hull, captures, truth, token);
            var fusionMilliseconds = elapsed.Elapsed.TotalMilliseconds;
            var rawMesh = Path.Combine(folder, "vehicule-fusionne.glb");
            File.WriteAllBytes(rawMesh, StudioModel.WriteAutoMesh(fusion.Parts,
                $"{meta.GetProperty("credit").GetString()}. AutoMesh-004 depuis des captures et silhouettes, UV xatlas et livrée de qualification.",
                fusion.Report.Surfaces));
            var model = StudioModel.Read(rawMesh);
            var fused = model.GeometryForQualification(0, 0, 0).ToArray();
            var measured = StudioModel.Read(Path.Combine(folder, "reconstruction.glb")).GeometryForQualification(0, 0, 0).ToArray();
            Assert.Equal(measured.GroupBy(t => t).ToDictionary(g => g.Key, g => g.Count()),
                fused.Where(t => t.Ua.HasValue).GroupBy(t => t).ToDictionary(g => g.Key, g => g.Count()),
                new GeometryMultisetComparer());
            Assert.True(fusion.Report.ReconstructedTriangles > 0);
            Assert.True(fusion.Report.ApproximationTriangles > 0);
            Assert.Equal(0, fusion.Report.FusedContinuity.NonManifoldEdges);
            Assert.All(fusion.Parts, p => Assert.Equal(fusion.Report.Surfaces[p.Name].VerifiedUv, p.Uvs != null));
            var after = AutoMeshDenseQualification.Compare("AutoMesh-004", fused, evaluation, captures, truth, token);
            var before = AutoMeshDenseQualification.Compare("AutoMesh-003", measured, evaluation, captures, truth, token);
            Assert.True(after.Where(m => m.Independent).Average(m => m.SilhouetteIoU!.Value)
                > before.Where(m => m.Independent).Average(m => m.SilhouetteIoU!.Value));
            Assert.Equal(before.Select(m => m.UvCellsOnMesh), after.Select(m => m.UvCellsOnMesh));
            var actual = alignedGeometry.Select(t => new AutoMeshSurfaceIndex.Face(t.A, t.B, t.C)).ToArray();
            var truthSurface = new AutoMeshSurfaceIndex(actual);
            var beforeSurface = new AutoMeshSurfaceIndex(measured.Select(t => new AutoMeshSurfaceIndex.Face(t.A,t.B,t.C)).ToArray());
            var afterSurface = new AutoMeshSurfaceIndex(fused.Select(t => new AutoMeshSurfaceIndex.Face(t.A,t.B,t.C)).ToArray());
            Write(Path.Combine(folder, "fusion.json"), new
            {
                fusion.Report, HullMilliseconds = hullMilliseconds, FusionMilliseconds = fusionMilliseconds,
                Before = before, After = after, UVTrianglesUnchanged = measured.Length,
                ReferenceTo003 = AreaDistances(actual, beforeSurface, token),
                ReferenceTo004 = AreaDistances(actual, afterSurface, token),
                GeometryToReference = fusion.Parts.GroupBy(p => fusion.Report.Surfaces[p.Name].Evidence.ToString())
                    .ToDictionary(g => g.Key, g => AreaDistances(g.SelectMany(AutoMeshSurfaceIndex.Faces), truthSurface, token))
            });
            var texturedPath = Path.Combine(folder, "reconstruction-fusion.odl");
            var texturedGlb = Path.ChangeExtension(texturedPath, ".glb");
            var texture = DrawLivery();
            File.WriteAllBytes(texturedGlb, model.Export(Path.GetFileName(texturedGlb), 0, 0, texture)[Path.GetFileName(texturedGlb)]);
            var textured = StudioModel.Read(texturedGlb);
            var exported = File.ReadAllBytes(texturedGlb);
            var jsonLength = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(exported.AsSpan(12));
            using (var gltf = JsonDocument.Parse(exported.AsMemory(20, jsonLength)))
            foreach (var primitive in gltf.RootElement.GetProperty("meshes").EnumerateArray()
                .SelectMany(mesh => mesh.GetProperty("primitives").EnumerateArray()))
            {
                var evidence = primitive.GetProperty("extras");
                var verified = evidence.GetProperty("odlVerifiedUv").GetBoolean();
                Assert.Equal(verified, primitive.GetProperty("attributes").TryGetProperty("TEXCOORD_0", out _));
                Assert.Equal(verified, evidence.TryGetProperty("odlObservedUvSet", out _));
            }
            var paintIndex = Assert.Single(Enumerable.Range(0, textured.Materials.Count),
                index => textured.Material(index).Image.HasValue && textured.Mesh(0, index).HasActiveUvs);
            var preview = textured.Mesh(0, paintIndex);
            var project = MainWindow.BuildStudioModelDocument(preview, new LiveryModel(Path.GetFileName(texturedGlb), preview.Sha256,
                true, 0, paintIndex, UseSourceTexture: true, DenseReconstruction: true, FusedReconstruction: true), Atlas, Atlas);
            project.Title = $"{meta.GetProperty("name").GetString()} · AutoMesh-004";
            project.PortableModel = textured.Package();
            using (var stream = File.Create(texturedPath)) OdlArchive.Write(stream, OdlGraphMapper.Capture(project));
            using var saved = File.OpenRead(texturedPath);
            var reopened = OdlArchive.Read(saved).Document;
            Assert.True(reopened.Livery?.Model?.FusedReconstruction);
            Assert.Equal(fused.Length, StudioModel.ReadBundle(reopened.PortableModel!).GeometryForQualification(0, paintIndex, 0).Count());
            var beforeMesh = StudioModel.Read(Path.Combine(folder, "reconstruction-texturee.glb"));
            var beforeIndex = Enumerable.Range(0, beforeMesh.Materials.Count).Single(i => beforeMesh.Material(i).Image.HasValue);
            CaptureReview(beforeMesh.Mesh(0, beforeIndex), folder, "003");
            CaptureReview(preview, folder, "004");
            if (advanced)
            {
                var (result, mesh005) = await RecordAdvanced(folder, exact, hull, cameras: truth, before, after, actual);
                Assert.Equal(0, result.Report.FusedContinuity.NonManifoldEdges);
                Assert.All(result.Parts, p => Assert.Equal(result.Report.Surfaces[p.Name].VerifiedUv, p.Uvs != null));
                CaptureReview(mesh005, folder, "005");
            }

        }

        void CaptureReview(LiveryObjMesh mesh, string folder, string version)
        {
            foreach (var (angle, suffix) in new[] { (-2.45f, "avant"), (.6f, "arriere") })
            {
                var frame = LiveryPreviewRenderer.Render(mesh, null, 0, 0, [],
                    new(angle, -.24f, 2.15f, Vector2.Zero), LiveryPreviewMode.Paint, 1000, 650, token,
                    scene: new ShowroomScene(Exposure: .45f, Floor: false), capture: true, opaque: true, filteredTextures: true);
                using var bitmap = new SKBitmap(1000, 650, SKColorType.Bgra8888, SKAlphaType.Unpremul);
                for (var y = 0; y < frame.Height; y++)
                    System.Runtime.InteropServices.Marshal.Copy(frame.Pixels, y * frame.Width, bitmap.GetPixels() + y * bitmap.RowBytes, frame.Width);
                bitmap.NotifyPixelsChanged();
                File.WriteAllBytes(Path.Combine(folder, $"studio-{version}-{suffix}.png"), StudioMediaRenderer.Encode(bitmap, false));
            }
        }

        var estimateExe = Environment.GetEnvironmentVariable("ODL_DENSE_BENCHMARK_COLMAP");
        var recoveredEstimate = reuse != null ? Directory.EnumerateDirectories(reuse, name + "-*")
            .Select(dir => Path.Combine(dir, "estimation-colmap")).FirstOrDefault(dir =>
                Directory.Exists(Path.Combine(dir, "controle-colmap-txt"))) : null;
        if ((estimateExe != null || recoveredEstimate != null)
            && (Environment.GetEnvironmentVariable("ODL_DENSE_BENCHMARK_ESTIMATED_VEHICLE") is not { } only || only == name))
        {
            Dictionary<string, DenseCamera> calibrated;
            if (recoveredEstimate != null)
            {
                calibrated = Directory.EnumerateDirectories(recoveredEstimate, "colmap-*")
                    .Select(AutoMeshDenseCameras.ReadColmap).MaxBy(c => c.Count)!;
                var localized = AutoMeshDenseCameras.ReadColmap(Path.Combine(recoveredEstimate, "controle-colmap-txt"));
                foreach (var independent in captures.Where(c => c.Holdout))
                    if (localized.TryGetValue(independent.Name, out var camera)) calibrated.Add(independent.Name, camera);
                File.WriteAllText(Path.Combine(root, "calibration-estimee-source.txt"), recoveredEstimate);
            }
            else
            {
                var colmap = Directory.CreateDirectory(Path.Combine(root, "estimation-colmap")).FullName;
                calibrated = await AutoMeshDenseCameras.Estimate(estimateExe!, colmap, captures, false, true, null, token);
            }
            var estimated = AutoMeshDense.Reconstruct(target, captures, calibrated, marks, wheelbase, scaleSource, "COLMAP SIFT CPU", null, token);
            var estimatedErrors = Record("cameras-estimees", estimated);
            var cameraChecks = calibrated.Select(pair =>
            {
                var mapped = estimated.Frame.Convert(pair.Value.Center);
                var reference = truth[pair.Key].Center - origin;
                return new { View = pair.Key, CenterErrorMetres = Vector3.Distance(mapped, reference),
                    FocalErrorPixels = pair.Value.Fx - truth[pair.Key].Fx };
            }).ToArray();
            Write(Path.Combine(root, "erreurs-cameras-estimees.json"), cameraChecks);
            Assert.True(estimated.Report.AcceptedPoints > 2500);
            Assert.InRange(estimatedErrors.MedianMillimetres, 0, 20);
            Assert.InRange(estimatedErrors.PaintedIoU, .50, 1);
            Assert.Contains(estimated.Report.Views, v => v.Holdout && v.RmsPixels != null);
            if (advanced)
            {
                var estimatedHull = AutoMeshPerspectiveHull.Reconstruct(estimated, captures, calibrated, .025f, token);
                var folder = Path.Combine(root, "cameras-estimees");
                var measuredMesh = StudioModel.Read(Path.Combine(folder, "reconstruction.glb")).GeometryForQualification(0, 0, 0).ToArray();
                var baseline = AutoMeshFusion.Fuse(estimated, estimatedHull, captures, calibrated, token);
                var baselinePath = Path.Combine(folder, "automesh-004.glb");
                File.WriteAllBytes(baselinePath, StudioModel.WriteAutoMesh(baseline.Parts, provenance: baseline.Report.Surfaces));
                var oldGeometry = StudioModel.Read(baselinePath).GeometryForQualification(0, 0, 0).ToArray();
                var evaluation = estimated with { Frame = new(origin, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, 1) };
                await RecordAdvanced(folder, estimated, estimatedHull, calibrated,
                    AutoMeshDenseQualification.Compare("AutoMesh-003", measuredMesh, evaluation, captures, truth, token),
                    AutoMeshDenseQualification.Compare("AutoMesh-004", oldGeometry, evaluation, captures, truth, token),
                    alignedGeometry.Select(t => new AutoMeshSurfaceIndex.Face(t.A, t.B, t.C)).ToArray());
            }
        }

        async Task<(AutoMeshFusionResult Result, LiveryObjMesh Mesh)> RecordAdvanced(string folder, DenseFit fit,
            AutoMeshHullResult hull, IReadOnlyDictionary<string, DenseCamera> cameras, DenseBenchmark[] old, DenseBenchmark[] baseline,
            AutoMeshSurfaceIndex.Face[] actual)
        {
            var elapsed = System.Diagnostics.Stopwatch.StartNew();
            var existing = reuse == null ? null : Directory.EnumerateDirectories(reuse, name + "-*")
                .Select(dir => Path.Combine(dir, Path.GetFileName(folder), "stereo-colmap", "stereo", "depth_maps"))
                .FirstOrDefault(dir => Directory.Exists(dir) && Directory.EnumerateFiles(dir, "*.geometric.bin").Count() > 1);
            var depthFolder = existing ?? (stereo != null
                ? await AutoMeshColmapStereo.Compute(stereo, Path.Combine(folder, "stereo-colmap"), fit, hull.Surface, captures,
                    cameras, null, token) : null);
            var stereoMs = elapsed.Elapsed.TotalMilliseconds;
            elapsed.Restart();
            var depth = AutoMeshDepthFusion.Fuse(depthFolder, fit, hull, captures, cameras, token);
            var result = AutoMeshFusion.Fuse(fit, hull, captures, cameras, token, depth);
            var fusionMs = elapsed.Elapsed.TotalMilliseconds;
            var path = Path.Combine(folder, "automesh-005.glb");
            File.WriteAllBytes(path, StudioModel.WriteAutoMesh(result.Parts,
                $"{meta.GetProperty("credit").GetString()}. AutoMesh-005, UV xatlas et livrée de qualification.", result.Report.Surfaces));
            var model = StudioModel.Read(path);
            var current = model.GeometryForQualification(0, 0, 0).ToArray();
            var measured = StudioModel.Read(Path.Combine(folder, "reconstruction.glb")).GeometryForQualification(0, 0, 0).ToArray();
            Assert.Equal(measured.GroupBy(t => t).ToDictionary(g => g.Key, g => g.Count()),
                current.Where(t => t.Ua.HasValue).GroupBy(t => t).ToDictionary(g => g.Key, g => g.Count()), new GeometryMultisetComparer());
            var comparison = AutoMeshDenseQualification.Compare("AutoMesh-005", current,
                fit with { Frame = new(origin, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, 1) }, captures, truth, token);
            var index = new AutoMeshSurfaceIndex(current.Select(t => new AutoMeshSurfaceIndex.Face(t.A, t.B, t.C)).ToArray());
            var truthSurface = new AutoMeshSurfaceIndex(actual);
            var previousPath = Path.Combine(folder, Path.GetFileName(folder) == "cameras-connues" ? "vehicule-fusionne.glb" : "automesh-004.glb");
            var previous = new AutoMeshSurfaceIndex(StudioModel.Read(previousPath).GeometryForQualification(0, 0, 0)
                .Select(t => new AutoMeshSurfaceIndex.Face(t.A, t.B, t.C)).ToArray());
            var details = alignedGeometry.Where(t => t.Material >= 0)
                .GroupBy(t => sourceModel.Material(t.Material).Name)
                .Where(g => g.Key.Contains("Lamp", StringComparison.OrdinalIgnoreCase)
                    || g.Key.Contains("Mirror", StringComparison.OrdinalIgnoreCase)
                    || g.Key.Contains("Intake", StringComparison.OrdinalIgnoreCase)
                    || g.Key.Contains("Tyre", StringComparison.OrdinalIgnoreCase)
                    || g.Key.Contains("Rim", StringComparison.OrdinalIgnoreCase))
                .ToDictionary(g => g.Key, g =>
                {
                    var faces = g.Select(t => new AutoMeshSurfaceIndex.Face(t.A, t.B, t.C)).ToArray();
                    return new { AutoMesh004 = AreaDistances(faces, previous, token), AutoMesh005 = AreaDistances(faces, index, token) };
                });
            Write(Path.Combine(folder, "comparaison-005.json"), new
            {
                Cameras = fit.Report.CameraSource, result.Report, StereoMs = stereoMs, FusionMs = fusionMs, UVTrianglesUnchanged = measured.Length,
                DepthSource = depthFolder, Before = old, Baseline = baseline, After = comparison,
                ReferenceTo004 = AreaDistances(actual, previous, token), ReferenceTo005 = AreaDistances(actual, index, token), Details = details,
                GeometryToReference = result.Parts.GroupBy(p => result.Report.Surfaces[p.Name].Evidence.ToString())
                    .ToDictionary(g => g.Key, g => AreaDistances(g.SelectMany(AutoMeshSurfaceIndex.Faces), truthSurface, token))
            });
            const string glbName = "reconstruction-005.glb";
            var glb = Path.Combine(folder, glbName);
            File.WriteAllBytes(glb, model.Export(glbName, 0, 0, DrawLivery())[glbName]);
            var textured = StudioModel.Read(glb);
            var paintIndex = Assert.Single(Enumerable.Range(0, textured.Materials.Count),
                i => textured.Material(i).Image.HasValue && textured.Mesh(0, i).HasActiveUvs);
            var mesh = textured.Mesh(0, paintIndex);
            var project = MainWindow.BuildStudioModelDocument(mesh, new LiveryModel(glbName, mesh.Sha256, true, 0, paintIndex,
                UseSourceTexture: true, DenseReconstruction: true, FusedReconstruction: true, ReconstructionVersion: 5), Atlas, Atlas);
            project.Title = $"{meta.GetProperty("name").GetString()} · AutoMesh-005";
            project.PortableModel = textured.Package();
            var odl = Path.Combine(folder, "reconstruction-005.odl");
            using (var stream = File.Create(odl)) OdlArchive.Write(stream, OdlGraphMapper.Capture(project));
            using var saved = File.OpenRead(odl);
            Assert.Equal(5, OdlArchive.Read(saved).Document.Livery?.Model?.ReconstructionVersion);
            if (Environment.GetEnvironmentVariable("ODL_ADAPTIVE_BENCHMARK_BASE006") is { } base006)
                RecordAdaptive(folder, base006, fit, cameras, depthFolder, current, comparison);
            if (surfaceExe != null && depthFolder != null)
                await RecordSurfaceCandidates(folder, depthFolder, fit, cameras, actual, model);
            return (result, mesh);
        }

        void RecordAdaptive(string folder, string base006, DenseFit fit, IReadOnlyDictionary<string, DenseCamera> cameras,
            string? depthFolder, DenseTriangle[] baseline005, DenseBenchmark[] baselineViews)
        {
            var caseName = Path.GetFileName(folder);
            var prior = Directory.EnumerateDirectories(base006, name + "-*")
                .Select(p => Path.Combine(p, caseName, "surfaces-006")).FirstOrDefault(Directory.Exists);
            if (prior == null || fit.Report.CameraSource.Contains("SIFT", StringComparison.Ordinal)) return;
            var destination = Directory.CreateDirectory(Path.Combine(folder, "adaptatif-007")).FullName;
            var training = captures.ToList();
            var allCameras = new Dictionary<string, DenseCamera>(cameras, StringComparer.OrdinalIgnoreCase);
            var referenceFrame = new DenseFrame(origin, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, 1);
            var assessment = new AutoMeshLossQualification(alignedGeometry, target,
                cameras.Values.Select(c => referenceFrame.Convert(c.Center)).ToArray(),
                Enumerable.Range(0, 8).SelectMany(a => new[] { -67, -29, 68 }.Select(e => referenceFrame.Convert(Camera(45 * a, e).Center))).ToArray(),
                token);
            var before = AutoMeshAdaptive.Run(target, training.ToArray(), allCameras, marks, wheelbase, scaleSource,
                fit.Report.CameraSource, depthFolder, null, null, token);
            var rounds = new List<object>();
            var tested = new HashSet<(int, int, AutoMeshAim?)>();
            var iteration = before;
            for (var round = 1; round <= 2; round++) // Fixed observation budget for the reproducible comparison only.
            {
                var general = iteration.Report.Directions.Where(p => p.CloseUp == null && !tested.Contains((p.Azimuth,p.Elevation,p.CloseUp)))
                    .Take(1).ToList();
                var wide = iteration.Report.Directions.Where(p => p.CloseUp == null && !tested.Contains((p.Azimuth,p.Elevation,p.CloseUp))
                        && general.All(chosen => chosen != p))
                    .MaxBy(p => p.VisibleWeightedSquareMetres);
                if (wide != null) general.Add(wide);
                var close = iteration.Report.Directions.FirstOrDefault(p => p.CloseUp != null && !tested.Contains((p.Azimuth,p.Elevation,p.CloseUp)));
                var selected = close != null ? general.Append(close).ToArray() : general.ToArray();
                if (selected.Length == 0) break;
                for (var i = 0; i < selected.Length; i++)
                {
                    var plan = selected[i];
                    tested.Add((plan.Azimuth, plan.Elevation, plan.CloseUp));
                    var id = $"adaptive-{round}-{i}";
                    var closeTarget = plan.CloseUp?.Centre;
                    var camera = closeTarget.HasValue
                        ? Camera(plan.Azimuth, plan.Elevation, iteration.Input.Fit.Frame.Source(closeTarget.Value),
                            plan.CloseUp!.DistanceMetres / iteration.Input.Fit.Frame.Scale)
                        : Camera(plan.Azimuth, plan.Elevation);
                    var location = Directory.CreateDirectory(AutoMeshDenseSession.PoseDirectory(kit, id)).FullName;
                    Render(geometry, camera, frames, location, colors, false, token);
                    var added = AutoMeshDensePattern.Read(location, target, false, token) with { CloseUp = plan.CloseUp != null };
                    training.Add(added);
                    allCameras.Add(id, camera);
                }
                iteration = AutoMeshAdaptive.Run(target, training.ToArray(), allCameras, marks, wheelbase, scaleSource,
                    fit.Report.CameraSource, depthFolder, iteration, null, token);
                Assert.True(iteration.Report.ReusedFrame);
                var iterativeGeometry = StudioModel.ReadAdaptation(StudioModel.WriteAutoMesh([iteration.Input.Fit.Surface]))
                    .GeometryForQualification(0, 0, 0).ToArray();
                rounds.Add(new { Selected = selected, iteration.Report, Coverage = assessment.Mesh(iterativeGeometry, token) });
            }
            Assert.NotEmpty(rounds);
            var adapted = iteration.Input.Fit;
            Assert.All(Enumerable.Range(0,fit.Points.Length).Where(i => fit.Points[i].HasValue),
                i => Assert.Equal(fit.Points[i],adapted.Points[i]));
            var newHull = AutoMeshPerspectiveHull.Reconstruct(adapted, training, allCameras, .025f, token);
            var adjusted = AutoMeshDepthFusion.Fuse(depthFolder, adapted, newHull, training, allCameras, token);
            var merged = AutoMeshFusion.Fuse(adapted, newHull, training, allCameras, token, adjusted);
            var raw = StudioModel.WriteAutoMesh(merged.Parts, meta.GetProperty("credit").GetString(), merged.Report.Surfaces, compact:true);
            File.WriteAllBytes(Path.Combine(destination, "reconstruction-007-brute.glb"), raw);
            var model = StudioModel.ReadAdaptation(raw);
            var model007 = model.GeometryForQualification(0, 0, 0).ToArray();
            const string glbName = "reconstruction-007.glb";
            var file = Path.Combine(destination, glbName);
            File.WriteAllBytes(file, model.Export(glbName, 0, 0, DrawLivery())[glbName]);
            var textured = StudioModel.Read(file);
            var paintIndex = Assert.Single(Enumerable.Range(0, textured.Materials.Count),
                i => textured.Material(i).Image.HasValue && textured.Mesh(0, i).HasActiveUvs);
            var texturedFaces = textured.GeometryForQualification(0, paintIndex, 0).ToArray();
            Assert.Equal(model007.Select(t => (t.A,t.B,t.C)), texturedFaces.Select(t => (t.A,t.B,t.C)));
            var model006 = StudioModel.Read(Path.Combine(prior, "poisson-hybride.glb")).GeometryForQualification(0, 0, 0).ToArray();
            var dense006 = AutoMeshPly.Read(Path.Combine(prior, "fused.ply"), token).Positions.Select(fit.Frame.Convert).ToArray();
            var meshed006 = AutoMeshPly.Read(Path.Combine(prior, "poisson.ply"), token).Surface("Poisson", fit.Frame);
            var dense = assessment.Cloud(dense006, token);
            var seeds = assessment.Cloud(fit.Points.OfType<DensePoint>().Select(p => p.Position).ToArray(), token);
            var gained = assessment.Cloud(adapted.Points.OfType<DensePoint>().Select(p => p.Position).ToArray(), token);
            var normalized = adapted with { Frame = referenceFrame };
            var observed007 = StudioModel.ReadAdaptation(StudioModel.WriteAutoMesh([adapted.Surface]))
                .GeometryForQualification(0, 0, 0).ToArray();
            AutoMeshPart? wire = null;
            AutoMeshRasterWire? traced = null;
            if (Environment.GetEnvironmentVariable("ODL_ADAPTIVE_BENCHMARK_WIRE") == "1")
                wire = RecordRasterWire(destination,adapted,out traced);
            Assert.Equal(observed007.GroupBy(t => t).ToDictionary(g => g.Key, g => g.Count()),
                model007.Where(t => t.Ua.HasValue).GroupBy(t => t).ToDictionary(g => g.Key, g => g.Count()), new GeometryMultisetComparer());
            Write(Path.Combine(destination, "pertes-et-acquisition.json"), new
            {
                Before = before.Report, Rounds = rounds, After = iteration.Report,
                ObservationsUv = new { Original = assessment.Uv(captures,fit,cameras,referenceFrame,token),
                    Adaptive = assessment.Uv(training,adapted,allCameras,referenceFrame,token) },
                Triangulated = new { Original = new { seeds.Coverage, seeds.Precision }, Adaptive = new { gained.Coverage, gained.Precision } },
                Colmap006 = new { dense.Coverage, dense.Precision },
                Unfused006 = assessment.Mesh(AutoMeshSurfaceIndex.Faces(meshed006).Select(t => new DenseTriangle(t.A,t.B,t.C,null,null,null)), token),
                Unfused007 = assessment.Mesh(observed007, token),
                Fused005 = assessment.Mesh(baseline005, token),
                Fused006 = assessment.Mesh(model006, token), Fused007 = assessment.Mesh(model007, token),
                Textured007 = assessment.Mesh(texturedFaces, token),
                SurfacesPeintes005 = assessment.Mesh(baseline005.Where(t => t.Ua.HasValue), token),
                SurfacesPeintes006 = assessment.Mesh(model006.Where(t => t.Ua.HasValue), token),
                SurfacesPeintes007 = assessment.Mesh(texturedFaces.Where(t => t.Ua.HasValue), token),
                merged.Report.FusedContinuity,
                Controls = new { AutoMesh005 = baselineViews.Where(v => v.Independent),
                    AutoMesh006 = AutoMeshDenseQualification.Compare("AutoMesh-006", model006, normalized, captures, truth, token).Where(v => v.Independent),
                    AutoMesh007 = AutoMeshDenseQualification.Compare("AutoMesh-007", texturedFaces, normalized, captures, truth, token).Where(v => v.Independent) }
            });
            var mesh = textured.Mesh(0, paintIndex);
            var document = MainWindow.BuildStudioModelDocument(mesh,
                new(glbName, mesh.Sha256, true, 0, paintIndex, UseSourceTexture: true, DenseReconstruction: true,
                    FusedReconstruction: true, ReconstructionVersion: 7), Atlas, Atlas);
            document.Title = $"{meta.GetProperty("name").GetString()} · AutoMesh-007";
            document.PortableModel = textured.Package();
            using var stream = File.Create(Path.Combine(destination,"reconstruction-007.odl"));
            OdlArchive.Write(stream, OdlGraphMapper.Capture(document));
            CaptureReview(mesh, destination, "007");
            if (Environment.GetEnvironmentVariable("ODL_HYBRID_BENCHMARK_MAPS") is { } inferenceRoot)
                RecordHybrid(destination,inferenceRoot,prior,adapted,normalized,training.ToArray(),allCameras,depthFolder,
                    merged,observed007,assessment,wire);
            if (Environment.GetEnvironmentVariable("ODL_PANELS_BENCHMARK") == "1" && traced != null)
                RecordPanels009(destination,traced,adapted,normalized,training.ToArray(),allCameras,observed007,assessment,merged,texturedFaces);
        }

        AutoMeshPart? RecordRasterWire(string destination, DenseFit fit, out AutoMeshRasterWire traced, bool onlyContours = false)
        {
            var file = Path.Combine(destination,"filaire-atlas.png");
            using (var bitmap = new SKBitmap(Atlas,Atlas))
            using (var canvas = new SKCanvas(bitmap))
            using (var ink = new SKPaint { Color = SKColors.Black, StrokeWidth = 1.15f, IsAntialias = true })
            {
                canvas.Clear(SKColors.White);
                var edges = alignedGeometry.Where(t => t.Ua.HasValue)
                    .SelectMany(t => new[] { (t.Ua!.Value, t.Ub!.Value), (t.Ub.Value, t.Uc!.Value), (t.Uc.Value, t.Ua.Value) });
                if (onlyContours)
                    edges = edges.GroupBy(e => e.Item1.X < e.Item2.X || e.Item1.X == e.Item2.X && e.Item1.Y <= e.Item2.Y
                        ? e : (e.Item2, e.Item1)).Where(group => group.Count() == 1).Select(group => group.Key);
                foreach (var (a, b) in edges)
                {
                    canvas.DrawLine(a.X * Atlas, a.Y * Atlas, b.X * Atlas, b.Y * Atlas, ink);
                }
                canvas.Flush();
                using var png = bitmap.Encode(SKEncodedImageFormat.Png,100);
                File.WriteAllBytes(file,png.ToArray());
            }
            var source = AutoMeshWireSource.Read(file);
            traced = AutoMeshRasterWire.Trace(source, source.Layers.Single(), AutoMeshWireInk.Dark, .42f, token);
            var result = AutoMeshWirePanels.Fit(traced,fit,token,alignSeams:Environment.GetEnvironmentVariable("ODL_HYBRID_BENCHMARK_MAPS") != null);
            Assert.True(result.Report.ClosedFaces > 0);
            File.WriteAllText(Path.Combine(destination,"filaire.svg"),traced.Svg(),Encoding.UTF8);
            File.WriteAllBytes(Path.Combine(destination,"panneaux-a-plat.glb"),StudioModel.WriteAutoMesh([result.Flat]));
            if (result.Estimated is { } placed)
                File.WriteAllBytes(Path.Combine(destination,"panneaux-deformes.glb"),StudioModel.WriteAutoMesh([placed],
                    provenance: new Dictionary<string,AutoMeshSurfaceInfo> { [placed.Name] = AutoMeshWirePanels.EstimateEvidence("Filaire") }));
            Write(Path.Combine(destination,"qualification-filaire.json"),result.Report);
            return result.Estimated;
        }

        void RecordPanels009(string destination,AutoMeshRasterWire wire,DenseFit fit,DenseFit normalized,DenseCapture[] input,
            IReadOnlyDictionary<string,DenseCamera> cameras,DenseTriangle[] measured,AutoMeshLossQualification evaluation,
            AutoMeshFusionResult merged, DenseTriangle[] baseline007)
        {
            var folder = Directory.CreateDirectory(Path.Combine(destination,"panneaux-009")).FullName;
            using var visibility = AutoMeshMeasuredVisibility.Raster(fit,input,cameras,token);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var result = AutoMeshWirePanels.Fit(wire,fit,token,alignSeams:true,refinePanels:true,visibility:visibility);
            var seconds = watch.Elapsed.TotalSeconds;
            Assert.True(result.Report.RefinedTriangles >= wire.Faces.Sum(face => face.Triangles.Length/3));
            var source = StudioModel.ReadAdaptation(AutoMeshWirePanels.Assemble(fit,result,meta.GetProperty("credit").GetString()));
            var triangles = source.GeometryForQualification(0,0,0).ToArray();
            var measuredCounts = measured.GroupBy(t => t).ToDictionary(g => g.Key,g => g.Count());
            var totalCounts = triangles.GroupBy(t => t).ToDictionary(g => g.Key,g => g.Count());
            Assert.All(measuredCounts, pair => Assert.True(totalCounts.GetValueOrDefault(pair.Key) >= pair.Value));
            var estimate = triangles.Where(t => !measuredCounts.ContainsKey(t)).ToArray();
            var occlusionMesh = measured.Concat(estimate.Select(t => t with { Ua = null, Ub = null, Uc = null })).ToArray();
            var continuity = AutoMeshFusion.Continuity(result.Estimated is { } placed ? [fit.Surface,placed] : [fit.Surface]);
            Write(Path.Combine(folder,"qualification-panneaux-009.json"),new { Vehicle = name,result.Report,Seconds = seconds,
                Whole = evaluation.Mesh(triangles,token), Painted = evaluation.Mesh(triangles.Where(t => t.Ua.HasValue),token),
                Measured = evaluation.Mesh(measured,token), Continuity = continuity,
                Controls = AutoMeshDenseQualification.Compare("AutoMesh-009",triangles,normalized,captures,truth,token).Where(v => v.Independent),
                OcclusionControls = AutoMeshDenseQualification.Compare("AutoMesh-009 · occultation",occlusionMesh,normalized,captures,truth,token).Where(v => v.Independent) });

            if (Environment.GetEnvironmentVariable("ODL_PANELS_AND_SURFACES_BENCHMARK") == "1")
            {
                var combined = AutoMeshPanelsAndSurfaces.Combine(fit, result, merged, input, cameras, token);
                Assert.True(combined.Report.AcceptedComplements > 0);
                var bytes = StudioModel.WriteAutoMesh(combined.Parts,meta.GetProperty("credit").GetString(),combined.Evidence,compact:true);
                var hybrid = StudioModel.ReadAdaptation(bytes);
                var triangles010 = hybrid.GeometryForQualification(0,0,0).ToArray();
                Assert.Equal(triangles, triangles010.Where(t => t.Ua.HasValue).ToArray());
                var control009 = AutoMeshDenseQualification.Compare("AutoMesh-009",triangles,normalized,captures,truth,token).Where(v => v.Independent).ToArray();
                var control010 = AutoMeshDenseQualification.Compare("AutoMesh-010",triangles010,normalized,captures,truth,token).Where(v => v.Independent).ToArray();
                Write(Path.Combine(destination,"qualification-hybride-010.json"), new
                {
                    Vehicle = name, combined.Report,
                    Whole = evaluation.Mesh(triangles010, token),
                    Painted = evaluation.Mesh(triangles010.Where(t => t.Ua.HasValue), token),
                    Controls007 = AutoMeshDenseQualification.Compare("AutoMesh-007",baseline007,normalized,captures,truth,token).Where(v => v.Independent),
                    Controls009 = control009, Controls010 = control010
                });
                File.WriteAllBytes(Path.Combine(destination,"reconstruction-010.glb"),bytes);
                if (Environment.GetEnvironmentVariable("ODL_FORM_BENCHMARK") == "1" && name == "gt-race-car")
                    RecordFormComparison(destination, fit, normalized, input, cameras, evaluation, triangles, triangles010,
                        combined.Parts, combined.Evidence);
            }

            const string glbName = "reconstruction-009.glb";
            var glb = Path.Combine(folder,glbName);
            File.WriteAllBytes(glb,source.Export(glbName,0,0,DrawLivery())[glbName]);
            var textured = StudioModel.Read(glb);
            var paint = Assert.Single(Enumerable.Range(0,textured.Materials.Count),
                i => textured.Material(i).Image.HasValue && textured.Mesh(0,i).HasActiveUvs);
            var mesh = textured.Mesh(0,paint);
            var project = MainWindow.BuildStudioModelDocument(mesh,new(glbName,mesh.Sha256,true,0,paint,
                UseSourceTexture:true,DenseReconstruction:true,FusedReconstruction:true,ReconstructionVersion:9),Atlas,Atlas);
            project.Title = $"{meta.GetProperty("name").GetString()} · AutoMesh-009";
            project.PortableModel = textured.Package();
            using var output = File.Create(Path.Combine(folder,"reconstruction-009.odl"));
            OdlArchive.Write(output,OdlGraphMapper.Capture(project));
            CaptureReview(mesh,folder,"009");
        }

        void RecordFormComparison(string destination, DenseFit fit, DenseFit normalized, DenseCapture[] input,
            IReadOnlyDictionary<string, DenseCamera> cameras, AutoMeshLossQualification evaluation,
            DenseTriangle[] baseline009, DenseTriangle[] baseline010, AutoMeshPart[] parts010,
            Dictionary<string, AutoMeshSurfaceInfo> provenance010, AutoMeshRasterWire? wire = null,
            AutoMeshFusionResult? fusion = null)
        {
            var folder = wire == null ? Directory.CreateDirectory(Path.Combine(destination, "forme-012")).FullName : destination;
            var licence = meta.GetProperty("credit").GetString() + ". Cotes issues de l’actif autorisé.";
            var tyre = Material("Tyre");
            var measures = new List<AutoMeshFormMeasure>();
            foreach (var front in new[] { true, false })
            {
                var wheel = wheels[front ? DenseWheel.FrontLeft : DenseWheel.RearLeft];
                var sample = geometry.Where(t => t.Material == tyre).SelectMany(t => new[] { t.A, t.B, t.C })
                    .Where(p => p.X > 0 && Math.Sign(p.Z) == Math.Sign(wheel.Z)).ToArray();
                var diameter = sample.Max(p => p.Y) - sample.Min(p => p.Y);
                var width = sample.Max(p => p.X) - sample.Min(p => p.X);
                measures.Add(new(front ? AutoMeshFormDimension.FrontTyreDiameter : AutoMeshFormDimension.RearTyreDiameter, diameter, licence));
                measures.Add(new(front ? AutoMeshFormDimension.FrontTyreWidth : AutoMeshFormDimension.RearTyreWidth, width, licence));
                var wheelRim = geometry.Where(t => t.Material == Material(front ? "Rim_Gold" : "Rim_Gunmetal"))
                    .SelectMany(t => new[] { t.A, t.B, t.C }).Where(p => p.X > 0 && Math.Sign(p.Z) == Math.Sign(wheel.Z)).ToArray();
                if (wheelRim.Length != 0)
                    measures.Add(new(front ? AutoMeshFormDimension.FrontRimDiameter : AutoMeshFormDimension.RearRimDiameter,
                        wheelRim.Max(p => p.Y) - wheelRim.Min(p => p.Y), licence));
            }
            measures.Add(new(AutoMeshFormDimension.Wheelbase, wheelbase, licence));
            measures.Add(new(AutoMeshFormDimension.Height, geometry.SelectMany(t => new[] { t.A.Y, t.B.Y, t.C.Y }).Max()
                - geometry.SelectMany(t => new[] { t.A.Y, t.B.Y, t.C.Y }).Min(), licence));
            var format = new AutoMeshFormProfile(1, target,
                name == "gt-race-car" ? AutoMeshBodyFamily.CompetitionGt : AutoMeshBodyFamily.Sedan, measures.ToArray(),
                MarksOnOuterHub: false, ConstrainHeight: true);
            var glass = geometry.Where(t => t.Material == Material("Glass")).ToArray();
            var annotations = new Dictionary<AutoMeshVehiclePart, DenseTriangle[]>
            {
                [AutoMeshVehiclePart.Headlight] = geometry.Where(t => name == "gt-race-car"
                    ? t.Material == Material("Lamp") : IsLamp(t) && Face(t).Center.Z > 1).ToArray(),
                [AutoMeshVehiclePart.TailLight] = geometry.Where(t => name == "gt-race-car"
                    ? t.Material == Material("Lamp_Red") : IsLamp(t) && Face(t).Center.Z < -1).ToArray(),
                [AutoMeshVehiclePart.Windscreen] = glass.Where(t => (t.A.Z + t.B.Z + t.C.Z) / 3 > .3f
                    && MathF.Abs(t.A.X + t.B.X + t.C.X) / 3 < .62f).ToArray()
            };
            foreach (var (part, annotatedFaces) in annotations)
            foreach (var capture in input.Where(capture => !capture.CloseUp
                && (!capture.Holdout || windscreenBenchmark && part == AutoMeshVehiclePart.Windscreen)))
            {
                using var mask = FormView(annotatedFaces, cameras[capture.Name], Vector3.Zero, mask: true, token);
                var path = Path.Combine(Path.GetDirectoryName(capture.AnchorPath)!, AutoMeshForm.MaskName(part));
                File.WriteAllBytes(path, StudioMediaRenderer.Encode(mask, false));
            }
            var glazing = new Dictionary<GlassComponent, DenseTriangle[]>();
            if (hybridBenchmark)
            {
                var otherGlass = glass.Except(annotations[AutoMeshVehiclePart.Windscreen]).ToArray();
                glazing[GlassComponent.Front] = annotations[AutoMeshVehiclePart.Windscreen];
                glazing[GlassComponent.Rear] = otherGlass.Where(t => Face(t).Center.Z < 0
                    && MathF.Abs(Face(t).Normal.X) < .55f).ToArray();
                var sideGlass = otherGlass.Except(glazing[GlassComponent.Rear]).ToArray();
                glazing[GlassComponent.Left] = sideGlass.Where(t => Face(t).Center.X > .40f).ToArray();
                glazing[GlassComponent.Right] = sideGlass.Where(t => Face(t).Center.X < -.40f).ToArray();
                foreach (var (piece, faces) in glazing.Where(pair => pair.Value.Length > 0))
                foreach (var capture in input.Where(capture => !capture.CloseUp))
                {
                    using var mask = FormView(faces, cameras[capture.Name], Vector3.Zero, mask: true, token);
                    var path = Path.Combine(Path.GetDirectoryName(capture.AnchorPath)!, piece.Mask);
                    File.WriteAllBytes(path, StudioMediaRenderer.Encode(mask, false));
                }
            }

            var refined = AutoMeshForm.Refine(fit, parts010, provenance010, format, input, cameras, .025f, token, refinePanels: false);
            var credit = meta.GetProperty("credit").GetString();
            var glb = StudioModel.WriteAutoMesh(refined.Parts, credit, refined.Evidence, compact: true);
            var model = StudioModel.ReadAdaptation(glb);
            var geometry011 = model.GeometryForQualification(0, 0, 0).ToArray();
            Assert.Equal(baseline010.Where(t => t.Ua.HasValue), geometry011.Where(t => t.Ua.HasValue));
            var curved = AutoMeshForm.Refine(fit, parts010, provenance010, format, input, cameras, .025f, token);
            var curvedGlb = StudioModel.WriteAutoMesh(curved.Parts, credit, curved.Evidence, compact: true);
            var curvedModel = StudioModel.ReadAdaptation(curvedGlb);
            var geometry012 = curvedModel.GeometryForQualification(0, 0, 0).ToArray();
            Assert.Equal(geometry011.Where(t => t.Ua.HasValue), geometry012.Where(t => t.Ua.HasValue));
            Assert.Equal(refined.Report.Continuity.NonManifoldEdges, curved.Report.Continuity.NonManifoldEdges);
            if (wire == null)
            {
                Assert.Contains(curved.Report.Components, component => component.Curves is { MovedVertices: > 0 });
                Assert.Equal(4, refined.Report.Components.Count(part => part.Part == AutoMeshVehiclePart.Wheel
                    && part.Name.EndsWith("pneumatique", StringComparison.Ordinal) && part.KeptTriangles > 0));
            }
            Assert.DoesNotContain(refined.Report.Components.SelectMany(part => part.FittingViews), view => view.StartsWith("controle", StringComparison.Ordinal));
            var variants = new Dictionary<string, DenseTriangle[]>
            {
                ["009"] = baseline009, ["010"] = baseline010, ["011"] = geometry011, ["012"] = geometry012
            };
            var geometry014 = geometry012;
            var selected = false;
            if (wire != null && fusion != null)
            {
                using var visibility = AutoMeshMeasuredVisibility.Raster(fit, input, cameras, token);
                var native = AutoMeshWirePanels.Fit(wire, fit, token, alignSeams: true, refinePanels: true,
                    visibility: visibility, parametric: true);
                AutoMeshContinuity? candidateContinuity = null;
                if (native.Native is { Count: > 0 })
                {
                    var combined = AutoMeshPanelsAndSurfaces.Combine(fit, native, fusion, input, cameras, token);
                    var built = AutoMeshForm.Refine(fit, combined.Parts, combined.Evidence, format, input, cameras, .025f,
                        token, protectAllPaint: true);
                    Assert.Contains(fit.Surface, built.Parts);
                    candidateContinuity = built.Report.Continuity;
                    selected = MainWindow.AcceptParametricContinuity(curved.Report.Continuity, candidateContinuity);
                    var candidate = StudioModel.WriteAutoMesh(built.Parts, credit, built.Evidence, compact: true);
                    var nativeModel = StudioModel.ReadAdaptation(candidate);
                    geometry014 = nativeModel.GeometryForQualification(0, 0, 0).ToArray();
                    File.WriteAllBytes(Path.Combine(folder, "reconstruction-014.glb"), candidate);
                    if (cleanupBenchmark)
                        Write(Path.Combine(folder, "diagnostic-014.json"), AutoMeshCleanup.Audit(built.Parts, built.Evidence, token));
                    if (selected) SaveProject(nativeModel, "014");
                }
                variants.Add("014", geometry014);
                Write(Path.Combine(folder, "construction-014.json"), new
                {
                    Selected = selected, NativePanels = native.Native?.Count ?? 0, Panels = native.ConstructionReport,
                    CandidateContinuity = candidateContinuity, BaselineContinuity = curved.Report.Continuity
                });
            }
            if (cleanupBenchmark)
            {
                using var visibility = AutoMeshMeasuredVisibility.Raster(fit, input, cameras, token, protectFullPaint: true,
                    additionalPaint: curved.Parts.Where(part => part.Uvs != null && part != fit.Surface));
                var repairs = AutoMeshCleanup.Repair(curved.Parts, curved.Evidence, .025f, token, visibility);
                var repaired = StudioModel.WriteAutoMesh(repairs.Parts, credit, repairs.Evidence, compact: true);
                var corrected = StudioModel.ReadAdaptation(repaired);
                var geometry015 = corrected.GeometryForQualification(0, 0, 0).ToArray();
                Assert.Equal(geometry012.Where(t => t.Ua.HasValue), geometry015.Where(t => t.Ua.HasValue));
                Assert.NotEqual(geometry012.Length, geometry015.Length);
                variants.Add("015", geometry015);
                Write(Path.Combine(folder, "diagnostic-010.json"), AutoMeshCleanup.Audit(parts010, provenance010, token));
                Write(Path.Combine(folder, "diagnostic-011.json"), AutoMeshCleanup.Audit(refined.Parts, refined.Evidence, token));
                Write(Path.Combine(folder, "diagnostic-012.json"), AutoMeshCleanup.Audit(curved.Parts, curved.Evidence, token));
                Write(Path.Combine(folder, "diagnostic-015.json"), AutoMeshCleanup.Audit(repairs.Parts, repairs.Evidence, token));
                Write(Path.Combine(folder, "corrections-015.json"), repairs.Changes);
                File.WriteAllBytes(Path.Combine(folder, "reconstruction-010.glb"),
                    StudioModel.WriteAutoMesh(parts010, credit, provenance010, compact: true));
                File.WriteAllBytes(Path.Combine(folder, "reconstruction-015.glb"), repaired);
                File.WriteAllBytes(Path.Combine(folder, "gris-012.glb"),
                    StudioModel.WriteAutoMesh(curved.Parts, credit, curved.Evidence, compact: true, neutralDiagnostic: true));
                File.WriteAllBytes(Path.Combine(folder, "gris-015.glb"),
                    StudioModel.WriteAutoMesh(repairs.Parts, credit, repairs.Evidence, compact: true, neutralDiagnostic: true));
                SaveProject(corrected, "015");
                DenseTriangle[]? geometry016 = null;
                DenseTriangle[]? geometry017 = null;
                var accepted016 = false;
                if (windscreenBenchmark)
                {
                    var earlier = repairs.Parts.Single(part => repairs.Evidence[part.Name].Part == AutoMeshVehiclePart.Windscreen
                        && repairs.Evidence[part.Name].Evidence == AutoMeshEvidence.SegmentedComponent);
                    var result = AutoMeshWindscreen.Build(fit, input, cameras, repairs.Parts.Where(part => part.Uvs != null).ToArray(),
                        earlier, .025f, token);
                    accepted016 = result.Accepted;
                    if (result.Candidate is { } pane)
                    {
                        var combined = AutoMeshWindscreen.Assemble(repairs.Parts, repairs.Evidence, pane, .025f, token);
                        var bytes = StudioModel.WriteAutoMesh(combined.Parts, credit, combined.Evidence, compact: true);
                        var reconstructed = StudioModel.ReadAdaptation(bytes);
                        geometry016 = reconstructed.GeometryForQualification(0, 0, 0).ToArray();
                        Assert.Equal(geometry015.Where(triangle => triangle.Ua.HasValue), geometry016.Where(triangle => triangle.Ua.HasValue));
                        Assert.DoesNotContain(combined.Parts, part => part.Name == earlier.Name);
                        var stem = accepted016 ? "reconstruction-016" : "candidat-016-ecarte";
                        File.WriteAllBytes(Path.Combine(folder, stem + ".glb"), bytes);
                        File.WriteAllBytes(Path.Combine(folder, "pare-brise-isole-016.glb"), StudioModel.WriteAutoMesh([pane],
                            credit, new Dictionary<string, AutoMeshSurfaceInfo> { [pane.Name] = combined.Evidence[pane.Name] },
                            compact: true, neutralDiagnostic: true));
                        Write(Path.Combine(folder, "qualification-composant-016.json"), new
                        {
                            Selected = accepted016, Removed = combined.Removed, result.Report,
                            Baseline = AreaDistances(annotations[AutoMeshVehiclePart.Windscreen]
                                .Select(t => new AutoMeshSurfaceIndex.Face(t.A - origin, t.B - origin, t.C - origin)),
                                new AutoMeshSurfaceIndex(AutoMeshSurfaceIndex.Faces(earlier)), token),
                            Candidate = AreaDistances(annotations[AutoMeshVehiclePart.Windscreen]
                                .Select(t => new AutoMeshSurfaceIndex.Face(t.A - origin, t.B - origin, t.C - origin)),
                                new AutoMeshSurfaceIndex(AutoMeshSurfaceIndex.Faces(pane)), token)
                        });
                        variants.Add("016", geometry016);
                        if (accepted016) SaveProject(reconstructed, "016");
                        if (accepted016 && hybridBenchmark)
                        {
                            var glazing017 = AutoMeshWindscreen.BuildGlazing(fit, input, cameras, combined.Parts,
                                combined.Evidence, hasFront016: true, .025f, token);
                            if (name == "gt-race-car")
                                Assert.Contains(glazing017.Attempts, attempt => attempt.Component == GlassComponent.Left
                                    && attempt.Result.Accepted && attempt.Removed > 0);
                            var reports = new List<object>();
                            foreach (var (piece, revision, removed) in glazing017.Attempts)
                            {
                                object? distances = null;
                                if (revision.Candidate is { } candidate)
                                {
                                    distances = AreaDistances(glazing[piece].Select(t => new AutoMeshSurfaceIndex.Face(
                                        t.A - origin, t.B - origin, t.C - origin)),
                                        new AutoMeshSurfaceIndex(AutoMeshSurfaceIndex.Faces(candidate)), token);
                                    File.WriteAllBytes(Path.Combine(folder, Path.GetFileNameWithoutExtension(piece.Mask) + ".glb"),
                                        StudioModel.WriteAutoMesh([candidate], credit, compact: true, neutralDiagnostic: true));
                                }
                                reports.Add(new { piece.Name, Selected = revision.Accepted, Removed = removed, revision.Report, Distances = distances });
                            }
                            Write(Path.Combine(folder, "qualification-composants-017.json"), reports);
                            if (glazing017.Attempts.Any(attempt => attempt.Result.Accepted))
                            {
                                var assembled = StudioModel.WriteAutoMesh(glazing017.Parts, credit, glazing017.Evidence, compact: true);
                                var result017 = StudioModel.ReadAdaptation(assembled);
                                geometry017 = result017.GeometryForQualification(0, 0, 0).ToArray();
                                Assert.Equal(geometry016.Where(t => t.Ua.HasValue), geometry017.Where(t => t.Ua.HasValue));
                                File.WriteAllBytes(Path.Combine(folder, "reconstruction-017.glb"), assembled);
                                variants.Add("017", geometry017);
                                SaveProject(result017, "017");
                            }
                        }
                    }
                    else Write(Path.Combine(folder, "qualification-composant-016.json"), new { Selected = false, result.Report });
                }

                (string Name, int Azimuth, int Elevation)[] angles =
                [
                    ("avant",0,2), ("arriere",180,2), ("gauche",90,2), ("droite",270,2),
                    ("dessus",0,89), ("trois-quarts-avant",38,18), ("trois-quarts-arriere",218,18)
                ];
                foreach (var (angle, azimuth, elevation) in angles)
                    RenderComparison("general-" + angle, Camera(azimuth, elevation, origin, 5.8f));
                RenderComparison("detail-roue", Camera(78, 4, wheels[DenseWheel.FrontLeft], 1.65f));
                var windscreen = annotations[AutoMeshVehiclePart.Windscreen].Select(Face).Select(face => face.Center).ToArray();
                if (windscreen.Length > 0)
                    RenderComparison("detail-pare-brise", Camera(33, 25, windscreen.Aggregate(Vector3.Zero, (sum, p) => sum + p)
                        / windscreen.Length, 2.45f));
                foreach (var (piece, faces) in glazing.Where(pair => pair.Key != GlassComponent.Front && pair.Value.Length > 0))
                {
                    var center = faces.Select(t => Face(t).Center).Aggregate(Vector3.Zero, (sum, p) => sum + p) / faces.Length;
                    var azimuth = piece == GlassComponent.Rear ? 205 : piece.Side > 0 ? 80 : 280;
                    RenderComparison("detail-" + Path.GetFileNameWithoutExtension(piece.Mask), Camera(azimuth, 20, center, 2.45f));
                }

                foreach (var group in curved.Parts.GroupBy(part => curved.Evidence[part.Name].Evidence))
                {
                    var faces = group.SelectMany(AutoMeshSurfaceIndex.Faces).Select(face =>
                        new DenseTriangle(face.A, face.B, face.C, null, null, null)).ToArray();
                    var view = Camera(38, 18, origin, 5.8f);
                    using var render = FormView(faces, view, origin, mask: false, token, neutral: true);
                    File.WriteAllBytes(Path.Combine(folder, $"provenance-{group.Key}.png"), StudioMediaRenderer.Encode(render, false));
                }

                void RenderComparison(string key, DenseCamera view)
                {
                    const int width = 900, height = 650;
                    var camera = view with { Width = width, Height = height, Fx = 970, Fy = 970, Cx = width / 2, Cy = height / 2 };
                    var tiles = geometry017 != null
                        ? new[] { (alignedGeometry, "Référence"), (geometry016!, "AutoMesh 016"), (geometry017, "AutoMesh 017") }
                        : geometry016 != null
                        ? new[] { (alignedGeometry, "Référence"), (geometry015, "AutoMesh 015"),
                            (geometry016, accepted016 ? "AutoMesh 016" : "Candidat 016 écarté") }
                        : new[] { (alignedGeometry, "Référence"), (geometry012, "AutoMesh 012"), (geometry015, "AutoMesh 015") };
                    if (key.StartsWith("general-", StringComparison.Ordinal))
                    {
                        var projections = tiles.SelectMany(tile => tile.Item1)
                            .SelectMany(t => new[] { t.A, t.B, t.C }).Distinct()
                            .Select(p => camera.Project(p + origin)).OfType<Vector2>().ToArray();
                        var min = projections.Aggregate(Vector2.Min);
                        var max = projections.Aggregate(Vector2.Max);
                        var scale = Math.Min((width - 72) / (max.X - min.X), (height - 72) / (max.Y - min.Y));
                        camera = camera with { Fx = camera.Fx * scale, Fy = camera.Fy * scale,
                            Cx = width / 2 - scale * ((min.X + max.X) / 2 - camera.Cx),
                            Cy = height / 2 - scale * ((min.Y + max.Y) / 2 - camera.Cy) };
                    }
                    using var sheet = new SKBitmap(3 * width, height + 40);
                    using var canvas = new SKCanvas(sheet);
                    using var label = new SKPaint { Color = SKColors.White, IsAntialias = true };
                    using var font = new SKFont(SKTypeface.Default, 22);
                    canvas.Clear(new SKColor(20, 23, 31));
                    for (var i = 0; i < tiles.Length; i++)
                    {
                        using var bitmap = FormView(tiles[i].Item1, camera, origin, mask: false, token, neutral: true);
                        canvas.DrawBitmap(bitmap, i * width, 0);
                        canvas.DrawText(tiles[i].Item2, i * width + 15, height + 27, SKTextAlign.Left, font, label);
                    }
                    File.WriteAllBytes(Path.Combine(folder, $"{key}.png"), StudioMediaRenderer.Encode(sheet, false));
                }
            }
            var indices = variants.ToDictionary(pair => pair.Key, pair => new AutoMeshSurfaceIndex(pair.Value.Select(Face)));
            var measurements = variants.ToDictionary(pair => pair.Key, pair => new
            {
                Whole = evaluation.Mesh(pair.Value, token),
                Painted = evaluation.Mesh(pair.Value.Where(t => t.Ua.HasValue), token),
                BoundsMetres = Bounds(pair.Value),
                WindscreenNormals = Normals(annotations[AutoMeshVehiclePart.Windscreen]
                    .Select(t => t with { A = t.A - origin, B = t.B - origin, C = t.C - origin }), indices[pair.Key]),
                Controls = AutoMeshDenseQualification.Compare(pair.Key, pair.Value, normalized,
                    captures.Where(capture => capture.Holdout).ToArray(), truth, token)
            });
            var byPart = annotations.ToDictionary(pair => pair.Key.ToString(),
                pair => Measure(pair.Value.Select(t => t with { A = t.A - origin, B = t.B - origin, C = t.C - origin })));
            byPart.Add("Pneumatiques", Measure(alignedGeometry.Where(t => t.Material == tyre)));
            if (wire != null)
                byPart.Add("Carrosserie peignable", Measure(alignedGeometry.Where(t => t.Ua.HasValue)));
            Write(Path.Combine(folder, cleanupBenchmark ? "qualification-maillage-015.json"
                : wire == null ? "qualification-forme-012.json" : "qualification-forme-014.json"), new
            {
                Vehicle = name, Report011 = refined.Report, Report012 = curved.Report,
                ReferenceBoundsMetres = Bounds(alignedGeometry), Measurements = measurements, Parts = byPart,
                Seams = AutoMeshDecorationSeams.Compare(target, alignedGeometry, variants, token),
                WheelCenters = fit.WheelCenters?.Select(wheel => new
                {
                    Wheel = wheel.Wheel.ToString(), wheel.Position.X, wheel.Position.Y, wheel.Position.Z, wheel.ErrorPixels,
                    ErrorMillimetres = 1000 * Vector3.Distance(wheel.Position, wheels[wheel.Wheel] - origin)
                })
            });
            File.WriteAllBytes(Path.Combine(folder, "profil-automobile.json"), format.Encode());
            File.WriteAllBytes(Path.Combine(folder, "reconstruction-011.glb"), glb);
            File.WriteAllBytes(Path.Combine(folder, "reconstruction-012.glb"), curvedGlb);
            SaveProject(curvedModel, "012");

            (string Name, int Azimuth, int Elevation)[] review =
            [
                ("avant",0,2), ("arriere",180,2), ("gauche",90,2), ("droite",270,2),
                ("dessus",0,89), ("trois-quarts-avant",38,18), ("trois-quarts-arriere",218,18)
            ];
            foreach (var (view, azimuth, elevation) in cleanupBenchmark ? [] : review)
            {
                var camera = Camera(azimuth, elevation) with { Width = 660, Height = 456, Fx = 594, Fy = 594, Cx = 330, Cy = 228 };
                using var sheet = new SKBitmap(wire == null ? 1320 : 1980, 960);
                using var canvas = new SKCanvas(sheet);
                using var caption = new SKPaint { Color = SKColors.White, IsAntialias = true };
                using var font = new SKFont(SKTypeface.Default, 17);
                canvas.Clear(new SKColor(20, 23, 31));
                Draw(alignedGeometry, "Référence autorisée", 0, 0);
                Draw(baseline010, "AutoMesh 010", 660, 0);
                Draw(geometry011, "AutoMesh 011", 0, 480);
                Draw(geometry012, "AutoMesh 012", 660, 480);
                if (wire != null)
                    Draw(geometry014, selected ? "AutoMesh 014" : ReferenceEquals(geometry014, geometry012)
                        ? "AutoMesh 014 · repli 012" : "AutoMesh 014 · candidat écarté", 1320, 0);
                File.WriteAllBytes(Path.Combine(folder, $"comparatif-{view}.png"), StudioMediaRenderer.Encode(sheet, false));

                void Draw(DenseTriangle[] faces, string title, int x, int y)
                {
                    using var frame = FormView(faces, camera, origin, mask: false, token, neutral: wire != null);
                    canvas.DrawBitmap(frame, x, y);
                    canvas.DrawText(title, x + 12, y + 471, SKTextAlign.Left, font, caption);
                }
            }

            Dictionary<string, object> Measure(IEnumerable<DenseTriangle> triangles)
            {
                var surfaces = triangles.Select(Face).ToArray();
                if (wire == null) return indices.ToDictionary(pair => pair.Key, pair => AreaDistances(surfaces, pair.Value, token));
                var neighbours = new Dictionary<(Vector3, Vector3), List<AutoMeshSurfaceIndex.Face>>();
                foreach (var face in surfaces.Where(face => float.IsFinite(face.Normal.LengthSquared())))
                {
                    AddEdge(face.A, face.B, face);
                    AddEdge(face.B, face.C, face);
                    AddEdge(face.C, face.A, face);
                }
                var probes = neighbours.Values.Where(pair => pair.Count == 2).Select(pair => (A: pair[0], B: pair[1])).ToArray();
                return indices.ToDictionary(pair => pair.Key, pair => (object)new
                {
                    Distance = AreaDistances(surfaces, pair.Value, token), Courbure = Bending(pair.Value)
                });

                void AddEdge(Vector3 a, Vector3 b, AutoMeshSurfaceIndex.Face triangle)
                {
                    var key = a.X < b.X || a.X == b.X && (a.Y < b.Y || a.Y == b.Y && a.Z <= b.Z) ? (a, b) : (b, a);
                    if (!neighbours.TryGetValue(key, out var adjacent)) neighbours.Add(key, adjacent = []);
                    adjacent.Add(triangle);
                }

                object Bending(AutoMeshSurfaceIndex mesh)
                {
                    var deviations = new List<float>();
                    foreach (var (a, b) in probes)
                    {
                        token.ThrowIfCancellationRequested();
                        if (mesh.Nearest(a.Center, .025f, a.Normal, .25f) is not { } x
                            || mesh.Nearest(b.Center, .025f, b.Normal, .25f) is not { } y) continue;
                        var expected = MathF.Acos(Math.Clamp(Vector3.Dot(a.Normal, b.Normal), -1, 1));
                        var actual = MathF.Acos(Math.Clamp(Vector3.Dot(mesh.Normal(x.Triangle), mesh.Normal(y.Triangle)), -1, 1));
                        deviations.Add(MathF.Abs(expected - actual) * 180 / MathF.PI);
                    }
                    deviations.Sort();
                    return new
                    {
                        Matched = deviations.Count, Total = probes.Length,
                        MedianBendErrorDegrees = deviations.Count == 0 ? (float?)null : deviations[deviations.Count / 2],
                        P95BendErrorDegrees = deviations.Count == 0 ? (float?)null : deviations[(int)Math.Ceiling(.95 * deviations.Count) - 1]
                    };
                }
            }

            void SaveProject(StudioModel candidate, string version)
            {
                var glbName = $"atelier-{version}.glb";
                var file = Path.Combine(folder, glbName);
                File.WriteAllBytes(file, candidate.Export(glbName, 0, 0, DrawLivery())[glbName]);
                var textured = StudioModel.Read(file);
                var paint = textured.QualificationPaintMaterial(0);
                var mesh = textured.Mesh(0, paint);
                var project = MainWindow.BuildStudioModelDocument(mesh, new(glbName, mesh.Sha256, true, 0, paint,
                    UseSourceTexture: true, DenseReconstruction: true, FusedReconstruction: true,
                    ReconstructionVersion: int.Parse(version)), Atlas, Atlas);
                project.Title = $"{meta.GetProperty("name").GetString()} · AutoMesh {version}";
                project.PortableModel = textured.Package();
                using var stream = File.Create(Path.ChangeExtension(file, ".odl"));
                OdlArchive.Write(stream, OdlGraphMapper.Capture(project));
            }

            int Material(string label) => Enumerable.Range(0, sourceModel.Materials.Count)
                .FirstOrDefault(index => sourceModel.Material(index).Name == label, -1);
            bool IsLamp(DenseTriangle face) => face.Material >= 0
                && sourceModel.Material(face.Material).Name.StartsWith("Lamp", StringComparison.Ordinal);
            static AutoMeshSurfaceIndex.Face Face(DenseTriangle t) => new(t.A, t.B, t.C);
            static object Bounds(IEnumerable<DenseTriangle> query)
            {
                var vertex = query.SelectMany(t => new[] { t.A, t.B, t.C }).ToArray();
                var size = vertex.Aggregate(Vector3.Max) - vertex.Aggregate(Vector3.Min);
                return new { Width = size.X, Height = size.Y, Length = size.Z };
            }
            static object Normals(IEnumerable<DenseTriangle> reference, AutoMeshSurfaceIndex mesh)
            {
                var errors = new List<float>();
                var total = 0;
                foreach (var face in reference.Select(Face))
                {
                    if (!float.IsFinite(face.Normal.LengthSquared())) continue;
                    total++;
                    if (mesh.Nearest(face.Center, .025f) is not { } found) continue;
                    var dot = Math.Clamp(MathF.Abs(Vector3.Dot(face.Normal, mesh.Normal(found.Triangle))), 0, 1);
                    errors.Add(MathF.Acos(dot) * (180 / MathF.PI));
                }
                errors.Sort();
                return new { Samples = errors.Count, Total = total,
                    P50Degrees = errors.Count > 0 ? (float?)errors[errors.Count / 2] : null,
                    P95Degrees = errors.Count > 0 ? (float?)errors[(int)Math.Ceiling(.95 * errors.Count) - 1] : null };
            }
        }

        void RecordHybrid(string destination,string inferenceRoot,string prior,DenseFit fit,DenseFit normalized,DenseCapture[] input,
            IReadOnlyDictionary<string,DenseCamera> cameras,string? stereo,AutoMeshFusionResult baseline,DenseTriangle[] original,
            AutoMeshLossQualification evaluation,AutoMeshPart? wire)
        {
            var source = Directory.EnumerateDirectories(inferenceRoot,name+"-*").Single();
            var folder = Directory.CreateDirectory(Path.Combine(destination,"hybride-008")).FullName;
            var cloud = Path.Combine(prior,"fused.ply");
            var originalGeometry = StudioModel.ReadAdaptation(StudioModel.WriteAutoMesh(baseline.Parts,provenance:baseline.Report.Surfaces,compact:true))
                .GeometryForQualification(0,0,0).ToArray();
            var cases = new List<object>();
            foreach (var alternative in new[] { "colmap","depth-anything","midas" })
            {
                var elapsed = System.Diagnostics.Stopwatch.StartNew();
                var ai = alternative != "colmap" ? AutoMeshLocalDepth.Open(Path.Combine(source,alternative)) : null;
                if (ai != null)
                    foreach (var view in ai.Views)
                    {
                        var capture = input.Single(c => c.Name == view.Name);
                        var path = Path.Combine(Path.GetDirectoryName(capture.AnchorPath)!,AutoMeshColorStudy.FileName);
                        Assert.Equal(SHA256.HashData(File.ReadAllBytes(path)),SHA256.HashData(File.ReadAllBytes(view.Image)));
                    }
                var hybrid = AutoMeshHybrid.Build(baseline,fit,input,cameras,ai,stereo,cloud,wire,token);
                var raw = StudioModel.WriteAutoMesh(hybrid.Parts,meta.GetProperty("credit").GetString(),hybrid.Provenance,compact:true);
                File.WriteAllBytes(Path.Combine(folder,alternative+".glb"),raw);
                var model = StudioModel.ReadAdaptation(raw);
                var geometry008 = model.GeometryForQualification(0,0,0).ToArray();
                Assert.Equal(original.GroupBy(t => t).ToDictionary(g => g.Key,g => g.Count()),
                    geometry008.Where(t => t.Ua.HasValue).GroupBy(t => t).ToDictionary(g => g.Key,g => g.Count()),new GeometryMultisetComparer());
                Assert.Equal(baseline.Report.FusedContinuity.NonManifoldEdges,hybrid.Report.After.NonManifoldEdges);
                var controls = AutoMeshDenseQualification.Compare(alternative,geometry008,normalized,captures,truth,token)
                    .Where(v => v.Independent).ToArray();
                cases.Add(new { Alternative = alternative, hybrid.Report, FusionSeconds = elapsed.Elapsed.TotalSeconds,
                    Whole = evaluation.Mesh(geometry008,token), Painted = evaluation.Mesh(geometry008.Where(t => t.Ua.HasValue),token),
                    Controls = controls });
                if (alternative != "depth-anything") continue;
                const string glbName = "reconstruction-008.glb";
                var glb = Path.Combine(folder,glbName);
                File.WriteAllBytes(glb,model.Export(glbName,0,0,DrawLivery())[glbName]);
                var painted = StudioModel.Read(glb);
                var material = Assert.Single(Enumerable.Range(0,painted.Materials.Count),
                    i => painted.Material(i).Image.HasValue && painted.Mesh(0,i).HasActiveUvs);
                var mesh = painted.Mesh(0,material);
                var project = MainWindow.BuildStudioModelDocument(mesh,new(glbName,mesh.Sha256,true,0,material,
                    UseSourceTexture:true,DenseReconstruction:true,FusedReconstruction:true,ReconstructionVersion:8),Atlas,Atlas);
                project.Title = $"{meta.GetProperty("name").GetString()} · AutoMesh-008";
                project.PortableModel = painted.Package();
                using var output = File.Create(Path.Combine(folder,"reconstruction-008.odl"));
                OdlArchive.Write(output,OdlGraphMapper.Capture(project));
                CaptureReview(mesh,folder,"008");
            }
            Write(Path.Combine(folder,"qualification-hybride.json"),new { Vehicle = name,
                Baseline = evaluation.Mesh(originalGeometry,token),Cases = cases });
        }

        async Task RecordSurfaceCandidates(string folder, string depthFolder, DenseFit fit,
            IReadOnlyDictionary<string, DenseCamera> cameras, AutoMeshSurfaceIndex.Face[] actual, StudioModel previous)
        {
            var work = Directory.CreateDirectory(Path.Combine(folder, "surfaces-006")).FullName;
            var stack = await AutoMeshSurfaceReconstruction.Compute(surfaceExe!, work, depthFolder, fit, captures, cameras,
                compare: true, Environment.GetEnvironmentVariable("ODL_SURFACE_BENCHMARK_OPEN3D"),
                Environment.GetEnvironmentVariable("ODL_SURFACE_BENCHMARK_SCRIPT"), null, token);
            var expected = new AutoMeshSurfaceIndex(actual);
            var cloud = AutoMeshPly.Read(stack.Cloud.Path, token);
            var errors = cloud.Positions.Select(p => expected.Nearest(fit.Frame.Convert(p))!.Value.Distance * 1000).Order().ToArray();
            var baseline = previous.GeometryForQualification(0, 0, 0).ToArray();
            var all = new List<object>();
            var projectionFrame = fit with { Frame = new(origin, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, 1) };
            var panels = AutoMeshUvPanels.Build(fit, token);
            File.WriteAllText(Path.Combine(work, "contours-uv.svg"), panels.SvgWire, Encoding.UTF8);
            var panelFile = Path.Combine(work, "panneaux-uv.glb");
            File.WriteAllBytes(panelFile, StudioModel.WriteAutoMesh(panels.Parts, provenance: panels.Provenance));
            SaveAlternative(StudioModel.Read(panelFile), work, "reconstruction-006-panneaux");
            all.Add(new
            {
                Method = "Panneaux UV", panels.Report, Continuity = AutoMeshFusion.Continuity(panels.Parts),
                Views = AutoMeshDenseQualification.Compare("Panneaux UV", StudioModel.Read(panelFile).GeometryForQualification(0,0,0).ToArray(),
                    projectionFrame, captures, truth, token),
                ReferenceToMesh = AreaDistances(actual, new AutoMeshSurfaceIndex(panels.Parts.SelectMany(AutoMeshSurfaceIndex.Faces)), token)
            });
            foreach (var extr in stack.Meshes)
            {
                var elapsed = System.Diagnostics.Stopwatch.StartNew();
                var surface = AutoMeshPly.Read(extr.Path, token).Surface(extr.Method, fit.Frame);
                var transferred = AutoMeshSurfaceTransfer.Transfer(surface, fit, token);
                var milliseconds = elapsed.Elapsed.TotalMilliseconds;
                var exported = Path.ChangeExtension(extr.Path, "glb");
                File.WriteAllBytes(exported, StudioModel.WriteAutoMesh(transferred.Parts,
                    $"{meta.GetProperty("credit").GetString()}. AutoMesh-006, méthode {extr.Method}.", transferred.Provenance));
                var model = StudioModel.Read(exported);
                var geometry006 = model.GeometryForQualification(0, 0, 0).ToArray();
                Assert.Equal(surface.Indices.Length / 3, geometry006.Length);
                var viewResults = AutoMeshDenseQualification.Compare(extr.Method, geometry006, projectionFrame, captures, truth, token);
                all.Add(new
                {
                    extr.Method, extr.Seconds, extr.PeakBytes, TransferMs = milliseconds, transferred.Transfer,
                    Continuity = AutoMeshFusion.Continuity(transferred.Parts), Views = viewResults,
                    ReferenceToMesh = AreaDistances(actual, new AutoMeshSurfaceIndex(AutoMeshSurfaceIndex.Faces(surface)), token),
                    MeshToReference = AreaDistances(AutoMeshSurfaceIndex.Faces(surface), expected, token)
                });
                if (transferred.Transfer.TransferredTriangles > 0)
                    SaveAlternative(model, work, "reconstruction-006-" + Path.GetFileNameWithoutExtension(extr.Path));
                if (extr.Method is "Poisson" or "Delaunay")
                {
                    var hybrid = AutoMeshSurfaceTransfer.Compose(surface, fit, captures, cameras, token);
                    var hybridFile = Path.Combine(work, Path.GetFileNameWithoutExtension(extr.Path) + "-hybride.glb");
                    File.WriteAllBytes(hybridFile, StudioModel.WriteAutoMesh(hybrid.Parts, provenance: hybrid.Report.Surfaces));
                    var hybridModel = StudioModel.Read(hybridFile);
                    var triangles = hybridModel.GeometryForQualification(0, 0, 0).ToArray();
                    all.Add(new { Method = extr.Method + " + mesures UV", Continuity = hybrid.Report.FusedContinuity,
                        Views = AutoMeshDenseQualification.Compare(extr.Method + " + mesures UV", triangles, projectionFrame, captures, truth, token),
                        ReferenceToMesh = AreaDistances(actual, new AutoMeshSurfaceIndex(hybrid.Parts.SelectMany(AutoMeshSurfaceIndex.Faces)), token) });
                    SaveAlternative(hybridModel, work, "reconstruction-006-" + Path.GetFileNameWithoutExtension(hybridFile));
                    if (extr.Method == "Poisson")
                    {
                        var runtime = Directory.CreateDirectory(Path.Combine(work, "studio-natif")).FullName;
                        var delivery = await AutoMeshSurfaceDelivery.Build(AutoMeshSurfaceMode.PoissonHybrid, runtime,
                            surfaceExe, null, false, depthFolder, fit, captures, cameras, new Progress<string>(), token);
                        Assert.True(File.Exists(Path.Combine(runtime, "raccords.json")), delivery.Message);
                        Assert.True(File.Exists(Path.Combine(runtime, "carte-acquisition.glb")), delivery.Message);
                        var delivered = StudioModel.Read(delivery.Path).GeometryForQualification(0, 0, 0).ToArray();
                        // Poisson is parallel. The invariant is the exact set of measured faces, regardless of remeshing order.
                        var measured = StudioModel.ReadAdaptation(StudioModel.WriteAutoMesh([fit.Surface]))
                            .GeometryForQualification(0, 0, 0).ToArray();
                        Assert.True(delivered.Length > measured.Length);
                        Assert.Equal(measured.GroupBy(t => t).ToDictionary(g => g.Key, g => g.Count()),
                            delivered.Where(t => t.Ua.HasValue).GroupBy(t => t).ToDictionary(g => g.Key, g => g.Count()),
                            new GeometryMultisetComparer());
                    }
                }
            }
            Write(Path.Combine(work, "comparaison-surfaces.json"), new
            {
                fit.Report.CameraSource, SourceMapDirectory = depthFolder, stack.Cloud, CloudPoints = errors.Length,
                CloudMedianMillimetres = errors[errors.Length / 2], CloudP95Millimetres = errors[(int)(.95 * (errors.Length - 1))],
                Baseline005 = AreaDistances(actual, new AutoMeshSurfaceIndex(baseline.Select(t => new AutoMeshSurfaceIndex.Face(t.A,t.B,t.C))), token),
                Baseline005Views = AutoMeshDenseQualification.Compare("AutoMesh-005", baseline, projectionFrame, captures, truth, token),
                Methods = all
            });
        }

        void SaveAlternative(StudioModel model, string folder, string stem)
        {
            var glb = stem + ".glb";
            var at = Path.Combine(folder, "studio-" + glb);
            File.WriteAllBytes(at, model.Export(glb, 0, 0, DrawLivery())[glb]);
            var textured = StudioModel.Read(at);
            var active = Assert.Single(Enumerable.Range(0, textured.Materials.Count),
                i => textured.Material(i).Image.HasValue && textured.Mesh(0, i).HasActiveUvs);
            var mesh = textured.Mesh(0, active);
            var document = MainWindow.BuildStudioModelDocument(mesh,
                new(Path.GetFileName(at), mesh.Sha256, true, 0, active, UseSourceTexture: true, DenseReconstruction: true,
                    FusedReconstruction: true, ReconstructionVersion: 6), Atlas, Atlas);
            document.Title = $"{meta.GetProperty("name").GetString()} · AutoMesh-006";
            document.PortableModel = textured.Package();
            using var stream = File.Create(Path.Combine(folder, stem + ".odl"));
            OdlArchive.Write(stream, OdlGraphMapper.Capture(document));
            if (stem is "reconstruction-006-poisson-hybride" or "reconstruction-006-delaunay-hybride")
                CaptureReview(mesh, folder, stem);
        }

        Vector3 Wheel(string key)
        {
            var p = meta.GetProperty("wheels").GetProperty(key);
            return new(p[0].GetSingle(), p[1].GetSingle(), p[2].GetSingle());
        }

        (double MedianMillimetres, double PaintedIoU) Record(string method, DenseFit fit)
        {
            var folder = Directory.CreateDirectory(Path.Combine(root, method)).FullName;
            var parts = fit.Surface;
            var rawMesh = Path.Combine(folder, "reconstruction.glb");
            var attribution = $"{meta.GetProperty("credit").GetString()}. Maillage recalculé par AutoMesh-003 depuis des images de calibration. UV xatlas et livrée de qualification.";
            File.WriteAllBytes(rawMesh, StudioModel.WriteAutoMesh([parts], attribution));
            var model = StudioModel.Read(rawMesh);
            Assert.True(model.Mesh(0, 0).HasActiveUvs);
            var texture = DrawLivery();
            File.WriteAllBytes(Path.Combine(folder, "livree-qualification.png"), texture);
            var textured = model.Export("reconstruction-texturee.glb", 0, 0, texture)["reconstruction-texturee.glb"];
            var texturedPath = Path.Combine(folder, "reconstruction-texturee.glb");
            File.WriteAllBytes(texturedPath, textured);
            var texturedModel = StudioModel.Read(texturedPath);
            var paintedMaterial = Assert.Single(Enumerable.Range(0, texturedModel.Materials.Count),
                index => texturedModel.Material(index).Image.HasValue && texturedModel.Mesh(0, index).HasActiveUvs);
            var texturedMesh = texturedModel.Mesh(0, paintedMaterial);
            var binding = new LiveryModel(Path.GetFileName(texturedPath), texturedMesh.Sha256, true, 0, paintedMaterial,
                UseSourceTexture: true, DenseReconstruction: true);
            var document = MainWindow.BuildStudioModelDocument(texturedMesh, binding, Atlas, Atlas);
            document.Title = $"{meta.GetProperty("name").GetString()} · AutoMesh-003";
            document.PortableModel = texturedModel.Package();
            var documentPath = Path.Combine(folder, "reconstruction-texturee.odl");
            using (var stream = File.Create(documentPath))
                OdlArchive.Write(stream, OdlGraphMapper.Capture(document));
            using (var stream = File.OpenRead(documentPath))
            {
                var reopened = OdlArchive.Read(stream).Document;
                Assert.True(reopened.Livery?.Model?.DenseReconstruction);
                Assert.True(StudioModel.ReadBundle(reopened.PortableModel!).Mesh(0, paintedMaterial).HasActiveUvs);
            }
            var projected = model.GeometryForQualification(0, 0, 0).ToArray();
            var errors = fit.Points.Select((p, index) => p is { } sample && !ambiguous[index] && atlas[index] is { } known
                ? (float?)Vector3.Distance(sample.Position, known) * 1000 : null).OfType<float>().Order().ToArray();
            Assert.NotEmpty(errors);
            var median = errors[errors.Length / 2];
            var p95 = errors[(int)Math.Ceiling(.95 * errors.Length) - 1];
            // Both reconstructions are projected through the original cameras in the same metric vehicle frame.
            var evaluation = fit with { Frame = new(origin, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, 1) };
            var measurements = AutoMeshDenseQualification.Compare("AutoMesh-003", projected, evaluation, captures, truth, token);
            var paintedIoU = measurements.Where(m => m.Independent && m.PaintedSilhouetteIoU.HasValue)
                .Select(m => m.PaintedSilhouetteIoU!.Value).DefaultIfEmpty(0).Average();
            using (var points = new BinaryWriter(File.Create(Path.Combine(folder, "observations-uv.ply"))))
            {
                points.Write(Encoding.ASCII.GetBytes("ply\nformat binary_little_endian 1.0\n" +
                    $"element vertex {fit.Report.AcceptedPoints}\nproperty float x\nproperty float y\nproperty float z\n" +
                    "property float u\nproperty float v\nend_header\n"));
                for (var i = 0; i < fit.Points.Length; i++)
                {
                    if (fit.Points[i] is not { } p) continue;
                    var uv = target.Uv(i);
                    points.Write(p.Position.X); points.Write(p.Position.Y); points.Write(p.Position.Z);
                    points.Write(uv.X); points.Write(uv.Y);
                }
            }
            Write(Path.Combine(folder, "mesures.json"), new
            {
                Vehicle = name, Credit = meta.GetProperty("credit").GetString(), ReferenceGeometryTriangles = geometry.Length,
                ReferencePaintTriangles = geometry.Count(t => t.Ua.HasValue),
                Capture = new { Width = ImageWidth, Height = ImageHeight, Filtering = "bilinear", Input = "rendered independent GLB" },
                ReferenceNonAmbiguousAtlasCells = atlas.Where((p, i) => p.HasValue && !ambiguous[i]).Count(),
                TestedAtlasCells = errors.Length, MedianMillimetres = median, P95Millimetres = p95,
                RmsMillimetres = Math.Sqrt(errors.Average(e => (double)e * e)),
                Reconstruction = fit.Report, Views = measurements
            });
            return (median, paintedIoU);
        }
    }

    private sealed class GeometryMultisetComparer : IEqualityComparer<Dictionary<DenseTriangle, int>>
    {
        public bool Equals(Dictionary<DenseTriangle, int>? a, Dictionary<DenseTriangle, int>? b) =>
            a != null && b != null && a.Count == b.Count && a.All(pair => b.GetValueOrDefault(pair.Key) == pair.Value);
        public int GetHashCode(Dictionary<DenseTriangle, int> value) => value.Count;
    }

    private static object AreaDistances(IEnumerable<AutoMeshSurfaceIndex.Face> faces, AutoMeshSurfaceIndex target, CancellationToken token)
    {
        var measured = new List<(float Error, double Area)>();
        double area = 0;
        double within25 = 0;
        double within50 = 0;
        foreach (var face in faces)
        {
            token.ThrowIfCancellationRequested();
            var weight = Vector3.Cross(face.B - face.A, face.C - face.A).Length() / 6d;
            if (weight <= 0) continue;
            Sample((4 * face.A + face.B + face.C) / 6);
            Sample((face.A + 4 * face.B + face.C) / 6);
            Sample((face.A + face.B + 4 * face.C) / 6);
            void Sample(Vector3 p)
            {
                var error = target.Nearest(p)!.Value.Distance * 1000;
                measured.Add((error, weight));
                area += weight;
                if (error <= 25) within25 += weight;
                if (error <= 50) within50 += weight;
            }
        }
        measured.Sort((x,y) => x.Error.CompareTo(y.Error));
        return new { AreaSquareMetres = area, Within25Mm = within25 / area, Within50Mm = within50 / area,
            MedianMillimetres = Percentile(.5), P95Millimetres = Percentile(.95) };

        float Percentile(double percentile)
        {
            double total = 0;
            foreach (var (error, weight) in measured)
            {
                total += weight;
                if (total >= area * percentile) return error;
            }
            return measured[^1].Error;
        }
    }

    private static IEnumerable<(string Name, int Azimuth, int Elevation, bool Holdout)> Poses()
    {
        foreach (var angle in Enumerable.Range(0, 12).Select(i => i * 30)) yield return ($"bas-{angle:000}", angle, 10, false);
        foreach (var angle in Enumerable.Range(0, 8).Select(i => i * 45 + 15)) yield return ($"milieu-{angle:000}", angle, 32, false);
        foreach (var angle in Enumerable.Range(0, 5).Select(i => i * 72 + 10)) yield return ($"haut-{angle:000}", angle, 56, false);
        yield return ("controle-avant", 13, 18, true);
        yield return ("controle-arriere", 197, 15, true);
        yield return ("controle-lateral", 277, 11, true);
        yield return ("controle-dessus", 45, 70, true);
    }

    private static DenseCamera Camera(int angle, int elevation, Vector3? focus = null, float distance = 6.3f)
    {
        var azimuth = angle * MathF.PI / 180;
        var pitch = elevation * MathF.PI / 180;
        var target = focus ?? new Vector3(0, .74f, 0);
        var center = target + distance * new Vector3(MathF.Sin(azimuth) * MathF.Cos(pitch), MathF.Sin(pitch),
            MathF.Cos(azimuth) * MathF.Cos(pitch));
        var forward = Vector3.Normalize(target - center);
        var right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitY));
        var down = Vector3.Cross(forward, right);
        var rotation = Quaternion.CreateFromRotationMatrix(new(right.X, down.X, forward.X, 0,
            right.Y, down.Y, forward.Y, 0, right.Z, down.Z, forward.Z, 0, 0, 0, 0, 1));
        return new(ImageWidth, ImageHeight, 990, 990, ImageWidth / 2d, ImageHeight / 2d, rotation, Vector3.Transform(-center, rotation));
    }

    private static SKBitmap FormView(DenseTriangle[] faces, DenseCamera camera, Vector3 offset, bool mask, CancellationToken token,
        bool neutral = false)
    {
        var bitmap = new SKBitmap(camera.Width, camera.Height, SKColorType.Bgra8888, SKAlphaType.Opaque);
        bitmap.Erase(mask ? SKColors.Black : new SKColor(25, 30, 40));
        var pixels = new byte[bitmap.RowBytes * bitmap.Height];
        System.Runtime.InteropServices.Marshal.Copy(bitmap.GetPixels(), pixels, 0, pixels.Length);
        var depth = new float[camera.Width * camera.Height];
        var light = Vector3.Normalize(new(.35f, .8f, .42f));
        foreach (var face in faces)
        {
            token.ThrowIfCancellationRequested();
            if (Project(face.A) is not { } a || Project(face.B) is not { } b || Project(face.C) is not { } c) continue;
            var n = Vector3.Normalize(Vector3.Cross(face.B - face.A, face.C - face.A));
            var strength = .45f + .55f * MathF.Max(0, Vector3.Dot(n, light));
            AutoMeshDenseQualification.Raster(a.P, b.P, c.P, camera.Width, camera.Height, (x, y, i, j, k) =>
            {
                var previous = y * camera.Width + x;
                var z = i * a.D + j * b.D + k * c.D;
                if (z <= depth[previous]) return;
                depth[previous] = z;
                var p = y * bitmap.RowBytes + x * 4;
                if (mask)
                {
                    pixels[p] = pixels[p + 1] = pixels[p + 2] = 255;
                    return;
                }
                var color = neutral ? new Vector3(179) : new Vector3(100, 116, 135);
                if (!neutral && face.Ua is { } u && face.Ub is { } v && face.Uc is { } w)
                {
                    var uv = (u * (i * a.D) + v * (j * b.D) + w * (k * c.D)) / z;
                    var probe = uv.X + .8f * uv.Y;
                    color = MathF.Abs(probe % .19f - .075f) < .027f ? new(248, 200, 125) : new(148, 77, 65);
                }
                pixels[p] = (byte)(color.Z * strength);
                pixels[p + 1] = (byte)(color.Y * strength);
                pixels[p + 2] = (byte)(color.X * strength);
            });
        }
        System.Runtime.InteropServices.Marshal.Copy(pixels, 0, bitmap.GetPixels(), pixels.Length);
        bitmap.NotifyPixelsChanged();
        return bitmap;

        (Vector2 P, float D)? Project(Vector3 point)
        {
            var p = Vector3.Transform(point + offset, camera.Rotation) + camera.Translation;
            return p.Z > .00001f ? (new((float)(camera.Cx + camera.Fx * p.X / p.Z),
                (float)(camera.Cy + camera.Fy * p.Y / p.Z)), 1 / p.Z) : null;
        }
    }

    private static void Render(DenseTriangle[] geometry, DenseCamera camera, IReadOnlyDictionary<string, byte[]> frames,
        string directory, Vector4[] colors, bool stereo, CancellationToken token)
    {
        var pixels = new RenderPixel[ImageWidth * ImageHeight];
        var light = Vector3.Normalize(new(.35f, .9f, .28f));
        foreach (var t in geometry)
        {
            token.ThrowIfCancellationRequested();
            var a = Project(t.A); var b = Project(t.B); var c = Project(t.C);
            if (a.Rho <= 0 || b.Rho <= 0 || c.Rho <= 0) continue;
            var ab = b.Screen - a.Screen; var ac = c.Screen - a.Screen;
            var det = Cross(ab, ac);
            if (Math.Abs(det) < 1e-6f) continue;
            var left = Math.Clamp((int)MathF.Floor(MathF.Min(a.Screen.X, MathF.Min(b.Screen.X, c.Screen.X))), 0, ImageWidth - 1);
            var right = Math.Clamp((int)MathF.Ceiling(MathF.Max(a.Screen.X, MathF.Max(b.Screen.X, c.Screen.X))), 0, ImageWidth - 1);
            var top = Math.Clamp((int)MathF.Floor(MathF.Min(a.Screen.Y, MathF.Min(b.Screen.Y, c.Screen.Y))), 0, ImageHeight - 1);
            var bottom = Math.Clamp((int)MathF.Ceiling(MathF.Max(a.Screen.Y, MathF.Max(b.Screen.Y, c.Screen.Y))), 0, ImageHeight - 1);
            var normal = Vector3.Normalize(Vector3.Cross(t.B - t.A, t.C - t.A));
            var lighting = (byte)Math.Clamp(128 + 80 * Math.Max(Vector3.Dot(normal, light), 0), 120, 209);
            var anyPaint = t.Ua.HasValue && t.Ub.HasValue && t.Uc.HasValue;
            var ua = t.Ua.GetValueOrDefault() * a.Rho;
            var ub = t.Ub.GetValueOrDefault() * b.Rho;
            var uc = t.Uc.GetValueOrDefault() * c.Rho;
            for (var y = top; y <= bottom; y++)
            for (var x = left; x <= right; x++)
            {
                var offset = new Vector2(x + .5f, y + .5f) - a.Screen;
                var w1 = Cross(offset, ac) / det;
                var w2 = Cross(ab, offset) / det;
                var w0 = 1 - w1 - w2;
                if (Math.Min(w0, Math.Min(w1, w2)) < 0) continue;
                var rho = w0 * a.Rho + w1 * b.Rho + w2 * c.Rho;
                var at = y * ImageWidth + x;
                if (rho <= pixels[at].Depth) continue;
                pixels[at] = new(rho, (w0 * ua + w1 * ub + w2 * uc) / rho, anyPaint, lighting, t.Material);
            }
        }
        var addresses = new TexturePixel[pixels.Length];
        for (var i = 0; i < pixels.Length; i++)
        {
            if (!pixels[i].CanPaint) continue;
            var u = Math.Clamp(pixels[i].Uv.X * Atlas - .5f, 0, Atlas - 1);
            var v = Math.Clamp(pixels[i].Uv.Y * Atlas - .5f, 0, Atlas - 1);
            var x = (int)u;
            var y = (int)v;
            var x2 = Math.Min(x + 1, Atlas - 1);
            var y2 = Math.Min(y + 1, Atlas - 1);
            addresses[i] = new(18 + (y * Atlas + x) * 4, 18 + (y * Atlas + x2) * 4,
                18 + (y2 * Atlas + x) * 4, 18 + (y2 * Atlas + x2) * 4, u - x, v - y);
        }
        using var image = new SKBitmap(ImageWidth, ImageHeight, SKColorType.Rgba8888, SKAlphaType.Opaque);
        var rgba = image.GetPixelSpan();
        foreach (var (name, texture) in frames)
        {
            token.ThrowIfCancellationRequested();
            for (var i = 0; i < pixels.Length; i++)
            {
                var p = pixels[i];
                var at = i * 4;
                if (p.CanPaint)
                {
                    var address = addresses[i];
                    rgba[at] = (byte)(11 + p.Neutral * Sample(texture, address, 2) / 255);
                    rgba[at + 1] = (byte)(13 + (p.Neutral - 6) * Sample(texture, address, 1) / 255);
                    rgba[at + 2] = (byte)(15 + (p.Neutral - 9) * Sample(texture, address, 0) / 255);
                }
                else
                {
                    var grey = p.Depth > 0 ? (byte)(p.Neutral / 6) : (byte)68;
                    rgba[at] = rgba[at + 1] = rgba[at + 2] = grey;
                }
                rgba[at + 3] = 255;
            }
            Save(name + ".png");
        }
        for (var i = 0; i < pixels.Length; i++)
            rgba[i * 4] = rgba[i * 4 + 1] = rgba[i * 4 + 2] = pixels[i].Depth > 0 ? (byte)255 : (byte)0;
        Save("silhouette.png");
        for (var i = 0; i < pixels.Length; i++)
            rgba[i * 4] = rgba[i * 4 + 1] = rgba[i * 4 + 2] = pixels[i].CanPaint ? (byte)255 : (byte)0;
        Save("surface-peinte.png");
        for (var i = 0; i < pixels.Length; i++)
        {
            var p = pixels[i];
            var baseColor = p.Depth > 0 && (uint)p.Material < colors.Length ? colors[p.Material] : new Vector4(.12f);
            var lightAmount = p.Depth > 0 ? p.Neutral / 208f : 1;
            if (stereo && p.Depth > 0)
            {
                // Stable, surface-anchored microcontrast for the stereo fixture, with no change to depth or calibration inputs.
                var ray = new Vector3((float)((i % ImageWidth + .5 - camera.Cx) / camera.Fx),
                    (float)((i / ImageWidth + .5 - camera.Cy) / camera.Fy), 1);
                var world = camera.Center + Vector3.Transform(ray, Quaternion.Conjugate(camera.Rotation)) / p.Depth;
                var pattern = MathF.Sin(Vector3.Dot(world, new(197, 149, 83)))
                    * MathF.Sin(Vector3.Dot(world, new(61, -127, 103))) + .45f * MathF.Cos(Vector3.Dot(world, new(-83, 87, 67)));
                baseColor += new Vector4(.016f * (1.45f + pattern));
                lightAmount *= .90f + .12f * pattern;
            }
            rgba[i * 4] = Channel(baseColor.X, lightAmount);
            rgba[i * 4 + 1] = Channel(baseColor.Y, lightAmount);
            rgba[i * 4 + 2] = Channel(baseColor.Z, lightAmount);
        }
        Save(AutoMeshColorStudy.FileName);

        static byte Channel(float value, float lightAmount) => (byte)(255 * MathF.Pow(Math.Clamp(value * lightAmount, 0, 1), 1 / 2.2f));
        void Save(string name)
        {
            image.NotifyPixelsChanged();
            using var png = image.Encode(SKEncodedImageFormat.Png, 100);
            using var stream = File.Create(Path.Combine(directory, name));
            png.SaveTo(stream);
        }
        (Vector2 Screen, float Rho) Project(Vector3 point)
        {
            var p = Vector3.Transform(point, camera.Rotation) + camera.Translation;
            var inverse = 1 / p.Z;
            return (new((float)(camera.Cx + camera.Fx * p.X * inverse), (float)(camera.Cy + camera.Fy * p.Y * inverse)), inverse);
        }
        static float Cross(Vector2 u, Vector2 v) => u.X * v.Y - u.Y * v.X;
        static float Sample(byte[] texture, TexturePixel p, int channel)
        {
            var t = texture[p.TopLeft + channel];
            var b = texture[p.BottomLeft + channel];
            var top = t + (texture[p.TopRight + channel] - t) * p.X;
            var bottom = b + (texture[p.BottomRight + channel] - b) * p.X;
            return top + (bottom - top) * p.Y;
        }
    }

    private static byte[] DrawLivery()
    {
        using var image = new SKBitmap(Atlas, Atlas);
        using var canvas = new SKCanvas(image);
        canvas.Clear(new SKColor(20, 42, 69));
        using var paint = new SKPaint { Color = new SKColor(219, 80, 31), IsAntialias = true };
        using var font = new SKFont(SKTypeface.Default, 52);
        for (var row = 0; row < 8; row++)
        for (var column = 0; column < 8; column++)
        {
            var x = column * 128f;
            var y = row * 128f;
            paint.Color = new(228, (byte)(140 - 13 * row), (byte)(28 + 20 * column));
            canvas.DrawRect(x, y, 128, 16, paint);
            paint.Color = new(245, 247, 252);
            canvas.DrawText($"{(char)('A' + row)}{column}", x + 24, y + 78, SKTextAlign.Left, font, paint);
        }
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }

    private static void WriteCameras(string directory, IReadOnlyDictionary<string, DenseCamera> cameras)
    {
        var first = cameras.Values.First();
        File.WriteAllText(Path.Combine(directory, "cameras.txt"),
            FormattableString.Invariant($"1 PINHOLE {first.Width} {first.Height} {first.Fx} {first.Fy} {first.Cx} {first.Cy}\n"));
        using var text = File.CreateText(Path.Combine(directory, "images.txt"));
        var i = 0;
        foreach (var (name, p) in cameras)
        {
            var q = p.Rotation;
            var t = p.Translation;
            text.WriteLine(FormattableString.Invariant($"{++i} {q.W:R} {q.X:R} {q.Y:R} {q.Z:R} {t.X:R} {t.Y:R} {t.Z:R} 1 {name}/ancre.png"));
            text.WriteLine();
        }
    }

    private static void Write<T>(string path, T data) => File.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(data, Json));
}
