// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Services;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

[Collection("Avalonia controls")]
public sealed class LiveryGuideTests(UiSmokeSession runtime) : IClassFixture<UiSmokeSession>
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private const string Caption = "Comment créer ma livrée ?";

    [Fact]
    public async Task McLarenGuidanceConfirmationDraftAndSixGameCards()
    {
        var source = Environment.GetEnvironmentVariable("ODL_GUIDE_MCLAREN");
        var output = Environment.GetEnvironmentVariable("ODL_GUIDE_021");
        if (source == null || output == null) return;
        var originalHash = Hash(source);
        var folder = Directory.CreateDirectory(Path.Combine(output, "guide-ui-" + Guid.NewGuid().ToString("N"))).FullName;
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await runtime.Session.Dispatch(async () =>
        {
            CandidatePaths.UseDataDirectory(Path.Combine(folder, "app-state"));
            using var fixture = new UiSmokeWindow();
            var window = fixture.Window;
            var document = (Document)fixture.Model.Document;
            var copy = Path.Combine(folder, "McLaren-guide.odl");
            File.Copy(source, copy);
            await (Task)Invoke("OpenOdlProjectAsync", copy)!;
            fixture.Flush();
            window = WorkshopRecipe.Active(window);
            Assert.Equal(Ams2Vehicle.McLaren.Id, document.Livery!.Vehicle);
            var key = LiveryGuideJournal.Key(document);
            OpenStudioGuide();
            var guide = Owned(window);
            Assert.Contains("McLaren 720S GT3 Evo", Labels(guide));
            Assert.Contains("2/7 · Préparer la peinture", Labels(guide));
            Assert.Contains(document.Livery.Paint == null ? "Masque complet de carrosserie non vérifié"
                : "couverture complète de la carrosserie reste non vérifiée", Labels(guide));
            Assert.DoesNotContain("Mercedes", Labels(guide));
            Save(guide, "01-mclaren-masque.png");
            Assert.True(window.IsEnabled);
            for (var i = 0; i < 2; i++) Click(Find(guide, "Suivant"));
            Assert.Contains("4/7 · Vérifier", Labels(guide));
            Assert.Contains(document.Livery.Template, Labels(guide));
            Assert.Contains("slot attesté pour la voiture et le build", Labels(guide), StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Mercedes", Labels(guide));
            Save(guide, "02-mclaren-verifier.png");
            guide.Close();
            OpenStudioGuide();
            guide = Owned(window);
            Assert.Contains("4/7 · Vérifier", Labels(guide));
            var pending = (Task<bool>)Invoke("ConfirmGuideInstall", document.Livery, Path.Combine(folder, "simulation"),
                new[] { "body.dds", Ams2Vehicle.McLaren.UserFile },
                new Dictionary<string, string?> { [Ams2Vehicle.McLaren.UserFile] = "exists", ["body.dds"] = null },
                "Slot · témoin de recette", "Les fichiers remplacés resteront dans la sauvegarde.")!;
            fixture.Flush();
            var confirmation = window.OwnedWindows.Single(item => item.Title == "Confirmer l’installation active");
            Assert.Contains("Créer · body.dds", Labels(confirmation));
            Assert.Contains("Remplacer · mclaren_720s_gt3_evo.xml", Labels(confirmation));
            Assert.Contains("simulation", Labels(confirmation));
            Assert.Contains("sauvegarde", Labels(confirmation));
            Save(confirmation, "03-confirmation-annulee.png");
            Click(Find(confirmation, "Annuler"));
            Assert.False(await pending);
            Assert.False(Directory.Exists(Path.Combine(folder, "simulation")));
            for (var i = 0; i < 3; i++) Click(Find(guide, "Suivant"));
            Assert.Contains("7/7 · Voir dans le jeu", Labels(guide));
            Assert.Contains("showroom", Labels(guide));
            Assert.Contains("Rendu en jeu · Non testé", Labels(guide));
            Assert.Contains("Installation active autorisée · Non testé", Labels(guide));
            Save(guide, "04-mclaren-en-jeu-nt.png");
            Click(Find(guide, "Je vois ma livrée"));
            var proof = Owned(guide);
            Click(Find(proof, "Consigner"));
            Assert.Contains("joignez une capture", Labels(proof));
            Click(Find(proof, "Annuler"));
            Click(Find(guide, "Elle ne s’affiche pas"));
            proof = Owned(guide);
            var fields = proof.GetLogicalDescendants().OfType<TextBox>().ToArray();
            Assert.Equal(2, fields.Length);
            fields[0].Text = "build de recette";
            fields[1].Text = "Diagnostic de test isolé, sans lancement du jeu.";
            Click(Find(proof, "Consigner"));
            Assert.False(LiveryGuideJournal.Read(document.OdlId, key).Observation!.Visible);
            Assert.Contains("Échec signalé", Labels(guide));
            Assert.Equal(key, LiveryGuideJournal.Key(document));
            Assert.False(document.IsModified);
            Assert.Equal(originalHash, Hash(copy));
            guide.Close();

            Invoke("BeginWorkshopCreation", false, null, null);
            window = WorkshopRecipe.Active(window);
            fixture.Flush();
            foreach (var (game, marker) in new[] { ("ams2", "Reiza"), ("lmu", "LiveryTemplates"),
                ("acevo", "Mes voitures"), ("acr", "Readme.pdf"), ("ac", "SDK"), ("pmr", "GIANTS") })
            {
                var gameLabel = LiveryGames.Get(game).Name;
                var help = window.GetVisualDescendants().OfType<Button>().Single(button =>
                    AutomationProperties.GetName(button) == Caption + " · " + gameLabel);
                Click(help);
                guide = Owned(window);
                Assert.Contains(gameLabel, Labels(guide));
                Assert.Contains("1/7 · Choisir la voiture", Labels(guide));
                Click(Find(guide, "Suivant"));
                Assert.Contains(marker, Labels(guide));
                guide.Close();
            }
            return true;

            void OpenStudioGuide() => window.GetLogicalDescendants().OfType<MenuItem>()
                .Single(item => Equals(item.Header, "Guide de création…"))
                .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

            object? Invoke(string name, params object?[] args) => typeof(MainWindow).GetMethod(name, Private)!.Invoke(window, args);
            Window Owned(Window parent)
            {
                fixture.Flush();
                return Assert.Single(parent.OwnedWindows);
            }
            void Click(Button button) { button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); fixture.Flush(); }
            void Save(Window target, string name)
            {
                using var frame = target.CaptureRenderedFrame() ?? throw new IOException("Capture de recette indisponible.");
                frame.Save(Path.Combine(folder, name), PngBitmapEncoderOptions.Default);
            }
        }, timeout.Token);
        Assert.Equal(originalHash, Hash(source));
    }

    [Fact]
    public void McLarenRealSlotAndDdsRestoreOnlyInSandbox()
    {
        var source = Environment.GetEnvironmentVariable("ODL_GUIDE_MCLAREN");
        if (source == null) return;
        var profile = new Automobilista2Profile(Ams2Vehicle.McLaren);
        var root = Assert.IsType<string>(profile.DetectRoot());
        var car = Ams2Vehicle.McLaren;
        var slots = Ams2SlotCatalog.Read(root, car);
        Assert.NotEmpty(slots);
        using var input = File.OpenRead(source);
        var doc = OdlArchive.Read(input).Document;
        var project = doc.Livery! with { Ams2Slot = slots.First().Id };
        var destination = profile.Destination(root, project);
        Assert.EndsWith(car.Id, destination);
        var names = Ams2Overrides.RestorationSets(slots.First().Id, car).SelectMany(items => items)
            .Append(car.DistributionFile).Distinct().ToArray();
        var before = LiveryDelivery.Inspect(destination, names);
        var files = new Dictionary<string, byte[]> { ["body.dds"] = Ams2Overrides.ReadBodySource(destination, slots.First().Id, car).Bytes };
        LiveryGuideTransfer.VerifyIsolated(project, profile, root, destination, doc.OdlId, doc.Title, files);
        Assert.Equal(before.OrderBy(pair => pair.Key), LiveryDelivery.Inspect(destination, names).OrderBy(pair => pair.Key));
    }

    [Fact]
    public void EvidenceKeepsStagesAndVehiclesSeparate()
    {
        var directory = Path.GetDirectoryName(OdlPersistenceTests.Output("capture.png"))!;
        CandidatePaths.UseDataDirectory(Path.Combine(directory, "app-state"));
        var capture = Path.Combine(directory, "capture.png");
        File.WriteAllBytes(capture, LiveryTextures.EncodePng(2, 2, Enumerable.Repeat((byte)255, 16).ToArray()));
        var document = new Document();
        var project = new LiveryProject("ams2", "mclaren_720s_gt3_evo", "GT3 Gen2", "UV", 32, 48, document.ActiveLayerId,
            null, null, true, [], null, [], new string('a', 64), null, null);
        document.Livery = project;
        var key = LiveryGuideJournal.Key(document);
        LiveryGuideJournal.SaveStep(document.OdlId, project, 4);
        var copied = LiveryGuideJournal.Attach(document.OdlId, capture);
        Assert.Equal(Hash(capture), Hash(copied));
        LiveryGuideJournal.Update(document.OdlId, key, log => log with { Export = new(DateTimeOffset.Now, "Éprouvette") });
        var exported = LiveryGuideJournal.Read(document.OdlId, key);
        Assert.NotNull(exported.Export);
        Assert.Null(exported.Installation);
        Assert.Null(exported.Isolated);
        Assert.Null(exported.Observation);
        LiveryGuideJournal.Update(document.OdlId, key, log => log with { Observation = new(DateTimeOffset.Now, true, "Build témoin", "", copied) });
        document.Livery = project with { Vehicle = Ams2Vehicle.Mercedes.Id };
        Assert.NotEqual(key, LiveryGuideJournal.Key(document));
        Assert.Null(LiveryGuideJournal.Read(document.OdlId, LiveryGuideJournal.Key(document)).Observation);
        Assert.Equal(-1, LiveryGuideJournal.ReadStep(document.OdlId, document.Livery));
        document.Livery = project with { BaseColor = "#FF0000" };
        Assert.NotEqual(key, LiveryGuideJournal.Key(document));
        Assert.Equal(4, LiveryGuideJournal.ReadStep(document.OdlId, document.Livery));
        Assert.DoesNotContain("Mercedes", LiveryGuideInstructions.For("ams2").Play);
    }

    [Theory]
    [InlineData("lmu", "customskin.tga")]
    [InlineData("acr", "body_livery_albedo.dds")]
    [InlineData("iracing", "car_17.tga")]
    public void IsolatedFilesystemTransactionPreservesExistingSource(string game, string file)
    {
        var directory = Path.GetDirectoryName(OdlPersistenceTests.Output(file))!;
        var path = Path.Combine(directory, file);
        File.WriteAllBytes(path, [4, 8, 12]);
        var before = Hash(path);
        var project = new LiveryProject(game, game == "acr" ? "Peugeot306IIMaxi" : "vehicule-recette", "Catégorie de recette", "UV", 4, 4,
            Guid.NewGuid(), null, null, true, [], null, [], new string('a', 64), null, null);
        var profile = LiveryGames.Get(project);
        var files = new Dictionary<string, byte[]> { [file] = [24, 32, 48] };
        if (game == "acr")
        {
            files.Add("livery.json", "{}"u8.ToArray());
            files.Add("icon.png", [1]);
        }
        LiveryGuideTransfer.VerifyIsolated(project, profile, null, directory, Guid.NewGuid(), "Recette", files);
        Assert.Equal(before, Hash(path));
        var exported = LiveryDelivery.Export(directory, files);
        LiveryDelivery.VerifyExport(exported, files);
        File.WriteAllBytes(Path.Combine(exported, file), [2, 3]);
        Assert.Throws<IOException>(() => LiveryDelivery.VerifyExport(exported, files));
    }

    [Fact]
    public void EvoGuidePreservesSavedCarAndTestsActualPackageInOwnSandbox()
    {
        var fixture = Environment.GetEnvironmentVariable("ODL_ACEVO_019");
        if (fixture == null) return;
        var previous = Path.Combine(fixture, "run-20261126-182050");
        var root = Path.Combine(previous, "isolated-ACE");
        using var input = File.OpenRead(Path.Combine(previous, "Porsche-Recette-27.odl"));
        var document = OdlArchive.Read(input).Document;
        var project = document.Livery!;
        var car = Assert.IsType<AceEvoGarage.SavedCar>(AceEvoGarage.Find(root, project.AceEvo));
        var before = Hash(car.Path);
        var package = Directory.GetDirectories(previous, "Porsche-Recette-27-*").Single();
        var files = Directory.GetFiles(package).ToDictionary(path => Path.GetFileName(path), File.ReadAllBytes);
        LiveryGuideTransfer.VerifyIsolated(project, LiveryGames.Get(project), root, null, document.OdlId, document.Title, files);
        Assert.Equal(before, Hash(car.Path));
    }

    private static Button Find(Window window, string caption) => window.GetLogicalDescendants().OfType<Button>()
        .Last(button => Equals(button.Content, caption) && button.IsEffectivelyVisible);

    private static string Labels(Window window) => string.Join("\n", window.GetLogicalDescendants().OfType<TextBlock>().Select(label => label.Text));

    private static string Hash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }
}
