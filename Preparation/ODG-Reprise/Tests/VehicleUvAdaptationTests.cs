// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using System.Threading;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class VehicleUvAdaptationTests
{
    [Fact]
    public void ReferenceMatchCrossesQuantizationCellsAndRejectsConflictingUvs()
    {
        var points = new[] { new Vector3(.500037f, 0, .499997f), new(1, 0, .5f), new(.5f, 1, .5f) };
        var paint = new AutoMeshPart("Référence", 0, points, Enumerable.Repeat(Vector3.UnitZ, 3).ToArray(),
            [new(0, 0), new(.4f, 0), new(0, .4f)], [0, 1, 2]);
        var sourcePart = paint with
        {
            Name = "Source",
            Points = [new(.500043f, 0, .500003f), points[1], points[2]],
            Uvs = null,
            Indices = [2, 0, 1]
        };
        var reference = StudioModel.ReadAdaptation(StudioModel.WriteAutoMesh([paint]));
        var source = StudioModel.ReadAdaptation(StudioModel.WriteAutoMesh([sourcePart]));
        var result = VehicleUvReferenceMatch.Apply(source, reference, 0, 0, CancellationToken.None);
        Assert.Equal(1, result.ReferenceFaces);
        Assert.Equal(1, result.MatchedSourceFaces);
        Assert.Equal(0, result.Ambiguous);
        var expected = Assert.Single(reference.GeometryForQualification(0, 0, 0));
        var actual = Assert.Single(StudioModel.ReadAdaptation(result.Glb).GeometryForQualification(result.UvSet, 0, 0));
        Assert.Equal((expected.Uc, expected.Ua, expected.Ub), (actual.Ua, actual.Ub, actual.Uc));
        Assert.Equal((sourcePart.Points[2], sourcePart.Points[0], sourcePart.Points[1]), (actual.A, actual.B, actual.C));

        var overlap = paint with { Name = "Autre atlas", Uvs = paint.Uvs!.Select(uv => uv + new Vector2(.5f)).ToArray() };
        var ambiguous = StudioModel.ReadAdaptation(StudioModel.WriteAutoMesh([paint, overlap]));
        Assert.Throws<InvalidDataException>(() => VehicleUvReferenceMatch.Apply(source, ambiguous, 0, 0, CancellationToken.None));
    }

    [Fact]
    public void AddsIndependentUvAndKeepsGeometryAndMaterialBindings()
    {
        using var sample = new Fixture();
        var result = VehicleUvAdaptation.Apply(sample.Source, sample.Mesh, sample.Atlas, sample.Plan);
        Assert.Equal(2, result.MappedIslands);
        Assert.Equal(2, result.TotalIslands);
        Assert.Equal(2, result.ControlledIslands);
        Assert.Equal(1, result.Reflections);
        Assert.Equal(1, result.Seams);
        Assert.True(result.MaxSeamGap > 300);
        Assert.InRange(result.MaxCheckError!.Value, 0, .002);
        Assert.InRange(result.MaxDistortion, 1, 1.002);
        Assert.Equal(0, result.MissingMaterialFaces);
        var adapted = StudioModel.ReadAdaptation(result.Glb);
        var after = adapted.Mesh(result.UvSet, 0);
        Assert.Equal(new[] { 0, 1 }, adapted.UvSets);
        Assert.Equal(sample.Mesh.Positions, after.Positions);
        Assert.Equal(sample.Source.Materials[0], adapted.Materials[0]);
        Assert.Equal(4, after.Faces.Count(face => face.ActiveUv));
        Assert.False(StudioModelAtlas.Analyze(after).Overlapping);
        for (var index = 0; index < after.Faces.Length; index++)
        {
            var before = sample.Source.TriangleUvs(index, 0)!.Value;
            Assert.Equal(before, adapted.TriangleUvs(index, 0));
            var fit = adapted.TriangleUvs(index, result.UvSet)!.Value;
            var expected = sample.Mesh.Islands[index] == sample.Plan.Islands[0].Island
                ? new Vector2(.46f - before.A.X, .10f + before.A.Y)
                : new Vector2(.1f + before.A.X, .12f + before.A.Y);
            Assert.True(Vector2.Distance(fit.A, expected) < .00001f);
        }
        var path = Path.Combine(sample.Folder, "panneaux.odluvmatch");
        File.WriteAllBytes(path, sample.Plan.Encode());
        var reloaded = VehicleUvPlan.Read(path);
        Assert.Equal(result.Glb, VehicleUvAdaptation.Apply(sample.Source, sample.Mesh, sample.Atlas, reloaded).Glb);
    }

    [Fact]
    public void ReopensTheQualificationOfflineAndRejectsAnotherAtlas()
    {
        using var sample = new Fixture();
        var result = VehicleUvAdaptation.Apply(sample.Source,sample.Mesh,sample.Atlas,sample.Plan);
        var adapted = StudioModel.ReadAdaptation(result.Glb);
        var mesh = adapted.Mesh(result.UvSet,0);
        var key = sample.Atlas;
        var project = new LiveryProject(key.Game,key.Vehicle,"Essai",key.Template,key.Width,key.Height,Guid.NewGuid(),null,null,true,[],
            new("panneaux.glb",mesh.Sha256,true,result.UvSet,0),[],key.GuideHash,null,null);
        var origin = WorkshopAsset.Read(sample.PathObj,"Géométrie de test");
        var proof = new VehicleUvQualification(sample.Plan,result.ControlledIslands,result.TotalIslands,result.Reflections,
            result.MaxDistortion,result.MaxCheckError,result.Seams,result.MaxSeamGap,false);
        var folder = Directory.CreateDirectory(Path.Combine(sample.Folder,"bibliotheque")).FullName;
        try
        {
            var catalog = new WorkshopCatalog(folder);
            var file = Path.Combine(folder,"panneaux-adaptes.glb");
            File.WriteAllBytes(file,result.Glb);
            var pack = StudioModel.Read(file).Package();
            catalog.SavePreparedModel(project,pack,origin,proof);
            var disk = new WorkshopCatalog(folder);
            var stored = Assert.IsType<PreparedVehicleModel>(disk.FindPreparedModel(project));
            Assert.Equal(2,stored.UvQualification!.ControlledIslands);
            Assert.Equal(sample.Plan.Encode(),stored.UvQualification.Plan.Encode());
            Assert.Equal(mesh.Sha256,disk.LoadPreparedModel(stored).Mesh.Sha256);
            var wrong = project with { GuideHash = new string('B',64) };
            Assert.Null(disk.FindPreparedModel(wrong));
            Assert.Throws<InvalidDataException>(() => catalog.SavePreparedModel(wrong,pack,origin,proof));
            var lookalike = new WorkshopVehicle("iracing","Race","mazda-mx-5-cup-2010","Global Mazda MX-5 Cup");
            Assert.Empty(VehicleModelFinder.ForVehicle(lookalike));
            Assert.Contains(VehicleModelFinder.ForVehicle(lookalike with { Id = WorkshopCatalog.IRacingMazdaId }),
                lead => lead.Source.Host == "www.iracing.com");
        }
        finally { Directory.Delete(folder,recursive:true); }
    }

    [Fact]
    public void RejectsWrongReferenceAndInvalidLandmarksAndCanPreviewOneIsland()
    {
        using var sample = new Fixture();
        Assert.Throws<InvalidDataException>(() => VehicleUvAdaptation.Apply(sample.Source, sample.Mesh,
            sample.Atlas with { GuideHash = new string('B', 64) }, sample.Plan));
        Assert.Throws<InvalidDataException>(() => VehicleUvAdaptation.Apply(sample.Source, sample.Mesh,
            sample.Atlas, sample.Plan with { SourceHash = new string('B', 64) }));
        var island = sample.Plan.Islands[0];
        var coincident = sample.Plan with { Islands = [island with { Landmarks = [island.Landmarks[0], island.Landmarks[0], island.Landmarks[2]] }] };
        Assert.Throws<InvalidDataException>(() => VehicleUvAdaptation.Apply(sample.Source, sample.Mesh, sample.Atlas, coincident));
        var outside = sample.Plan with
        {
            Islands = [island with { Landmarks = [
                new(new(.10, .10), new(.95, .95)),
                new(new(.12, .10), new(.99, .95)),
                new(new(.10, .12), new(.95, .99)) ] }]
        };
        Assert.Throws<InvalidDataException>(() => VehicleUvAdaptation.Apply(sample.Source, sample.Mesh, sample.Atlas, outside));
        var preview = VehicleUvAdaptation.Apply(sample.Source, sample.Mesh, sample.Atlas, sample.Plan with { Islands = [island] });
        Assert.Equal(1, preview.MappedIslands);
        Assert.Equal(2, StudioModel.ReadAdaptation(preview.Glb).Mesh(preview.UvSet, 0).Faces.Count(face => face.ActiveUv));
        var repeatedCheck = island with { Landmarks = [..island.Landmarks.Take(3),island.Landmarks[0]] };
        var duplicate = VehicleUvAdaptation.Apply(sample.Source,sample.Mesh,sample.Atlas,sample.Plan with { Islands = [repeatedCheck] });
        Assert.Equal(0,duplicate.ControlledIslands);
        Assert.Null(duplicate.MaxCheckError);
    }

    [Fact]
    public void SeparatesNewUvAtAnIndexedVertexSharedByTwoIslands()
    {
        using var sample = new Fixture();
        using var bytes = new MemoryStream();
        using var write = new BinaryWriter(bytes);
        foreach (var component in new float[] { 0, 0, 0, -1, 0, 0, 0, 1, 0, 1, 0, 0, 0, -1, 0,
            .4f, .4f, .2f, .4f, .4f, .2f, .6f, .4f, .4f, .6f }) write.Write(component);
        foreach (var index in new ushort[] { 0, 2, 1, 0, 4, 3 }) write.Write(index);
        var binary = bytes.ToArray();
        var path = Path.Combine(sample.Folder, "sommets-partages.gltf");
        try
        {
            File.WriteAllText(path, JsonSerializer.Serialize(new
            {
                asset = new { version = "2.0" },
                nodes = new[] { new { mesh = 0 } },
                meshes = new[] { new { primitives = new[] { new { attributes = new { POSITION = 0, TEXCOORD_0 = 1 }, indices = 2, material = 0 } } } },
                materials = new[] { new { name = "Panneaux" } },
                buffers = new[] { new { byteLength = binary.Length, uri = "data:application/octet-stream;base64," + Convert.ToBase64String(binary) } },
                bufferViews = new[]
                {
                    new { buffer = 0, byteOffset = 0, byteLength = 60 },
                    new { buffer = 0, byteOffset = 60, byteLength = 40 },
                    new { buffer = 0, byteOffset = 100, byteLength = 12 }
                },
                accessors = new[]
                {
                    new { bufferView = 0, componentType = 5126, count = 5, type = "VEC3" },
                    new { bufferView = 1, componentType = 5126, count = 5, type = "VEC2" },
                    new { bufferView = 2, componentType = 5123, count = 6, type = "SCALAR" }
                }
            }));
            var source = StudioModel.Read(path);
            var fitted = source.ExportAdaptedUv(0, new System.Collections.Generic.Dictionary<int, AdaptedUvTriangle>
            {
                [0] = new(0, new(.3f, .3f), new(.3f, .1f), new(.1f, .3f)),
                [1] = new(1, new(.7f, .7f), new(.7f, .9f), new(.9f, .7f))
            });
            var result = StudioModel.ReadAdaptation(fitted.Bytes);
            var bounds = result.Mesh(1, 0);
            Assert.Equal(2, bounds.Faces.Count(face => face.ActiveUv));
            Assert.Equal(source.Mesh(0, 0).Positions, bounds.Positions);
            Assert.Equal(source.TriangleUvs(0, 0), result.TriangleUvs(0, 0));
            Assert.Equal(source.TriangleUvs(1, 0), result.TriangleUvs(1, 0));
            Assert.Equal(new Vector2(.3f, .3f), result.TriangleUvs(0, 1)!.Value.A);
            Assert.Equal(new Vector2(.7f, .7f), result.TriangleUvs(1, 1)!.Value.A);
        }
        finally { File.Delete(path); }
    }

    internal sealed class Fixture : IDisposable
    {
        private readonly bool _temporary;
        internal string Folder { get; }
        internal string PathObj { get; }
        internal StudioModel Source { get; }
        internal LiveryObjMesh Mesh { get; }
        internal UvProfileKey Atlas { get; }
        internal VehicleUvPlan Plan { get; }

        internal Fixture(string? output = null)
        {
            _temporary = output == null;
            Folder = output ?? Path.Combine(Path.GetTempPath(), "odl-adaptation-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Folder);
            PathObj = Path.Combine(Folder, "panneaux.obj");
            File.WriteAllText(Path.Combine(Folder, "panneaux.mtl"), "newmtl body\nKd 0.3 0.5 0.7\n");
            File.WriteAllText(PathObj, """
                mtllib panneaux.mtl
                o Panneaux
                v -1 0 0
                v 0 0 0
                v 0 1 0
                v -1 1 0
                v 1 0 0
                v 1 1 0
                vt .10 .90
                vt .28 .90
                vt .28 .72
                vt .10 .72
                vt .48 .90
                vt .66 .90
                vt .66 .72
                vt .48 .72
                usemtl body
                g Gauche
                f 1/1 2/2 3/3
                f 1/1 3/3 4/4
                g Droite
                f 2/5 5/6 6/7
                f 2/5 6/7 3/8
                """);
            Source = StudioModel.ReadAdaptation(StudioModel.Read(PathObj).Export("panneaux.glb", [])["panneaux.glb"]);
            Mesh = Source.Mesh(0, 0);
            Atlas = new("lmu", "qualification-panneaux", "Atlas de contrôle", new string('A', 64), 1024, 1024);
            Plan = new(1, Atlas, Source.Sha256, 0, 0, [
                new(Mesh.Islands[0], [
                    new(new(.10, .10), new(.36, .20)), new(new(.28, .10), new(.18, .20)),
                    new(new(.28, .28), new(.18, .38)), new(new(.10, .28), new(.36, .38))]),
                new(Mesh.Islands[2], [
                    new(new(.48, .10), new(.58, .22)), new(new(.66, .10), new(.76, .22)),
                    new(new(.66, .28), new(.76, .40)), new(new(.48, .28), new(.58, .40))])
            ]);
        }

        public void Dispose()
        {
            if (!_temporary) return;
            File.Delete(PathObj);
            File.Delete(Path.Combine(Folder, "panneaux.mtl"));
            File.Delete(Path.Combine(Folder, "panneaux.odluvmatch"));
            if (!Directory.EnumerateFileSystemEntries(Folder).Any()) Directory.Delete(Folder);
        }
    }
}
