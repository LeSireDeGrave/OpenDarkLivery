// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using OpenDarkLivery.Candidate.Services;
using SkiaSharp;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class AutoMeshComponentReviewTests
{
    [Fact]
    public void QualifyAdditionalNativeParts018()
    {
        var lab = Environment.GetEnvironmentVariable("ODL_UV_TRANSFER_LAB");
        var output = Environment.GetEnvironmentVariable("ODL_UV_TRANSFER_OUTPUT");
        if (lab == null || output == null || Environment.GetEnvironmentVariable("ODL_COMPONENT_REVIEW_018") != "1") return;
        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(8));
        var token = limit.Token;
        foreach (var tag in new[] { "gt-race-car-ff04e5c7", "executive-sedan-9ebe1895" })
        {
            var input = Path.Combine(lab, "verified", tag);
            var folder = Directory.CreateDirectory(Path.Combine(output, "composants", tag)).FullName;
            var reference = Path.Combine(input, "reference-atlas.glb");
            using var metadata = JsonDocument.Parse(File.ReadAllBytes(Path.ChangeExtension(reference, ".json")));
            var info = metadata.RootElement;
            var kit = Directory.EnumerateDirectories(input, "Mire-*").Single();
            var session = JsonSerializer.Deserialize<DenseSession>(File.ReadAllBytes(Path.Combine(kit, "session.json")))!;
            var cameras = AutoMeshDenseCameras.ReadColmap(Path.Combine(input, "cameras-verite"));
            var target = new DenseTarget("qualification", tag, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(reference))), 1024, 1024, 4);
            var captures = session.Poses.Select(pose =>
            {
                var location = AutoMeshDenseSession.PoseDirectory(kit, pose.Name);
                return AutoMeshDensePattern.Read(location, target, pose.Holdout, token) with { CloseUp = pose.CloseUp };
            }).ToArray();
            var fit = AutoMeshDense.Reconstruct(target, captures, cameras, session.Marks, session.Wheelbase, session.ScaleSource,
                "Caméras de la recette 017", null, token);
            var prior = Path.Combine(input, "composants-017", tag.StartsWith("gt", StringComparison.Ordinal)
                ? "reconstruction-017.glb" : "reconstruction-016.glb");
            var baseline = StudioModel.Read(prior);
            var priorTriangles = baseline.GeometryForQualification(0, 0, 0).ToArray();
            var paint = Part("Carrosserie conservée", priorTriangles.Where(t => t.Ua.HasValue));
            Assert.NotNull(paint);
            var authorized = StudioModel.Read(reference);
            var source = authorized.GeometryForQualification(0, info.GetProperty("material").GetInt32(), 0).ToArray();
            var gt = tag.StartsWith("gt", StringComparison.Ordinal);
            var glass = source.Where(t => t.Material >= 0 && authorized.Material(t.Material).Name == "Glass")
                .Where(t => !(VehicleUvSurfaceMatch.Face(t).Center.Z > .3f
                    && Math.Abs(VehicleUvSurfaceMatch.Face(t).Center.X) < .62f)).ToArray();
            var rear = glass.Where(t => VehicleUvSurfaceMatch.Face(t).Center.Z < 0
                && Math.Abs(VehicleUvSurfaceMatch.Face(t).Normal.X) < .55f).ToArray();
            var sides = glass.Except(rear).ToArray();
            var results = new Dictionary<string, object>();
            foreach (var piece in new[] { GlassComponent.Rear, GlassComponent.Left, GlassComponent.Right })
            {
                var earlier = Part(piece.Name, priorTriangles.Where((_, i) => baseline.TriangleObject(i).StartsWith(piece.Name, StringComparison.Ordinal)));
                var detail = piece with { PitchFactor = .39f };
                var truth = piece.Side == 0 ? rear : sides.Where(t => VehicleUvSurfaceMatch.Face(t).Center.X * piece.Side > .40f).ToArray();
                TryPart(piece.Mask, piece.Name, 10, earlier, captures, truth, detail);
            }
            DeriveMasks("piece-headlight.png", "Optiques avant", 12, (_, material, t) =>
                gt ? material == "Lamp" : IsLamp(material) && VehicleUvSurfaceMatch.Face(t).Center.Z > 1);
            DeriveMasks("piece-taillight.png", "Feux arrière", 13, (_, material, t) =>
                gt ? material == "Lamp_Red" : IsLamp(material) && VehicleUvSurfaceMatch.Face(t).Center.Z < -1);
            DeriveMasks("piece-wheel-front-left.png", "Pneumatique avant gauche", 3, (name, material, _) =>
                name == "Wheel_FL" && (material.StartsWith("Tyre", StringComparison.Ordinal) || material is "Sidewall" or "Tread_Car"));
            DeriveMasks("piece-rim-front-left.png", "Jante avant gauche", 4, (name, material, _) =>
                name == "Wheel_FL" && (material.StartsWith("Rim_", StringComparison.Ordinal) || material is "Alloy" or "Alloy_Dark" or "Cap"));
            DeriveMasks("piece-mirror.png", "Miroirs extérieurs", 8, (name, material, _) =>
                name == "Body" && material is "Mirror" or "Mirror_Case");
            File.WriteAllBytes(Path.Combine(folder, "qualification-composants.json"),
                JsonSerializer.SerializeToUtf8Bytes(new { Credit = info.GetProperty("credit").GetString(),
                    Baseline = Path.GetFileName(prior), Components = results }, new JsonSerializerOptions { WriteIndented = true }));

            void DeriveMasks(string mask, string label, int material, Func<string, string, DenseTriangle, bool> selection)
            {
                var component = source.Where((t, i) => t.Material >= 0
                    && selection(authorized.TriangleObject(i), authorized.Material(t.Material).Name, t)).ToArray();
                if (component.Length == 0) return;
                var observed = new List<DenseCapture>();
                foreach (var c in captures.Where(c => !c.CloseUp))
                {
                    var directory = Directory.CreateDirectory(Path.Combine(folder, "contours-autorisés", c.Name)).FullName;
                    if (RenderMask(component, cameras[c.Name], Path.Combine(directory, mask)))
                        observed.Add(c with { AnchorPath = Path.Combine(directory, "ancre.png") });
                }
                var oldGeometry = priorTriangles.Where((t, i) => t.Material == material && (material is not (3 or 4)
                    || baseline.TriangleObject(i).Contains(AutoMeshDense.WheelLabel(DenseWheel.FrontLeft), StringComparison.Ordinal)));
                TryPart(mask, label, material, Part(label, oldGeometry), observed.ToArray(), component);
            }

            void TryPart(string mask, string label, int material, AutoMeshPart? old, DenseCapture[] views,
                DenseTriangle[] truth, GlassComponent? piece = null)
            {
                var candidate = AutoMeshComponentReview.Build(fit, views, cameras, [paint!], old, label + " · 018",
                    mask, material, .0125f, token, piece);
                var referenceFaces = truth.Select(t => new AutoMeshSurfaceIndex.Face(
                    fit.Frame.Convert(t.A), fit.Frame.Convert(t.B), fit.Frame.Convert(t.C))).ToArray();
                var baselineP95 = old == null ? null : SymmetricP95(old, referenceFaces, token);
                var candidateP95 = candidate.Candidate == null ? null : SymmetricP95(candidate.Candidate, referenceFaces, token);
                var shapeQualified = candidateP95 is { } p95 && p95 <= 25 && (baselineP95 == null || p95 <= baselineP95 + .05);
                results[label] = new { ContoursAndContactQualified = candidate.Qualified, ShapeQualified = shapeQualified,
                    Selected = candidate.Qualified && shapeQualified, candidate.Reason, candidate.Intersections, candidate.ContactP95Millimetres,
                    BaselineP95Millimetres = baselineP95, CandidateP95Millimetres = candidateP95,
                    Triangles = candidate.Candidate?.Indices.Length / 3, candidate.Views };
                if (candidate.Candidate is { } part)
                    File.WriteAllBytes(Path.Combine(folder, Path.GetFileNameWithoutExtension(mask) + ".glb"),
                        StudioModel.WriteAutoMesh([part], info.GetProperty("credit").GetString(), compact: true));
            }
        }

        static bool IsLamp(string material) => material.StartsWith("Lens", StringComparison.Ordinal)
            || material.StartsWith("Lamp_", StringComparison.Ordinal) || material.StartsWith("LED", StringComparison.Ordinal)
            || material is "Projector" or "Reflector";
    }

    private static double? SymmetricP95(AutoMeshPart part, AutoMeshSurfaceIndex.Face[] reference, CancellationToken token)
    {
        if (reference.Length == 0) return null;
        var candidate = AutoMeshSurfaceIndex.Faces(part).ToArray();
        return Math.Max(OneWay(reference, new(candidate)), OneWay(candidate, new(reference)));

        double OneWay(AutoMeshSurfaceIndex.Face[] source, AutoMeshSurfaceIndex target)
        {
            var samples = new List<(double Distance, double Area)>(source.Length);
            double total = 0;
            foreach (var face in source)
            {
                token.ThrowIfCancellationRequested();
                var area = Vector3.Cross(face.B - face.A, face.C - face.A).Length() / 2d;
                if (area <= 0) continue;
                samples.Add((target.Nearest(face.Center)!.Value.Distance * 1000, area));
                total += area;
            }
            samples.Sort((a, b) => a.Distance.CompareTo(b.Distance));
            double sum = 0;
            foreach (var sample in samples)
                if ((sum += sample.Area) >= total * .95) return sample.Distance;
            return 0;
        }
    }

    private static bool RenderMask(DenseTriangle[] component, DenseCamera camera, string output)
    {
        var pixels = new SKColor[camera.Width * camera.Height];
        Array.Fill(pixels, SKColors.Black);
        var total = 0;
        foreach (var face in component)
        {
            if (camera.Project(face.A) is not { } a || camera.Project(face.B) is not { } b || camera.Project(face.C) is not { } c) continue;
            AutoMeshDenseQualification.Raster(a, b, c, camera.Width, camera.Height, (x, y, _, _, _) =>
            {
                pixels[y * camera.Width + x] = SKColors.White;
                total++;
            });
        }
        if (total == 0) return false;
        using var image = new SKBitmap(camera.Width, camera.Height, SKColorType.Bgra8888, SKAlphaType.Opaque) { Pixels = pixels };
        File.WriteAllBytes(output, StudioMediaRenderer.Encode(image, false));
        return true;
    }

    private static AutoMeshPart? Part(string name, IEnumerable<DenseTriangle> triangles)
    {
        var points = new List<Vector3>();
        var byPoint = new Dictionary<Vector3, uint>();
        var indices = new List<uint>();
        foreach (var t in triangles)
        {
            Add(t.A); Add(t.B); Add(t.C);
        }
        return indices.Count == 0 ? null : new(name, 0, points.ToArray(), new Vector3[points.Count], null, indices.ToArray());

        void Add(Vector3 point)
        {
            if (!byPoint.TryGetValue(point, out var index))
            {
                index = (uint)points.Count;
                byPoint.Add(point, index);
                points.Add(point);
            }
            indices.Add(index);
        }
    }
}
