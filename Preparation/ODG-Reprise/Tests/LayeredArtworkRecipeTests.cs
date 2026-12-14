// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.ViewModels;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class LayeredArtworkRecipeTests
{
    [Fact]
    public void GimpFixturesRetainMaskedAlphaOrderOffsetsAndEditablePaths()
    {
        var folder = Environment.GetEnvironmentVariable("ODL_LAYERED_FIXTURES");
        if (folder == null) return;
        foreach (var name in new[] { "blend-mask.xcf", "blend-mask-210-compatible.xcf", "blend-mask-path.xcf" })
        {
            var source = Path.Combine(folder, name);
            var artwork = LayeredArtwork.Read(source);
            Assert.Equal((137, 109, 4), (artwork.Width, artwork.Height, artwork.Entries));
            var group = Assert.Single(artwork.Layers, layer => layer.Name == "Groupe");
            Assert.Equal(new[] { "Multiplier", "Écran" }, group.Children!.Select(layer => layer.Name));
            var multiply = group.Children![0];
            var screen = group.Children[1];
            Assert.Equal((-3, 11), (multiply.Left, multiply.Top));
            Assert.Equal((19, 11), (screen.Left, screen.Top));
            Assert.Equal(.67, screen.Opacity, precision: 3);
            Assert.Contains(multiply.Blend, new[] { "3", "30" });
            Assert.Contains(screen.Blend, new[] { "4", "31" });
            Assert.Equal(0, multiply.Pixels!.Rgba[3]);
            Assert.Equal(255, screen.Pixels!.Rgba[3]);
            var document = artwork.ToDocument(source);
            document.ActiveLayer.Name = "Édition de recette";
            using var archive = new MemoryStream();
            OdlArchive.Write(archive, OdlGraphMapper.Capture(document));
            var reopened = OdlArchive.Read(archive).Document;
            Assert.Equal("Édition de recette", reopened.ActiveLayer.Name);
            if (name == "blend-mask-path.xcf")
            {
                var vectors = Assert.Single(reopened.Layers, l => l.Name == "Tracés importés");
                Assert.False(vectors.IsVisible);
                var shape = Assert.IsType<PathShape>(Assert.Single(vectors.Shapes));
                var segment = Assert.IsType<PathCubicBezierSegment>(Assert.Single(shape.Segments));
                Assert.Equal(31 * 25.4 / 96, segment.Control1.X, precision: 8);
                Assert.Equal(61 * 25.4 / 96, segment.Control2.X, precision: 8);
            }
        }
    }

    [Fact]
    public async Task WindowsNativeRoundTripAndWorkshop()
    {
        var folder = Environment.GetEnvironmentVariable("ODL_LAYERED_RECIPE");
        var inputs = Environment.GetEnvironmentVariable("ODL_LAYERED_INPUT");
        if (folder == null || inputs == null || !OperatingSystem.IsWindows()) return;
        Directory.CreateDirectory(folder);
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                CandidatePaths.UseDataDirectory(Path.Combine(folder, "app-state"));
                AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont()
                    .AfterSetup(_ => Dispatcher.UIThread.Post(async () =>
                    {
                        var lifetime = (IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!;
                        try
                        {
                            var window = Assert.IsType<MainWindow>(lifetime.MainWindow);
                            Assert.NotEqual(IntPtr.Zero, window.TryGetPlatformHandle()!.Handle);
                            var model = (MainWindowViewModel)Field(window, "_viewModel")!;
                            var document = Assert.IsType<Document>(model.Document);
                            var savedPath = "";
                            window.OdlPathPickerForTests = (_, _) => Task.FromResult<string?>(savedPath);
                            window.OdlMessageForTests = (title, message) => throw new Exception(title + " " + message);
                            var selectedExtension = Environment.GetEnvironmentVariable("ODL_LAYERED_EXTENSION");
                            foreach (var extension in new[] { "psd", "xcf" }.Where(extension => selectedExtension == null || extension == selectedExtension))
                            {
                                var source = Path.Combine(inputs, "Template_GTE_PorscheRSR." + extension);
                                var original = Hash(source);
                                savedPath = Path.Combine(folder, $"Porsche-{extension}.odl");
                                var opening = (Task)Invoke(window, "OpenProjectAsync", null, source)!;
                                var mode = await Until(() => window.OwnedWindows.OfType<Window>().SingleOrDefault());
                                Capture(mode, folder, $"{extension}-choix");
                                Click(await Until(() => FindButton(mode, "Document graphique libre")));
                                var report = await Until(() =>
                                {
                                    if (opening.IsCompleted) opening.GetAwaiter().GetResult();
                                    return window.OwnedWindows.OfType<Window>().SingleOrDefault(w => w.Title!.StartsWith("Rapport"));
                                });
                                Capture(report, folder, $"{extension}-import");
                                Click(await Until(() => FindButton(report, "Continuer dans l’éditeur")));
                                await opening;
                                Assert.NotNull(document.LayeredSource);
                                Assert.Null(document.Livery);
                                Assert.True(document.IsModified);
                                Assert.Contains(document.Layers, l => l.Name == "Wireframe");
                                Assert.Contains(document.Layers, l => l.Name == "Region");
                                Assert.Contains(document.Layers, l => l.Name == "Class Stickers");
                                Assert.Contains(document.Layers, l => l.Name.StartsWith("Number Plates"));
                                Assert.Contains(document.Layers, l => l.Name == "Plastic");
                                Capture(window, folder, $"{extension}-creation");
                                var composition = RasterExportScene.Capture(document, RasterExportScope.Document, [], null,
                                    shape => (Control?)InvokeCreateShape(window, shape));
                                File.WriteAllBytes(Path.Combine(folder, $"{extension}-odl.png"), composition.EncodeTexture(4096, 4096));
                                Click(await Until(() => FindButton(window, "Template UV")));
                                Capture(window, folder, $"{extension}-template-uv");
                                Click(await Until(() => FindButton(window, "Création")));
                                document.ActiveLayer.Name = "Décoration recette";
                                var added = new CircleShape(new OpenDarkLivery.Candidate.Core.Point(12, 12), 4);
                                document.ActiveLayer.AddShape(added);
                                Assert.True(await (Task<bool>)Invoke(window, "SaveDocumentAsync", false)!);
                                var savedTab = window;
                                await (Task)Invoke(window, "OpenOdlProjectAsync", savedPath)!;
                                window = WorkshopRecipe.Active(window);
                                document = WorkshopRecipe.DocumentOf(window);
                                Assert.NotSame(window, savedTab);
                                Assert.False(WorkshopRecipe.DocumentOf(savedTab).IsModified);
                                savedTab.Close();
                                Assert.Equal("Décoration recette", document.ActiveLayer.Name);
                                Assert.Equal(added.Id, Assert.Single(document.ActiveLayer.Shapes).Id);
                                Capture(window, folder, $"{extension}-calques");
                                Assert.Equal(original, Hash(source));

                                Invoke(window, "OnApplyDesignToVehicle", null, new RoutedEventArgs());
                                await SelectVehicle(window, source);
                                Click(await Until(() => FindButton(window, extension == "xcf" ? "Associer le XCF au projet" : "Associer le PSD au projet")));
                                Click(await Until(() => FindButton(window, "Continuer")));
                                if (extension == "xcf")
                                {
                                    var confirmation = await Until(() => window.GetLogicalDescendants().OfType<CheckBox>()
                                        .FirstOrDefault(box => box.Content is TextBlock text && text.Text!.StartsWith("J’ai vérifié les niveaux")));
                                    confirmation.IsChecked = true;
                                }
                                Click(await Until(() => FindButton(window, "Ouvrir l’atelier")));
                                await Until(() => document.Livery);
                                AssertLivery(document, hasArtwork: true);
                                savedPath = Path.Combine(folder, $"Porsche-{extension}-applique.odl");
                                Assert.True(await (Task<bool>)Invoke(window, "SaveDocumentAsync", true)!);
                                await (Task)Invoke(window, "OpenOdlProjectAsync", savedPath)!;
                                window = WorkshopRecipe.Active(window);
                                document = WorkshopRecipe.DocumentOf(window);
                                AssertLivery(document, hasArtwork: true);
                                var project = document.Livery!;
                                Assert.All(document.Layers.Where(l => l.Name is "Plastic" or "Carbon" or "Mask(Disable for export)"),
                                    l => Assert.False(ArtworkLayerRoles.IncludesPaintLayer(document, project, l, null)));
                                object?[] prepare = [document, project, LiveryGames.Get(project.Game), null, null, null];
                                Assert.Empty((System.Collections.Generic.List<string>)Invoke(window, "PrepareLiveryPaint", prepare)!);
                                var paint = Assert.IsType<byte[]>(prepare[4]);
                                var profile = LiveryGames.Get(project.Game);
                                var textures = profile.Encode(project, paint, (ImagePixels?)prepare[5]);
                                var paintPath = Path.Combine(folder, $"{extension}-customskin.tga");
                                File.WriteAllBytes(paintPath, textures["customskin.tga"]);
                                Assert.Equal(paint, LiveryTextures.ReadTga(paintPath).CopyRgba());
                                File.WriteAllBytes(Path.Combine(folder, $"{extension}-final.png"),
                                    LiveryTextures.EncodePng(project.Width, project.Height, paint));
                                Click(await Until(() => FindButton(window, "Texture finale")));
                                Capture(window, folder, $"{extension}-export-final");
                                Click(await Until(() => FindButton(window, "Création")));

                                var uv = (Task)Invoke(window, "OpenProjectAsync", null, source)!;
                                mode = await Until(() => window.OwnedWindows.OfType<Window>().SingleOrDefault());
                                Click(await Until(() => FindButton(mode, "Template UV pour une voiture")));
                                await uv;
                                window = WorkshopRecipe.Active(window);
                                document = WorkshopRecipe.DocumentOf(window);
                                await SelectVehicle(window, source);
                                Click(await Until(() => FindButton(window, "Importer et ouvrir l’atelier")));
                                await Until(() => document.Livery is { } livery && !document.Layers.Any(l => l.Name == "Wireframe")
                                    ? livery : null);
                                AssertLivery(document, hasArtwork: false);
                                Capture(window, folder, $"{extension}-uv");
                                savedPath = Path.Combine(folder, $"Porsche-{extension}-uv.odl");
                                Assert.True(await (Task<bool>)Invoke(window, "SaveDocumentAsync", false)!);
                                await (Task)Invoke(window, "OpenOdlProjectAsync", savedPath)!;
                                window = WorkshopRecipe.Active(window);
                                document = WorkshopRecipe.DocumentOf(window);
                                AssertLivery(document, hasArtwork: false);
                                Assert.Equal(original, Hash(source));
                            }
                        }
                        catch (Exception error)
                        {
                            if (lifetime.MainWindow is { } failed)
                                File.WriteAllLines(Path.Combine(folder, "diagnostic-ui.txt"),
                                    failed.GetLogicalDescendants().OfType<TextBlock>()
                                        .Where(label => label.IsEffectivelyVisible && !string.IsNullOrWhiteSpace(label.Text))
                                        .Select(label => label.Text!));
                            finished.TrySetException(error);
                        }
                        finally { lifetime.Shutdown(); }
                    }, DispatcherPriority.ApplicationIdle))
                    .StartWithClassicDesktopLifetime([], ShutdownMode.OnExplicitShutdown);
                finished.TrySetResult();
            }
            catch (Exception error) { finished.TrySetException(error); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await finished.Task.WaitAsync(TimeSpan.FromMinutes(5));
    }

    private static async Task SelectVehicle(MainWindow window, string source)
    {
        var draft = await Until(() => Field(window, "_workshopDraft"));
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        draft.GetType().GetProperty("Game", flags)!.SetValue(draft, LiveryGames.Get("lmu"));
        draft.GetType().GetProperty("Vehicle", flags)!.SetValue(draft, WorkshopCatalog.PorscheRsr);
        draft.GetType().GetProperty("Step", flags)!.SetValue(draft, 3);
        draft.GetType().GetProperty("PendingTemplate", flags)!.SetValue(draft, source);
        Invoke(window, "RenderWorkshopCreation");
    }

    private static void AssertLivery(Document document, bool hasArtwork)
    {
        var livery = Assert.IsType<LiveryProject>(document.Livery);
        Assert.Equal("porsche-911-rsr-19", livery.Vehicle);
        Assert.Equal("GTE", livery.VehicleClass);
        Assert.Equal((4096, 4096), (livery.Width, livery.Height));
        Assert.Null(livery.Model);
        Assert.NotNull(livery.RegionLayer);
        Assert.NotNull(livery.ProtectedLayer);
        Assert.Contains(document.Layers, l => l.IsLocked && l.Name.Contains("Wireframe"));
        Assert.Contains(document.Layers, l => l.IsLocked && l.Name.Contains("Number Plates"));
        Assert.Contains(document.Layers, l => l.IsLocked && l.Name.Contains("Class Stickers"));
        Assert.Contains(document.Layers, l => l.IsLocked && l.Name.Contains("Plastic"));
        Assert.Contains(document.Layers, l => l.IsLocked && l.Name.StartsWith("Region"));
        Assert.NotNull(document.LayeredSource);
        Assert.Equal(hasArtwork, document.Layers.Any(l => l.Name == "Wireframe"));
    }

    private static Button? FindButton(Window window, string content) => window.GetLogicalDescendants().OfType<Button>()
        .LastOrDefault(button => Equals(button.Content, content) && button.IsEffectivelyEnabled);
    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static object? Field(MainWindow window, string name) =>
        typeof(MainWindow).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window);
    private static object? Invoke(MainWindow window, string name, params object?[] args) =>
        typeof(MainWindow).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, args);
    private static object? InvokeCreateShape(MainWindow window, IShape shape) =>
        typeof(MainWindow).GetMethod("CreateShapeControl", BindingFlags.Instance | BindingFlags.NonPublic,
            null, [typeof(IShape), typeof(Func<ITextShape, ITextShape>)], null)!
            .Invoke(window, [shape, (Func<ITextShape, ITextShape>)(text => text)]);
    private static async Task<T> Until<T>(Func<T?> read) where T : class
    {
        for (var i = 0; i < 450; i++)
        {
            if (read() is { } value) return value;
            await Task.Delay(100);
        }
        throw new TimeoutException("Le contrôle ou l’état ODL attendu n’est pas apparu.");
    }
    private static string Hash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }
    private static void Capture(Window window, string folder, string name)
    {
        window.UpdateLayout();
        var scale = window.RenderScaling;
        using var image = new RenderTargetBitmap(new PixelSize((int)(window.ClientSize.Width * scale),
            (int)(window.ClientSize.Height * scale)), new Vector(scale * 96, scale * 96));
        image.Render(window);
        image.Save(Path.Combine(folder, name + ".png"), PngBitmapEncoderOptions.Default);
    }
}
