// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Services;
using SkiaSharp;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed partial class StudioModelTests
{
    internal static async Task RunIRacing(MainWindow window, string output, string? sourcePsd = null,
        bool captureNative = true)
    {
        var psd = sourcePsd ?? Path.Combine(output, "source", "Mazda MX5 2016.psd");
        var vehicle = WorkshopCatalog.Resolve("iracing", "", WorkshopCatalog.IRacingMazdaId);
        Assert.Equal("Global Mazda MX-5 Cup", vehicle.Label);
        Assert.Equal(WorkshopCatalog.IRacingMazdaPsdHash, WorkshopAsset.Read(psd, "iRacing").Sha256);
        Assert.NotNull(WorkshopCatalog.KnownTemplateConflict(new WorkshopVehicle("iracing", "GT", "other", "Autre"), psd));
        var index = PsdTemplateIndex.Read(psd);
        File.WriteAllLines(Path.Combine(output, "calques-psd.txt"), index.Layers.Select(layer => $"{layer.Scene} · {layer.Name} · {layer.Width} × {layer.Height}"));
        var template = NativeWorkshopPsd.Prepare(vehicle, psd);
        var guide = LiveryTextures.ReadPng(template.Guide).Compact();
        File.Copy(template.Guide, Path.Combine(output, "guide-local.png"), overwrite: true);
        var doc = new Document { Title = "Mazda MX-5 Cup · ODL Racing 31", PageBounds = new(0, 0, guide.WidthMm, guide.HeightMm) };
        doc.ActiveLayer.Name = "Décoration vectorielle";
        var guideLayer = new Layer("Guide UV Mazda · PSD officiel iRacing") { IsLocked = true, IsVisible = true };
        guideLayer.AddShape(new ImageShape(guide, new(guide.WidthMm / 2, guide.HeightMm / 2)) { IsLocked = true });
        doc.AddLayer(guideLayer);
        doc.Layers.Move(doc.Layers.IndexOf(guideLayer), 0);
        doc.Livery = new("iracing", vehicle.Id, vehicle.Category, Path.GetFileName(psd), guide.Width, guide.Height,
            guideLayer.Id, null, null, true, [], null, [], guide.ContentKey, null, null, CustomerId: 31, BaseColor: "#0D263B");
        doc.Livery.Validate();
        var numbers = Assert.Single(template.Parts, part => part.Name == "Number Blocks");
        var numberBlocks = LiveryTextures.ReadPng(numbers.Path);
        File.Copy(numbers.Path, Path.Combine(output, "plaques-local.png"), overwrite: true);
        var selection = new byte[guide.Width * guide.Height];
        var numberPixels = numberBlocks.CopyRgba();
        for (var i = 0; i < selection.Length; i++) selection[i] = numberPixels[i * 4 + 3];
        var key = UvProfileKey.For(doc.Livery, (guide.Width, guide.Height));
        var uvProfile = new WorkshopUvProfile(1, key, [new(Guid.NewGuid(), "Plaques de numéro du PSD Mazda", UvEntryRole.Selection,
            UvEntryOrigin.UserSelection, UvEntryReview.LocallyReviewed, UvProfileMask.From(new PixelSelection(guide.Width, guide.Height, selection)))]);
        var uvPath = Path.Combine(output, "Mazda-MX5-Cup.odluv");
        uvProfile.Write(uvPath);
        Assert.Single(WorkshopUvProfile.Read(uvPath, key).Entries);
        Assert.Throws<InvalidDataException>(() => WorkshopUvProfile.Read(uvPath, key with { Vehicle = "other" }));
        doc.EmbeddedUvProfile = new OdlAttachment(uvProfile.Encode());
        var studio = doc.ActiveLayer;
        Stripe(.35, .50, .09, 0.72, "#057D96");
        Stripe(.42, .50, .02, 0.72, "#F2C156");
        Stripe(.65, .50, .068, 0.72, "#057D96");
        Stripe(.59, .50, .014, 0.72, "#F2C156");
        var raster = new Layer("Accent peint au pinceau") { ExportVisibility = true };
        var brush = new RasterPaintStroke(guide.Width, guide.Height, new Dictionary<PaintTile, ImageShape>(), null,
            RasterTool.Brush, new RasterBrush(24, .65, .95, .9, .18, 1, 15, false), VectorColor.Parse("#23D1D8"));
        brush.Move(new SKPoint(700, 500), 1);
        brush.FinishPath(new SKPoint(720, 1550), 1);
        foreach (var tile in brush.Changed)
            if (brush.Finish(tile) is { } pixels)
                raster.AddShape(RasterPaintLayers.MakeTile(doc, guide.Width, guide.Height, tile, pixels, null));
        Assert.NotEmpty(raster.Shapes);
        doc.AddLayer(raster);
        doc.Livery = doc.Livery with { LayerSettings = [new(raster.Id, Raster: new(guide.Width, guide.Height))] };
        var driver = doc.Livery;
        var team = driver with { CustomerId = 3100, IRacing = new(true, true, false) };
        doc.Livery = team;
        var plates = new List<UvProfileMask>();
        var remaining = (byte[])selection.Clone();
        for (var start = 0; start < remaining.Length; start++)
        {
            if (remaining[start] < 128) continue;
            var plate = PixelSelection.Flood(guide.Width, guide.Height, start % guide.Width, start / guide.Width,
                (x, y) => remaining[y * guide.Width + x] >= 128);
            var bounds = UvProfileMask.From(plate);
            for (var y = bounds.Y; y < bounds.Y + bounds.Height; y++)
            for (var x = bounds.X; x < bounds.X + bounds.Width; x++)
                if (plate.Coverage[y * guide.Width + x] != 0) remaining[y * guide.Width + x] = 0;
            if (bounds.Width >= 16 && bounds.Height >= 16) plates.Add(bounds);
        }
        File.WriteAllLines(Path.Combine(output, "plaques-positions.txt"), plates.Select(p => $"{p.X} {p.Y} {p.Width} {p.Height}"));
        Assert.NotEmpty(plates);
        foreach (var plate in plates.OrderByDescending(p => p.Width * p.Height).Take(3))
        {
            var scale = guide.WidthMm / guide.Width;
            var n = new TextShape(new(scale * (plate.X + plate.Width / 2d), scale * (plate.Y + plate.Height / 2d)),
                "31", fontSize: scale * Math.Min(plate.Width, plate.Height) * .55, isBold: true, name: "Numéro personnalisé");
            n.VisualStyle.FillEnabled = true;
            n.VisualStyle.FillColor = VectorColor.Parse("#F2C156");
            n.VisualStyle.Stroke.IsEnabled = false;
            studio.Shapes.Add(n);
        }
        var profile = new IRacingProfile();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var prepare = typeof(MainWindow).GetMethod("PrepareLiveryPaint", flags)!;
        var metallic = Gray(guide.Width, 0);
        var roughness = Gray(guide.Width, 116);
        var spec = IRacingSpecMap.Encode(team, metallic, roughness, null);
        var teamPaint = Prepare(team);
        var teamFiles = profile.Encode(team, teamPaint, null);
        teamFiles.Add(IRacingSpecMap.Filename(team), spec);
        Assert.Equal(new[] { "car_num_team_3100.tga", "car_spec_team_3100.tga" }, teamFiles.Keys);
        var teamPath = Path.Combine(output, "equipe");
        Directory.CreateDirectory(teamPath);
        LiveryDelivery.VerifyExport(LiveryDelivery.Export(teamPath, teamFiles), teamFiles);
        var project = Path.Combine(output, "Mazda-MX5-Cup-ODL-31.odl");
        using (var stream = File.Create(project)) OdlArchive.Write(stream, OdlGraphMapper.Capture(doc));
        using (var stream = File.OpenRead(project))
        {
            var archive = OdlArchive.Read(stream);
            Assert.Equal(6, archive.SchemaVersion);
            var reopened = archive.Document;
            Assert.Equal(team.IRacing, reopened.Livery!.IRacing);
            Assert.Equal(team.GuideHash, reopened.Livery.GuideHash);
            Assert.NotNull(reopened.EmbeddedUvProfile);
            Assert.Contains(reopened.Layers, layer => reopened.Livery.IsRasterLayer(layer.Id) && layer.ExportVisibility == true);
            Assert.Contains(reopened.Layers.SelectMany(layer => layer.Shapes), shape => shape is TextShape { Content: "31" });
        }
        foreach (var shape in studio.Shapes.OfType<TextShape>().ToArray()) studio.Shapes.Remove(shape);
        doc.Livery = driver;
        var driverFiles = profile.Encode(driver, Prepare(driver), null);
        driverFiles.Add(IRacingSpecMap.Filename(driver), spec);
        var driverPath = Path.Combine(output, "pilote");
        Directory.CreateDirectory(driverPath);
        LiveryDelivery.VerifyExport(LiveryDelivery.Export(driverPath, driverFiles), driverFiles);
        var isolated = Path.Combine(output, "installation-isolee", "paint", vehicle.Id);
        Directory.CreateDirectory(isolated);
        Assert.Equal(isolated, profile.Destination(Path.Combine(output, "installation-isolee"), team));
        var first = LiveryDelivery.Install(isolated, teamFiles, LiveryDelivery.Inspect(isolated, teamFiles.Keys));
        var replacement = new Dictionary<string, byte[]>(teamFiles)
        {
            ["car_num_team_3100.tga"] = driverFiles["car_31.tga"]
        };
        var update = LiveryDelivery.Install(isolated, replacement, LiveryDelivery.Inspect(isolated, teamFiles.Keys));
        LiveryDelivery.VerifyExport(isolated, replacement);
        LiveryDelivery.RestoreAny(isolated, update, IRacingSpecMap.RestorationSets(team, profile));
        LiveryDelivery.VerifyExport(isolated, teamFiles);
        LiveryDelivery.RestoreAny(isolated, first, IRacingSpecMap.RestorationSets(team, profile));
        Assert.All(teamFiles.Keys, name => Assert.False(File.Exists(Path.Combine(isolated, name))));

        var alphaLayer = new Layer(IRacingSpecMap.BodyAlphaName) { IsVisible = false, IsLocked = true };
        alphaLayer.AddShape(new ImageShape(Gray(guide.Width, 147), new(guide.WidthMm / 2, guide.HeightMm / 2)) { IsLocked = true });
        doc.AddLayer(alphaLayer);
        var alphaProject = driver with { IRacing = new(false, false, true), TemplateLayers = [alphaLayer.Id] };
        var alphaPaint = Prepare(alphaProject);
        Assert.Equal(147, alphaPaint[3]);
        Assert.Equal(24, driverFiles["car_31.tga"][16]);
        Assert.Equal(32, profile.Encode(alphaProject, alphaPaint, null)["car_31.tga"][16]);

        if (captureNative)
        {
            await (Task)typeof(MainWindow).GetMethod("OpenOdlProjectAsync", flags)!.Invoke(window, [project])!;
            await Dispatcher.UIThread.InvokeAsync(window.UpdateLayout, DispatcherPriority.ApplicationIdle);
            CaptureNativeClient(window, Path.Combine(output, "atelier-uv.png"));
        }

        byte[] Prepare(LiveryProject settings)
        {
            doc.Livery = settings;
            object?[] values = [doc, settings, profile, null, null, null];
            Assert.Empty((List<string>)prepare.Invoke(window, values)!);
            return Assert.IsType<byte[]>(values[4]);
        }

        void Stripe(double u, double v, double width, double height, string hue)
        {
            var band = new RectangleShape(new(guide.WidthMm * u, guide.HeightMm * v), guide.WidthMm * width,
                guide.HeightMm * height, name: "Bande de décoration");
            band.VisualStyle.FillEnabled = true;
            band.VisualStyle.FillColor = VectorColor.Parse(hue);
            band.VisualStyle.Stroke.IsEnabled = false;
            studio.Shapes.Add(band);
        }

        static ImagePixels Gray(int dimension, byte value)
        {
            var pixels = new byte[dimension * dimension * 4];
            for (var i = 0; i < pixels.Length; i += 4)
            {
                pixels[i] = pixels[i + 1] = pixels[i + 2] = value;
                pixels[i + 3] = 255;
            }
            return ImagePixels.FromRgba(dimension, dimension, pixels);
        }
    }
}

[Collection("Avalonia controls")]
public sealed class IRacing2dQualificationTests(LiveryRecipeTestSession runtime) : IClassFixture<LiveryRecipeTestSession>
{
    [Fact]
    public async Task MazdaOfficialPsdExportsAndRestoresWithoutDesktop()
    {
        var source = Environment.GetEnvironmentVariable("ODL_IRACING_OFFICIAL_PSD");
        if (source == null) return;
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var output = TestOutput.WorkDirectory("iracing-mazda");
        await runtime.Session.Dispatch(async () =>
        {
            using var fixture = new LiveryRecipeTestWindow();
            await StudioModelTests.RunIRacing(fixture.Window, output, source, captureNative: false);
        }, timeout.Token);
    }
}
