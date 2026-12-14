using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Services;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class LiveryContinuityTests
{
    private static readonly LiveryCamera Camera = new(0, 0, 3.1f, Vector2.Zero);
    private static readonly LiveryRoutePoint[] Route = [new(.36, .48), new(.5, .51), new(.64, .48)];

    [Fact]
    public async Task ThreePanelsJoinAcrossTwoUvSeamsAndKeepEditableContoursInV3()
    {
        var mesh = ReadPanels();
        var frame = LiveryPreviewRenderer.Render(mesh, null, 0, 0, [], Camera, LiveryPreviewMode.Islands,
            600, 320, CancellationToken.None);
        var result = LiverySurfaceStrip.Project(mesh, frame, Route, .06, curve: true, 0, 0);
        Assert.Equal(["front", "door", "rear"], result.Surfaces);
        Assert.Equal(2, result.Seams);
        Assert.Equal(3, result.Islands.Count);
        Assert.Empty(result.Warnings);
        Assert.InRange(result.Islands[0].SelectMany(path => path).Max(p => p.x), .249999, .250001);
        Assert.InRange(result.Islands[1].SelectMany(path => path).Min(p => p.x), .349999, .350001);

        var document = new Document();
        var guide = new Layer("Guide") { IsLocked = true };
        var pixels = ImagePixels.FromRgba(2, 1, [0, 0, 0, 255, 0, 0, 0, 255]);
        guide.AddShape(new ImageShape(pixels, new Point(3, 3)) { IsLocked = true });
        document.AddLayer(guide);
        var variantLayer = new Layer("Pilote A");
        document.AddLayer(variantLayer);
        var project = new LiveryProject("acr", "Fictive", "", "UV", 2, 1, guide.Id, null, null,
            true, [], new("panels.obj", mesh.Sha256, true), [new("A", "Pilote A", "44", "FR", "", "", variantLayer.Id)],
            pixels.ContentKey, null, null);
        var recipe = new LiveryContinuity(Guid.NewGuid(), mesh.Sha256, 0, 0, Camera.Distance, 0, 0, 600, 320, Route, .06,
            "#992211", false, SurfaceAnchors: result.SurfaceAnchors);
        document.Livery = project;
        var layer = document.Layers[0];
        var source = new RectangleShape(new Point(30, 30), 8, 8);
        layer.AddShape(source);
        Assert.Throws<InvalidOperationException>(() => MainWindow.CommitLiveryContinuity(document,
            project with { Model = project.Model! with { UvConfirmed = false } }, layer, source, recipe, result, false));
        var group = MainWindow.CommitLiveryContinuity(document, project, layer, source, recipe, result, false);
        document.History.Undo();
        Assert.Same(source, Assert.Single(layer.Shapes));
        Assert.Null(document.Livery!.Continuities);
        document.History.Redo();
        var adjusted = MainWindow.CommitLiveryContinuity(document, document.Livery!, layer, group,
            recipe with { Width = .07 }, result, true);
        Assert.Equal(group.Id, adjusted.Id);
        Assert.NotSame(group, adjusted);
        document.History.Undo();
        Assert.Contains(group, layer.Shapes);
        var path = OdlPersistenceTests.Output("continuous.odl");
        var store = new OdlFileStore();
        await store.SaveAsync(path, OdlGraphMapper.Capture(document), null);
        var loaded = (await store.LoadAsync(path)).Project;
        Assert.Equal(3, loaded.SchemaVersion);
        Assert.Equal(group.Id, Assert.Single(loaded.Document.Livery!.Continuities!).Group);
        Assert.Equal(Route, loaded.Document.Livery.Continuities![0].Points);
        Assert.Equal(result.SurfaceAnchors, loaded.Document.Livery.Continuities![0].SurfaceAnchors);
        var editable = Assert.Single(loaded.Document.Layers[0].Shapes.OfType<GroupShape>());
        Assert.Equal(3, editable.Children.Count);
        Assert.All(editable.Children, child => Assert.IsType<CompoundPathShape>(child));
        Assert.Equal(variantLayer.Id, loaded.Document.Livery.Variants[0].CustomLayer);
    }

    [Fact]
    public void SurfaceWidthOnBentPanelsIsStableAcrossViews()
    {
        var mesh = ReadPanels();
        mesh = mesh with { Positions = mesh.Positions.Select(point => point with { Z = point.Z * 6 }).ToArray() };
        var endpoints = new[] { (mesh.Positions[0] + mesh.Positions[2]) / 2, (mesh.Positions[9] + mesh.Positions[11]) / 2 };
        const double width = .05;
        foreach (var camera in new[] { Camera, Camera with { Yaw = .4f, Distance = 3.5f } })
        {
            var rotation = Quaternion.CreateFromYawPitchRoll(camera.Yaw, camera.Pitch, 0);
            var frame = LiveryPreviewRenderer.Render(mesh, null, 0, 0, [], camera, LiveryPreviewMode.Islands,
                600, 320, CancellationToken.None);
            var points = endpoints.Select(point =>
            {
                var screen = LiveryPreviewRenderer.Project(Vector3.Transform(point, rotation), camera, 600, 320).Screen;
                return new LiveryRoutePoint(screen.X / 600, screen.Y / 320);
            }).ToArray();
            var strip = LiverySurfaceStrip.Project(mesh, frame, points, width, curve: false, 0, 0);
            Assert.Equal(2, strip.Seams);
            Assert.Empty(strip.Warnings);
            var door = strip.Islands[1].SelectMany(path => path).ToArray();
            var measured = (door.Max(point => point.y) - door.Min(point => point.y)) / .8
                * Vector3.Distance(mesh.Positions[5], mesh.Positions[6]);
            Assert.InRange(measured, 2 * width - .001, 2 * width + .001);
        }
    }

    [Fact]
    public void GapsRequireManualReview()
    {
        var mesh = ReadPanels(gap: true);
        var frame = LiveryPreviewRenderer.Render(mesh, null, 0, 0, [], Camera, LiveryPreviewMode.Islands,
            600, 320, CancellationToken.None);
        var result = LiveryUvContinuity.Project(mesh, frame, Route, .04, curve: false);
        Assert.Equal(3, result.Islands.Count);
        Assert.NotEmpty(result.Warnings);
        Assert.Equal(1, result.Seams);
    }

    [Fact]
    public void HiddenTriangleWithStackedUvCannotBePaintedByAccident()
    {
        var original = ReadPanels();
        var front = original.Faces[0];
        var count = original.Positions.Length;
        var stacked = original with
        {
            Positions = original.Positions.Concat(new[] { front.A, front.B, front.C }
                .Select(corner => original.Positions[corner.Position] + new Vector3(0, 0, .4f))).ToArray(),
            Faces = original.Faces.Append(new MeshFace(new(count, front.A.Uv), new(count + 1, front.B.Uv),
                new(count + 2, front.C.Uv), "hidden")).ToArray(),
            Islands = original.Islands.Append(6).ToArray()
        };
        var frame = LiveryPreviewRenderer.Render(stacked, null, 0, 0, [], Camera, LiveryPreviewMode.Islands,
            600, 320, CancellationToken.None);
        Assert.DoesNotContain(stacked.Faces.Length - 1, frame.FaceIndices);
        Assert.Throws<InvalidOperationException>(() => LiveryUvContinuity.Project(stacked, frame, Route, .07,
            curve: false, textureWidth: 4096, textureHeight: 4096));
    }

    [Fact]
    public void DocumentedIracingTeamNamingAndRallyDdsRequirementsAreChecked()
    {
        var profile = new IRacingProfile();
        var project = new LiveryProject("iracing", "car", "GT", "UV", 1024, 1024, Guid.NewGuid(), null, null,
            true, [], null, [], new string('a', 64), null, null, CustomerId: 456, IRacing: new(true, true, true));
        var errors = new System.Collections.Generic.List<string>();
        profile.Check(project, null, null, errors);
        Assert.Empty(errors);
        var paint = new byte[1024 * 1024 * 4];
        var tga = profile.Encode(project, paint, null)["car_num_team_456.tga"];
        Assert.Equal(32, tga[16]);
        Assert.Equal(10, tga[2]);
        profile.Check(project with { Height = 1000 }, null, null, errors);
        Assert.Single(errors);

        var folder = Path.GetDirectoryName(OdlPersistenceTests.Output("body_livery_roughness.dds"))!;
        var file = Path.Combine(folder, "body_livery_roughness.dds");
        var header = new byte[128];
        "DDS "u8.CopyTo(header);
        "ATI1"u8.CopyTo(header.AsSpan(84));
        void Set(int at, int value) => BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(at), value);
        Set(4, 124); Set(12, 4096); Set(16, 4096); Set(28, 1); Set(76, 32); Set(80, 4);
        using (var stream = File.Create(file)) { stream.Write(header); stream.SetLength(128 + 1024L * 1024 * 8); }
        Assert.Single(RallyMaterialFiles.Read(folder));
        using (var stream = File.OpenWrite(file)) stream.SetLength(129);
        Assert.Throws<IOException>(() => RallyMaterialFiles.Read(folder));
    }

    internal static LiveryObjMesh ReadPanels(bool gap = false)
    {
        var file = OdlPersistenceTests.Output("panels.obj");
        // Position indices are duplicated at the UV seams, as some OBJ exporters do.
        var cut = gap ? "-0.38" : "-0.5";
        File.WriteAllText(file, $"""
            v -1.5 -0.45 0
            v -0.5 -0.45 0
            v -0.5 0.45 0
            v -1.5 0.45 0
            v {cut} -0.45 0
            v 0.5 -0.45 0.08
            v 0.5 0.45 0.08
            v {cut} 0.45 0
            v 0.5 -0.45 0.08
            v 1.5 -0.45 0.17
            v 1.5 0.45 0.17
            v 0.5 0.45 0.08
            vt 0 0.15
            vt 0.25 0.15
            vt 0.25 0.85
            vt 0 0.85
            vt 0.35 0.1
            vt 0.6 0.1
            vt 0.6 0.9
            vt 0.35 0.9
            vt 0.7 0.15
            vt 1 0.15
            vt 1 0.85
            vt 0.7 0.85
            g front
            f 1/1 2/2 3/3
            f 1/1 3/3 4/4
            g door
            f 5/5 6/6 7/7
            f 5/5 7/7 8/8
            g rear
            f 9/9 10/10 11/11
            f 9/9 11/11 12/12
            """);
        return LiveryObjMesh.Read(file);
    }

}

[Collection("Avalonia controls")]
public sealed class LiveryContinuityUiTests(UiSmokeSession runtime) : IClassFixture<UiSmokeSession>
{
    [Fact]
    public async Task ProjectedBandRendersAcrossTheSeamsAndVariantLayersStayIndependent()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var mesh = LiveryContinuityTests.ReadPanels();
        var camera = new LiveryCamera(0, 0, 3.1f, Vector2.Zero);
        var frame = LiveryPreviewRenderer.Render(mesh, null, 0, 0, [], camera, LiveryPreviewMode.Islands,
            600, 320, timeout.Token);
        LiveryRoutePoint[] points = [new(.36, .5), new(.64, .5)];
        var projection = LiverySurfaceStrip.Project(mesh, frame, points, .055, curve: false, textureWidth: 512, textureHeight: 512);
        await runtime.Session.Dispatch(() =>
        {
            using var fixture = new UiSmokeWindow();
            var document = (Document)fixture.Model.Document;
            const int size = 512;
            var world = size * 25.4 / 96;
            document.PageBounds = new(0, 0, world, world);
            var common = document.ActiveLayer;
            var first = new Layer("Pilote A") { IsVisible = false };
            var second = new Layer("Pilote B");
            document.AddLayer(first);
            document.AddLayer(second);
            Paint(common, .5, .9, "#2050F0");
            Paint(first, .15, .9, "#24D635");
            Paint(second, .85, .9, "#D51E15");
            var variants = new LiveryVariant[] { new("A", "", "", "", "", "", first.Id), new("B", "", "", "", "", "", second.Id) };
            var project = new LiveryProject("acr", "Fictive", "", "UV", size, size, Guid.NewGuid(), null, null,
                true, [], new("panels.obj", mesh.Sha256, true), variants, new string('a', 64), null, null);
            document.Livery = project;
            var original = new RectangleShape(new Point(2, 2), 1, 1);
            common.AddShape(original);
            var recipe = new LiveryContinuity(Guid.NewGuid(), mesh.Sha256, 0, 0, camera.Distance, 0, 0, 600, 320,
                points, .055, "#DC281A", false, false, projection.SurfaceAnchors);
            MainWindow.CommitLiveryContinuity(document, project, common, original, recipe, projection, false);
            var render = fixture.Window.CaptureLiveryPaint(document, document.Livery!, null, size, size);
            var painted = LiveryPreviewRenderer.Render(mesh, render, size, size, [], camera, LiveryPreviewMode.Paint,
                600, 320, timeout.Token);
            for (var x = 220; x <= 380; x++)
            {
                var pixel = painted.Pixels[160 * 600 + x];
                Assert.True(((pixel >> 16) & 255) > 3 * ((pixel >> 8) & 255), $"Raccord invisible au pixel {x}.");
            }
            var a = fixture.Window.CaptureLiveryPaint(document, document.Livery!, null, size, size, variants[0]);
            var b = fixture.Window.CaptureLiveryPaint(document, document.Livery!, null, size, size, variants[1]);
            byte[] Read(byte[] rgba, double u) => rgba.AsSpan(4 * ((int)(u * size) + (int)(.9 * size) * size), 4).ToArray();
            Assert.Equal(new byte[] { 255, 255, 255, 255 }, Read(render, .15));
            Assert.Equal(new byte[] { 255, 255, 255, 255 }, Read(render, .85));
            Assert.Equal(new byte[] { 0x24, 0xD6, 0x35, 255 }, Read(a, .15));
            Assert.Equal(new byte[] { 255, 255, 255, 255 }, Read(a, .85));
            Assert.Equal(new byte[] { 0xD5, 0x1E, 0x15, 255 }, Read(b, .85));
            Assert.Equal(new byte[] { 255, 255, 255, 255 }, Read(b, .15));
            Assert.Equal(Read(render, .5), Read(a, .5));
            Assert.Equal(Read(a, .5), Read(b, .5));
            return true;

            void Paint(ILayer layer, double u, double v, string color)
            {
                var shape = new RectangleShape(new Point(u * world, v * world), 6, 6);
                shape.VisualStyle.FillColor = VectorColor.Parse(color);
                shape.VisualStyle.FillEnabled = true;
                shape.VisualStyle.Stroke.IsEnabled = false;
                layer.AddShape(shape);
            }
        }, timeout.Token);
    }
}
