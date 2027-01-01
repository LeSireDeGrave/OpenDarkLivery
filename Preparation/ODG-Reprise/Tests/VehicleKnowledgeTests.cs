// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using System.Threading;
using OpenDarkLivery.Candidate.Services;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class VehicleKnowledgeTests
{
    [Fact]
    public void EmbeddedRecordsResolveThroughTheWorkshopAndSupplyMetricPriors()
    {
        var records = VehicleKnowledgeCatalog.All.ToArray();
        Assert.Equal(new[] { "acevo", "acr", "ams2", "iracing", "lmu" }, records.GroupBy(v => v.Game).Select(g => g.Key).Order());
        Assert.All(records.GroupBy(v => v.Game), group => Assert.Equal(group.Key == "acr" ? 3 : 2, group.Count()));
        foreach (var record in records)
        {
            var vehicle = WorkshopCatalog.Resolve(record.Game, "", record.Vehicle);
            Assert.Same(record, VehicleKnowledgeCatalog.Find(vehicle));
            var atlas = record.Atlases!.First();
            var target = new DenseTarget(record.Game, vehicle.Id, atlas.GuideHash ?? new string('A', 64), 4096, 4096);
            AutoMeshFormProfile.Default(target, vehicle).Validate(target);
        }

        var rally = Rally();
        var peugeot = VehicleKnowledgeCatalog.Find(rally)!;
        var body = peugeot.Atlases!.Single(a => a.Id == "Body");
        var targetRally = new DenseTarget(rally.Game, rally.Id, body.GuideHash!, 4096, 4096);
        var profile = AutoMeshFormProfile.Default(targetRally, rally);
        Assert.Equal(2.580f, profile.Measure(AutoMeshFormDimension.Wheelbase)!.Value);
        Assert.Null(profile.Measure(AutoMeshFormDimension.FrontOverhang));
        Assert.Null(profile.Measure(AutoMeshFormDimension.FrontFenderWidth));
        Assert.Contains(peugeot.Landmarks!, p => p.Xyz[1] == null);
        ModelMaterial[] materials = [new("Windows", Vector4.One, 0, .5f, "OPAQUE", 0, null),
            new("Body", Vector4.One, 0, .5f, "OPAQUE", 0, null)];
        Assert.Equal(1, peugeot.ReferenceMaterial(targetRally, materials));
        Assert.Null(peugeot.ReferenceMaterial(targetRally with { GuideHash = new string('A', 64) }, materials));
        Assert.Null(peugeot.ReferenceMaterial(targetRally, [..materials, materials[1]]));
        var lc = WorkshopCatalog.Resolve("librecorsa", "", "lc25");
        Assert.Equal(LibreCorsaProfile.Templates.Count(t => t.Car == lc.Id), VehicleKnowledgeCatalog.Find(lc)!.Atlases!.Length);
    }

    [Fact]
    public void LocalContributionsSurviveReopenAndOrdinaryCatalogWrites()
    {
        var folder = Path.Combine(Path.GetTempPath(), "odl-knowledge-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "workshop-catalog.json"), """{"Version":1,"Vehicles":{},"SearchDirectory":"source"}""");
            var catalog = new WorkshopCatalog(folder);
            var vehicle = Rally();
            var initial = catalog.FindKnowledge(vehicle)!;
            catalog.SaveKnowledge(vehicle, new(initial.Game, initial.Vehicle, initial.Variant, initial.Family,
                Landmarks: [new("control", KnowledgeStatus.Measured, "Fixture", [0, 1, 0], .002f)]));
            catalog.SaveKnowledge(vehicle, new(initial.Game, initial.Vehicle, initial.Variant, initial.Family,
                Dimensions: [new("width", "mm", KnowledgeStatus.Measured, "Fixture", 1840, 2, Form: AutoMeshFormDimension.Width)]));
            catalog.SetProjectDirectory("projects");
            var reopened = new WorkshopCatalog(folder);
            var actual = reopened.FindKnowledge(vehicle)!;
            Assert.Equal("source", reopened.SearchDirectory);
            Assert.Equal("projects", reopened.ProjectDirectory);
            Assert.Contains(actual.Landmarks!, p => p.Id == "control" && p.Xyz[1] == 1);
            Assert.Equal(initial.Panels!.Length, actual.Panels!.Length);
            Assert.Equal(1840, actual.Dimensions!.Single(p => p.Id == "width").Value);
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public void CurvatureUsesTheMetricOfTheSurfaceAndRejectsSingularSamples()
    {
        // A sphere of radius 2 m at the pole in unequal, oblique tangent coordinates.
        var u = new Vector3(3, 0, 0);
        var v = new Vector3(1, 2, 0);
        var sample = new PanelSample(Vector3.Zero, u, v, new(0, 0, -4.5f),
            new(0, 0, -1.5f), new(0, 0, -2.5f));
        var values = sample.Curvatures()!.Value;
        Assert.Equal(-.5, values.Minimum, 6);
        Assert.Equal(-.5, values.Maximum, 6);
        Assert.Equal(.25, values.Gaussian, 6);
        Assert.Equal(2, values.MinimumRadiusMetres!.Value, 6);
        Assert.Equal(.5, sample.Curvatures(reverseNormal: true)!.Value.Mean, 6);
        Assert.Null((sample with { V = u }).Curvatures());
        Assert.Null((sample with { UU = Vector3.Zero, UV = Vector3.Zero, VV = Vector3.Zero })
            .Curvatures()!.Value.MaximumRadiusMetres);
    }

    [Fact]
    public void TracesTheOfficialRallyWireWhenSupplied()
    {
        var directory = Environment.GetEnvironmentVariable("ODL_KNOWLEDGE_RALLY_WIRES");
        var output = Environment.GetEnvironmentVariable("ODL_KNOWLEDGE_WIRE_REPORT");
        if (directory == null || output == null) return;
        var knowledge = VehicleKnowledgeCatalog.Find(Rally())!;
        var results = knowledge.Atlases!.Select(atlas =>
        {
            var path = Path.Combine(directory, atlas.File);
            Assert.Equal(atlas.FileSha256, WorkshopAsset.Read(path, atlas.Source).Sha256);
            var source = AutoMeshWireSource.Read(path);
            var wire = AutoMeshRasterWire.Trace(source, source.Layers.Single(), AutoMeshWireInk.Light, .08f, CancellationToken.None);
            var edges = wire.Faces.SelectMany(face => face.Boundary.Zip(face.Boundary.Skip(1).Append(face.Boundary[0])))
                .Select(pair => pair.First < pair.Second ? pair : (pair.Second, pair.First)).Distinct().Count();
            Assert.NotEmpty(wire.Faces);
            Assert.True(edges > 0);
            return new
            {
                atlas.Id, atlas.FileSha256, Vertices = wire.Vertices.Length, Edges = edges, Faces = wire.Faces.Length,
                Charts = wire.Faces.Select(face => face.Chart).Distinct().Count(), Junctions = wire.Junctions.Length,
                wire.OpenEnds, wire.RejectedContours
            };
        }).ToArray();
        File.WriteAllText(output, JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
    }

    [Fact]
    public void OpensTheRallyPrototypeWithSeparatePaintingDomainsWhenSupplied()
    {
        var path = Environment.GetEnvironmentVariable("ODL_KNOWLEDGE_RALLY_PROTOTYPE");
        if (path == null) return;
        var model = StudioModel.Read(path);
        var body = Enumerable.Range(0, model.Materials.Count).Single(i => model.Material(i).Name == "Body");
        var windows = Enumerable.Range(0, model.Materials.Count).Single(i => model.Material(i).Name == "Windows");
        var painted = model.Mesh(0, body, true);
        var glass = model.Mesh(0, windows, true);
        Assert.True(painted.HasActiveUvs);
        Assert.True(glass.HasActiveUvs);
        Assert.Equal(painted.Faces.Length, glass.Faces.Length);
        Assert.True(painted.Faces.Count(face => face.ActiveUv) > 20_000);
        Assert.True(glass.Faces.Count(face => face.ActiveUv) > 10_000);
        Assert.DoesNotContain(painted.Faces.Zip(glass.Faces), face => face.First.ActiveUv && face.Second.ActiveUv);

        const int size = 768;
        const int width = 560;
        const int height = 385;
        var texture = new byte[size*size*4];
        for (var i = 0; i < texture.Length; i += 4)
        {
            texture[i] = texture[i+1] = texture[i+2] = 180;
            texture[i+3] = 255;
        }
        var camera = LiveryPreviewRenderer.FrameModel(painted, new(MathF.PI+.46f, -.75f, 3f, Vector2.Zero), width, height);
        LiveryFrame Draw() => LiveryPreviewRenderer.Render(painted, texture, size, size, [], camera,
            LiveryPreviewMode.Paint, width, height, CancellationToken.None);
        var before = Draw();
        var pixel = Enumerable.Range(0, before.Pixels.Length).First(i => before.FaceIndices[i] >= 0
            && painted.Faces[before.FaceIndices[i]].ActiveUv && before.Uvs[i] is { X: > .05f and < .95f, Y: > .05f and < .95f });
        var hit = WorkshopSurfacePicking.At(painted, before, pixel % width, pixel / width);
        Assert.NotNull(hit?.Uv);
        var atlas = hit!.Value.Uv!.Value * size;
        for (var y = (int)atlas.Y-12; y <= (int)atlas.Y+12; y++)
        for (var x = (int)atlas.X-12; x <= (int)atlas.X+12; x++)
        {
            var index = (y*size+x)*4;
            texture[index] = 255;
            texture[index+1] = 23;
            texture[index+2] = 72;
        }
        var after = Draw();
        Assert.NotEqual(before.Pixels[pixel], after.Pixels[pixel]);
        Assert.Equal(before.FaceIndices[pixel], after.FaceIndices[pixel]);
    }

    [Fact]
    public void FabiaUsesTheRally2CatalogAndItsOwnOfficialAtlas()
    {
        var target = WorkshopCatalog.Resolve("acr", "Rally2", "SkodaFabiaRSRally2");
        var knowledge = VehicleKnowledgeCatalog.Find(target)!;
        var body = knowledge.Atlases!.Single(a => a.Id == "Body");
        var profile = AutoMeshFormProfile.Default(new(target.Game, target.Id, body.GuideHash ?? new string('A', 64),
            body.Width, body.Height), target);
        Assert.Equal("skoda-fabia-rs-rally2-2022", knowledge.Vehicle);
        Assert.Equal(2.563f, profile.Measure(AutoMeshFormDimension.Wheelbase)!.Value);
        Assert.Equal(4.108f, profile.Measure(AutoMeshFormDimension.Length)!.Value);
        Assert.Null(profile.Measure(AutoMeshFormDimension.FrontTrack));

        var path = Environment.GetEnvironmentVariable("ODL_KNOWLEDGE_FABIA_BODY");
        if (path == null) return;
        Assert.Equal(body.FileSha256, WorkshopAsset.Read(path, body.Source).Sha256);
        var guide = LiveryTextures.ReadPng(path);
        Assert.Equal((4096, 4096), (guide.Width, guide.Height));
        if (body.GuideHash != null) Assert.Equal(body.GuideHash, guide.ContentKey);
        var output = Environment.GetEnvironmentVariable("ODL_KNOWLEDGE_FABIA_GUIDE_REPORT");
        if (output != null) File.WriteAllText(output, guide.ContentKey);
    }

    private static WorkshopVehicle Rally() => WorkshopCatalog.Resolve("acr", "Kit Car", "Peugeot306IIMaxi");
}
