// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public class OdlPersistenceEdgesTests
{
    [Fact]
    public void NativeRasterAboveFourMegapixelsUsesBoundedBlocksWithoutLosingPixels()
    {
        var doc = new Document();
        var pixels = new byte[3000 * 2000 * 4]; pixels[0] = 120; pixels[^1] = 240;
        doc.ActiveLayer.Shapes.Add(new ImageShape(ImagePixels.FromRgba(3000, 2000, pixels), new(100, 100)));
        var snapshot = OdlGraphMapper.Capture(doc);
        Assert.Single(snapshot.Scene.Resources.Single().Parts);
        Assert.All(snapshot.Blobs.Values, b => Assert.True(b.Length <= OdlArchive.MaxAssetBytes));
        var result = OdlPersistenceTests.Decode(OdlPersistenceTests.Encode(doc)).Document;
        Assert.Equal(pixels, Assert.IsType<ImageShape>(result.ActiveLayer.Shapes.Single()).Pixels.CopyRgba());
    }
    [Fact]
    public async Task V1CompatibilityTextResizesWithoutChangingItsImplicitFontAndRefusesUnsupportedStyles()
    {
        var loaded = await new OdlFileStore().LoadAsync(OdlPersistenceTests.ReferenceV1());
        var doc = loaded.Project.Document; var text = LinkedCloneService.Nodes(doc).OfType<TextShape>().Single();
        var frame = text.OdlV1Box!; text.Resize(frame.Width * 2, frame.Height * 1.5);
        Assert.Equal(28, TypographyUnits.PointsToMillimeters(text.FontSize), 10);
        Assert.Equal(frame.Width * 2, text.Width, 8); Assert.Equal(frame.Height * 1.5, text.Height, 8);
        var back = LinkedCloneService.Nodes(OdlPersistenceTests.Decode(OdlPersistenceTests.Encode(doc)).Document).OfType<TextShape>().Single();
        Assert.Equal(text.Width, back.Width, 8); Assert.Equal(text.Height, back.Height, 8);
        text.IsBold = true;
        Assert.Throws<InvalidDataException>(() => OdlPersistenceTests.Encode(doc));
    }
    [Fact]
    public void CircularArrayGroupCloneAndTextLinkKeepTheirLiveRelationships()
    {
        var doc = new Document();
        var group = new GroupShape(new[] { new GeometryService().CreateShape(ShapeType.Rectangle, new Point(20, 30), 10, 20) });
        doc.ActiveLayer.Shapes.Add(group);
        var clone = new LinkedCloneShape(group.Id, id => LinkedCloneService.Nodes(doc).FirstOrDefault(s => s.Id == id), new(100, 90, 15));
        doc.ActiveLayer.Shapes.Add(clone);
        doc.ActiveLayer.Shapes.Add(new DynamicArrayShape(new RectangleShape(new(50, 70), 10, 5),
            new DynamicArrayParameters { Mode = DynamicRepeatMode.Circular, InstanceCount = 5, Radius = 25, StartAngle = 10, TotalAngle = 240, FollowRotation = true }));
        var restored = OdlPersistenceTests.Decode(OdlPersistenceTests.Encode(doc)).Document;
        var shapes = restored.ActiveLayer.Shapes;
        var back = Assert.IsType<LinkedCloneShape>(shapes[1]); Assert.Same(shapes[0], back.Source);
        Assert.Equal(clone.GetWorldBounds().MinX, back.GetWorldBounds().MinX, 8);
        var bounds = back.GetWorldBounds(); ((IGroupShape)shapes[0]).Children[0].Translate(5, 2);
        Assert.NotEqual(bounds, back.GetWorldBounds());
        Assert.Equal(5, Assert.IsType<DynamicArrayShape>(shapes[2]).Parameters.InstanceCount);
    }

    [Fact]
    public void ImageCropAdjustmentsClipAndSamplingRoundTrip()
    {
        var doc = new Document();
        var image = new ImageShape(ImagePixels.FromRgba(2, 2, new byte[16]), new(50, 50));
        image.SetSampling(ImageSampling.Pixelated);
        image.SetCrop(new(.1, .15, .9, .95));
        image.SetClip(new RasterClip(new PathShape(new[] { new Point(0, 0), new Point(1, 0), new Point(.7, 1), new Point(0, 1) }, true)));
        image.SetAdjustments(new ImageAdjustments { Brightness = 20, Contrast = 10, Gamma = 1.2, IsInverted = true });
        doc.ActiveLayer.Shapes.Add(image);
        var back = Assert.IsType<ImageShape>(OdlPersistenceTests.Decode(OdlPersistenceTests.Encode(doc)).Document.ActiveLayer.Shapes.Single());
        Assert.Equal(image.Crop, back.Crop); Assert.Equal(image.Adjustments, back.Adjustments); Assert.Equal(image.Sampling, back.Sampling);
        Assert.Equal(image.GetWorldBounds(), back.GetWorldBounds());
    }

    [Fact]
    public void StainedGlassAndShadowsKeepTheirCanonicalRegionIdentities()
    {
        var doc = new Document(); var shape = new RectangleShape(new(40, 40), 40, 40);
        var path = StainedGlassPath.FromPath(new PathShape(new[] { new Point(20, 20), new Point(60, 20), new Point(60, 60), new Point(20, 60) }, true));
        var id = Guid.NewGuid();
        shape.VisualStyle.StainedGlass = new(new[] { path }, Array.Empty<StainedGlassPath>(),
            new[] { new StainedGlassRegion(id, new[] { path }, new(20, 40, 180, 160), "fictitious", "region-1") }, 1, id);
        shape.VisualStyle.Shadow = new ShadowStyle { Enabled = true, OffsetX = 2, OffsetY = 3, Blur = 1, Opacity = .5 };
        doc.ActiveLayer.Shapes.Add(shape);
        var back = OdlPersistenceTests.Decode(OdlPersistenceTests.Encode(doc)).Document.ActiveLayer.Shapes.Single();
        Assert.Equal(id, back.VisualStyle.StainedGlass!.Regions.Single().Id);
        Assert.Equal(shape.VisualStyle.Shadow, back.VisualStyle.Shadow);
    }

    [Fact]
    public void ExternalLinkedImageRefusesSaveBeforeTouchingItsSource()
    {
        var doc = new Document();
        var link = new LinkedImageSource("not-read/fictitious.png", true, 2, 2, 96, 96, new string('0', 64));
        var image = ImageShape.Missing(link); doc.ActiveLayer.Shapes.Add(new GroupShape(new[] { image }));
        var error = Assert.Throws<InvalidDataException>(() => OdlPersistenceTests.Encode(doc));
        Assert.Contains("liée", error.Message); Assert.True(doc.IsModified);
    }

    [Fact]
    public async Task CapturedSaveStateDoesNotMarkLaterEditsCleanOrCoalesceThemAway()
    {
        var doc = new Document(); var shape = new RectangleShape(new(30, 40), 10, 10); doc.ActiveLayer.Shapes.Add(shape);
        doc.History.Clear(); RecordMove(doc, shape, 1);
        using var entered = new ManualResetEventSlim(); using var release = new ManualResetEventSlim();
        var session = new OdlProjectSession(doc, new OdlFileStore(new PausedNewCommitter(entered, release)));
        var path = OdlPersistenceTests.Output("captured.odl"); var save = session.SaveAsync(path, null);
        try
        {
            Assert.True(entered.Wait(TimeSpan.FromSeconds(20)));
            RecordMove(doc, shape, 2); Assert.Equal(2, doc.History.UndoCount);
        }
        finally { release.Set(); }
        await save;
        Assert.True(doc.IsModified); doc.History.Undo(); Assert.False(doc.IsModified);
        Assert.Equal(31, shape.PositionX, 8); doc.History.Redo(); Assert.True(doc.IsModified);
        Assert.Equal(31, OdlPersistenceTests.Decode(File.ReadAllBytes(path)).Document.ActiveLayer.Shapes.Single().PositionX, 8);
    }
    private static void RecordMove(Document doc, IShape shape, double dx)
    {
        var before = ShapeStateCapture.Capture(shape); shape.Translate(dx, 0); var after = ShapeStateCapture.Capture(shape);
        doc.History.Record(ShapeStateCapture.Command("Déplacer", new[] { before }, new[] { after }, coalesceKey: "test-move"));
    }
    private sealed class PausedNewCommitter(ManualResetEventSlim entered, ManualResetEventSlim release) : IOdlFileCommitter
    {
        public void Commit(string temporary, string destination, string? backup)
        { entered.Set(); if (!release.Wait(TimeSpan.FromSeconds(25))) throw new IOException("Test gate timed out"); File.Move(temporary, destination, false); }
    }

    [Fact]
    public async Task UnrecordedMetadataChangeDuringSaveRemainsDirty()
    {
        var doc = new Document();
        using var entered = new ManualResetEventSlim(); using var release = new ManualResetEventSlim();
        var session = new OdlProjectSession(doc, new OdlFileStore(new PausedNewCommitter(entered, release)));
        var save = session.SaveAsync(OdlPersistenceTests.Output("metadata.odl"), null);
        try { Assert.True(entered.Wait(TimeSpan.FromSeconds(20))); doc.Title = "Changed during save"; doc.NotifyModified(); }
        finally { release.Set(); }
        await save; Assert.True(doc.IsModified);
    }

    [Fact]
    public async Task PostCommitFailureRetainsExactPreviousVersionAndDoesNotMarkClean()
    {
        var path = OdlPersistenceTests.Output("post-commit.odl"); var original = OdlPersistenceTests.Encode(new Document());
        File.WriteAllBytes(path, original);
        var doc = OdlPersistenceTests.Rich(); var committer = new FailAfterReplace(); var store = new OdlFileStore(committer);
        var session = new OdlProjectSession(doc, store);
        var expected = await store.GetFingerprintAsync(path);
        var error = await Assert.ThrowsAsync<IOException>(() => session.SaveAsync(path, expected));
        Assert.NotNull(committer.Backup); Assert.Equal(original, File.ReadAllBytes(committer.Backup!));
        Assert.Contains(committer.Backup!, error.Message); Assert.True(doc.IsModified);
        Assert.Equal(doc.OdlId, OdlPersistenceTests.Decode(File.ReadAllBytes(path)).Document.OdlId);
    }
    private sealed class FailAfterReplace : IOdlFileCommitter
    {
        internal string? Backup;
        public void Commit(string temporary, string destination, string? backup)
        { Backup = backup; File.Replace(temporary, destination, backup); throw new IOException("Injected after replacement"); }
    }
}
