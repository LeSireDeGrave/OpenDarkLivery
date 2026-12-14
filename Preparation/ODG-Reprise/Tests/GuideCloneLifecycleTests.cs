// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class GuideCloneLifecycleTests
{
    [Theory]
    [InlineData(GuideOrientation.Horizontal)]
    [InlineData(GuideOrientation.Vertical)]
    public void LinkedClonesShareTheRasterAndPreserveContentWhenTheMasterIsDeleted(GuideOrientation orientation)
    {
        var document = new Document();
        var axis = new WorkspaceGuide(orientation, 100) { Symmetry = new(IsLive: true) };
        document.Guides.Add(axis);
        var pixels = ImagePixels.FromRgba(2, 2, [255, 0, 0, 255, 0, 0, 0, 0, 0, 0, 255, 255, 0, 255, 0, 255]);
        var logo = new ImageShape(pixels, new(23, 24), name: "Logo détouré");
        logo.Resize(20, 15);
        logo.SetClip(new RasterClip(new PathShape([new(0, 0), new(1, 0), new(.7, 1), new(0, 1)], true)));
        var master = new GroupShape([logo, new TextShape(new(35, 40), "PX 07"), new TriangleShape(new(50, 25), 13, 9)], name: "Maître");
        var parent = new GroupShape([master]) { DocumentTransform = DocumentAffine.Translation(12, 16) * DocumentAffine.Rotation(13) };
        document.ActiveLayer.AddShape(parent);

        for (var index = 0; index < 64; index++)
        {
            var settings = axis.Symmetry! with { ContentOrientation = (SymmetryContentOrientation)(index % 3) };
            new GuideDuplication(document, axis, settings, [master]).Apply(_ => { });
            var clone = Assert.IsType<LinkedCloneShape>(parent.Children[1]);
            clone.Translate(index * 2, index * .5);
            clone.Rotate(index);
            clone.Resize(clone.Width * 1.15, clone.Height * .85);
            var projectedLogo = Assert.Single(GroupHierarchy.Leaves(clone.Materialize()).OfType<ImageShape>());
            Assert.Same(pixels, projectedLogo.Pixels);
            Assert.NotNull(projectedLogo.BaseClip);
        }
        var graph = OdlGraphMapper.Capture(document);
        Assert.Single(graph.Scene.Resources);
        using var buffer = new MemoryStream();
        OdlArchive.Write(buffer, graph);
        var reopened = OdlArchive.Read(buffer).Document;
        var restoredParent = Assert.IsType<GroupShape>(Assert.Single(reopened.ActiveLayer.Shapes));
        var restoredMaster = Assert.IsType<GroupShape>(restoredParent.Children[0]);
        var linked = LinkedCloneService.ClonesOf(reopened, restoredMaster).ToArray();
        Assert.Equal(64, linked.Length);
        var storedLogo = Assert.Single(GroupHierarchy.Leaves(restoredMaster).OfType<ImageShape>());
        var originalOrder = restoredParent.Children.Select(node => node.Id).ToArray();

        Assert.False(LinkedCloneService.Delete(reopened, [restoredMaster], CloneSourceDeletion.Cancel));
        Assert.Equal(originalOrder, restoredParent.Children.Select(node => node.Id));
        var oldProjection = linked[0].Materialize();
        var oldBounds = linked[0].GetWorldBounds();
        Assert.True(LinkedCloneService.Delete(reopened, [linked[0]], CloneSourceDeletion.DeleteClones));
        Assert.Equal(63, LinkedCloneService.ClonesOf(reopened, restoredMaster).Count);
        reopened.History.Undo();
        Assert.Equal(originalOrder, restoredParent.Children.Select(node => node.Id));
        Assert.NotSame(oldProjection, linked[0].Materialize());
        Assert.Equal(oldBounds, linked[0].GetWorldBounds());
        reopened.History.Redo();
        Assert.Equal(63, LinkedCloneService.ClonesOf(reopened, restoredMaster).Count);
        reopened.History.Undo();

        var bounds = linked.ToDictionary(clone => clone.Id, clone => clone.GetWorldBounds());
        Assert.True(LinkedCloneService.Delete(reopened, [restoredMaster], CloneSourceDeletion.UnlinkClones));
        Assert.Equal(originalOrder.Skip(1), restoredParent.Children.Select(node => node.Id));
        Assert.All(restoredParent.Children, independent =>
        {
            Assert.IsType<GroupShape>(independent);
            var image = Assert.Single(GroupHierarchy.Leaves(independent).OfType<ImageShape>());
            Assert.Same(storedLogo.Pixels, image.Pixels);
            Assert.NotNull(image.BaseClip);
            var expected = bounds[independent.Id];
            var actual = independent.GetWorldBounds();
            Assert.Equal(expected.CenterX, actual.CenterX, 7);
            Assert.Equal(expected.CenterY, actual.CenterY, 7);
            Assert.Equal(expected.Width, actual.Width, 7);
            Assert.Equal(expected.Height, actual.Height, 7);
        });
        reopened.History.Undo();
        Assert.Equal(originalOrder, restoredParent.Children.Select(node => node.Id));
        Assert.All(LinkedCloneService.ClonesOf(reopened, restoredMaster), clone => Assert.Same(restoredMaster, clone.Source));
        reopened.History.Redo();
        Assert.Equal(64, restoredParent.Children.Count);
        Assert.Empty(restoredParent.Children.OfType<LinkedCloneShape>());
        reopened.History.Undo();
        Assert.True(LinkedCloneService.Delete(reopened, [restoredMaster], CloneSourceDeletion.DeleteClones));
        Assert.Empty(restoredParent.Children);
        reopened.History.Undo();
        Assert.Equal(originalOrder, restoredParent.Children.Select(node => node.Id));
        reopened.History.Redo();
        Assert.Empty(restoredParent.Children);
    }
}
