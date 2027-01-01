using System.Collections.Immutable;
using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using OpenDarkLivery.Core;
using OpenDarkLivery.Core.Persistence;

namespace OpenDarkLivery.Tests;

public class ProjectArchiveTests
{
    [Fact]
    public void InvalidNumbersAndOversizedImageMetadataAreRejectedBeforeWriting()
    {
        var document = new LiveryDocument(); document.Add(ItemKind.Rectangle);
        var source = document.CaptureSnapshot(); var item = source.Items[0];
        Assert.Throws<ArgumentException>(() => (source with { Items = [item with { Transform = DocumentAffine.Translation(double.NaN, 0) }] }).Validate());
        Assert.Throws<ArgumentException>(() => (source with { Items = [item with { Appearance = new(0, Opacity: double.PositiveInfinity) }] }).Validate());
        var image = ProjectTestData.Image();
        var images = Enumerable.Range(0, 3).Select(_ => item with
        {
            Id = Guid.NewGuid(), Kind = ItemKind.Image,
            Image = image with { Bytes = image.Bytes.ToArray().ToImmutableArray(), PixelWidth = int.MaxValue, PixelHeight = int.MaxValue }
        }).ToImmutableArray();
        Assert.Throws<ArgumentException>(() => (source with { Items = images }).Validate());
    }
    [Fact]
    public void EmptyProjectRetainsDocumentIdentityAndDimensions()
    {
        var source = new LiveryDocument().CaptureSnapshot() with { PageWidth = 1200, PageHeight = 600 };
        var reopened = ProjectTestData.Decode(ProjectTestData.Encode(source));
        Assert.Equal(source.Id, reopened.Id); Assert.Equal(1200, reopened.PageWidth); Assert.Equal(600, reopened.PageHeight);
        Assert.Empty(reopened.Items);
    }
    [Fact]
    public void VectorsTextAffineStyleAndOrderSurviveWithoutHistoryOrSelection()
    {
        var document = new LiveryDocument();
        document.Add(ItemKind.Rectangle, width: 80.125, height: 15.75);
        document.TransformAroundSelection(31, 1.25);
        document.Add(ItemKind.Ellipse); document.Add(ItemKind.Text, "Livrée — été 日本語");
        var snapshot = document.CaptureSnapshot();
        snapshot = snapshot with { Items = snapshot.Items.SetItem(0, snapshot.Items[0] with { Appearance = new(0x806412FA, 0x20441122, 2.25, .35) }) };
        var bytes = ProjectTestData.Encode(snapshot); var restored = ProjectTestData.Decode(bytes);
        Assert.Equal(snapshot.Items.ToArray(), restored.Items.ToArray()); Assert.Equal(snapshot.Id, restored.Id);
        var reopened = LiveryDocument.FromSnapshot(restored);
        Assert.Empty(reopened.Selection); Assert.False(reopened.History.CanUndo); Assert.True(reopened.History.IsAtSavePoint);
        reopened.Select(new[] { reopened.Items[2].Id }); reopened.SetText("Modifiable"); Assert.Equal("Modifiable", reopened.Items[2].Text);
        using var zip = new ZipArchive(new MemoryStream(bytes));
        using var reader = new StreamReader(zip.GetEntry("document.json")!.Open(), Encoding.UTF8);
        Assert.DoesNotContain("Users", reader.ReadToEnd(), StringComparison.OrdinalIgnoreCase);
    }
    [Fact]
    public void PngJpegAndAlphaBytesSurviveWithOneEntryPerSharedResource()
    {
        var document = new LiveryDocument(); var png = ProjectTestData.Image(); var jpeg = ProjectTestData.Image(true);
        document.Add(ItemKind.Image, image: png); document.Add(ItemKind.Image, image: png);
        document.Add(ItemKind.Image, image: png with { Bytes = png.Bytes.ToArray().ToImmutableArray() });
        document.Add(ItemKind.Image, image: jpeg);
        var bytes = ProjectTestData.Encode(document.CaptureSnapshot());
        using var zip = new ZipArchive(new MemoryStream(bytes)); Assert.Equal(4, zip.Entries.Count);
        var loaded = ProjectTestData.Decode(bytes);
        Assert.Same(loaded.Items[0].Image, loaded.Items[1].Image); Assert.Same(loaded.Items[1].Image, loaded.Items[2].Image);
        Assert.Equal(png.Bytes.ToArray(), loaded.Items[0].Image!.Bytes.ToArray());
        Assert.Equal(jpeg.Bytes.ToArray(), loaded.Items[3].Image!.Bytes.ToArray());
    }
    [Theory]
    [InlineData("version", "Version")]
    [InlineData("type", "Type d'objet")]
    [InlineData("duplicate-id", "identité")]
    [InlineData("dimension", "Objet invalide")]
    [InlineData("matrix", "singulière")]
    [InlineData("unknown-field", "JSON")]
    [InlineData("path", "Chemin ZIP")]
    [InlineData("orphan", "inutilisées")]
    public void UntrustedProjectIsRejectedForItsSpecificInvariant(string fault, string expected)
    {
        var document = new LiveryDocument(); document.Add(ItemKind.Rectangle); document.Add(ItemKind.Text, "test");
        var bytes = ProjectTestData.Rewrite(ProjectTestData.Encode(document.CaptureSnapshot()), (manifest, data, files) =>
        {
            var objects = data["objects"]!.AsArray();
            switch (fault)
            {
                case "version": manifest["schemaVersion"] = 99; break;
                case "type": objects[0]!["type"] = "unsupported"; break;
                case "duplicate-id": objects[1]!["id"] = objects[0]!["id"]!.GetValue<string>(); break;
                case "dimension": objects[0]!["width"] = 1e308; break;
                case "matrix": objects[0]!["matrix"]!["a"] = 0; break;
                case "unknown-field": data["unexpected"] = true; break;
                case "path": files["../outside.txt"] = new byte[] { 1 }; break;
                case "orphan": files["assets/" + new string('a', 64) + ".png"] = new byte[] { 1 }; break;
            }
        });
        Assert.Contains(expected, Assert.Throws<ProjectFormatException>(() => ProjectTestData.Decode(bytes)).Message, StringComparison.OrdinalIgnoreCase);
    }
    [Fact]
    public void DuplicateZipAndJsonMembersAndOversizeEntriesAreRejected()
    {
        var duplicateZip = ProjectTestData.Zip(new[] { ("manifest.json", new byte[] { 1 }), ("manifest.json", new byte[] { 2 }) });
        Assert.Contains("dupliquée", Assert.Throws<ProjectFormatException>(() => ProjectTestData.Decode(duplicateZip)).Message);
        var duplicateJson = ProjectTestData.Zip(new[] { ("manifest.json", Encoding.UTF8.GetBytes("{\"format\":\"OpenDarkLivery\",\"format\":\"other\"}")), ("document.json", new byte[] { 1 }) });
        Assert.Contains("dupliquée", Assert.Throws<ProjectFormatException>(() => ProjectTestData.Decode(duplicateJson)).Message);
        var huge = ProjectTestData.Zip(new[] { ("manifest.json", new byte[] { 1 }), ("document.json", new byte[ProjectArchive.MaxDocumentBytes + 1]) });
        Assert.Contains("volumineuse", Assert.Throws<ProjectFormatException>(() => ProjectTestData.Decode(huge)).Message);
        var tooMany = ProjectTestData.Zip(Enumerable.Range(0, 131).Select(i => ("entry" + i, Array.Empty<byte>())));
        Assert.Contains("Nombre", Assert.Throws<ProjectFormatException>(() => ProjectTestData.Decode(tooMany)).Message);
        Assert.Throws<ProjectFormatException>(() => ProjectTestData.Decode(new byte[] { 1, 2, 3, 4 }));
        using var link = new MemoryStream();
        using (var zip = new ZipArchive(link, ZipArchiveMode.Create, true))
        {
            zip.CreateEntry("manifest.json").ExternalAttributes = unchecked((int)0xA1FF0000);
            zip.CreateEntry("document.json");
        }
        Assert.Contains("symbolique", Assert.Throws<ProjectFormatException>(() => ProjectTestData.Decode(link.ToArray())).Message);
    }
    [Fact]
    public void MissingAndUndecodableImageNeverBecomePartialDocuments()
    {
        var document = new LiveryDocument(); document.Add(ItemKind.Image, image: ProjectTestData.Image());
        var bytes = ProjectTestData.Encode(document.CaptureSnapshot());
        var missing = ProjectTestData.Rewrite(bytes, (_, data, files) => files.Remove(data["assets"]![0]!["path"]!.GetValue<string>()));
        Assert.Contains("manquante", Assert.Throws<ProjectFormatException>(() => ProjectTestData.Decode(missing)).Message);
        var broken = BrokenImage(bytes);
        Assert.Contains("image", Assert.Throws<ProjectFormatException>(() => ProjectTestData.Decode(broken)).Message, StringComparison.OrdinalIgnoreCase);
    }
    internal static byte[] BrokenImage(byte[] valid) => ProjectTestData.Rewrite(valid, (_, data, files) =>
    {
        var asset = data["assets"]![0]!; var old = asset["path"]!.GetValue<string>(); files.Remove(old);
        var bytes = new byte[] { 137, 80, 78, 71, 13, 10, 26, 10, 0, 1, 2, 3 };
        var hash = ProjectArchive.Hash(bytes); var path = "assets/" + hash + ".png";
        asset["path"] = path; asset["sha256"] = hash; files[path] = bytes;
        data["objects"]![0]!["asset"] = path;
    });
}
