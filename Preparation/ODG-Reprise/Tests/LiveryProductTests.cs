using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Services;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class LiveryProductTests
{
    [Fact]
    public async Task ProductProjectRoundTripsWithImmutableAssetsAndLegacyKeepsV2()
    {
        var document = new Document { Title = "Livrée locale" };
        var guide = ImagePixels.FromRgba(2, 1, [4, 3, 2, 255, 1, 2, 3, 255]);
        var technical = new Layer("Guide UV") { IsLocked = true };
        technical.AddShape(new ImageShape(guide, new Point(5, 2), name: "Guide") { IsLocked = true });
        document.AddLayer(technical);
        var store = new OdlFileStore();
        var legacy = OdlPersistenceTests.Output("legacy.odl");
        await store.SaveAsync(legacy, OdlGraphMapper.Capture(document), null);
        Assert.Equal(2, (await store.LoadAsync(legacy)).Project.SchemaVersion);
        document.Livery = new("lmu", "Voiture fictive", "Hypercar", "Template", 2, 1, technical.Id, null, null,
            true, [new("Porte", 0, 0, .5, .5, false, "porte")],
            new("autorise.obj", new string('A', 64), true), [new("Équipe", "A", "5", "FR", "B", "C")],
            guide.ContentKey, null, null);
        var path = OdlPersistenceTests.Output("product.odl");
        await store.SaveAsync(path, OdlGraphMapper.Capture(document), null);
        var project = (await store.LoadAsync(path)).Project;
        Assert.Equal(3, project.SchemaVersion);
        Assert.Equal(document.OdlId, project.Document.OdlId);
        var loaded = Assert.IsType<LiveryProject>(project.Document.Livery);
        Assert.Equal("porte", loaded.Zones.Single().Surface);
        Assert.Equal("5", loaded.Variants.Single().Number);
        Assert.Equal(document.Livery.Model, loaded.Model);
        Assert.Equal(guide.ContentKey, ((ImageShape)project.Document.Layers[1].Shapes.Single()).Pixels.ContentKey);
    }

    [Fact]
    public void LmuPaletteProtectionAndTgaOrientationAreChecked()
    {
        var guideHash = new string('a', 64);
        var project = new LiveryProject("lmu", "Fictive", "GT3", "UV", 2, 2, Guid.NewGuid(), null, null,
            true, [], null, [], guideHash, null, null);
        var art = ImagePixels.FromRgba(2, 2, [255, 0, 0, 255, 0, 255, 0, 255, 0, 0, 255, 255, 0, 0, 0, 0]);
        var regions = ImagePixels.FromRgba(2, 2, [0, 0, 0, 255, 255, 255, 255, 255, 255, 0, 0, 255, 0, 0, 255, 255]);
        var overlay = ImagePixels.FromRgba(2, 2, [10, 20, 30, 255, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]);
        var adapter = new LeMansUltimateProfile();
        var messages = new List<string>();
        adapter.Check(project, regions, overlay, messages);
        Assert.Empty(messages);
        adapter.Check(project with { LevelsPrepared = false }, overlay, null, messages);
        Assert.Equal(3, messages.Count);
        var paint = LiveryTextures.Composite(art, overlay);
        var package = adapter.Encode(project, paint, regions);
        Assert.Equal(adapter.TextureNames(project), package.Keys);
        var tga = package["customskin.tga"];
        Assert.Equal(2, tga[2]);
        Assert.Equal((ushort)2, BinaryPrimitives.ReadUInt16LittleEndian(tga.AsSpan(12)));
        Assert.Equal((ushort)2, BinaryPrimitives.ReadUInt16LittleEndian(tga.AsSpan(14)));
        Assert.Equal(32, tga[16]);
        Assert.Equal(0x28, tga[17]);
        Assert.Equal(24, package["customskin_region.tga"][16]);
        Assert.Equal(new byte[] { 30, 20, 10, 255, 0, 255, 0, 255, 255, 0, 0, 255, 255, 255, 255, 255 }, tga[18..]);
    }

    [Fact]
    public void LmuPorscheTemplatesResolveToDistinctCarsAndRejectAnInvertedPair()
    {
        var rsr = WorkshopCatalog.Resolve("lmu", "GTE", "porsche-911-rsr-19");
        var gt3 = WorkshopCatalog.Resolve("lmu", "LMGT3", "911GT3R_2024");
        Assert.Equal("Porsche_911RSR-19_2023", rsr.InstalledId);
        Assert.Equal("porsche-911-gt3-r", gt3.Id);
        Assert.Equal("GTE", rsr.DisplayCategory);
        Assert.Equal("LMGT3", gt3.DisplayCategory);

        var root = Path.GetDirectoryName(OdlPersistenceTests.Output("game"))!;
        var templates = Directory.CreateDirectory(Path.Combine(root, "Support", "LiveryTemplates")).FullName;
        var rsrPsd = Path.Combine(templates, "Template_GTE_PorscheRSR.psd");
        var gt3Psd = Path.Combine(templates, "Template_GT3_Porsche911LMGT3R_2025_ELMS.psd");
        var renamed = Path.Combine(root, "copie.psd");
        File.WriteAllBytes(rsrPsd, [1, 2]);
        File.WriteAllBytes(gt3Psd, [2, 3]);
        File.Copy(rsrPsd, renamed);
        Assert.Equal(rsrPsd, Assert.Single(WorkshopCatalog.Discover(rsr, root, null)));
        Assert.Equal(gt3Psd, Assert.Single(WorkshopCatalog.Discover(gt3, root, null)));
        WorkshopCatalog.ValidateLmuPsd(rsr, renamed, root);
        Assert.Throws<InvalidDataException>(() => WorkshopCatalog.ValidateLmuPsd(gt3, renamed, root));

        var pixels = ImagePixels.FromRgba(2, 1, [0, 0, 0, 255, 0, 0, 0, 255]);
        var overlay = ImagePixels.FromRgba(2, 1, [0, 0, 0, 255, 0, 0, 0, 0]);
        var project = new LiveryProject("lmu", rsr.Id, rsr.Category, Path.GetFileNameWithoutExtension(rsrPsd),
            2, 1, Guid.NewGuid(), null, null, true, [], null, [], pixels.ContentKey, null, null);
        var messages = new List<string>();
        var profile = new LeMansUltimateProfile();
        profile.Check(project, pixels, overlay, messages);
        Assert.Empty(messages);
        profile.Check(project with { Template = Path.GetFileName(gt3Psd) }, pixels, overlay, messages);
        Assert.Contains("Porsche 911 GT3 R (LMGT3)", Assert.Single(messages));

        File.WriteAllBytes(Path.Combine(root, "start_protected_game.exe"), []);
        var destination = Directory.CreateDirectory(Path.Combine(root, "UserData", "Liveries")).FullName;
        Assert.Equal(destination, profile.Destination(root, project));
        Assert.Equal(destination, profile.Destination(root, project with { Vehicle = gt3.Id, VehicleClass = gt3.Category }));
    }

    [Fact]
    public void ReadsBottomRightRleTgaAndRejectsPacketOverflow()
    {
        var path = OdlPersistenceTests.Output("import.tga");
        byte[] data = [0, 0, 10, 0, 0, 0, 0, 0, 0, 0, 0, 0, 2, 0, 2, 0, 32, 0x18,
            0x81, 0, 0, 255, 100,
            1, 0, 255, 0, 255, 255, 0, 0, 255];
        File.WriteAllBytes(path, data);
        var image = LiveryTextures.ReadTga(path);
        Assert.Equal(new byte[] { 0, 0, 255, 255, 0, 255, 0, 255, 255, 0, 0, 100, 255, 0, 0, 100 }, image.CopyRgba());
        data[18] = 0x84;
        File.WriteAllBytes(path, data);
        Assert.Throws<InvalidDataException>(() => LiveryTextures.ReadTga(path));
    }

    [Fact]
    public void Bc1WritesOpaqueBlocksAndCompleteMipChainForOddSize()
    {
        var pixels = Enumerable.Range(0, 24).SelectMany(i => new byte[] { 0, 0, i % 4 < 2 ? (byte)0 : (byte)255, 255 }).ToArray();
        var dds = LiveryDds.EncodeBc1(4, 6, pixels);
        Assert.True(dds.AsSpan(0, 4).SequenceEqual("DDS "u8));
        Assert.True(dds.AsSpan(84, 4).SequenceEqual("DXT1"u8));
        Assert.Equal(3, BinaryPrimitives.ReadInt32LittleEndian(dds.AsSpan(28)));
        Assert.Equal(128 + 16 + 8 + 8, dds.Length);
        var first = dds.AsSpan(128, 8);
        Assert.Equal(31, BinaryPrimitives.ReadUInt16LittleEndian(first));
        Assert.Equal(0, BinaryPrimitives.ReadUInt16LittleEndian(first[2..]));
        Assert.Equal(0x05050505u, BinaryPrimitives.ReadUInt32LittleEndian(first[4..]));
    }

    [Fact]
    public void ReferenceLmuPairLoadsAtNativeResolution()
    {
        var local = Environment.GetEnvironmentVariable("ODL_REFERENCE_EXAMPLES");
        if (local == null) return;
        var folder = Path.Combine(local, "LMU", "Corvette", "GT3");
        var paint = LiveryTextures.ReadTga(Path.Combine(folder, "customskin.tga"));
        var regions = LiveryTextures.ReadTga(Path.Combine(folder, "customskin_region.tga"));
        Assert.Equal((4096, 4096), (paint.Width, paint.Height));
        Assert.Equal((paint.Width, paint.Height), (regions.Width, regions.Height));
        Assert.False(paint.HasAlpha);
        var project = new LiveryProject("lmu", "Corvette", "LMGT3", "UV", 4096, 4096,
            Guid.NewGuid(), null, null, true, [], null, [], paint.ContentKey, null, null);
        var output = new LeMansUltimateProfile().Encode(project, paint.CopyRgba(), regions);
        Assert.Equal(2, output["customskin.tga"][2]);
        Assert.Equal(32, output["customskin.tga"][16]);
        Assert.Equal(24, output["customskin_region.tga"][16]);
        var restored = OdlPersistenceTests.Output("export.tga");
        File.WriteAllBytes(restored, output["customskin.tga"]);
        Assert.Equal(paint.ContentKey, LiveryTextures.ReadTga(restored).ContentKey);
    }

    [Fact]
    public void VerifiedShowroomPairRoundTripsWithObservedHeaders()
    {
        var folder = Environment.GetEnvironmentVariable("ODL_REFERENCE_LMU_SHOWROOM");
        if (folder == null) return;
        var paint = LiveryTextures.ReadTga(Path.Combine(folder, "customskin.tga"));
        var regions = LiveryTextures.ReadTga(Path.Combine(folder, "customskin_region.tga"));
        var project = new LiveryProject("lmu", "Voiture de référence", "GT", "UV", paint.Width, paint.Height,
            Guid.NewGuid(), null, null, true, [], null, [], paint.ContentKey, null, null, LmuShowroomFormat: true);
        var package = new LeMansUltimateProfile().Encode(project, paint.CopyRgba(), regions);
        Assert.Equal(new byte[] { 10, 32, 8 }, new[] { package["customskin.tga"][2], package["customskin.tga"][16], package["customskin.tga"][17] });
        Assert.Equal(new byte[] { 2, 24, 0 }, new[] { package["customskin_region.tga"][2], package["customskin_region.tga"][16], package["customskin_region.tga"][17] });
        var folderOut = Path.GetDirectoryName(OdlPersistenceTests.Output("pair"))!;
        Assert.Equal(paint.ContentKey, Verify("customskin.tga"));
        Assert.Equal(regions.ContentKey, Verify("customskin_region.tga"));
        string Verify(string name)
        {
            var path = Path.Combine(folderOut, name);
            File.WriteAllBytes(path, package[name]);
            return LiveryTextures.ReadTga(path).ContentKey;
        }
    }

    [Fact]
    public void RallyPackageKeepsAlphaAndAddsNewFolderWithoutReplacingExistingLivery()
    {
        var profile = new AssettoCorsaRallyProfile();
        var official = Environment.GetEnvironmentVariable("ODL_REFERENCE_ACR_BODY");
        var guide = official == null ? null : LiveryTextures.ReadPng(official);
        Assert.True(guide == null || guide.Width == guide.Height);
        var project = new LiveryProject("acr", "Peugeot306IIMaxi", "Rallye", "Body", guide?.Width ?? 1254, guide?.Height ?? 1254,
            Guid.NewGuid(), null, null, true, [], null, [], new string('a', 64), null, null);
        var (width, height) = profile.OutputSize(project);
        var rgba = new byte[width * height * 4];
        rgba[3] = 255;
        var package = profile.Encode(project, rgba, null);
        var dds = package["body_livery_albedo.dds"];
        Assert.True(dds.AsSpan(84, 4).SequenceEqual("DXT5"u8));
        Assert.Equal(1, BinaryPrimitives.ReadInt32LittleEndian(dds.AsSpan(28)));
        Assert.Equal(255, dds[128]);
        Assert.Equal(0, dds[129]);
        Assert.Equal(0, dds[130] & 7);
        Assert.Equal(1, (dds[130] >> 3) & 7);
        Assert.Equal(48, BinaryPrimitives.ReadInt32BigEndian(package["icon.png"].AsSpan(16)));
        Assert.Equal(48, BinaryPrimitives.ReadInt32BigEndian(package["icon.png"].AsSpan(20)));
        using var json = System.Text.Json.JsonDocument.Parse(package["livery.json"]);
        Assert.True(json.RootElement.GetProperty("UseStickers").GetBoolean());
        var root = Path.GetDirectoryName(OdlPersistenceTests.Output("game"))!;
        var target = Directory.CreateDirectory(Path.Combine(root, "Liveries", project.Vehicle)).FullName;
        var existing = Directory.CreateDirectory(Path.Combine(target, "existing")).FullName;
        Directory.CreateDirectory(Path.Combine(target, "_ignored"));
        Assert.Equal(target, profile.Destination(root, project));
        var written = LiveryDelivery.InstallNewLivery(target, package, 2);
        Assert.Equal(profile.TextureNames(project).Order(), Directory.GetFiles(written).Select(Path.GetFileName).Order());
        Assert.True(Directory.Exists(existing));
        Assert.Throws<IOException>(() => LiveryDelivery.InstallNewLivery(target, package, 2));
    }

    [Fact]
    public void RealAms2GuideProducesNativeSizeBodyTexture()
    {
        var local = Environment.GetEnvironmentVariable("ODL_REFERENCE_EXAMPLES");
        if (local == null) return;
        const string name = "AMS2_merc_amg_gt3_evo_template";
        var folder = Path.Combine(local, "AMS2", name);
        var guide = LiveryTextures.ReadPng(Path.Combine(folder, name + ".png"));
        var project = new LiveryProject("ams2", Automobilista2Profile.Vehicle, "GT3", "BODY", guide.Width, guide.Height,
            Guid.NewGuid(), null, null, true, [], null, [], guide.ContentKey, null, null);
        var profile = new Automobilista2Profile();
        var messages = new List<string>();
        profile.Check(project, null, null, messages);
        Assert.Empty(messages);
        var (width, height) = profile.OutputSize(project);
        var guidePixels = LiveryTextures.Reduce(guide, width, height);
        var expected = File.ReadAllBytes(Path.Combine(folder, name + ".dds"));
        var output = profile.Encode(project, guidePixels.CopyRgba(), null)["body.dds"];
        Assert.True(expected.AsSpan(12, 8).SequenceEqual(output.AsSpan(12, 8)));
        Assert.True(expected.AsSpan(84, 4).SequenceEqual(output.AsSpan(84, 4)));
        Assert.True(BinaryPrimitives.ReadInt32LittleEndian(output.AsSpan(28)) > 1);
        var source = Environment.GetEnvironmentVariable("ODL_REFERENCE_AMS2_OVERRIDES");
        if (source == null) return;
        var activePath = Path.Combine(source, Ams2Overrides.UserFile);
        var initial = File.ReadAllBytes(activePath);
        var sandbox = Path.GetDirectoryName(OdlPersistenceTests.Output("staging"))!;
        var userFile = Path.Combine(sandbox, Ams2Overrides.UserFile);
        File.WriteAllBytes(userFile, initial);
        var entries = XDocument.Load(userFile);
        var selected = entries.Root!.Elements("LIVERY_OVERRIDE").First(entry =>
            entry.Elements("TEXTURE").Any(node => (string?)node.Attribute("NAME") == "BODY"));
        var slot = (int)selected.Attribute("LIVERY")!;
        var body = selected.Elements("TEXTURE").Single(node => (string?)node.Attribute("NAME") == "BODY");
        var previous = (string?)body.Attribute("PATH");
        var root = profile.DetectRoot();
        if (root != null) Assert.Contains(Ams2SlotCatalog.Read(root), choice => choice.Id == slot);
        var miniature = Ams2Preview.Encode(ImagePixels.FromRgba(2, 1, [255, 180, 0, 255, 35, 25, 80, 255]));
        Ams2Preview.Validate(miniature);
        var plan = Ams2Overrides.Prepare(sandbox, slot, output, miniature);
        Assert.Equal(previous, plan.PreviousBody);
        var bodyName = Ams2Overrides.InstallationNames(slot)[0];
        var previewName = plan.Files.Keys.Single(file => file.EndsWith(".dds", StringComparison.Ordinal) && file != bodyName);
        var names = plan.Files.Keys.ToArray();
        body.SetAttributeValue("PATH", bodyName);
        var previewNode = selected.Element("PREVIEWIMAGE");
        if (previewNode == null)
        {
            previewNode = new XElement("PREVIEWIMAGE");
            selected.Add(previewNode);
        }
        previewNode.SetAttributeValue("PATH", previewName);
        var backup = LiveryDelivery.Install(sandbox, plan.Files, plan.Expected);
        Assert.True(XNode.DeepEquals(entries.Root, XDocument.Load(userFile).Root));
        Assert.Equal(output, File.ReadAllBytes(Path.Combine(sandbox, bodyName)));
        Assert.Equal(miniature, File.ReadAllBytes(Path.Combine(sandbox, previewName)));
        LiveryDelivery.Restore(sandbox, backup, names);
        Assert.Equal(initial, File.ReadAllBytes(userFile));
        Assert.Equal(initial, File.ReadAllBytes(activePath));
        Assert.False(File.Exists(Path.Combine(sandbox, bodyName)));
        Assert.False(File.Exists(Path.Combine(sandbox, previewName)));
    }

    [Fact]
    public void IRacingSpecularPacksSeparateRgbAndOptionalReflectionChannels()
    {
        var project = new LiveryProject("iracing", "car", "", "UV", 1024, 1024, Guid.NewGuid(), null, null,
            true, [], null, [], new string('a', 64), null, null, CustomerId: 42, IRacing: new(true, true, true));
        var metallic = Gray(64);
        var roughness = Gray(192);
        var mask = Gray(128);
        Assert.Equal("car_spec_team_42.tga", IRacingSpecMap.Filename(project));
        Assert.Equal("car_spec_42.tga", IRacingSpecMap.Filename(project with { IRacing = null }));
        Assert.Equal(24, IRacingSpecMap.Encode(project, metallic, roughness, null)[16]);
        var tga = IRacingSpecMap.Encode(project, metallic, roughness, mask);
        Assert.Equal(32, tga[16]);
        var path = OdlPersistenceTests.Output("material.tga");
        File.WriteAllBytes(path, tga);
        Assert.True(LiveryTextures.ReadTga(path).Rgba[..4].SequenceEqual(new byte[] { 64, 192, 255, 128 }));
        Assert.Throws<IOException>(() => IRacingSpecMap.Encode(project with { Width = 2048 }, metallic, roughness, mask));

        static ImagePixels Gray(byte sample)
        {
            var rgba = new byte[1024 * 1024 * 4];
            for (var index = 0; index < rgba.Length; index += 4)
            {
                rgba[index] = rgba[index + 1] = rgba[index + 2] = sample;
                rgba[index + 3] = 255;
            }
            return ImagePixels.FromRgba(1024, 1024, rgba);
        }
    }

    [Fact]
    public void RleRoundTripsRunsAndRawPacketsWithoutCrossingScanlines()
    {
        const int width = 260;
        const int height = 3;
        var rgba = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var at = (y * width + x) * 4;
            rgba[at] = (byte)(x < 135 ? y + 20 : x % 141);
            rgba[at + 1] = (byte)(y * 25);
            rgba[at + 2] = 90;
            rgba[at + 3] = 255;
        }
        var tga = LiveryTextures.Tga(width, height, rgba, rle: true);
        Assert.Equal(10, tga[2]);
        var offset = 18;
        var raw = new List<byte>();
        var row = 0;
        while (offset < tga.Length)
        {
            var flags = tga[offset++];
            var length = (flags & 127) + 1;
            Assert.InRange(length, 1, width - row);
            for (var i = 0; i < length; i++)
            {
                raw.AddRange(tga.AsSpan(offset, 3));
                if ((flags & 128) == 0) offset += 3;
            }
            if ((flags & 128) != 0) offset += 3;
            row = (row + length) % width;
        }
        Assert.Equal(0, row);
        Assert.Equal(LiveryTextures.Tga(width, height, rgba, rle: false)[18..], raw);
    }

    [Fact]
    public void InstallationPreservesBothVersionsAndRestoresInitiallyMissingFile()
    {
        var folder = Path.GetDirectoryName(OdlPersistenceTests.Output("game"))!;
        string[] names = ["customskin.tga", "customskin_region.tga"];
        var first = Path.Combine(folder, names[0]);
        var second = Path.Combine(folder, names[1]);
        File.WriteAllBytes(first, [1]);
        var package = new Dictionary<string, byte[]> { [names[0]] = [2], [names[1]] = [3] };
        var expected = LiveryDelivery.Inspect(folder, names);
        File.WriteAllBytes(first, [4]);
        Assert.Throws<IOException>(() => LiveryDelivery.Install(folder, package, expected));
        Assert.Equal(new byte[] { 4 }, File.ReadAllBytes(first));
        Assert.False(File.Exists(second));
        var export = LiveryDelivery.Export(folder, package);
        Assert.Equal(new byte[] { 3 }, File.ReadAllBytes(Path.Combine(export, names[1])));
        var backup = LiveryDelivery.Install(folder, package, LiveryDelivery.Inspect(folder, names));
        Assert.Equal(new byte[] { 4 }, File.ReadAllBytes(Path.Combine(backup, names[0])));
        Assert.Equal(new byte[] { 3 }, File.ReadAllBytes(second));
        var restored = LiveryDelivery.Restore(folder, backup, names);
        Assert.Equal(new byte[] { 4 }, File.ReadAllBytes(first));
        Assert.False(File.Exists(second));
        Assert.Equal(new byte[] { 3 }, File.ReadAllBytes(Path.Combine(restored, names[1])));
        Assert.Throws<IOException>(() => LiveryDelivery.Restore(folder, backup, names));
    }

    [Fact]
    public void ObjUsesItsOwnAtlasAndRendererPicksTheVisibleSurface()
    {
        var file = OdlPersistenceTests.Output("fixture.obj");
        File.WriteAllText(file, """
            mtllib should-never-be-opened.mtl
            v -1 -1 0
            v 1 -1 0
            v 0 1 0
            vt 0 0
            vt 1 0
            vt 0.5 1
            g Body
            f -3/-3 -2/-2 -1/-1
            """);
        var mesh = LiveryObjMesh.Read(file);
        Assert.Equal(1, mesh.Uvs[0].Y);
        Assert.Equal(0, mesh.Uvs[2].Y);
        var camera = new LiveryCamera(0, 0, 3.1f, Vector2.Zero);
        var frame = LiveryPreviewRenderer.Render(mesh, [255, 0, 0, 255], 1, 1, [], camera,
            LiveryPreviewMode.Paint, 160, 100, CancellationToken.None);
        var center = 80 + 50 * 160;
        Assert.Equal(0, frame.FaceIndices[center]);
        Assert.InRange(frame.Uvs[center].X, .48f, .52f);
        Assert.InRange(frame.Uvs[center].Y, .48f, .52f);
        Assert.Equal(0, frame.Pixels[center] & 0xffff);
        Assert.Equal("Body", mesh.Faces[0].Surface);
        File.AppendAllText(file, "\nf 1 2 3\n");
        Assert.Throws<InvalidDataException>(() => LiveryObjMesh.Read(file));
    }

    [Fact]
    public void VerifiedZonePairMapsRelativeCoordinatesInBothDirections()
    {
        var from = new LiveryZone("Gauche", 0, .25, .25, .25, false);
        var to = new LiveryZone("Droite", .5, .5, .5, .25, false);
        var relation = new LiverySymmetry(from.Name, to.Name, true, false);
        var (u, v) = relation.Map(from, to, .0625, .375);
        Assert.Equal((.875, .625), (u, v));
        Assert.Equal((.0625, .375), relation.Map(to, from, u, v));
        Assert.Throws<ArgumentException>(() => relation.Map(from, to, .4, .375));
    }
}

[Collection("Avalonia controls")]
public sealed class LiveryRasterUiTests(UiSmokeSession runtime) : IClassFixture<UiSmokeSession>
{
    [Fact]
    public async Task NativeCanvasRendersAms2BodyAtFullResolutionWithoutFlatteningRallyAlpha()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await runtime.Session.Dispatch(() =>
        {
            using var fixture = new UiSmokeWindow();
            var doc = (Document)fixture.Model.Document;
            doc.PageBounds = new(0, 0, 128 * 25.4 / 96, 192 * 25.4 / 96);
            var ams2 = new LiveryProject("ams2", Automobilista2Profile.Vehicle, "GT3", "UV", 128, 192,
                Guid.NewGuid(), null, null, true, [], null, [], new string('a', 64), null, null, BaseColor: "#349A78");
            doc.Livery = ams2;
            var raw = fixture.Window.CaptureLiveryPaint(doc, ams2, null, 4096, 6144);
            Assert.Equal(4096 * 6144 * 4, raw.Length);
            Assert.Equal(new byte[] { 0x34, 0x9a, 0x78, 255 }, raw[^4..]);
            var rally = ams2 with { Game = "acr", Vehicle = "Peugeot306IIMaxi" };
            var transparent = fixture.Window.CaptureLiveryPaint(doc, rally, null, 16, 24, preserveAlpha: true);
            Assert.Equal(0, transparent[^1]);
            return true;
        }, timeout.Token);
    }

    [Fact]
    public async Task NativeCanvasExportsDecorationAndProtectionWithoutGuideOrRegionPixels()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await runtime.Session.Dispatch(() =>
        {
            using var fixture = new UiSmokeWindow();
            var doc = (Document)fixture.Model.Document;
            const int width = 64, height = 32;
            var guide = ImagePixels.FromRgba(width, height, Enumerable.Range(0, width * height)
                .SelectMany(_ => new byte[] { 0, 255, 0, 255 }).ToArray());
            var mask = ImagePixels.FromRgba(width, height, Enumerable.Range(0, width * height)
                .SelectMany(i => new byte[] { 255, 0, 0, (byte)(i % width < width / 4 ? 255 : 0) }).ToArray());
            var region = ImagePixels.FromRgba(width, height, Enumerable.Repeat((byte)255, width * height * 4).ToArray());
            var artwork = ImagePixels.FromRgba(16, 32, Enumerable.Range(0, 16 * 32)
                .SelectMany(_ => new byte[] { 0, 0, 255, 255 }).ToArray());
            doc.PageBounds = new(0, 0, guide.WidthMm, guide.HeightMm);
            doc.ActiveLayer.AddShape(new ImageShape(artwork, new Point(guide.WidthMm / 2, guide.HeightMm / 2)));
            Layer Put(string name, ImagePixels pixels)
            {
                var layer = new Layer(name) { IsLocked = true };
                layer.AddShape(new ImageShape(pixels, new Point(guide.WidthMm / 2, guide.HeightMm / 2)) { IsLocked = true });
                doc.AddLayer(layer);
                return layer;
            }
            var g = Put("Guide", guide);
            var r = Put("Régions", region);
            var p = Put("Protection", mask);
            var project = new LiveryProject("lmu", "Fictive", "GT", "UV", width, height, g.Id, r.Id, p.Id,
                true, [], null, [], guide.ContentKey, region.ContentKey, mask.ContentKey, BaseColor: "#123456");
            doc.Livery = project;
            Assert.Same(mask, LiveryTextures.TechnicalImage(doc, p.Id, mask.ContentKey));
            var rgba = fixture.Window.CaptureLiveryPaint(doc, project, mask, width, height);
            byte[] Read(int x) => rgba.AsSpan((x + height / 2 * width) * 4, 4).ToArray();
            Assert.Equal(new byte[] { 255, 0, 0, 255 }, Read(3));
            Assert.Equal(new byte[] { 0, 0, 255, 255 }, Read(32));
            Assert.Equal(new byte[] { 0x12, 0x34, 0x56, 255 }, Read(55));
            return true;
        }, timeout.Token);
    }
}
