// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using OpenDarkLivery.Candidate.Services;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class AutoMesh005Tests
{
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
    }
}
