// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

[Collection("Avalonia controls")]
public sealed class LibreCorsa2dTests(LiveryRecipeTestSession runtime) : IClassFixture<LiveryRecipeTestSession>
{
    [Theory]
    [InlineData("amg-gt3")]
    [InlineData("bmw-m4-gt3")]
    public void OfficialGt3GuideMatchesTheVehicle(string car)
    {
        var fixture = Environment.GetEnvironmentVariable("ODL_LIBRECORSA_OFFICIAL_TEMPLATE");
        if (fixture == null) return;
        var (template, guide) = LibreCorsaProfile.ReadTemplate(Path.Combine(Path.GetDirectoryName(fixture)!, car + "-template.png"));
        Assert.Equal(car, template.Car);
        Assert.Equal("GT3", template.Category);
        Assert.Equal((2048, 2048), (guide.Width, guide.Height));
    }

    [Fact]
    public async Task OfficialPorscheCanExportV6WithoutMeshOrViewOrientation()
    {
        var source = Environment.GetEnvironmentVariable("ODL_LIBRECORSA_OFFICIAL_TEMPLATE");
        if (source == null) return;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await runtime.Session.Dispatch(() =>
        {
            using var fixture = new LiveryRecipeTestWindow();
            var (template, guide) = LibreCorsaProfile.ReadTemplate(source);
            Assert.Equal("lc-lmdh", template.Car);
            var credit = new LibreCorsaCredit("963 Recette 2D", "Projet OpenDarkLivery", "CC BY 4.0");
            var document = MainWindow.BuildLibreCorsaDocument(template, guide, credit, null);
            var decoration = document.ActiveLayer;
            var mark = new RectangleShape(new(document.WidthMm / 4, document.HeightMm / 3), 40, 25);
            mark.VisualStyle.FillEnabled = true;
            mark.VisualStyle.FillColor = VectorColor.Parse("#F12040");
            mark.VisualStyle.Stroke.IsEnabled = false;
            decoration.AddShape(mark);
            decoration.AddShape(new TextShape(new(document.WidthMm / 4, document.HeightMm / 2), "963", fontSize: 32));
            var project = document.Livery! with { BaseColor = "#1E3C5A" };
            document.Livery = project;
            using var archive = new MemoryStream();
            OdlArchive.Write(archive, OdlGraphMapper.Capture(document));
            archive.Position = 0;
            var reopened = OdlArchive.Read(archive);
            Assert.Equal(6, reopened.SchemaVersion);
            Assert.Null(reopened.Document.Livery!.Model);
            var profile = new LibreCorsaProfile();
            var initial = Render(document);
            var viewport = fixture.Window.FindControl<CanvasViewportControl>("CanvasViewport")!;
            Assert.True(viewport.SetViewOrientation(1));
            var afterRotation = Render(reopened.Document);
            Assert.True(initial.AsSpan().SequenceEqual(afterRotation));
            Assert.Equal(new byte[] { 30, 60, 90, 255 }, initial.AsSpan(0, 4).ToArray());
            Assert.Equal(new byte[] { 241, 32, 64, 255 },
                initial.AsSpan((682 * guide.Width + 512) * 4, 4).ToArray());
            var export = Assert.Single(profile.Encode(project, afterRotation, null));
            using var zip = new ZipArchive(new MemoryStream(export.Value), ZipArchiveMode.Read);
            Assert.Equal(new[] { "ATTRIBUTION.txt", "mod.json", "skins/livree/atlas.png" },
                zip.Entries.Select(item => item.FullName).Order(StringComparer.Ordinal));

            var free = new Document();
            free.ActiveLayer.AddShape(new TextShape(new(30, 50), "Design réutilisé"));
            var copy = OdlGraphMapper.Restore(OdlGraphMapper.Capture(free));
            var derived = MainWindow.BuildLibreCorsaDocument(template, guide, credit, null, copy);
            Assert.NotEqual(free.OdlId, derived.OdlId);
            Assert.Null(free.Livery);
            Assert.Contains(derived.Layers.SelectMany(layer => layer.Shapes), shape => shape is TextShape);

            var evidence = TestOutput.WorkDirectory("librecorsa-963");
            File.WriteAllBytes(Path.Combine(evidence, "Porsche-963-2D.odl"), archive.ToArray());
            File.WriteAllBytes(Path.Combine(evidence, export.Key), export.Value);
            var game = Directory.CreateDirectory(Path.Combine(evidence, "LibreCorsa", "mods")).Parent!.FullName;
            var id = document.OdlId;
            var destination = LibreCorsaDelivery.Inspect(game, id);
            var files = profile.PackageFiles(project, afterRotation, LibreCorsaDelivery.PackageId(id));
            Assert.Null(LibreCorsaDelivery.Install(game, id, destination, files));
            LiveryDelivery.VerifyExport(destination.Path, files);
            return true;

            byte[] Render(Document doc) =>
                fixture.Window.CaptureLiveryPaint(doc, doc.Livery!, null, guide.Width, guide.Height);
        }, timeout.Token);
    }

    [Fact]
    public void ReplacingAndRestoringKeepsOtherModsAndRejectsAnOutdatedConfirmation()
    {
        var mods = Directory.CreateDirectory(Path.Combine(TestOutput.WorkDirectory("librecorsa"), "mods"));
        var root = mods.Parent!.FullName;
        var sibling = Directory.CreateDirectory(Path.Combine(mods.FullName, "autre.livree"));
        File.WriteAllText(Path.Combine(sibling.FullName, "mod.json"), "{}");
        var project = Guid.NewGuid();
        var id = LibreCorsaDelivery.PackageId(project);
        Assert.Matches(@"^[a-z0-9][a-z0-9_-]{0,15}\.[a-z0-9][a-z0-9_-]{0,23}$", id);
        var debut = LibreCorsaDelivery.Inspect(root, project);
        var initial = Package(1);
        var update = Package(2);
        Assert.Null(LibreCorsaDelivery.Install(root, project, debut, initial));
        var current = LibreCorsaDelivery.Inspect(root, project);
        Assert.Throws<IOException>(() => LibreCorsaDelivery.Install(root, project, debut, update));
        var previous = Assert.IsType<string>(LibreCorsaDelivery.Install(root, project, current, update));
        Assert.Equal(LibreCorsaDelivery.BackupDirectory(root), Path.GetDirectoryName(previous));
        LiveryDelivery.VerifyExport(current.Path, update);
        var save = LibreCorsaDelivery.InspectBackup(root, project, previous);
        var restored = LibreCorsaDelivery.Restore(root, project, LibreCorsaDelivery.Inspect(root, project), save);
        LiveryDelivery.VerifyExport(current.Path, initial);
        LiveryDelivery.VerifyExport(restored, update);
        Assert.Equal("{}", File.ReadAllText(Path.Combine(sibling.FullName, "mod.json")));

        Dictionary<string, byte[]> Package(byte value) => new()
        {
            ["mod.json"] = System.Text.Encoding.UTF8.GetBytes("{\"id\":\"" + id + "\"}"),
            ["ATTRIBUTION.txt"] = [42],
            ["skins/livree/atlas.png"] = [value]
        };
    }
}
