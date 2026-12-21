// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Core.Services;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.ViewModels;
using OpenDarkLivery.Candidate.Viewport;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class TransformLinkInstallationTests
{
    private static (Layer Second, RectangleShape A, RectangleShape B, RectangleShape C) AddObjects(Document doc)
    {
        var a = new RectangleShape(new(10, 10), 4, 6);
        var b = new RectangleShape(new(24, 15), 6, 4);
        var c = new RectangleShape(new(40, 25), 5, 5);
        doc.ActiveLayer.AddShape(a);
        doc.ActiveLayer.AddShape(b);
        var second = new Layer("Décoration");
        second.AddShape(c);
        doc.AddLayer(second);
        return (second, a, b, c);
    }

    [Fact]
    public void A_ClickLinksAcrossLayersAndDeduplicateGroupChildren()
    {
        var doc = new Document();
        var (second, a, b, c) = AddObjects(doc);
        var first = doc.ActiveLayer;
        first.RemoveShape(a);
        first.RemoveShape(b);
        var group = new GroupShape([a, b]);
        first.AddShape(group);
        using var browser = new ObjectBrowserViewModel(doc, new SelectionService());
        ObjectBrowserShapeRowViewModel Row(IShape shape) =>
            browser.Rows.OfType<ObjectBrowserShapeRowViewModel>().Single(row => row.Shape == shape);
        Assert.True(browser.ToggleTransformLink(Row(group)));
        Assert.True(browser.ToggleTransformLink(Row(a)));
        Assert.True(browser.ToggleTransformLink(browser.Rows.OfType<ObjectBrowserLayerRowViewModel>().Single(row => row.Layer == second)));
        var linked = doc.TransformationLinks.Resolve(doc, [a]);
        Assert.Equal(2, linked.Length);
        Assert.Contains(group, linked);
        Assert.Contains(c, linked);
        Assert.DoesNotContain(a, linked);
        Assert.DoesNotContain(b, linked);
        var before = new[] { a, b, c }.Select(shape => shape.GetWorldBounds()).ToArray();
        var drag = new GroupDragController();
        drag.Begin(linked, 0, 0, linkedAffine: true);
        Assert.True(drag.MoveTo(12, 9));
        drag.End();
        foreach (var (shape, bounds) in new[] { a, b, c }.Zip(before))
        {
            Assert.Equal(bounds.CenterX + 12, shape.GetWorldBounds().CenterX, 8);
            Assert.Equal(bounds.CenterY + 9, shape.GetWorldBounds().CenterY, 8);
        }
        c.IsLocked = true;
        Assert.False(ShapeEditPolicy.CanEdit(doc, doc.TransformationLinks.Resolve(doc, [a]), ShapeEditingLocks.Position));
        Assert.True(browser.ToggleTransformLink(browser.Rows.OfType<ObjectBrowserLayerRowViewModel>().Single(row => row.Layer == second)));
        Assert.Single(doc.TransformationLinks.Resolve(doc, [a]));
        doc.History.Undo();
        Assert.Contains(c, doc.TransformationLinks.Resolve(doc, [a]));
    }

    [Fact]
    public async Task B_CommonTransformUndoRedoAndDissociation()
    {
        var session = new LiveryRecipeTestSession();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        await session.Session.Dispatch(() =>
        {
            using var fixture = new LiveryRecipeTestWindow();
            var doc = (Document)fixture.Model.Document;
            var (_, a, b, c) = AddObjects(doc);
            doc.TransformationLinks = new([a.Id, b.Id, c.Id], [], []);
            doc.NotifyModified();
            var selection = (ISelectionService)typeof(MainWindow).GetField("_selectionService",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(fixture.Window)!;
            selection.Select(a);
            var shapes = new IShape[] { a, b, c };
            var centers = shapes.Select(shape => new Point(shape.GetWorldBounds().CenterX, shape.GetWorldBounds().CenterY)).ToArray();
            var delta = DocumentAffine.Translation(3, 5) * DocumentAffine.Around(new(10, 10),
                DocumentAffine.Rotation(20) * DocumentAffine.Scale(1.3, 1.3));
            fixture.Window.ApplyDocumentAffine(delta);
            for (int i = 0; i < shapes.Length; i++)
            {
                var expected = delta.Apply(centers[i]);
                Assert.Equal(expected.X, shapes[i].GetWorldBounds().CenterX, 7);
                Assert.Equal(expected.Y, shapes[i].GetWorldBounds().CenterY, 7);
            }
            doc.History.Undo();
            Assert.All(shapes, shape => Assert.Equal(DocumentAffine.Identity, shape.DocumentTransform));
            doc.History.Redo();
            Assert.All(shapes, shape => Assert.Equal(delta, shape.DocumentTransform));
            using var browser = new ObjectBrowserViewModel(doc, selection);
            Assert.True(browser.ToggleTransformLink(browser.Rows.OfType<ObjectBrowserShapeRowViewModel>().Single(row => row.Shape == c)));
            fixture.Window.ApplyDocumentAffine(DocumentAffine.Translation(10, 0));
            Assert.Equal(delta, c.DocumentTransform);
            Assert.Equal(DocumentAffine.Translation(10, 0) * delta, b.DocumentTransform);
            doc.History.Undo();
            Assert.All(shapes, shape => Assert.Equal(delta, shape.DocumentTransform));
            doc.History.Undo();
            Assert.Contains(c.Id, doc.TransformationLinks.Objects);
        }, timeout.Token);
    }

    [Fact]
    public void C_NativeArchivePreservesObjectLayerAndFolderLinks()
    {
        var doc = new Document();
        var (second, a, b, c) = AddObjects(doc);
        second.BrowserFolder = "Parent\u001fEnfant";
        doc.BrowserFolders = ["Parent", "Parent\u001fEnfant", "Vide"];
        doc.BrowserFolderSlots["Vide"] = 0;
        doc.TransformationLinks = new([a.Id], [second.Id], ["Parent"]);
        var legacy = OdlPersistenceTests.Encode(doc);
        var old = OdlPersistenceTests.Decode(legacy).Document;
        Assert.Null(Assert.IsType<Layer>(old.Layers.Single(l => l.Id == second.Id)).Fill);
        Assert.IsType<RectangleShape>(old.Layers.Single(l => l.Id == second.Id).Shapes.Single());
        second.Fill = new(ArtworkKind.Linear,[new(0,"#FFFFFFFF"),new(.4,"#FF224466"),new(1,"#00000000")],37);
        var mask = new ImageShape(ImagePixels.FromRgba(1,1,[255,255,255,128]),new Point(1,1))
            {IsLocked=true,IsVisible=false};
        second.Shapes.Add(mask);
        doc.Livery = new("studio3d","free","","guide",20,10,Guid.NewGuid(),null,null,true,[],null,[],new string('A',64),null,null,
            LayerSettings:[new(second.Id,.6,Composition:new(RasterBlend.Screen,Mask:mask.Id))]);
        using var archive = new MemoryStream();
        OdlArchive.Write(archive, OdlGraphMapper.Capture(doc)); archive.Position = 0;
        var restored = OdlArchive.Read(archive).Document;
        var saved = Assert.IsType<Layer>(restored.Layers.Single(l => l.Id == second.Id));
        Assert.Equal(second.Fill.Stops,saved.Fill!.Stops);
        Assert.Equal(37,saved.Fill.Angle);
        Assert.Equal(mask.Id,restored.Livery!.Settings(saved).Composition!.Mask);
        Assert.Equal(128,saved.Shapes.OfType<ImageShape>().Single().Pixels.CopyRgba()[3]);
        Assert.Equal(doc.TransformationLinks.Objects, restored.TransformationLinks.Objects);
        Assert.Equal(doc.TransformationLinks.Layers, restored.TransformationLinks.Layers);
        Assert.Equal(doc.TransformationLinks.Folders, restored.TransformationLinks.Folders);
        Assert.Equal(0, restored.BrowserFolderSlots["Vide"]);
        var restoredA = restored.Layers.SelectMany(layer => layer.Shapes).Single(shape => shape.Id == a.Id);
        Assert.Equal(new[] { a.Id, c.Id }.OrderBy(id => id),
            restored.TransformationLinks.Resolve(restored, [restoredA]).Select(shape => shape.Id).OrderBy(id => id));
        using var browser = new ObjectBrowserViewModel(restored, new SelectionService());
        browser.RenameFolder(browser.Rows.OfType<ObjectBrowserLayerGroup>().Single(row => row.Key == "Parent"), "Nouveau");
        Assert.Equal("Nouveau", restored.TransformationLinks.Folders.Single());
        restored.History.Undo();
        Assert.Equal("Parent", restored.TransformationLinks.Folders.Single());
    }

    [Fact]
    public void D_PreflightReusesOnlyMatchingVerifiedAtlasAndListsActualFiles()
    {
        var vehicle = Ams2Vehicle.Mercedes;
        var guide = ImagePixels.FromRgba(2, 3, new byte[24]);
        var profile = new Automobilista2Profile(vehicle);
        var project = new LiveryProject("ams2", vehicle.Id, "GT3", vehicle.Template + ".psd",
            2, 3, Guid.NewGuid(), null, null, false, [], null, [], guide.ContentKey, null, null, Ams2Slot: 22);
        var entry = new WorkshopResources(new("guide.png", new string('A', 64), "catalogue"), guide.ContentKey,
            2, 3, null, null, null, null, true);
        Assert.True(LiveryInstallationPreflight.FromRegisteredResources(project, profile, entry, guide, null, null)?.LevelsPrepared);
        Assert.Null(LiveryInstallationPreflight.FromRegisteredResources(project, profile, entry with { Prepared = false }, guide, null, null));
        Assert.Null(LiveryInstallationPreflight.FromRegisteredResources(project, profile,
            entry with { GuideContentKey = new string('B', 64) }, guide, null, null));
        Assert.Equal(Ams2Overrides.InstallationNames(22, vehicle),
            LiveryInstallationPreflight.InstallationFiles(profile, project, false));
        Assert.Equal(LeMansUltimateProfile.Pair, LiveryInstallationPreflight.InstallationFiles(new LeMansUltimateProfile(),
            project with { Game = "lmu" }, false));
    }
}
