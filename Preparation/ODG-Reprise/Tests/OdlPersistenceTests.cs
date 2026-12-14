// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public class OdlPersistenceTests
{
    internal static string Output(string name)
    {
        var root = Environment.GetEnvironmentVariable("ODL_REPRISE_OUTPUT_BASE") ?? throw new InvalidOperationException("Set the isolated local evidence directory.");
        var dir = Path.Combine(root, "persistence-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir); return Path.Combine(dir, name);
    }
    internal static string ReferenceV1()
    {
        return Environment.GetEnvironmentVariable("ODL_V1_REFERENCE") ?? SyntheticV1.Value;
    }
    private static readonly Lazy<string> SyntheticV1 = new(() => CreateSyntheticV1());
    private static string CreateSyntheticV1(int width = 4, int height = 3)
    {
        var path = Output("synthetic-v1.odl");
        using var bitmap = new SkiaSharp.SKBitmap(width, height); bitmap.Erase(new SkiaSharp.SKColor(0, 210, 30, 120));
        using var image = SkiaSharp.SKImage.FromBitmap(bitmap);
        using var png = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        using var jpeg = image.Encode(SkiaSharp.SKEncodedImageFormat.Jpeg, 90);
        var resources = new[] { (Bytes: png.ToArray(), Extension: ".png"), (Bytes: jpeg.ToArray(), Extension: ".jpg") }
            .Select(r => new { r.Bytes, Path = "assets/" + OdlArchive.Hash(r.Bytes) + r.Extension }).ToArray();
        var id = Guid.Parse("15f396ab-1cbf-4dfe-9ef9-0401078ebf21");
        var objects = new[] { "rectangle", "ellipse", "text", "image", "image" }.Select((kind, i) => new
        {
            Id = Guid.Parse("00000000-0000-0000-0000-" + (i + 1).ToString("D12")), Type = kind, Width = 96d, Height = 50d,
            Matrix = DocumentAffine.Translation(20 + i * 110, 30 + i * 10),
            Appearance = new { FillArgb = kind == "text" ? 0xff000000u : 0xff6495edu, StrokeArgb = 0xff483d8bu, StrokeWidth = 1d, Opacity = .85 },
            Text = kind == "text" ? "ODL TEST" : "", Asset = i < 3 ? null : resources[i - 3].Path
        }).ToArray();
        var document = JsonSerializer.SerializeToUtf8Bytes(new
        {
            Id = id, PageWidth = 800d, PageHeight = 500d, Objects = objects,
            Assets = resources.Select(r => new { r.Path, Sha256 = OdlArchive.Hash(r.Bytes), PixelWidth = width, PixelHeight = height }).ToArray()
        }, OdlArchive.Json);
        using var output = File.Create(path); using var zip = new ZipArchive(output, ZipArchiveMode.Create);
        void Entry(string name, byte[] bytes) { using var s = zip.CreateEntry(name).Open(); s.Write(bytes); }
        Entry("manifest.json", JsonSerializer.SerializeToUtf8Bytes(new OdlManifest("OpenDarkLivery", 1, id, OdlArchive.Hash(document)), OdlArchive.Json));
        Entry("document.json", document); foreach (var r in resources) Entry(r.Path, r.Bytes);
        return path;
    }
    internal static Document Rich()
    {
        var doc = new Document { Title = "Fictif V2", Author = "Recette" };
        var rectangle = new RectangleShape(new Point(65, 40), 30, 20, name: "Rectangle alpha") { CornerRadius = 2 };
        rectangle.DocumentTransform = DocumentAffine.Translation(12, 8) * DocumentAffine.ShearX(.25);
        rectangle.VisualStyle.FillEnabled = true;
        rectangle.VisualStyle.FillGradient = new GradientFill(FillKind.LinearGradient, new(50, 30), new(80, 30), new(50, 50),
            new[] { new ColorStop(0, new(220, 0, 10, 64)), new ColorStop(1, new(0, 20, 230, 190)) });
        rectangle.VisualStyle.Opacity = .7;
        rectangle.VisualStyle.Stroke.DashStyle = StrokeDashStyle.Custom;
        rectangle.VisualStyle.Stroke.DashPattern = new[] { 2d, 3d };
        rectangle.VisualStyle.Stroke.Cap = StrokeCap.Square;
        rectangle.SetRotationPivot(new(53, 32));
        var ellipse = new GeometryService().CreateShape(ShapeType.Ellipse, new Point(110, 50), 25, 15);
        var path = new PathShape(new[] { new Point(10, 110), new Point(70, 110), new Point(90, 140) }, true);
        path.SetSegmentCubicBezier(path.Segments[0].Id, new(20, 80), new(50, 150));
        path.SetNodeType(new[] { path.Nodes[0].Id }, BezierNodeType.Smooth);
        var text = new TextShape(new(130, 110), "LIVRÉE — été\nV2", "Default", 23, true, true, isUnderline: true)
            { TrackingEm = .12, WordSpacingEm = .1, ScaleX = 1.2, LineHeightFactor = 1.3, BaselineShiftEm = .1 };
        text.VisualStyle.FillColor = new(20, 50, 90, 150);
        var inner = new GroupShape(new[] { (IShape)rectangle, ellipse }, name: "Groupe imbriqué");
        inner.VisualStyle.Opacity = .6;
        var outer = new GroupShape(new IShape[] { inner, text }, name: "Groupe racine") { AffinePivot = new(70, 60) };
        outer.DocumentTransform = DocumentAffine.Translation(4, 9);
        doc.ActiveLayer.Shapes.Add(outer);
        doc.ActiveLayer.Shapes.Add(path);
        var linkedText = new TextShape(new(40, 100), "SUR COURBE") { PathBinding = new(path.Id, 3, OffsetMm: 1) };
        doc.ActiveLayer.Shapes.Add(linkedText);
        var contourA = new PathShape(new[] { new Point(240, 20), new Point(280, 20), new Point(280, 60), new Point(240, 60) }, true);
        var contourB = new PathShape(new[] { new Point(250, 30), new Point(270, 30), new Point(270, 50), new Point(250, 50) }, true);
        var compound = new CompoundPathShape(new[] { contourA, contourB }, "Chemin composé") { FillRule = PathFillRule.EvenOdd };
        compound.Contours[0].Name = "Contour extérieur";
        compound.Contours[0].DocumentTransform = DocumentAffine.Translation(1, 2);
        doc.ActiveLayer.Shapes.Add(compound);
        var master = new VectorMasterShape(new PathShape(new[] { new Point(280, 180), new Point(330, 180), new Point(330, 220) }, true),
            new[] { new PathShape(new[] { new Point(280, 180), new Point(300, 180), new Point(300, 200) }, true),
                    new PathShape(new[] { new Point(300, 190), new Point(330, 190), new Point(330, 220) }, true) });
        master.Appearance[0].VisualStyle.FillColor = new(230, 0, 0);
        master.Appearance[1].VisualStyle.FillColor = new(0, 0, 230);
        master.Appearance[1].DocumentTransform = DocumentAffine.Translation(2, 3);
        doc.ActiveLayer.Shapes.Add(master);
        var pixels = ImagePixels.FromRgba(2, 2, new byte[] { 255, 0, 0, 120, 0, 255, 0, 255, 0, 0, 255, 0, 255, 255, 0, 255 }, 144, 96);
        var image = new ImageShape(pixels, new(170, 80), name: "Pixels fictifs"); image.Resize(24, 20);
        var second = new Layer("Images et liens", "#145680") { IsLocked = true, IsVisible = false };
        second.Shapes.Add(image);
        second.Shapes.Add(new ImageShape(pixels, new(200, 80)));
        second.Shapes.Add(new LinkedCloneShape(rectangle.Id, id => LinkedCloneService.Nodes(doc).FirstOrDefault(s => s.Id == id), new(220, 110, 15, 1.2, .8)));
        var arraySource = new RectangleShape(new(10, 200), 8, 5);
        second.Shapes.Add(new DynamicArrayShape(arraySource, new(2, 3, 4, 5)));
        doc.AddLayer(second);
        doc.ActiveLayerId = second.Id;
        doc.Guides.Add(new(GuideOrientation.Vertical, 53) { IsLocked = true, IsVisible = false });
        doc.PageBounds = new ShapeBounds(-20, -10, 480, 390);
        return doc;
    }
    internal static byte[] Encode(Document doc)
    { using var stream = new MemoryStream(); OdlArchive.Write(stream, OdlGraphMapper.Capture(doc)); return stream.ToArray(); }
    internal static OdlLoaded Decode(byte[] bytes)
    { using var stream = new MemoryStream(bytes, false); return OdlArchive.Read(stream); }

    [Fact]
    public void SelfContainedSyntheticV1FixtureConvertsWithoutPrivateTestData()
    {
        var source = File.ReadAllBytes(CreateSyntheticV1()); var doc = Decode(source).Document;
        Assert.Equal(5, doc.ActiveLayer.Shapes.Count); Assert.Equal(2, doc.OdlOriginalImages.Count);
        var restored = Decode(Encode(doc)).Document;
        Assert.Equal(doc.OdlId, restored.OdlId); Assert.Equal(doc.ActiveLayer.Shapes.Select(s => s.Id), restored.ActiveLayer.Shapes.Select(s => s.Id));
        foreach (var (key, bytes) in doc.OdlOriginalImages) Assert.Equal(bytes, restored.OdlOriginalImages[key]);
    }

    [Fact]
    public void LargeV1EncodedImagesRemainWithinTheirOriginalArchiveBudget()
    {
        var source = File.ReadAllBytes(CreateSyntheticV1(3000, 2000));
        var doc = Decode(source).Document;
        var snapshot = OdlGraphMapper.Capture(doc);
        Assert.All(snapshot.Scene.Resources, r => Assert.DoesNotContain(".rgba", r.Path));
        var encoded = Encode(doc); var result = Decode(encoded).Document;
        foreach (var (key, bytes) in doc.OdlOriginalImages) Assert.Equal(bytes, result.OdlOriginalImages[key]);
        Assert.Equal(2, result.ActiveLayer.Shapes.OfType<ImageShape>().Count());
    }

    [Fact]
    public void RichV2PreservesGraphIdsStylesGeometryTypographyAndSharedImages()
    {
        var before = Rich(); var bytes = Encode(before); var loaded = Decode(bytes);
        Assert.Equal(2, loaded.SchemaVersion);
        var original = OdlGraphMapper.Capture(before); var after = OdlGraphMapper.Capture(loaded.Document);
        Assert.True(OdlArchive.Equivalent(JsonSerializer.SerializeToElement(original.Scene, OdlArchive.Json), JsonSerializer.SerializeToElement(after.Scene, OdlArchive.Json)));
        Assert.Equal(original.Blobs.Keys, after.Blobs.Keys);
        foreach (var (key, value) in original.Blobs) Assert.Equal(value, after.Blobs[key]);
        Assert.Equal(before.OdlId, loaded.Document.OdlId);
        Assert.Equal(before.Layers.Select(l => l.Id), loaded.Document.Layers.Select(l => l.Id));
        var oldShapes = LinkedCloneService.Nodes(before).ToDictionary(s => s.Id);
        var newShapes = LinkedCloneService.Nodes(loaded.Document).ToDictionary(s => s.Id);
        Assert.Equal(oldShapes.Keys.Order(), newShapes.Keys.Order());
        foreach (var (id, shape) in oldShapes)
        {
            var other = newShapes[id]; Assert.Equal(shape.GetType(), other.GetType());
            Assert.Equal(shape.PositionX, other.PositionX, 8); Assert.Equal(shape.PositionY, other.PositionY, 8);
            Assert.Equal(shape.GetWorldBounds().MinX, other.GetWorldBounds().MinX, 8);
            Assert.Equal(shape.GetWorldBounds().MaxY, other.GetWorldBounds().MaxY, 8);
            Assert.Equal(shape.Points.Count, other.Points.Count);
            for (var i = 0; i < shape.Points.Count; i++)
            { Assert.Equal(shape.Points[i].X, other.Points[i].X, 8); Assert.Equal(shape.Points[i].Y, other.Points[i].Y, 8); }
        }
        var images = newShapes.Values.OfType<ImageShape>().ToArray(); Assert.Same(images[0].Pixels, images[1].Pixels);
        var oldCompound = oldShapes.Values.OfType<CompoundPathShape>().Single();
        var newCompound = newShapes.Values.OfType<CompoundPathShape>().Single();
        Assert.Equal(oldCompound.Contours.Select(c => c.Id), newCompound.Contours.Select(c => c.Id));
        Assert.Equal(oldCompound.Contours.Select(c => c.Name), newCompound.Contours.Select(c => c.Name));
        Assert.Equal(oldCompound.Contours.Select(c => c.DocumentTransform), newCompound.Contours.Select(c => c.DocumentTransform));
        var oldMaster = oldShapes.Values.OfType<VectorMasterShape>().Single();
        var newMaster = newShapes.Values.OfType<VectorMasterShape>().Single();
        Assert.Equal(oldMaster.Appearance.Select(c => c.Id), newMaster.Appearance.Select(c => c.Id));
        Assert.Equal(oldMaster.Appearance.Select(c => c.VisualStyle.FillColor), newMaster.Appearance.Select(c => c.VisualStyle.FillColor));
        Assert.Equal(oldMaster.Appearance.Select(c => c.DocumentTransform), newMaster.Appearance.Select(c => c.DocumentTransform));
        Assert.False(loaded.Document.IsModified); Assert.Equal(0, loaded.Document.History.UndoCount);
        using var zip = new ZipArchive(new MemoryStream(bytes));
        using var text = new StreamReader(zip.GetEntry("document.json")!.Open()); var json = text.ReadToEnd();
        Assert.DoesNotContain("formatVersion", json); Assert.DoesNotContain("rasterAssets", json); Assert.DoesNotContain("rgba\":", json);
        File.WriteAllBytes(Output("rich.odl"), bytes);
    }

    [Theory]
    [InlineData(ShapeType.Line)] [InlineData(ShapeType.Rectangle)] [InlineData(ShapeType.Circle)]
    [InlineData(ShapeType.Ellipse)] [InlineData(ShapeType.Polygon)] [InlineData(ShapeType.Triangle)]
    [InlineData(ShapeType.RegularPolygon)] [InlineData(ShapeType.Star)] [InlineData(ShapeType.Spiral)] [InlineData(ShapeType.Diamond)]
    [InlineData(ShapeType.Bezier)] [InlineData(ShapeType.Polyline)] [InlineData(ShapeType.Arc)] [InlineData(ShapeType.Custom)]
    public void EveryNativePrimitiveKeepsEditableIdentityAndGeometry(ShapeType type)
    {
        var points = new[] { new Point(10, 10), new Point(40, 10), new Point(30, 40), new Point(10, 40) };
        var doc = new Document(); var shape = type is ShapeType.Bezier or ShapeType.Polyline or ShapeType.Arc or ShapeType.Custom
            ? new GeometryService().CreateShape(type, type == ShapeType.Arc ? points.Take(3).ToArray() : points) : type == ShapeType.Line
            ? new GeometryService().CreateShape(type, new Point(10, 10), new Point(40, 30)) : type == ShapeType.Polygon
            ? new GeometryService().CreateShape(type, new[] { new Point(10, 10), new Point(40, 10), new Point(30, 40) })
            : new GeometryService().CreateShape(type, new Point(90, 80), 30, 20);
        doc.ActiveLayer.Shapes.Add(shape); var restored = Decode(Encode(doc)).Document;
        var other = Assert.Single(restored.ActiveLayer.Shapes);
        Assert.Equal(shape.Id, other.Id); Assert.Equal(shape.Type, other.Type);
        Assert.Equal(shape.Width, other.Width, 8); Assert.Equal(shape.Height, other.Height, 8);
    }

    [Fact]
    public async Task V1ReadsReferenceFaithfullyAndRequiresDistinctV2Destination()
    {
        var source = ReferenceV1(); var originalBytes = File.ReadAllBytes(source); var doc = new Document();
        var session = new OdlProjectSession(doc); session.AcceptOpen(source, await session.PrepareOpenAsync(source));
        Assert.Equal(source, session.SourceV1); Assert.False(doc.IsModified);
        using var zip = new ZipArchive(new MemoryStream(originalBytes));
        using var json = JsonDocument.Parse(zip.GetEntry("document.json")!.Open());
        var d = json.RootElement; Assert.Equal(d.GetProperty("id").GetGuid(), doc.OdlId);
        var objects = d.GetProperty("objects").EnumerateArray().ToArray(); var actual = doc.ActiveLayer.Shapes.ToArray();
        Assert.Equal(objects.Length, actual.Length);
        for (var i = 0; i < objects.Length; i++)
        {
            var o = objects[i]; Assert.Equal(o.GetProperty("id").GetGuid(), actual[i].Id);
            Assert.Equal(o.GetProperty("width").GetDouble(), actual[i].Width, 7);
            Assert.Equal(o.GetProperty("height").GetDouble(), actual[i].Height, 7);
            Assert.Equal(o.GetProperty("matrix").Deserialize<DocumentAffine>(OdlArchive.Json), actual[i].DocumentTransform);
            var a = o.GetProperty("appearance");
            Assert.Equal(a.GetProperty("opacity").GetDouble(), actual[i].VisualStyle.Opacity);
            Assert.Equal(a.GetProperty("fillArgb").GetUInt32(), ColorArgb(actual[i].VisualStyle.FillColor));
            if (actual[i] is TextShape text)
            { Assert.Equal(o.GetProperty("text").GetString(), text.Content); Assert.NotNull(text.OdlV1Box); Assert.Equal(28, TypographyUnits.PointsToMillimeters(text.FontSize), 10); }
        }
        foreach (var entry in zip.Entries.Where(e => e.FullName.StartsWith("assets/")))
        { using var stream = new MemoryStream(); entry.Open().CopyTo(stream); Assert.Contains(doc.OdlOriginalImages.Values, v => v.SequenceEqual(stream.ToArray())); }
        await Assert.ThrowsAsync<IOException>(() => session.SaveAsync(source, null));
        Assert.Equal(originalBytes, File.ReadAllBytes(source));
        var target = Output("converted-v2.odl"); await session.SaveAsync(target, null);
        Assert.Null(session.SourceV1); Assert.Equal(originalBytes, File.ReadAllBytes(source));
        var back = Decode(File.ReadAllBytes(target)).Document;
        Assert.Equal(doc.OdlId, back.OdlId); Assert.Equal(actual.Select(s => s.Id), back.ActiveLayer.Shapes.Select(s => s.Id));
        Assert.Equal(doc.OdlOriginalImages.Count, back.OdlOriginalImages.Count);
        foreach (var (key, value) in doc.OdlOriginalImages) Assert.Equal(value, back.OdlOriginalImages[key]);
    }
    private static uint ColorArgb(VectorColor c) => (uint)c.A << 24 | (uint)c.R << 16 | (uint)c.G << 8 | c.B;

    [Theory]
    [InlineData("version")] [InlineData("duplicate-json")] [InlineData("unknown-field")]
    [InlineData("duplicate-entry")] [InlineData("traversal")] [InlineData("hash")]
    [InlineData("cycle")] [InlineData("dangling")] [InlineData("orphan")]
    [InlineData("broken-clone")] [InlineData("broken-text")] [InlineData("pixel-budget")]
    [InlineData("singular")] [InlineData("unknown-state")] [InlineData("symlink")] [InlineData("signature")]
    [InlineData("ambiguous-text")]
    public async Task HostileArchiveCannotReplaceDirtyDocument(string defect)
    {
        var bytes = Encode(Rich()); var archive = Rewrite(bytes, defect);
        var current = Rich(); var layer = current.ActiveLayer; var session = new OdlProjectSession(current);
        var before = OdlGraphMapper.Capture(current);
        var path = Output("invalid.odl"); File.WriteAllBytes(path, archive);
        await Assert.ThrowsAsync<InvalidDataException>(async () => session.AcceptOpen(path, await session.PrepareOpenAsync(path)));
        Assert.Same(layer, current.ActiveLayer); Assert.True(current.IsModified);
        Assert.True(OdlArchive.Equivalent(JsonSerializer.SerializeToElement(before.Scene, OdlArchive.Json), JsonSerializer.SerializeToElement(OdlGraphMapper.Capture(current).Scene, OdlArchive.Json)));
    }
    internal static byte[] Rewrite(byte[] source, string defect)
    {
        using var input = new ZipArchive(new MemoryStream(source)); using var output = new MemoryStream();
        var entries = input.Entries.ToDictionary(e => e.FullName, e => { using var m = new MemoryStream(); e.Open().CopyTo(m); return m.ToArray(); });
        var text = Encoding.UTF8.GetString(entries["document.json"]);
        if (defect == "unknown-field") text = text.Insert(1, "\"unhandledGraphicProperty\":true,");
        if (defect == "duplicate-json") text = text.Insert(1, "\"title\":\"duplicate\",");
        if (defect is "cycle" or "dangling" or "orphan" or "broken-clone" or "broken-text" or "pixel-budget" or "singular" or "unknown-state" or "ambiguous-text")
        {
            var root = System.Text.Json.Nodes.JsonNode.Parse(text)!;
            if (defect == "orphan") root["layers"]![0]!["children"]!.AsArray().Clear();
            else if (defect == "broken-clone") root["objects"]!.AsArray().First(n => (string?)n!["kind"] == "clone")!["state"]!["sourceId"] = Guid.NewGuid().ToString();
            else if (defect == "broken-text") root["objects"]!.AsArray().First(n => n!["state"]?["pathBinding"] != null)!["state"]!["pathBinding"]!["supportId"] = Guid.NewGuid().ToString();
            else if (defect == "ambiguous-text") root["objects"]!.AsArray().First(n => n!["state"]?["pathBinding"] != null)!["state"]!["pathBinding"]!["supportId"] =
                (string?)root["objects"]!.AsArray().First(n => (string?)n!["kind"] == "path" && n["state"]?["contours"] != null)!["id"];
            else if (defect == "pixel-budget") root["resources"]![0]!["width"] = int.MaxValue;
            else if (defect == "singular") { root["objects"]![0]!["transform"]!["a"] = 0; root["objects"]![0]!["transform"]!["b"] = 0; }
            else if (defect == "unknown-state") root["objects"]![0]!["state"]!["lostProperty"] = true;
            else { var group = root["objects"]!.AsArray().First(n => (string?)n!["kind"] == "group")!; group["children"]![0] = defect == "cycle" ? (string?)group["id"] : Guid.NewGuid().ToString(); }
            text = root.ToJsonString();
        }
        entries["document.json"] = Encoding.UTF8.GetBytes(text);
        var manifest = OdlArchive.Parse<OdlManifest>(entries["manifest.json"]);
        manifest = manifest with { SchemaVersion = defect == "version" ? 99 : 2, DocumentSha256 = defect == "hash" ? new string('0', 64) : OdlArchive.Hash(entries["document.json"]) };
        entries["manifest.json"] = JsonSerializer.SerializeToUtf8Bytes(manifest, OdlArchive.Json);
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, true))
        {
            foreach (var (path, data) in entries)
            {
                var entry = zip.CreateEntry(path);
                if (defect == "symlink" && path == "document.json") entry.ExternalAttributes = unchecked((int)0xa0000000);
                using var s = entry.Open(); s.Write(data);
            }
            if (defect is "duplicate-entry" or "traversal")
            { using var s = zip.CreateEntry(defect == "traversal" ? "../outside.txt" : "document.json").Open(); s.WriteByte(0); }
        }
        var result = output.ToArray(); if (defect == "signature") result[0] = 0;
        return result;
    }

    [Fact]
    public async Task SaveFailureAndExternalConflictPreserveOriginalAndDirtyHistory()
    {
        var doc = Rich(); var path = Output("protected.odl"); var old = Encode(new Document()); File.WriteAllBytes(path, old);
        var store = new OdlFileStore(new FailingCommitter()); var expected = await store.GetFingerprintAsync(path);
        var session = new OdlProjectSession(doc, store);
        await Assert.ThrowsAsync<IOException>(() => session.SaveAsync(path, expected));
        Assert.Equal(old, File.ReadAllBytes(path)); Assert.True(doc.IsModified); Assert.False(session.Busy);
        File.WriteAllText(path, "changed externally");
        await Assert.ThrowsAsync<IOException>(() => session.SaveAsync(path, expected));
        Assert.Equal("changed externally", File.ReadAllText(path));
    }
    private sealed class FailingCommitter : IOdlFileCommitter
    { public void Commit(string temporary, string destination, string? backup) => throw new IOException("Injected commit failure"); }

    [Fact]
    public async Task SavedStateRemainsReachableThroughUndoRedo()
    {
        var doc = new Document(); var layer = doc.ActiveLayer; var shape = new RectangleShape(new(20, 30), 10, 15);
        doc.History.Push(new UndoableAction("Ajouter", () => layer.Shapes.Remove(shape), () => layer.Shapes.Add(shape)));
        var session = new OdlProjectSession(doc); await session.SaveAsync(Output("history.odl"), null);
        Assert.False(doc.IsModified); Assert.Equal(1, doc.History.UndoCount);
        doc.History.Push(new UndoableAction("Déplacer", () => shape.Translate(-10, 0), () => shape.Translate(10, 0)));
        Assert.True(doc.IsModified); doc.History.Undo(); Assert.False(doc.IsModified);
        doc.History.Redo(); Assert.True(doc.IsModified);
    }
}
