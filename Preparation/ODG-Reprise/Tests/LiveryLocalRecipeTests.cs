using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Services;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

[Collection("Avalonia controls")]
public sealed class LiveryLocalRecipeTests(LiveryRecipeTestSession runtime) : IClassFixture<LiveryRecipeTestSession>
{
    [Fact]
    public async Task WriteRallyRecipeFromOfficialBodyGuide()
    {
        var output = Environment.GetEnvironmentVariable("ODL_MANUAL_RECIPE");
        if (output == null) return;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var guide = LiveryTextures.ReadPng(Environment.GetEnvironmentVariable("ODL_REFERENCE_ACR_BODY")!);
        var profile = new AssettoCorsaRallyProfile();
        var lot010 = Environment.GetEnvironmentVariable("ODL_RALLY_RECIPE_INSTALL") == "1";
        var title = lot010 ? "ODL-010-306-Maxi" : "ODL-Recette-306";
        var (snapshot, paint) = await runtime.Session.Dispatch(() =>
        {
            using var fixture = new LiveryRecipeTestWindow();
            var document = (Document)fixture.Model.Document;
            document.Title = title;
            const double mm = 25.4 / 96;
            document.PageBounds = new(0, 0, guide.Width * mm, guide.Height * mm);
            var center = new Point(document.PageBounds.CenterX, document.PageBounds.CenterY);
            var technical = new Layer("Guide officiel Peugeot 306 Maxi") { IsLocked = true };
            technical.AddShape(new ImageShape(guide, center) { IsLocked = true });
            var decoration = document.ActiveLayer;
            if (!lot010) decoration.ExportVisibility = true;
            document.AddLayer(technical);
            for (var i = 0; i < 6; i++)
            {
                var u = .065 + .17 * i;
                AddRectangle(u, .5, .057, 1, "#F7AD13");
                AddRectangle(u + .046, .5, .035, 1, "#E52B51");
            }
            AddRectangle(.5, .22, 1, .025, "#FFFFFF");
            AddRectangle(.5, .74, 1, .018, "#FFFFFF");
            var layers = new List<LiveryLayerSettings>();
            if (lot010)
            {
                var raster = new Layer("Repères raster cyan");
                document.AddLayer(raster);
                var brush = new RasterBrush(60, .85, 1, 1, .15, 1, 36, false);
                var stroke = new RasterPaintStroke(guide.Width, guide.Height, new Dictionary<PaintTile, ImageShape>(),
                    null, RasterTool.Brush, brush, VectorColor.Parse("#0BE6D9"));
                foreach (var y in new[] { 490, 1530, 2660, 3520 })
                {
                    stroke.Move(new(650, y), 1);
                    stroke.FinishPath(new(860, y + 100), 1);
                    foreach (var tile in stroke.Changed)
                        if (stroke.Finish(tile) is { } pixels)
                            raster.AddShape(RasterPaintLayers.MakeTile(document, guide.Width, guide.Height, tile, pixels, null));
                    stroke = new RasterPaintStroke(guide.Width, guide.Height, new Dictionary<PaintTile, ImageShape>(),
                        null, RasterTool.Brush, brush, VectorColor.Parse("#0BE6D9"));
                }
                Assert.NotEmpty(raster.Shapes);
                layers.Add(new(raster.Id, Raster: new(guide.Width, guide.Height)));
            }
            var project = new LiveryProject("acr", "Peugeot306IIMaxi", "Kit Car", "Peugeot306IIMaxi_Body",
                guide.Width, guide.Height, technical.Id, null, null, true, [], null, [], guide.ContentKey, null, null,
                BaseColor: "#2139AC", Rally: new(true, .28, .12, .25), LayerSettings: lot010 ? layers.ToArray() : null);
            document.Livery = project;
            var messages = new List<string>();
            project.Validate();
            profile.Check(project, null, null, messages);
            Assert.Empty(messages);
            Assert.Same(guide, LiveryTextures.TechnicalImage(document, technical.Id, guide.ContentKey));
            var texture = fixture.Window.CaptureLiveryPaint(document, project, null, 4096, 4096, preserveAlpha: true);
            Assert.Equal(255, texture[(2048 * 4096 + 260) * 4 + 3]);
            Assert.Equal(0, texture[(2048 * 4096 + 4) * 4 + 3]);
            if (lot010) Assert.InRange(texture[(530 * 4096 + 734) * 4 + 1], 200, 255);
            return (OdlGraphMapper.Capture(document), texture);

            void AddRectangle(double u, double v, double width, double height, string color)
            {
                var bounds = document.PageBounds;
                var shape = new RectangleShape(new Point(bounds.Width * u, bounds.Height * v), bounds.Width * width, bounds.Height * height);
                shape.VisualStyle.FillEnabled = true;
                shape.VisualStyle.FillColor = VectorColor.Parse(color);
                shape.VisualStyle.Stroke.IsEnabled = false;
                decoration.AddShape(shape);
            }
        }, timeout.Token);
        var store = new OdlFileStore();
        var path = Path.Combine(output, title + ".odl");
        await store.SaveAsync(path, snapshot, null, timeout.Token);
        var reopened = (await store.LoadAsync(path, timeout.Token)).Project;
        Assert.Equal(lot010 ? 4 : 6, reopened.SchemaVersion);
        var project = reopened.Document.Livery!;
        Assert.Equal("Peugeot306IIMaxi", project.Vehicle);
        var gameFolder = Environment.GetEnvironmentVariable("ODL_REFERENCE_ACR_ROOT")!;
        Assert.Equal("Peugeot306IIMaxiKitCar", Path.GetFileName(profile.Destination(gameFolder, project)));
        var package = profile.Encode(project, paint, null);
        var dds = package["body_livery_albedo.dds"];
        Assert.Equal(4096, BinaryPrimitives.ReadInt32LittleEndian(dds.AsSpan(16)));
        Assert.Equal(4096, BinaryPrimitives.ReadInt32LittleEndian(dds.AsSpan(12)));
        Assert.Equal(1, BinaryPrimitives.ReadInt32LittleEndian(dds.AsSpan(28)));
        Assert.True(dds.AsSpan(84, 4).SequenceEqual("DXT5"u8));
        var destination = LiveryDelivery.Export(output, package, title);
        Assert.Equal(profile.TextureNames(project).Order(), Directory.GetFiles(destination).Select(Path.GetFileName).Order());
        File.WriteAllText(Path.Combine(output, "paquet.txt"), destination);
        if (lot010)
        {
            RallyDelivery.EnsureGameClosed();
            var vehicle = profile.Destination(gameFolder, project);
            var target = RallyDelivery.Inspect(vehicle, reopened.Document.OdlId, project.Vehicle, title);
            Assert.Null(target.Files);
            Assert.Null(RallyDelivery.Install(vehicle, target, package));
            LiveryDelivery.VerifyExport(target.Path, package);
            File.WriteAllText(Path.Combine(output, "installation-jeu.txt"), target.Path);
        }
        if (Environment.GetEnvironmentVariable("ODL_RALLY_RECIPE_ISOLATED_INSTALL") == "1")
        {
            var clean = Path.Combine(output,"installation-isolee");
            Directory.CreateDirectory(Path.Combine(clean,"Liveries","Peugeot306IIMaxiKitCar"));
            var vehicle = profile.Destination(clean,project);
            var target = RallyDelivery.Inspect(vehicle,reopened.Document.OdlId,project.Vehicle);
            Assert.Null(RallyDelivery.Install(vehicle,target,package));
            LiveryDelivery.VerifyExport(target.Path,package);
            File.WriteAllText(Path.Combine(output,"installation-isolee.txt"),target.Path);
        }
    }

    [Fact]
    public async Task WritePorscheCupRecipeFromGiantsGuide()
    {
        var output = Environment.GetEnvironmentVariable("ODL_PMR_CUP_RECIPE");
        if (output == null) return;
        const string title = "ODL 992 - Repères";
        const string stem = "Porsche_911_GT3_Cup_2022";
        var guide = LiveryTextures.ReadPng(Path.Combine(PmrLivery.Resources,"UV-2.4",stem+".png"));
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var snapshot = await runtime.Session.Dispatch(() =>
        {
            using var fixture = new LiveryRecipeTestWindow();
            var doc = (Document)fixture.Model.Document;
            doc.Title = title;
            var size = 4096 * 25.4 / 96;
            doc.PageBounds = new(0,0,size,size);
            var art = doc.ActiveLayer;
            art.Name = "Repères de carrosserie";
            art.ExportVisibility = true;
            var uv = new Layer("Guide GIANTS 2.4 · 911 GT3 Cup") { IsLocked = true };
            uv.AddShape(new ImageShape(guide,new Point(size/2,size/2)) { IsLocked=true });
            doc.AddLayer(uv);
            doc.Livery = new LiveryProject("pmr",PmrLivery.Porsche,"992 Trophy",stem,4096,4096,
                uv.Id,null,null,true,[],null,[],guide.ContentKey,null,null,BaseColor:"#15314B");
            void Fill(ShapeBase shape, string color)
            {
                shape.VisualStyle.FillEnabled = true;
                shape.VisualStyle.FillColor = VectorColor.Parse(color);
                shape.VisualStyle.Stroke.IsEnabled = false;
                art.AddShape(shape);
            }
            Point At(double x, double y) => new(size*x,size*y);
            Fill(new RectangleShape(At(.5,.5),size,size),"#15314B");
            Fill(new PathShape([At(.50,.218), At(.54,.249), At(.513,.249), At(.513,.285),
                At(.487,.285), At(.487,.249), At(.46,.249)],true),"#FFB52C");
            foreach (var (diameter,color) in new[] { (.106,"#F8F3DE"),(.069,"#15314B"),(.033,"#FFB52C") })
                Fill(new EllipseShape(ShapeType.Ellipse,At(.50,.55),size*diameter,size*diameter*2/3),color);
            Fill(new RectangleShape(At(.185,.493),size*.096,size*.018),"#42DDD1");
            Fill(new RectangleShape(At(.813,.478),size*.096,size*.018),"#FA7257");
            Fill(new RectangleShape(At(.813,.508),size*.096,size*.018),"#FA7257");
            doc.Livery.Validate();
            return OdlGraphMapper.Capture(doc);
        }, timeout.Token);
        var path = Path.Combine(output,"ODL-992-Reperes.odl");
        var store = new OdlFileStore();
        await store.SaveAsync(path,snapshot,null,timeout.Token);
        var loaded = (await store.LoadAsync(path,timeout.Token)).Project.Document;
        var paint = await runtime.Session.Dispatch(() =>
        {
            using var fixture = new LiveryRecipeTestWindow();
            object?[] args = [loaded,loaded.Livery!,new PmrProfile(),null,null,null];
            var prepare = typeof(MainWindow).GetMethod("PrepareLiveryPaint",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            Assert.Empty(Assert.IsType<List<string>>(prepare.Invoke(fixture.Window,args)));
            return Assert.IsType<byte[]>(args[4]);
        },timeout.Token);
        var package = PmrLivery.Create(PmrLivery.Porsche,loaded.OdlId,title,paint);
        var zip = Path.Combine(output,package.FileName);
        File.WriteAllBytes(zip,package.Bytes);
        var reread = PmrLivery.Open(zip)!;
        Assert.Equal(PmrLivery.Porsche, Assert.Single(reread.Skins).Vehicle);
        var received = PmrLivery.Open(Path.Combine(PmrLivery.Resources,"PMR1_Glasurit_54.zip"))!;
        Assert.Equal(PmrLivery.Porsche,Assert.Single(received.Skins).Vehicle);
    }

    [Fact]
    public async Task WriteAms2RecipeFromExactVehicleAtlas()
    {
        var output = Environment.GetEnvironmentVariable("ODL_MANUAL_RECIPE");
        if (output == null) return;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        const string atlas = "AMS2_merc_amg_gt3_evo_template";
        var examples = Environment.GetEnvironmentVariable("ODL_REFERENCE_EXAMPLES")!;
        var guide = LiveryTextures.ReadPng(Path.Combine(examples, "AMS2", atlas, atlas + ".png"));
        var profile = new Automobilista2Profile();
        var (snapshot, paint) = await runtime.Session.Dispatch(() =>
        {
            using var fixture = new LiveryRecipeTestWindow();
            var document = (Document)fixture.Model.Document;
            document.Title = "ODL Recette AMG GT3 Evo";
            const double mm = 25.4 / 96;
            document.PageBounds = new(0, 0, guide.Width * mm, guide.Height * mm);
            var center = new Point(document.PageBounds.CenterX, document.PageBounds.CenterY);
            var technical = new Layer("Guide BODY Mercedes-AMG GT3 Evo") { IsLocked = true };
            technical.AddShape(new ImageShape(guide, center) { IsLocked = true });
            var decoration = document.ActiveLayer;
            document.AddLayer(technical);
            for (var i = 1; i <= 6; i++)
            {
                var shape = new RectangleShape(new Point(center.X, document.HeightMm * i / 7), document.WidthMm, document.HeightMm * .066);
                shape.VisualStyle.FillEnabled = true;
                shape.VisualStyle.FillColor = VectorColor.Parse(i % 2 == 0 ? "#FFBD1F" : "#FC4269");
                shape.VisualStyle.Stroke.IsEnabled = false;
                decoration.AddShape(shape);
            }
            var project = new LiveryProject("ams2", Automobilista2Profile.Vehicle, "GT3", atlas,
                guide.Width, guide.Height, technical.Id, null, null, true, [], null, [], guide.ContentKey, null, null,
                BaseColor: "#202D71");
            document.Livery = project;
            project.Validate();
            var messages = new List<string>();
            profile.Check(project, null, null, messages);
            Assert.Empty(messages);
            var (width, height) = profile.OutputSize(project);
            return (OdlGraphMapper.Capture(document), fixture.Window.CaptureLiveryPaint(document, project, null, width, height));
        }, timeout.Token);
        var store = new OdlFileStore();
        var path = Path.Combine(output, "ODL-Recette-AMG.odl");
        await store.SaveAsync(path, snapshot, null, timeout.Token);
        var reopened = (await store.LoadAsync(path, timeout.Token)).Project;
        Assert.Equal(3, reopened.SchemaVersion);
        var project = reopened.Document.Livery!;
        Assert.Null(project.Ams2Slot);
        var package = profile.Encode(project, paint, null);
        var dds = package["body.dds"];
        Assert.Equal(4096, BinaryPrimitives.ReadInt32LittleEndian(dds.AsSpan(16)));
        Assert.Equal(6144, BinaryPrimitives.ReadInt32LittleEndian(dds.AsSpan(12)));
        Assert.True(dds.AsSpan(84, 4).SequenceEqual("DXT1"u8));
        Assert.True(BinaryPrimitives.ReadInt32LittleEndian(dds.AsSpan(28)) > 1);
        var destination = LiveryDelivery.Export(output, package, "ODL-Recette-AMG");
        File.WriteAllText(Path.Combine(output, "paquet-ams2.txt"), destination);
    }
}
