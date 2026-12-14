using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using ImageMagick;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

[Collection("Avalonia controls")]
public sealed class Ams2InGame025EvidenceTests(UiSmokeSession runtime) : IClassFixture<UiSmokeSession>
{
    [Fact]
    public async Task PreflightMeasuresProtectedAlphaAgainstTheRealSlot()
    {
        var directory = Environment.GetEnvironmentVariable("ODL_025_EVIDENCE");
        var source = Environment.GetEnvironmentVariable("ODL_025_PROJECT");
        var root = Environment.GetEnvironmentVariable("ODL_025_AMS2");
        if (directory == null || source == null || root == null) return;
        var car = Ams2Vehicle.McLaren;
        var profile = new Automobilista2Profile(car);
        var slot = Assert.Single(Ams2SlotCatalog.Read(root, car), s => s.Id == 53);
        Assert.Contains("Arrow McLaren Racing #72", slot.ToString());
        Assert.Equal("25391793", Ams2SlotCatalog.ReadBuild(root));
        var work = Directory.CreateDirectory(Path.Combine(directory, "work-" + Guid.NewGuid().ToString("N")));
        var copy = Path.Combine(work.FullName, "McLaren-slot53-temoin.odl");
        File.Copy(source, copy);
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(4));
        await runtime.Session.Dispatch(async () =>
        {
            CandidatePaths.UseDataDirectory(Path.Combine(directory, "app-state"));
            using var fixture = new UiSmokeWindow();
            var window = fixture.Window;
            window.OdlMessageForTests = (title, message) => throw new IOException(title + " · " + message);
            await (Task)Call("OpenOdlProjectAsync", copy)!;
            var document = (Document)fixture.Model.Document;
            var project = document.Livery!;
            Assert.Equal(car.Id, project.Vehicle);
            Assert.Equal("GT3 Gen2", project.VehicleClass);
            var (width, height) = profile.OutputSize(project);
            Assert.Equal((4096, 6144), (width, height));
            var previous = project.Paint!;
            var mask = PaintMask.FromPaint(previous, BasePaint.Pixels(document, project)!);
            var xMin = project.Width;
            var yMin = project.Height;
            var xMax = 0;
            var yMax = 0;
            for (var p = 0; p < mask.Coverage.Length; p++)
                if (mask.Coverage[p] > 0)
                {
                    xMin = Math.Min(xMin, p % project.Width);
                    xMax = Math.Max(xMax, p % project.Width);
                    yMin = Math.Min(yMin, p / project.Width);
                    yMax = Math.Max(yMax, p / project.Width);
                }
            var paintLayer = document.Layers.Single(layer => layer.Id == previous.Layer);
            Assert.True(paintLayer.IsLocked);
            paintLayer.IsLocked = false;
            var baseline = Capture(project);
            Call("ApplyBasePaint", document, project, mask, new VectorColor(241, 202, 56));
            project = document.Livery! with { Ams2Slot = 53 };
            typeof(MainWindow).GetMethod("UpdateLiveryMetadata", BindingFlags.NonPublic | BindingFlags.Static)!
                .Invoke(null, [document, project, "Slot 53"]);
            Assert.Equal(previous.Layer, project.Paint!.Layer);
            Assert.Equal(previous.SourceHash, project.Paint.SourceHash);
            Assert.Equal("#F1CA38", project.Paint.Color);
            var rendered = Capture(project);
            var destination = profile.Destination(root, project);
            Assert.EndsWith(car.Id, destination);
            var original = File.ReadAllBytes(Path.Combine(destination, "IMSA", "body_72.dds"));
            Assert.True(original.AsSpan(84, 4).SequenceEqual("DXT5"u8));
            var pixels = Decode(original).CopyRgba();
            var body = profile.Encode(project with { Ams2Slot = null }, rendered, null)["body.dds"];
            Assert.True(body.AsSpan(84, 4).SequenceEqual("DXT1"u8));
            var mipLevels = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(28, 4));
            Assert.Equal(13, mipLevels);
            var result = Decode(body);
            Assert.Equal((4096, 6144), (result.Width, result.Height));
            var candidate = result.CopyRgba();
            var changedInside = 0;
            var sourceIntermediateOutside = 0;
            var alphaChangedOutside = 0;
            var candidateYellow = 0;
            for (var p = 0; p < width * height; p++)
            {
                var i = p * 4;
                var changed = !baseline.AsSpan(i, 4).SequenceEqual(rendered.AsSpan(i, 4));
                var x = (p % width) * project.Width / width;
                var y = (p / width) * project.Height / height;
                if (x < xMin - 4 || x > xMax + 4 || y < yMin - 4 || y > yMax + 4)
                {
                    if (changed) throw new InvalidOperationException($"Couleur hors masque ODL en {p}.");
                    if (pixels[i + 3] is > 0 and < 255) sourceIntermediateOutside++;
                    if (pixels[i + 3] != candidate[i + 3]) alphaChangedOutside++;
                }
                else
                {
                    if (changed) changedInside++;
                    if (candidate[i] >= 230 && candidate[i + 1] is >= 185 and <= 215 && candidate[i + 2] < 75) candidateYellow++;
                }
            }
            Assert.True(changedInside > 10000);
            Assert.True(candidateYellow > 10000);
            Assert.True(sourceIntermediateOutside > 0);
            Assert.True(alphaChangedOutside > 0);
            typeof(MainWindow).GetMethod("UpdateLiveryMetadata", BindingFlags.NonPublic | BindingFlags.Static)!
                .Invoke(null, [document, project with { Ams2Slot = null }, "DDS de travail historique"]);
            var viewType = typeof(MainWindow).GetNestedType("ArtworkView", BindingFlags.NonPublic)!;
            Call("SetArtworkView", Enum.Parse(viewType, "FinalExport"));
            var final = Assert.IsType<Bitmap>(typeof(MainWindow).GetField("_finalExportBitmap",
                BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window));
            using var preview = new MemoryStream();
            final.Save(preview, PngBitmapEncoderOptions.Default);
            Assert.True(result.Rgba.SequenceEqual(LiveryTextures.ReadRenderedPng(preview.ToArray()).Rgba));
            typeof(MainWindow).GetMethod("UpdateLiveryMetadata", BindingFlags.NonPublic | BindingFlags.Static)!
                .Invoke(null, [document, project, "Slot 53"]);
            Assert.True(await (Task<bool>)Call("SaveDocumentAsync", false)!);
            File.Copy(copy, Path.Combine(directory, Path.GetFileName(copy)), overwrite: true);
            File.WriteAllBytes(Path.Combine(directory, "body-temoin-bc1.dds"), body);
            File.WriteAllBytes(Path.Combine(directory, "export-final-odl.png"), preview.ToArray());
            File.WriteAllText(Path.Combine(directory, "preflight.json"), JsonSerializer.Serialize(new
            {
                Vehicle = car.Name, Slot = 53, Build = "25391793", Destination = destination,
                Size = "4096x6144", EncodingOriginal = "BC3/DXT5", EncodingCandidate = "BC1/DXT1",
                MipLevelsCandidate = mipLevels, ChangedInsideMaskOdl = changedInside, YellowDecoded = candidateYellow,
                IntermediateAlphaOutsideMaskOriginal = sourceIntermediateOutside, ChangedAlphaOutsideMask = alphaChangedOutside,
                FinalPreviewEqualsDecoded = true, Verdict = "BC1 incompatible avec la conservation de l’alpha hors masque"
            }, new JsonSerializerOptions { WriteIndented = true }));
            return true;

            byte[] Capture(LiveryProject state)
            {
                object?[] args = [document, state, profile, null, null, null];
                Assert.Empty(Assert.IsType<System.Collections.Generic.List<string>>(Call("PrepareLiveryPaint", args)));
                return Assert.IsType<byte[]>(args[4]);
            }
            object? Call(string method, params object?[] args) => typeof(MainWindow).GetMethod(method,
                BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(window, args);
        }, timeout.Token);
    }

    private static ImagePixels Decode(byte[] dds)
    {
        using var image = new MagickImage(dds, MagickFormat.Dds);
        return LiveryTextures.ReadRenderedPng(image.ToByteArray(MagickFormat.Png32));
    }
}
