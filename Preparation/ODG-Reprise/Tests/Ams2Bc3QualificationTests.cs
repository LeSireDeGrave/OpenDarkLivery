using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Avalonia.Media.Imaging;
using ImageMagick;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

[Collection("Avalonia controls")]
public sealed partial class Ams2Bc3QualificationTests(UiSmokeSession runtime) : IClassFixture<UiSmokeSession>
{
    [Fact]
    public void PreservesAllAlphaAndProtectedBlocksAcrossAnOddMipChain()
    {
        var dimensions = new[] { (17, 13), (8, 6), (4, 3), (2, 1), (1, 1) };
        var parts = dimensions.Select(size =>
        {
            var source = new byte[size.Item1 * size.Item2 * 4];
            for (var i = 0; i < source.Length / 4; i++)
            {
                source[i * 4] = 80;
                source[i * 4 + 3] = (byte)(i % 249);
            }
            return LiveryDds.EncodeBc3(size.Item1, size.Item2, source);
        }).ToArray();
        var original = parts[0].Concat(parts.Skip(1).SelectMany(part => part.Skip(128))).ToArray();
        BinaryPrimitives.WriteInt32LittleEndian(original.AsSpan(28), dimensions.Length);
        BinaryPrimitives.WriteInt32LittleEndian(original.AsSpan(8), 0xA1007);
        BinaryPrimitives.WriteInt32LittleEndian(original.AsSpan(108), 0x401008);
        var mask = new byte[17 * 13 * 4];
        var design = new byte[mask.Length];
        for (var i = 0; i < mask.Length / 4; i++)
        {
            if (i % 17 >= 5) mask[i * 4 + 3] = 255;
            design[i * 4 + 1] = 255;
            design[i * 4 + 3] = 255;
        }
        var patch = LiveryDds.PatchBc3(original, ImagePixels.FromRgba(17, 13, mask), design);
        var levels = LiveryDds.ReadBc3(patch.Bytes);
        Assert.Equal(dimensions, levels.Select(l => (l.Width, l.Height)).ToArray());
        LiveryDds.VerifyBc3Reference(original, patch.Bytes);
        Assert.True(patch.Levels[0].BlocksChanged > 0);
        Assert.True(patch.Levels[1].BlocksChanged > 0);
        Assert.Equal(0, patch.Levels[^1].BlocksChanged);
        Assert.Equal(original.AsSpan(128, 16).ToArray(), patch.Bytes.AsSpan(128, 16).ToArray());
        var comparisons = new Measured[levels.Length];
        var levelWidths = Enumerable.Range(0, 17).Select(x => x >= 5).ToArray();
        for (var i = 0; i < levels.Length; i++)
        {
            var level = levels[i];
            if (i > 0)
            {
                var previous = levelWidths;
                levelWidths = Enumerable.Range(0, level.Width)
                    .Select(x => previous[(x * previous.Length / level.Width)..((x + 1) * previous.Length / level.Width)].All(value => value))
                    .ToArray();
            }
            var levelMask = new byte[level.Width * level.Height * 4];
            for (var pixel = 0; pixel < levelMask.Length / 4; pixel++)
                if (levelWidths[pixel % level.Width]) levelMask[pixel * 4 + 3] = 255;
            var extracted = (byte[])parts[i].Clone();
            patch.Bytes.AsSpan(level.Offset, level.Blocks * 16).CopyTo(extracted.AsSpan(128));
            comparisons[i] = Measure(Decode(parts[i]), Decode(extracted),
                ImagePixels.FromRgba(level.Width, level.Height, levelMask), extracted, parts[i]);
            Assert.Equal(0, comparisons[i].AlphaDifferences);
            Assert.Equal(0, comparisons[i].RgbOutside);
        }
        if (Environment.GetEnvironmentVariable("ODL_026_OUTPUT") is { } output)
            File.WriteAllText(Path.Combine(output, "chaine-mip-synthetique.json"),
                JsonSerializer.Serialize(new { patch.Levels, Decoded = comparisons }, new JsonSerializerOptions { WriteIndented = true }));
        var broken = patch.Bytes.ToArray();
        broken[levels[^1].Offset] ^= 1;
        Assert.Throws<InvalidDataException>(() => LiveryDds.VerifyBc3Reference(original, broken));
        Assert.Throws<InvalidDataException>(() => LiveryDds.ReadBc3(original[..^16]));
    }

    [Fact]
    public void RefusesBc1ForAnExplicitBc3BodyOnAnotherAms2Profile()
    {
        var directory = Path.GetDirectoryName(OdlPersistenceTests.Output("sample.dds"))!;
        var car = Ams2Vehicle.Mercedes;
        var xml = new XElement("USER_OVERRIDES", new XElement("LIVERY_OVERRIDE", new XAttribute("LIVERY", 54),
            new XElement("TEXTURE", new XAttribute("NAME", "BODY"), new XAttribute("PATH", "sample.dds"))));
        xml.Save(Path.Combine(directory, car.UserFile));
        var path = Path.Combine(directory, "sample.dds");
        File.WriteAllBytes(path, LiveryDds.EncodeBc3(4, 4, new byte[64]));
        Assert.Throws<InvalidDataException>(() => Ams2Overrides.RefuseBc1OverBc3(directory, 54, car));
        File.WriteAllBytes(path, LiveryDds.EncodeBc1(4, 4, new byte[64]));
        Ams2Overrides.RefuseBc1OverBc3(directory, 54, car);
    }

    [Fact]
    public async Task RealYellowWitnessExportPreviewAndIsolatedRestore()
    {
        var output = Environment.GetEnvironmentVariable("ODL_026_OUTPUT");
        var prior = Environment.GetEnvironmentVariable("ODL_025_ROOT");
        if (output == null || prior == null) return;
        var folder = Directory.CreateDirectory(Path.Combine(output, "recette-" + Guid.NewGuid().ToString("N"))).FullName;
        var steam = Directory.CreateDirectory(Path.Combine(folder, "steamapps")).FullName;
        var root = Directory.CreateDirectory(Path.Combine(steam, "common", "Automobilista 2")).FullName;
        File.WriteAllBytes(Path.Combine(root, "AMS2.exe"), []);
        File.WriteAllText(Path.Combine(steam, "appmanifest_1066890.acf"), "\"buildid\" \"25391793\"");
        var car = Ams2Vehicle.McLaren;
        var target = Automobilista2Profile.OverrideDirectory(root, car);
        var originals = Path.Combine(prior, "originaux-slot53");
        foreach (var file in Directory.EnumerateFiles(originals, "*", SearchOption.AllDirectories))
        {
            var path = Path.Combine(target, Path.GetRelativePath(originals, file));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.Copy(file, path);
        }
        var before = Snapshot(target);
        var projectPath = Path.Combine(folder, "McLaren-slot53-temoin.odl");
        File.Copy(Path.Combine(prior, "evidence-bc1", Path.GetFileName(projectPath)), projectPath);
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(4));
        await runtime.Session.Dispatch(async () =>
        {
            CandidatePaths.UseDataDirectory(Path.Combine(folder, "app-state"));
            using var fixture = new UiSmokeWindow();
            var window = fixture.Window;
            window.OdlMessageForTests = (title, message) => throw new IOException(title + " · " + message);
            var flags = BindingFlags.NonPublic | BindingFlags.Instance;
            typeof(MainWindow).GetField("_ams2Root", flags)!.SetValue(window, root);
            await (Task)typeof(MainWindow).GetMethod("OpenOdlProjectAsync", flags)!.Invoke(window, [projectPath])!;
            var document = (Document)fixture.Model.Document;
            var project = Assert.IsType<LiveryProject>(document.Livery);
            Assert.Equal(53, project.Ams2Slot);
            Assert.Equal("#F1CA38", project.Paint?.Color);
            var profile = Assert.IsType<Automobilista2Profile>(LiveryGames.Get(project));
            object?[] arguments = [document, project, profile, null, null, null, null];
            Assert.Empty(Assert.IsType<System.Collections.Generic.List<string>>(
                typeof(MainWindow).GetMethod("PrepareLiveryOutput", flags)!.Invoke(window, arguments)));
            var context = arguments[6]!;
            var patch = Assert.IsType<LiveryDds.Bc3Patch>(context.GetType().GetProperty("Patch")!.GetValue(context));
            var reference = Ams2Overrides.ReadBodySource(target, 53, car);
            var decoded = Decode(patch.Bytes);
            var original = Decode(reference.Bytes);
            var mask = BasePaint.Pixels(document, project)!;
            var stats = Measure(original, decoded, mask, patch.Bytes, reference.Bytes);
            Assert.Equal(0, stats.AlphaDifferences);
            Assert.Equal(0, stats.RgbOutside);
            Assert.True(stats.RgbInside > 10000);
            Assert.True(stats.Yellow > 10000);
            var view = typeof(MainWindow).GetNestedType("ArtworkView", BindingFlags.NonPublic)!;
            typeof(MainWindow).GetMethod("SetArtworkView", flags)!.Invoke(window, [Enum.Parse(view, "FinalExport")]);
            var bitmap = Assert.IsType<Bitmap>(typeof(MainWindow).GetField("_finalExportBitmap", flags)!.GetValue(window));
            using var png = new MemoryStream();
            bitmap.Save(png, PngBitmapEncoderOptions.Default);
            var displayed = ComparePreview(decoded, LiveryTextures.ReadRenderedPng(png.ToArray()));
            Assert.Equal(0, displayed.AlphaDifferences);
            Assert.Equal(0, displayed.OpaqueRgbDifferences);
            Assert.InRange(displayed.MaxCompositedRgbError, 0, 1);
            File.WriteAllBytes(Path.Combine(folder, "export-final.png"), png.ToArray());
            var files = profile.EncodeWithPreview(project, [], null, target, patch.Bytes);
            Assert.Throws<InvalidDataException>(() => profile.Encode(project, new byte[4], null));
            if (Environment.GetEnvironmentVariable("ODL_025B_CANDIDATE") is { } qualified)
            {
                var revised = Environment.GetEnvironmentVariable("ODL_025B_REVISED") == "1";
                Assert.Equal(!revised, patch.Bytes.AsSpan().SequenceEqual(File.ReadAllBytes(qualified)));
                var artwork = window.CaptureLiveryPaint(document, project, null, decoded.Width, decoded.Height, preserveAlpha: true);
                InspectBoundary025B(folder, reference.Bytes, patch.Bytes, original, decoded, mask, artwork, document, revised);
            }
            File.WriteAllBytes(Path.Combine(folder, "body-bc3.dds"), files["body.dds"]);
            var originalXml = XDocument.Load(Path.Combine(target, car.UserFile));
            var packaged = XDocument.Parse(System.Text.Encoding.UTF8.GetString(files[car.UserFile]));
            AssertOnlyBodyChanges(originalXml, packaged, "body.dds");
            LiveryGuideTransfer.VerifyIsolated(project, profile, root, target, document.OdlId, document.Title, files);
            var transfer = Ams2Overrides.Prepare(target, 53, files["body.dds"], car: car);
            var backup = LiveryDelivery.Install(target, transfer.Files, transfer.Expected);
            LiveryDelivery.VerifyExport(target, transfer.Files);
            AssertOnlyBodyChanges(originalXml, XDocument.Load(Path.Combine(target, car.UserFile)), "odl-body-53.dds");
            LiveryDelivery.Restore(target, backup, Ams2Overrides.InstallationNames(53, car));
            Assert.Equal(before, Snapshot(target));
            File.WriteAllText(Path.Combine(folder, "rapport.json"), JsonSerializer.Serialize(new
            {
                Slot = 53, Build = "25391793", reference.RelativePath, Format = "BC3/DXT5",
                RawMipCount = BinaryPrimitives.ReadInt32LittleEndian(reference.Bytes.AsSpan(28)),
                OriginalSha256 = Sha(reference.Bytes), ExportedSha256 = Sha(patch.Bytes),
                Levels = patch.Levels, DecodedLevel0 = stats, Preview = displayed,
                RestoredFileCount = before.Length
            }, new JsonSerializerOptions { WriteIndented = true }));
            return true;
        }, timeout.Token);
    }

    private sealed record Measured(int AlphaDifferences, int RgbInside, int RgbOutside, int Yellow, int FullBlocksOutsideChanged,
        int AlphaZero, int AlphaIntermediate, int AlphaOpaque);

    private sealed record PreviewMeasured(int AlphaDifferences, int OpaqueRgbDifferences, int MaxCompositedRgbError);

    private static PreviewMeasured ComparePreview(ImagePixels decoded, ImagePixels displayed)
    {
        Assert.Equal((decoded.Width, decoded.Height), (displayed.Width, displayed.Height));
        var a = decoded.Rgba;
        var b = displayed.Rgba;
        int alpha = 0, opaque = 0, visible = 0;
        for (var i = 0; i < a.Length; i += 4)
        {
            if (a[i + 3] != b[i + 3]) alpha++;
            if (a[i + 3] == 255 && !a.Slice(i, 3).SequenceEqual(b.Slice(i, 3))) opaque++;
            for (var channel = 0; channel < 3; channel++)
            {
                // Compare what survives composition. A Bitmap can discard invisible RGB at alpha zero.
                var first = (a[i + channel] * a[i + 3] + 127) / 255;
                var second = (b[i + channel] * b[i + 3] + 127) / 255;
                visible = Math.Max(visible, Math.Abs(first - second));
            }
        }
        return new(alpha, opaque, visible);
    }

    private static Measured Measure(ImagePixels original, ImagePixels output, ImagePixels mask, byte[] after, byte[] before)
    {
        int alpha = 0, inner = 0, outer = 0, yellow = 0, outsideBlocks = 0, zero = 0, intermediate = 0, opaque = 0;
        var width = original.Width;
        var height = original.Height;
        var sourcePixels = original.Rgba;
        var outputPixels = output.Rgba;
        var maskPixels = mask.Rgba;
        var blockOffset = 128;
        for (var by = 0; by < height; by += 4)
        for (var bx = 0; bx < width; bx += 4, blockOffset += 16)
        {
            var anyCovered = false;
            for (var y = by; y < Math.Min(height, by + 4); y++)
            for (var x = bx; x < Math.Min(width, bx + 4); x++)
            {
                var i = (y * width + x) * 4;
                var covered = maskPixels[(y * mask.Height / height * mask.Width + x * mask.Width / width) * 4 + 3] == 255;
                anyCovered |= covered;
                var a = sourcePixels[i + 3];
                if (a == 0) zero++; else if (a == 255) opaque++; else intermediate++;
                if (a != outputPixels[i + 3]) alpha++;
                if (sourcePixels.Slice(i, 3).SequenceEqual(outputPixels.Slice(i, 3))) continue;
                if (!covered) { outer++; continue; }
                inner++;
                if (outputPixels[i] >= 230 && outputPixels[i + 1] is >= 185 and <= 215 && outputPixels[i + 2] < 75) yellow++;
            }
            if (!anyCovered && !before.AsSpan(blockOffset, 16).SequenceEqual(after.AsSpan(blockOffset, 16))) outsideBlocks++;
        }
        Assert.Equal(0, outsideBlocks);
        return new(alpha, inner, outer, yellow, outsideBlocks, zero, intermediate, opaque);
    }

    private static void AssertOnlyBodyChanges(XDocument original, XDocument candidate, string path)
    {
        var expected = new XDocument(original);
        expected.Root!.Elements("LIVERY_OVERRIDE").Single(node => (int)node.Attribute("LIVERY")! == 53)
            .Elements("TEXTURE").Single(node => (string?)node.Attribute("NAME") == "BODY").SetAttributeValue("PATH", path);
        Assert.True(XNode.DeepEquals(expected.Root, candidate.Root));
    }

    private static (string, string)[] Snapshot(string path) => Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories)
        .Where(file => !Path.GetRelativePath(path, file).StartsWith("ODL-Sauvegarde-", StringComparison.Ordinal))
        .Order().Select(file => (Path.GetRelativePath(path, file), Sha(File.ReadAllBytes(file)))).ToArray();

    private static string Sha(byte[] data) => Convert.ToHexString(SHA256.HashData(data));

    private static ImagePixels Decode(byte[] body)
    {
        using var dds = new MagickImage(body, MagickFormat.Dds);
        return LiveryTextures.ReadRenderedPng(dds.ToByteArray(MagickFormat.Png32));
    }
}
