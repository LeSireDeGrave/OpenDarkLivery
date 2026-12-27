// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

[Collection("Avalonia controls")]
public sealed class Ams2PremiumTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    [Fact]
    public void BodyMustBeUniqueAndBoundToTheRequestedSlot()
    {
        var temp = Directory.CreateTempSubdirectory("odl-body-");
        try
        {
            var car = Ams2Vehicle.Oreca;
            var xml = Path.Combine(temp.FullName, car.UserFile);
            const string entry = "<LIVERY_OVERRIDE LIVERY=\"55\"><TEXTURE NAME=\"BODY\" PATH=\"odl-body-55.dds\"/></LIVERY_OVERRIDE>";
            void Write(string data) => File.WriteAllText(xml, $"<USER_OVERRIDES>{data}</USER_OVERRIDES>");
            Write(entry);
            Assert.True(Ams2Overrides.HasInstalledBody(temp.FullName, car, 55));
            Assert.False(Ams2Overrides.HasInstalledBody(temp.FullName, car, 58));
            Assert.False(Ams2Overrides.HasInstalledBody(temp.FullName, Ams2Vehicle.Mercedes, 55));
            Write(entry + entry);
            Assert.False(Ams2Overrides.HasInstalledBody(temp.FullName, car, 55));
            Write(entry.Replace("55.dds", "58.dds"));
            Assert.False(Ams2Overrides.HasInstalledBody(temp.FullName, car, 55));
        }
        finally { temp.Delete(true); }
    }

    [Fact]
    public void McLarenUpdateUsesTheOriginalReferenceAndRejectsAnAlteredBackup()
    {
        var temp = Directory.CreateTempSubdirectory("odl-bc3-update-");
        try
        {
            var directory = temp.FullName;
            var car = Ams2Vehicle.McLaren;
            var original = LiveryDds.EncodeTransparentBc3(4096, 6144);
            var xml = Path.Combine(directory, car.UserFile);
            File.WriteAllText(xml, """
                <USER_OVERRIDES><LIVERY_OVERRIDE LIVERY="53" NAME="Test" BASELIVERY="Default">
                <TEXTURE NAME="BODY" PATH="native.dds"/></LIVERY_OVERRIDE></USER_OVERRIDES>
                """);
            File.WriteAllBytes(Path.Combine(directory, "native.dds"), original);
            var candidate = original.ToArray();
            string Install(byte marker)
            {
                candidate[136] = marker; // colour only, leave alpha intact
                var plan = Ams2Overrides.Prepare(directory, 53, candidate, car: car);
                return LiveryDelivery.Install(directory, plan.Files, plan.Expected);
            }
            var first = Install(1);
            Install(2);
            var native = Ams2Overrides.ReadBodySource(directory, 53, car);
            Assert.Equal("native.dds", native.RelativePath);
            Assert.True(native.Bytes.AsSpan().SequenceEqual(original));
            File.AppendAllText(Path.Combine(first, car.UserFile), " ");
            Assert.Throws<InvalidDataException>(() => Ams2Overrides.ReadBodySource(directory, 53, car));
        }
        finally { temp.Delete(true); }
    }

    [Fact]
    public async Task GameThumbnailsAreDisplayedWithoutChangingTheirFormat()
    {
        var car = Ams2Vehicle.McLaren;
        var real = Environment.GetEnvironmentVariable("ODL_AMS2_READ_ONLY");
        var work = Directory.CreateTempSubdirectory("odl-cards-");
        var previous = CandidatePaths.DataDirectory;
        try
        {
            CandidatePaths.UseDataDirectory(Path.Combine(work.FullName, "state"));
            var root = real ?? Path.Combine(work.FullName, "common", "Game");
            var directory = Automobilista2Profile.OverrideDirectory(root, car);
            if (real == null)
            {
                Directory.CreateDirectory(directory);
                File.WriteAllBytes(Path.Combine(root, "AMS2.exe"), []);
                File.WriteAllText(Path.Combine(work.FullName, "appmanifest_1066890.acf"), "\"buildid\" \"25391793\"");
                File.WriteAllText(Path.Combine(directory, car.DistributionFile), "<USER_OVERRIDES/>");
                File.WriteAllText(Path.Combine(directory, car.UserFile), """
                    <USER_OVERRIDES><LIVERY_OVERRIDE LIVERY="53" NAME="Test" BASELIVERY="Default">
                    <PREVIEWIMAGE PATH="preview.dds"/><TEXTURE NAME="BODY" PATH="body.dds"/>
                    </LIVERY_OVERRIDE></USER_OVERRIDES>
                    """);
                File.WriteAllBytes(Path.Combine(directory, "preview.dds"), LiveryDds.EncodeBc3(80, 32, new byte[80 * 32 * 4]));
            }
            var paths = Ams2Overrides.ReadCustomPreviews(directory, car).Values.ToArray();
            Assert.NotEmpty(paths);
            var before = paths.Select(LiveryDelivery.Fingerprint).ToArray();
            var session = new LiveryRecipeTestSession();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            await session.Session.Dispatch<bool>(async () =>
            {
                await using var ui = new LiveryRecipeTestWindow();
                var window = ui.Window;
                var document = (Document)ui.Model.Document;
                var p = new LiveryProject("ams2", car.Id, "GT3 Gen2", car.Template, 256, 384, Guid.NewGuid(),
                    null, null, true, [], null, [], new string('A', 64), null, null);
                document.Livery = p;
                typeof(MainWindow).GetField("_ams2Root", Private)!.SetValue(window, root);
                typeof(MainWindow).GetMethod("ShowAms2InstallationGuide", Private)!.Invoke(window,
                    [document, p, new Automobilista2Profile(car), car]);
                var dialog = window.OwnedWindows.Single();
                await Task.Delay(250, timeout.Token);
                Dispatcher.UIThread.RunJobs();
                dialog.UpdateLayout();
                Assert.Equal(paths.Length, dialog.GetLogicalDescendants().OfType<Image>().Count(i => i.Source != null));
                if (real != null && Environment.GetEnvironmentVariable("ODL_PREMIUM_CAPTURES") is { } output)
                {
                    Directory.CreateDirectory(output);
                    using var frame = dialog.CaptureRenderedFrame()!;
                    frame.Save(Path.Combine(output, "Clair-McLaren.png"), PngBitmapEncoderOptions.Default);
                }
                dialog.Close(false);
                return true;
            }, timeout.Token);
            Assert.Equal(before, paths.Select(LiveryDelivery.Fingerprint));
        }
        finally { CandidatePaths.UseDataDirectory(previous); work.Delete(true); }
    }

    [Fact]
    public async Task VerifiedSlotAndTextureDriveAllThreePages()
    {
        var output = Environment.GetEnvironmentVariable("ODL_PREMIUM_CAPTURES");
        var projectPath = Environment.GetEnvironmentVariable("ODL_PREMIUM_ORECA");
        var session = new LiveryRecipeTestSession();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var work = Directory.CreateTempSubdirectory("odl-premium-");
        var previous = CandidatePaths.DataDirectory;
        try
        {
            var root = Path.Combine(work.FullName, "common", "Game");
            var car = projectPath == null ? Ams2Vehicle.Mercedes : Ams2Vehicle.Oreca;
            var directory = Directory.CreateDirectory(Automobilista2Profile.OverrideDirectory(root, car)).FullName;
            File.WriteAllBytes(Path.Combine(root, "AMS2.exe"), []);
            const string build = "25391793";
            File.WriteAllText(Path.Combine(work.FullName, "appmanifest_1066890.acf"), "\"buildid\" \"" + build + "\"");
            File.WriteAllText(Path.Combine(directory, car.DistributionFile), "BODY - test\n- 4096 x 4096\n- DXT1 with MIPs");
            var xml = Path.Combine(directory, car.UserFile);
            const string initial = "<USER_OVERRIDES><LIVERY_OVERRIDE LIVERY=\"55\" NAME=\"Pilote test\" BASELIVERY=\"Default\"/></USER_OVERRIDES>";
            File.WriteAllText(xml, initial);
            CandidatePaths.UseDataDirectory(Path.Combine(work.FullName, "profile"));
            Ams2GameLiveries.Record(root, car, Ams2LiveryCatalogue.ReadGame(root), [new(55, "Pilote test", null, "Pilote test", "Test isolé")]);
            await session.Session.Dispatch<bool>(async () =>
            {
                await using var ui = new LiveryRecipeTestWindow();
                var window = ui.Window;
                var document = (Document)ui.Model.Document;
                if (projectPath != null)
                {
                    var copy = Path.Combine(work.FullName, "test.odl");
                    File.Copy(projectPath, copy);
                    document.History.MarkSavePoint();
                    await (Task)typeof(MainWindow).GetMethod("OpenOdlProjectAsync", Private)!.Invoke(window, [copy])!;
                }
                else
                {
                    var pixels = ImagePixels.FromRgba(256, 384, new byte[256 * 384 * 4]);
                    document.PageBounds = new(0, 0, 256 * 25.4 / 96, 384 * 25.4 / 96);
                    var layer = new Layer("Guide") { IsLocked = true };
                    layer.AddShape(new ImageShape(pixels, new Core.Point(document.PageBounds.CenterX, document.PageBounds.CenterY)) { IsLocked = true });
                    document.AddLayer(layer);
                    document.Livery = new("ams2", car.Id, "GT3", car.Template, 256, 384, layer.Id, null, null, true,
                        [], null, [], pixels.ContentKey, null, null);
                }
                var profile = new Automobilista2Profile(car);
                var observation = car.AcceptObservedSlots ? Ams2SlotCatalog.Observe(root, car, 55) : null;
                var project = document.Livery! with { Ams2Slot = 55, Ams2ObservedSlot = observation };
                document.Livery = project;
                typeof(MainWindow).GetField("_ams2Root", Private)!.SetValue(window, root);
                var id = document.OdlId;
                LiveryGuideJournal.SaveAms2Install(id, project, new(Ams2InstallStep.View, root, Slot: 58,
                    Backup: "obsolete", Build: build));
                Window Open()
                {
                    typeof(MainWindow).GetMethod("ShowAms2InstallationGuide", Private)!.Invoke(window, [document, document.Livery, profile, car]);
                    return window.OwnedWindows.Single();
                }
                var dialog = Open();
                T[] Controls<T>() => dialog.GetLogicalDescendants().OfType<T>().ToArray();
                Button Next() => Controls<Button>().Single(b => b.Name == "Ams2GuideNext");
                string Labels() => string.Join(" | ", Controls<TextBlock>().Select(b => b.Text));
                async Task Ready()
                {
                    for (int i = 0; i < 1800; i++)
                    {
                        await Task.Delay(25, timeout.Token);
                        if (Controls<Button>().Any(b => b.Name == "Ams2GuideBack" && b.IsEffectivelyEnabled)) return;
                    }
                    throw new TimeoutException(Labels());
                }
                async Task Capture(string step)
                {
                    Assert.True(dialog.CanResize);
                    Assert.Empty(dialog.OwnedWindows);
                    Assert.DoesNotContain(Controls<Button>(), b => Equals(b.Content, "Terminer"));
                    foreach (var (theme, name) in new[] { (ThemeVariant.Light, "Clair"), (ThemeVariant.Dark, "Sombre"), (App.SportTheme, "Sport") })
                    {
                        Application.Current!.RequestedThemeVariant = theme;
                        await Task.Delay(150, timeout.Token);
                        Dispatcher.UIThread.RunJobs();
                        dialog.UpdateLayout();
                        Assert.Equal(theme, dialog.ActualThemeVariant);
                        foreach (var title in new[] { "1. Choisir", "2. Installer", "3. Visualiser" })
                            Assert.Contains(Controls<TextBlock>(), b => b.Text == title && b.IsEffectivelyVisible && b.Bounds.Width > 0);
                        Assert.True(Next().IsEffectivelyVisible, Labels());
                        var scroll = Controls<ScrollViewer>().Single(v => v.Content is StackPanel p && p.Children.OfType<StackPanel>().Any());
                        Assert.True(scroll.Extent.Height <= scroll.Viewport.Height + 1,
                            $"{step}: {scroll.Extent}/{scroll.Viewport}, dialog {dialog.Bounds}, screen {dialog.Screens.Primary?.WorkingArea}, requested {dialog.Height}.");
                        if (output == null) continue;
                        Directory.CreateDirectory(output);
                        using var frame = dialog.CaptureRenderedFrame() ?? throw new IOException("Capture absente.");
                        frame.Save(Path.Combine(output, $"{name}-{step}.png"), PngBitmapEncoderOptions.Default);
                    }
                }
                void Click(Button b)
                {
                    Assert.True(b.IsEffectivelyEnabled, Labels());
                    b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                await Ready();
                Click(Controls<Button>().Single(b => b.Name == "Ams2Slot55"));
                await Capture("1-Choisir");
                Click(Controls<Button>().Single(b =>
                    Avalonia.Automation.AutomationProperties.GetName(b)?.StartsWith("Ajouter les livrées du jeu") == true));
                await Ready();
                Assert.Empty(dialog.OwnedWindows);
                Assert.Contains(Controls<Button>(), b => Equals(b.Content, "Coller la capture"));
                Click(Controls<Button>().Single(b => b.Name == "Ams2GuideBack"));
                await Ready();
                Assert.True(Next().IsEffectivelyEnabled);

                Click(Next());
                await Ready();
                Assert.Contains("Gabarit et texture vérifiés", Labels());
                Assert.Contains("Slot 55", Labels());
                Assert.Equal(initial, File.ReadAllText(xml));
                await Capture("2-Installer");
                if (Ams2SlotCatalog.IsGameRunning())
                {
                    // The running-game guard must stay active even for a fake Steam tree.
                    Assert.False(Next().IsEffectivelyEnabled);
                    dialog.Close(false);
                    var paint = window.CaptureLiveryPaint(document, project, null, car.BodyWidth, car.BodyHeight);
                    var dds = profile.Encode(project, paint, null)["body.dds"];
                    var transfer = Ams2Overrides.Prepare(directory, 55, dds, null, car, observation);
                    var backup = LiveryDelivery.Install(directory, transfer.Files, transfer.Expected);
                    LiveryGuideJournal.SaveAms2Install(id, project, new(Ams2InstallStep.View, root, Slot: 55, Observation: observation,
                        Artwork: LiveryGuideJournal.Key(document, true), Backup: backup, Build: build));
                    dialog = Open();
                }
                else Click(Next());
                await Ready();
                if (Controls<Button>().Any(b => b.Name == "Ams2Slot55"))
                {
                    // A previously installed texture reopens the full list and still verifies the DDS.
                    Click(Next());
                    await Ready();
                }
                Assert.Contains("Fichiers installés", Labels());
                Assert.Contains("slot 55", Labels());
                await Capture("3-Visualiser");
                if (output != null)
                    File.WriteAllText(Path.Combine(output, "Texture-projet-test.sha256"),
                        LiveryDelivery.Fingerprint(Path.Combine(directory, "odl-body-55.dds")));
                dialog.Width = dialog.MinWidth;
                dialog.Height = dialog.MinHeight;
                await Task.Delay(100, timeout.Token);
                dialog.UpdateLayout();
                Assert.True(Next().TranslatePoint(new Avalonia.Point(Next().Bounds.Width, 0), dialog)!.Value.X <= dialog.Bounds.Width);
                Assert.True(Next().Bounds.Width > 100);
                Click(Controls<Button>().Single(b => b.Name == "Ams2GuideBack"));
                await Ready();
                Assert.True(Controls<Button>().Any(b => b.Name == "Ams2Slot55"), Labels());
                var valid = LiveryGuideJournal.ReadAms2Install(id, project);
                dialog.Close(false);
                LiveryGuideJournal.SaveAms2Install(id, project, valid with { Backup = Path.Combine(directory, "ODL-Sauvegarde-absente") });
                dialog = Open();
                await Ready();
                Assert.DoesNotContain("Fichiers installés", Labels());
                Click(Next());
                await Ready();
                Assert.Contains("Fichiers installés", Labels());
                Assert.DoesNotContain(Controls<Button>(), b =>
                    Avalonia.Automation.AutomationProperties.GetName(b) == "Restaurer la livrée précédente");
                dialog.Close(false);
                LiveryGuideJournal.SaveAms2Install(id, project, valid);
                var shape = new RectangleShape(new Core.Point(document.PageBounds.CenterX, document.PageBounds.CenterY),
                    document.WidthMm * .5, document.HeightMm * .5);
                shape.VisualStyle.FillEnabled = true;
                shape.VisualStyle.FillColor = VectorColor.Parse("#6C31D9");
                document.ActiveLayer.AddShape(shape);
                var receipt = LiveryGuideJournal.ReadAms2Install(id, project);
                // Even a log claiming the current artwork must not hide a different DDS.
                LiveryGuideJournal.SaveAms2Install(id, project, receipt with { Artwork = LiveryGuideJournal.Key(document, true) });
                dialog = Open();
                await Ready();
                Assert.True(Equals(Next().Content, "Mettre à jour ma livrée"), Labels());
                await Capture("2-Mise-a-jour");
                // A stale association cannot launch an installation on another vehicle.
                var validate = typeof(MainWindow).GetMethod("ValidateAms2InstallTarget", BindingFlags.Static | BindingFlags.NonPublic)!;
                Assert.IsType<IOException>(Assert.Throws<TargetInvocationException>(() =>
                    validate.Invoke(null, [root, build, car, project with { Vehicle = Ams2Vehicle.McLaren.Id }, 55])).InnerException);
                Assert.IsType<IOException>(Assert.Throws<TargetInvocationException>(() =>
                    validate.Invoke(null, [root, build, car, project, 54])).InnerException);
                dialog.Close(false);
                LiveryDelivery.RestoreAny(directory, receipt.Backup!, Ams2Overrides.RestorationSets(55, car));
                Assert.Equal(initial, File.ReadAllText(xml));
                dialog = Open();
                await Ready();
                Assert.DoesNotContain("Fichiers installés", Labels());
                dialog.Close(false);
                return true;
            }, timeout.Token);
        }
        finally
        {
            CandidatePaths.UseDataDirectory(previous);
            work.Delete(true);
        }
    }
}
