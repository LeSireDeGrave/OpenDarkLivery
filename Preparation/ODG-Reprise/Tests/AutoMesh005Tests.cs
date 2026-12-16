// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Services;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class AutoMesh005Tests
{
    [Fact]
    public void FamilyStructuresAreClosedAndRetainDimensionProvenance()
    {
        var atlas = new DenseTarget("acr", "Peugeot306IIMaxi", new string('A', 64), 4096, 4096);
        var target = WorkshopCatalog.Resolve(atlas.Game, "Kit Car", atlas.Vehicle);
        var profile = AutoMeshFormProfile.Default(atlas, target);
        Assert.Equal(AutoMeshBodyFamily.RallyHatchback, profile.Family);
        Assert.Equal(1.835f, profile.Measure(AutoMeshFormDimension.Width)!.Value);
        Assert.Null(profile.Measure(AutoMeshFormDimension.FrontFenderWidth));
        Assert.Throws<InvalidDataException>(() => profile.Validate(atlas with { Width = 1024, Height = 1024 }));
        foreach (var family in Enum.GetValues<AutoMeshBodyFamily>())
        {
            var shell = AutoMeshFormStructure.Build(profile with { Family = family });
            Assert.All(shell.Parts, part => Assert.Null(part.Uvs));
            Assert.Equal(0, AutoMeshFusion.Continuity(shell.Parts).BoundaryEdges);
            Assert.Contains(shell.Cotes, measure => measure.Dimension == AutoMeshFormDimension.Height && measure.Estimated);
            foreach (var (left, right) in shell.Parts.Take(6).Zip(shell.Parts.Skip(1).Take(5)))
            {
                Assert.Equal(left.Points.TakeLast(48), right.Points.Take(48));
                Assert.Equal(left.Normals.TakeLast(48), right.Normals.Take(48));
            }
        }
    }

    [Fact]
    public void AutomotiveGuidesShareTangentsAndKeepTheirMeasuredExtrema()
    {
        var stations = new[] { -2f, -.8f, .5f, 1.8f };
        var guides = new[] { new Vector3(.65f, .52f, .88f), new(.89f, .94f, .74f),
            new(.98f, 1.31f, .69f), new(.71f, .61f, .85f) };
        var curve = new AutoMeshGuideCurve(stations, guides);
        Assert.Equal(curve.Sample(0, 1), curve.Sample(1, 0));
        Assert.True(curve.Sample(1, 0).Slope.X > .02f);
        Assert.Equal(0, curve.Sample(1, 1).Slope.Y);
        for (var segment = 0; segment < guides.Length - 1; segment++)
        {
            var minimum = Vector3.Min(guides[segment], guides[segment + 1]);
            var maximum = Vector3.Max(guides[segment], guides[segment + 1]);
            for (var step = 0; step <= 40; step++)
            {
                var (value, _) = curve.Sample(segment, step / 40f);
                for (var axis = 0; axis < 3; axis++)
                    Assert.InRange(value[axis], minimum[axis] - 1e-6f, maximum[axis] + 1e-6f);
            }
        }
    }

    [Fact]
    public void CurvesReducePanelNoiseAndPreserveBordersPaintAndUvTopology()
    {
        const int size = 11;
        const float spacing = .02f;
        var points = new Vector3[size * size];
        var normals = Enumerable.Repeat(Vector3.UnitY, points.Length).ToArray();
        var faces = new List<uint>();
        for (var row = 0; row < size; row++)
        for (var column = 0; column < size; column++)
        {
            var a = row * size + column;
            var x = (column - size / 2) * spacing;
            var z = (row - size / 2) * spacing;
            points[a] = new(x, Height(x, z) + ((a % 2 == 0) ? .0012f : -.0012f), z);
            if (row == size - 1 || column == size - 1) continue;
            faces.AddRange([(uint)a, (uint)(a + size), (uint)(a + 1),
                (uint)(a + 1), (uint)(a + size), (uint)(a + size + 1)]);
        }
        var original = new AutoMeshPart("Panneau courbe", 8, points, normals, null, faces.ToArray());
        var (fit, report) = AutoMeshPanelCurvature.Fit(original, spacing, CancellationToken.None,
            nearPaint: point => point.X == 0 && point.Z == 0);
        Assert.Same(original.Indices, fit.Indices);
        Assert.Equal(AutoMeshFusion.Continuity([original]), AutoMeshFusion.Continuity([fit]));
        Assert.InRange(report.MaxDisplacementMetres, 1e-6f, .2f * spacing + 1e-6f);
        Assert.True(report.MovedVertices > 0);
        Assert.True(Residual(fit.Points) < .75 * Residual(points));
        for (var i = 0; i < points.Length; i++)
            if (i < size || i >= points.Length - size || i % size == 0 || i % size == size - 1 || i == points.Length / 2)
                Assert.Equal(points[i], fit.Points[i]);
        Assert.Same(original, AutoMeshPanelCurvature.Fit(original, spacing, CancellationToken.None, validFace: _ => false).Mesh);
        var paint = original with { Uvs = points.Select(point => new Vector2(point.X, point.Z)).ToArray() };
        Assert.Same(paint, AutoMeshPanelCurvature.Fit(paint, spacing, CancellationToken.None).Mesh);

        static float Height(float x, float z) => .7f * x * x + .4f * z * z;
        static double Residual(Vector3[] surface) =>
            Math.Sqrt(surface.Average(point => Math.Pow(point.Y - Height(point.X, point.Z), 2)));
    }

    [Fact]
    public void SimulatorProjectsKeepOfficialAtlasAndPrepareEditableRallyFamily()
    {
        var folder = Environment.GetEnvironmentVariable("ODL_FORM_PREPARATION_OUTPUT");
        if (folder == null) return;
        using var porscheFile = File.OpenRead(Environment.GetEnvironmentVariable("ODL_FORM_PORSCHE_PROJECT")!);
        var porsche = OdlArchive.Read(porscheFile).Document.Livery!;
        var lmu = WorkshopCatalog.Resolve(porsche.Game, porsche.VehicleClass, porsche.Vehicle);
        Assert.True(lmu.IsPorscheRsr);
        Assert.Equal("lmu", porsche.Game);
        Assert.Equal((4096, 4096), (porsche.Width, porsche.Height));
        var porscheProfile = AutoMeshFormProfile.Default(DenseTarget.For(porsche), lmu);
        Assert.Equal(2.513f, porscheProfile.Measure(AutoMeshFormDimension.Wheelbase)!.Value);
        File.WriteAllBytes(Path.Combine(folder, "LMU-Porsche-911-RSR-19-cotes.json"), porscheProfile.Encode());

        using var rallyFile = File.OpenRead(Environment.GetEnvironmentVariable("ODL_FORM_RALLY_PROJECT")!);
        var rally = OdlArchive.Read(rallyFile).Document.Livery!;
        Assert.Equal("acr", rally.Game);
        Assert.Equal("Peugeot306IIMaxi", rally.Vehicle);
        Assert.Equal((4096, 4096), (rally.Width, rally.Height));
        var template = DenseTarget.For(rally);
        var profile = AutoMeshFormProfile.Default(template, WorkshopCatalog.Resolve(rally.Game, rally.VehicleClass, rally.Vehicle));
        var compact = AutoMeshFormStructure.Build(profile);
        var path = Path.Combine(folder, "Compacte-de-rallye-base-estimee.glb");
        File.WriteAllBytes(path, StudioModel.WriteAutoMesh(compact.Parts, compact: true));
        File.WriteAllBytes(Path.Combine(folder, "Rally-Peugeot-306-II-cotes.json"), profile.Encode());
        File.WriteAllBytes(Path.Combine(folder, "Compacte-de-rallye-cotes-effectives.json"),
            (profile with { Measures = compact.Cotes }).Encode());
        var model = StudioModel.Read(path);
        var mesh = model.Mesh(0, 0, false);
        Assert.False(mesh.HasActiveUvs);
        var doc = MainWindow.BuildStudioModelDocument(mesh, new(Path.GetFileName(path), mesh.Sha256, false, 0, 0), 1024, 1024);
        doc.Title = "Compacte de rallye · base familiale estimée";
        doc.PortableModel = model.Package();
        var project = Path.ChangeExtension(path, ".odl");
        using (var stream = File.Create(project)) OdlArchive.Write(stream, OdlGraphMapper.Capture(doc));
        using var reopen = File.OpenRead(project);
        Assert.Equal("studio3d", OdlArchive.Read(reopen).Document.Livery?.Game);
    }

    [Fact]
    public void FusesTwoCalibratedDepthMapsAndKeepsControlViewsIndependent()
    {
        var root = Directory.CreateTempSubdirectory("odl-depth-test-");
        try
        {
            var plane = Plane(.08f);
            var measured = Plane(2) with { Points = Plane(2).Points.Select(p => p + Vector3.UnitX * 3).ToArray() };
            var frame = new DenseFrame(Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, 1);
            var fit = new DenseFit(measured, [], null!, frame);
            var hull = new AutoMeshHullResult(plane, .025, ["gauche", "droite"]);
            var cameras = new Dictionary<string, DenseCamera>();
            var captures = new List<DenseCapture>();
            Add("gauche", -.23f, false, 2);
            Add("droite", .23f, false, 2);
            Add("controle", .48f, true, 1.78f);
            var result = AutoMeshDepthFusion.Fuse(root.FullName, fit, hull, captures, cameras, CancellationToken.None);
            Assert.Equal(2, result.Report.Cards);
            Assert.Equal(4, result.Report.SupportedVertices);
            Assert.All(result.Hull.Surface.Points, p => Assert.InRange(Math.Abs(p.Z), 0, .0001f));
            Assert.Equal(.08f, hull.Surface.Points[0].Z);
            File.WriteAllBytes(Path.Combine(root.FullName, "droite.png.geometric.bin"), "16&16&1&"u8.ToArray());
            Assert.Throws<InvalidDataException>(() =>
                AutoMeshDepthFusion.Fuse(root.FullName, fit, hull, captures, cameras, CancellationToken.None));

            void Add(string view, float x, bool holdout, float z)
            {
                var rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI);
                var camera = new DenseCamera(64, 64, 90, 90, 32, 32, rotation, Vector3.Transform(new Vector3(-x, 0, -2), rotation));
                cameras.Add(view, camera);
                captures.Add(new(view, Path.Combine(root.FullName, view, "ancre.png"), 64, 64,
                    new Dictionary<int, DenseObservation>(), 0, 1, holdout));
                using var stream = File.Create(Path.Combine(root.FullName, view + ".png.geometric.bin"));
                stream.Write("64&64&1&"u8);
                using var writer = new BinaryWriter(stream);
                for (var i = 0; i < 64 * 64; i++) writer.Write(z);
            }
        }
        finally { root.Delete(recursive: true); }

        static AutoMeshPart Plane(float z) => new("carte", 8,
            [new(-.015f,-.015f,z), new(.015f,-.015f,z), new(.015f,.015f,z), new(-.015f,.015f,z)],
            [Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ], null, [0,1,2,0,2,3]);
    }

    [Fact]
    public void EditsApproximateVertexAndRetainsFrozenUvPositionsAndSource()
    {
        var observed = new AutoMeshPart("mesure", 0, [Vector3.Zero, Vector3.UnitX, Vector3.UnitY],
            [Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ], [Vector2.Zero, Vector2.UnitX, Vector2.UnitY], [0, 1, 2]);
        var approximate = new AutoMeshPart("complément", 8, [Vector3.Zero, -Vector3.UnitX, -Vector3.UnitY],
            [Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ], null, [0, 1, 2]);
        var labels = new Dictionary<string, AutoMeshSurfaceInfo>
        {
            [observed.Name] = new(AutoMeshEvidence.ObservedUv, AutoMeshVehiclePart.Hood, AutoMeshMaterialFamily.BodyPaint, .6f, "mire", true, false),
            [approximate.Name] = new(AutoMeshEvidence.ApproximateEnvelope, AutoMeshVehiclePart.Fender, AutoMeshMaterialFamily.Unspecified, 0, "test", false, false)
        };
        var original = StudioModel.ReadAdaptation(StudioModel.WriteAutoMesh([observed, approximate], provenance: labels));
        var move = new Vector3(0, 0, .025f);
        Assert.Throws<InvalidDataException>(() => original.CorrectAutoMesh(new(0, Vector3.UnitY, move, 0, 0, null)));
        Assert.Throws<InvalidDataException>(() => original.CorrectAutoMesh(new(1, Vector3.UnitX, move, 0, 0, null)));
        var edit = original.CorrectAutoMesh(new(1, Vector3.UnitY, move, 0, 0, "Aile ajustée"));
        Assert.Equal(1, edit.Moved);
        var corrected = StudioModel.ReadAdaptation(edit.Glb);
        var before = original.GeometryForQualification(0, 0, 0).ToArray();
        var after = corrected.GeometryForQualification(0, 0, 0).ToArray();
        Assert.Equal(before[0], after[0]);
        Assert.Equal(before[1].B + move, after[1].B);
        Assert.Equal(before[1].A, after[1].A);
        Assert.Null(after[1].Ua);
        Assert.Contains(corrected.Mesh(0, 0).Faces, face => face.Surface == "Aile ajustée");

        var cage = original.CorrectAutoMesh(new(1, Vector3.UnitY, Vector3.Zero, 0, 0, null,
            AutoMeshEditSelection.Panel, CageOffsets: Enumerable.Repeat(move, 8).ToArray(),
            Anchors: [new(1, Vector3.UnitZ)]));
        Assert.Equal(1, cage.Moved);
        var caged = StudioModel.ReadAdaptation(cage.Glb).GeometryForQualification(0, 0, 0).ToArray();
        Assert.Equal(before[0], caged[0]);
        Assert.Equal(before[1].B + move, caged[1].B);
        Assert.Equal(before[1].C, caged[1].C);
    }
}
