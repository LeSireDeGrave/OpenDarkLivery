// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

[Collection("Avalonia controls")]
public sealed class Ams2VehicleExportTests(UiSmokeSession runtime) : IClassFixture<UiSmokeSession>
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static Ams2Vehicle McLaren => Ams2Vehicle.McLaren;
    private static Ams2Vehicle Mercedes => Ams2Vehicle.Mercedes;

    [Fact]
    public void RefusesWrongGameVehicleTemplateAndCategory()
    {
        var project = Project(McLaren.Id, McLaren.Template);
        var profile = Assert.IsType<Automobilista2Profile>(LiveryGames.Get(project));
        var oldId = project with { Vehicle = McLaren.CatalogId };
        Assert.Equal(McLaren, Assert.IsType<Automobilista2Profile>(LiveryGames.Get(oldId)).Car);
        Assert.Empty(Check(profile, oldId));
        Assert.Contains(McLaren.Name, profile.Status);
        Assert.DoesNotContain(Mercedes.Name, profile.Status);
        Assert.Empty(Check(profile, project));
        Assert.DoesNotContain(Mercedes.Name, LiveryGames.Get("ams2").Status);
        Assert.Contains("McLaren 720S GT3.", Assert.Single(Check(profile,
            project with { Template = "AMS2_mclaren_720s_gt3_template.psd" })));
        var mismatch = project with { Template = Mercedes.Template + ".psd" };
        var message = Assert.Single(Check(profile, mismatch));
        Assert.Contains(McLaren.Name, message);
        Assert.Contains(Mercedes.Name, message);
        Assert.Throws<InvalidDataException>(() => profile.Encode(mismatch, [], null));
        Assert.Throws<InvalidDataException>(() => profile.Destination("unused", mismatch));
        var reverse = Project(Mercedes.Id, McLaren.Template + ".psd");
        message = Assert.Single(Check(LiveryGames.Get(reverse), reverse));
        Assert.Contains(McLaren.Name, message);
        Assert.Contains(Mercedes.Name, message);
        Assert.Contains(McLaren.Name, Assert.Single(Check(profile, project with { VehicleClass = "GT4" })));
        Assert.Contains("Automobilista 2", Assert.Single(Check(profile, project with { Game = "lmu" })));
        message = Assert.Single(Check(new Automobilista2Profile(), project));
        Assert.Contains(McLaren.Name, message);
        Assert.Contains(Mercedes.Name, message);
        var bmw = project with { Vehicle = "bmw-m4-gt3", Template = "Guide-BMW" };
        var bmwProfile = Assert.IsType<Automobilista2Profile>(LiveryGames.Get(bmw));
        Assert.True(bmwProfile.CanExport);
        Assert.NotEmpty(Check(bmwProfile, bmw));
        Assert.Throws<InvalidDataException>(() => bmwProfile.Encode(bmw, [], null));
        var unknown = project with { Vehicle = "vehicule-hors-catalogue-recette", Template = "Guide-Hors-Catalogue" };
        var unavailable = LiveryGames.Get(unknown);
        Assert.False(unavailable.CanExport);
        Assert.False(unavailable.CanInstall);
        message = Assert.Single(Check(unavailable, unknown));
        Assert.Contains(Automobilista2Profile.NoExport, message);
        Assert.DoesNotContain(Mercedes.Name, message);
    }

    [Fact]
    public async Task OfficialMcLarenPsdOrangeRectanglePreviewAndV4()
    {
        var output = Environment.GetEnvironmentVariable("ODL_AMS2_023");
        if (output == null) return;
        var source = Path.Combine(output, "Reiza", McLaren.Template + ".psd");
        var originalHash = Hash(source);
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        await runtime.Session.Dispatch(async () =>
        {
            CandidatePaths.UseDataDirectory(Path.Combine(output, "app-state-" + Guid.NewGuid().ToString("N")));
            using var fixture = new UiSmokeWindow();
            var window = fixture.Window;
            var document = Assert.IsType<Document>(fixture.Model.Document);
            var authoring = Path.Combine(output, "McLaren-orange-" + Guid.NewGuid().ToString("N") + ".odl");
            window.OdlPathPickerForTests = (_, _) => Task.FromResult<string?>(authoring);
            window.OdlMessageForTests = (title, message) => throw new InvalidOperationException(title + " " + message);
            var vehicle = WorkshopCatalog.Resolve("ams2", "gt3-gen2", McLaren.CatalogId);
            Assert.Equal(McLaren.Id, vehicle.Id);
            Assert.Equal("GT3 Gen2", vehicle.DisplayCategory);
            var index = PsdTemplateIndex.Read(source);
            Assert.Equal((4096, 6144), (index.Width, index.Height));
            Assert.True(NativeWorkshopPsd.FindGuide(index) != null, string.Join(", ", index.Layers.Select(layer => layer.Name)));
            Invoke("BeginWorkshopCreation", false, null, source);
            var draft = typeof(MainWindow).GetField("_workshopDraft", Private)!.GetValue(window)!;
            SetDraft("Game", LiveryGames.Get("ams2"));
            SetDraft("Vehicle", vehicle);
            SetDraft("Step", 3);
            SetDraft("PendingTemplate", source);
            Invoke("RenderWorkshopCreation");
            Click(await WaitFor(() => FindButton("Importer et ouvrir l’atelier")));
            var project = await WaitFor(() => document.Livery);
            Assert.Equal(McLaren.Id, project.Vehicle);
            Assert.Equal("GT3 Gen2", project.VehicleClass);
            Assert.Equal(Path.GetFileName(source), project.Template);
            Assert.True(project.LevelsPrepared);
            fixture.Flush();
            window.UiCommands.CreateShape.Execute(ShapeType.Rectangle);
            var page = document.PageBounds;
            fixture.Drag(new Core.Point(page.Width * .38, page.Height * .37), new Core.Point(page.Width * .64, page.Height * .64));
            var shape = Assert.IsType<RectangleShape>(Assert.Single(fixture.Selection.GetSelectedShapes()));
            shape.VisualStyle.FillEnabled = true;
            shape.VisualStyle.FillColor = new VectorColor(246, 116, 27);
            shape.VisualStyle.Stroke.IsEnabled = false;
            document.NotifyModified();
            fixture.Flush();
            Click(await WaitFor(() => FindButton("Texture finale")));
            var host = Assert.IsType<Border>(Field("_finalExportHost"));
            CheckPreview(4096, 6144, blocked: false, null);
            SaveFrame("McLaren-export-final.png");
            var profile = LiveryGames.Get(project);
            object?[] prepare = [document, project, profile, null, null, null];
            Assert.Empty(Assert.IsType<List<string>>(Invoke("PrepareLiveryPaint", prepare)));
            var dds = profile.Encode(project, Assert.IsType<byte[]>(prepare[4]), null)["body.dds"];
            Assert.True(dds.AsSpan(84, 4).SequenceEqual("DXT1"u8));
            Assert.Equal(13, BinaryPrimitives.ReadInt32LittleEndian(dds.AsSpan(28, 4)));
            File.WriteAllBytes(Path.Combine(output, "McLaren-body.dds"), dds);
            using var texture = new ImageMagick.MagickImage(dds, ImageMagick.MagickFormat.Dds);
            var decoded = LiveryTextures.ReadRenderedPng(texture.ToByteArray(ImageMagick.MagickFormat.Png32));
            Assert.True(ReadPreview().Rgba.SequenceEqual(decoded.Rgba));
            Assert.True(await (Task<bool>)Invoke("SaveDocumentAsync", true)!);
            await (Task)Invoke("OpenOdlProjectAsync", authoring)!;
            window = WorkshopRecipe.Active(window);
            document = WorkshopRecipe.DocumentOf(window);
            host = Assert.IsType<Border>(Field("_finalExportHost"));
            var persisted = Assert.IsType<LiveryProject>(document.Livery);
            Assert.Equal(project.Vehicle, persisted.Vehicle);
            Assert.Equal(project.VehicleClass, persisted.VehicleClass);
            Assert.Equal(project.Template, persisted.Template);
            Assert.Equal(project.GuideHash, persisted.GuideHash);
            var reopened = Assert.IsType<RectangleShape>(document.Layers.SelectMany(layer => layer.Shapes).Single(node => node.Id == shape.Id));
            Assert.Equal(shape.VisualStyle.FillColor, reopened.VisualStyle.FillColor);
            Assert.Equal(shape.GetWorldBounds(), reopened.GetWorldBounds());
            Click(await WaitFor(() => FindButton("Texture finale")));
            CheckPreview(4096, 6144, blocked: false, null);

            document.Livery = persisted with { Template = Mercedes.Template };
            Invoke("RefreshFinalExport");
            CheckPreview(persisted.Width, persisted.Height, blocked: true, Mercedes.Name);
            SaveFrame("McLaren-refus-template.png");
            document.Livery = persisted with { Vehicle = "bmw-m4-gt3", Template = "Guide-BMW" };
            Invoke("RefreshFinalExport");
            CheckPreview(persisted.Width, persisted.Height, blocked: true, "Identité du template UV non vérifiée",
                vehicleName: "BMW M4 GT3");
            document.Livery = persisted with { Vehicle = "vehicule-hors-catalogue-recette", Template = "Guide-Hors-Catalogue" };
            Invoke("RefreshFinalExport");
            CheckPreview(persisted.Width, persisted.Height, blocked: true, Automobilista2Profile.NoExport,
                vehicleName: WorkshopCatalog.Resolve("ams2", persisted.VehicleClass, document.Livery.Vehicle).Label);
            SaveFrame("Composition-export-indisponible.png");
            document.Livery = persisted;

            object? Invoke(string name, params object?[] args) => typeof(MainWindow).GetMethod(name, Private)!.Invoke(window, args);
            object? Field(string name) => typeof(MainWindow).GetField(name, Private)!.GetValue(window);
            void SetDraft(string property, object? value) =>
                draft.GetType().GetProperty(property, Private | BindingFlags.Public)!.SetValue(draft, value);
            Button? FindButton(string name) => window.GetLogicalDescendants().OfType<Button>().LastOrDefault(button =>
                Equals(button.Content, name) && button.IsEffectivelyEnabled && button.IsEffectivelyVisible);
            void Click(Button button)
            {
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                fixture.Flush();
            }
            async Task<T> WaitFor<T>(Func<T?> read) where T : class
            {
                for (var attempt = 0; attempt < 300; attempt++)
                {
                    if (read() is { } value) return value;
                    await Task.Delay(100, timeout.Token);
                    fixture.Flush();
                }
                var messages = window.GetLogicalDescendants().OfType<TextBlock>()
                    .Where(label => label.IsEffectivelyVisible).Select(label => label.Text);
                throw new InvalidOperationException(string.Join("\n", messages));
            }
            ImagePixels ReadPreview()
            {
                using var stream = new MemoryStream();
                Assert.IsType<Bitmap>(Field("_finalExportBitmap")).Save(stream, PngBitmapEncoderOptions.Default);
                return LiveryTextures.ReadRenderedPng(stream.ToArray());
            }
            void CheckPreview(int width, int height, bool blocked, string? reason, string vehicleName = "McLaren 720S GT3 Evo")
            {
                Assert.IsType<Grid>(host.Child);
                var labels = string.Join("\n", host.GetLogicalDescendants().OfType<TextBlock>().Select(label => label.Text));
                Assert.Contains(vehicleName, labels);
                Assert.Equal(blocked, labels.Contains("Export bloqué", StringComparison.Ordinal));
                if (reason != null) Assert.Contains(reason, labels);
                if (reason != Mercedes.Name) Assert.DoesNotContain(Mercedes.Name, labels);
                var pixels = ReadPreview();
                Assert.Equal((width, height), (pixels.Width, pixels.Height));
                var center = pixels.Rgba.Slice((width / 2 + height / 2 * width) * 4, 4);
                Assert.InRange(center[0], 230, 255);
                Assert.InRange(center[1], 105, 130);
                Assert.InRange(center[2], 15, 40);
                Assert.True(pixels.Rgba.Slice((width / 10 + height / 10 * width) * 4, 4)
                    .SequenceEqual(new byte[] { 255, 255, 255, 255 }));
            }
            void SaveFrame(string name)
            {
                using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("Capture indisponible.");
                frame.Save(Path.Combine(output, name), PngBitmapEncoderOptions.Default);
            }
            return true;
        }, timeout.Token);
        Assert.Equal(originalHash, Hash(source));
    }

    [Fact]
    public void RealMcLarenConfigurationAndIsolatedInstallRestore()
    {
        var output = Environment.GetEnvironmentVariable("ODL_AMS2_023");
        if (output == null) return;
        var root = Assert.IsType<string>(new Automobilista2Profile(McLaren).DetectRoot());
        var profile = new Automobilista2Profile(McLaren);
        var original = Automobilista2Profile.OverrideDirectory(root, McLaren);
        var activeXml = Path.Combine(original, McLaren.UserFile);
        var activeHash = Hash(activeXml);
        var slots = Ams2SlotCatalog.Read(root, McLaren);
        Assert.NotEmpty(slots);
        var slot = slots.First().Id;
        var project = Project(McLaren.Id, McLaren.Template) with { Ams2Slot = slot };
        Assert.Equal(original, profile.Destination(root, project));
        Assert.EndsWith(McLaren.Id, original);
        var xml = XDocument.Load(activeXml);
        var entry = xml.Root!.Elements("LIVERY_OVERRIDE").Single(node => (int)node.Attribute("LIVERY")! == slot);
        var body = entry.Elements("TEXTURE").Single(node => (string?)node.Attribute("NAME") == "BODY");
        var originalBody = Path.Combine(original, (string)body.Attribute("PATH")!);
        var originalBodyHash = Hash(originalBody);
        using (var dds = File.OpenRead(originalBody))
        {
            Span<byte> header = stackalloc byte[128];
            dds.ReadExactly(header);
            Assert.Equal(4096, BinaryPrimitives.ReadInt32LittleEndian(header[16..20]));
            Assert.Equal(6144, BinaryPrimitives.ReadInt32LittleEndian(header[12..16]));
        }
        var isolated = Path.Combine(output, "isolated-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(isolated);
        File.Copy(activeXml, Path.Combine(isolated, McLaren.UserFile));
        File.Copy(Path.Combine(original, McLaren.DistributionFile), Path.Combine(isolated, McLaren.DistributionFile));
        var reference = Ams2Overrides.ReadBodySource(original, slot, McLaren);
        var sourceCopy = Path.Combine(isolated, reference.RelativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(sourceCopy)!);
        File.Copy(originalBody, sourceCopy);
        var files = profile.EncodeWithPreview(project, [], null, isolated, reference.Bytes);
        var config = XDocument.Parse(System.Text.Encoding.UTF8.GetString(files[McLaren.UserFile]));
        var configured = Assert.Single(config.Root!.Elements("LIVERY_OVERRIDE"), node => (int)node.Attribute("LIVERY")! == slot);
        var configuredBody = Assert.Single(configured.Elements("TEXTURE"), node => (string?)node.Attribute("NAME") == "BODY");
        Assert.Equal("body.dds", (string?)configuredBody.Attribute("PATH"));
        var transfer = Ams2Overrides.Prepare(isolated, slot, files["body.dds"], car: McLaren);
        Assert.Equal((string?)body.Attribute("PATH"), transfer.PreviousBody);
        var changed = XDocument.Parse(System.Text.Encoding.UTF8.GetString(transfer.Files[McLaren.UserFile]));
        var repl = changed.Root!.Elements("LIVERY_OVERRIDE").Single(node => (int)node.Attribute("LIVERY")! == slot);
        var replacement = repl.Elements("TEXTURE").Single(node => (string?)node.Attribute("NAME") == "BODY");
        Assert.True(transfer.Files.ContainsKey((string)replacement.Attribute("PATH")!));
        body.SetAttributeValue("PATH", replacement.Attribute("PATH")!.Value);
        Assert.True(XNode.DeepEquals(xml.Root, changed.Root));
        var backup = LiveryDelivery.Install(isolated, transfer.Files, transfer.Expected);
        LiveryDelivery.Restore(isolated, backup, Ams2Overrides.InstallationNames(slot, McLaren));
        Assert.Equal(activeHash, Hash(Path.Combine(isolated, McLaren.UserFile)));
        Assert.Equal(activeHash, Hash(activeXml));
        Assert.Equal(originalBodyHash, Hash(originalBody));
    }

    private static LiveryProject Project(string vehicle, string template) =>
        new("ams2", vehicle, "GT3 Gen2", template, 2730, 4095, Guid.NewGuid(), null, null, true, [], null, [],
            new string('a', 64), null, null);

    private static List<string> Check(LiveryGameProfile profile, LiveryProject project)
    {
        var errors = new List<string>();
        profile.Check(project, null, null, errors);
        return errors;
    }

    private static string Hash(string path)
    {
        using var file = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(file));
    }
}
