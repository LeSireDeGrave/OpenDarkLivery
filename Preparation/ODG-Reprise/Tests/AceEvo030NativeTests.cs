using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Services;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed partial class LiveryGuideNativeTests
{
    [Fact]
    public async Task Evo030WindowsGaragePreflightAndIsolatedUpdateRestore()
    {
        var output = Environment.GetEnvironmentVariable("ODL_030_NATIVE");
        var recipe = Environment.GetEnvironmentVariable("ODL_ACEVO_019");
        if (!OperatingSystem.IsWindows() || output == null || recipe == null) return;
        Directory.CreateDirectory(output);
        var run = Path.Combine(recipe, "run-20261126-182050");
        var projectFile = Path.Combine(output, "Porsche-Cup-030.odl");
        File.Copy(Path.Combine(run, "Porsche-Recette-27.odl"), projectFile);
        var root = Path.Combine(output, "ACE-isole");
        var sample = Assert.Single(Directory.GetFiles(Path.Combine(recipe, "Kunos-sample"), "*" + AceEvoGarage.SaveExtension));
        AceEvoTarget target;
        using (var input = File.OpenRead(projectFile))
            target = OdlArchive.Read(input).Document.Livery!.AceEvo!;
        var garage = Directory.CreateDirectory(Path.Combine(root, "ProfileData", target.Profile!, "OpenData", "SavedCars")).FullName;
        var copied = Path.Combine(garage, Path.GetFileName(sample));
        File.Copy(sample, copied);
        var before = Hash(copied);
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                CandidatePaths.UseDataDirectory(Path.Combine(output, "app-state"));
                Program.BuildAvaloniaApp().AfterSetup(_ => Dispatcher.UIThread.Post(async () =>
                {
                    var lifetime = (IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!;
                    try { await Run((MainWindow)lifetime.MainWindow!); }
                    catch (Exception failure) { done.TrySetException(failure); }
                    finally { lifetime.Shutdown(); }
                }, DispatcherPriority.ApplicationIdle)).StartWithClassicDesktopLifetime([], ShutdownMode.OnExplicitShutdown);
                done.TrySetResult();
            }
            catch (Exception error) { done.TrySetException(error); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await done.Task.WaitAsync(TimeSpan.FromMinutes(4));
        Assert.Equal(before, Hash(copied));

        async Task Run(MainWindow window)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            Assert.NotEqual(IntPtr.Zero, window.TryGetPlatformHandle()!.Handle);
            window.Width = 1440;
            window.Height = 1000;
            var savedTab = window;
            await (Task)Call("OpenOdlProjectAsync", projectFile)!;
            await Layout();
            var model = typeof(MainWindow).GetField("_viewModel", flags)!.GetValue(window)!;
            var document = (Document)model.GetType().GetProperty("Document", flags | BindingFlags.Public)!.GetValue(model)!;
            Assert.Equal(AceEvoGarage.PorscheModel, document.Livery!.AceEvo!.NativeModel);
            if (AceEvoGarage.Find(AceEvoGarage.DetectRoot(), document.Livery.AceEvo) == null)
            {
                await Press(window, Button(window, "Préflight"));
                var refused = await Owned("Préflight de la livrée");
                Assert.Contains("Associez une sauvegarde compatible dans Options du jeu", Labels(refused));
                Assert.True(Button(refused, "Exporter la texture seule…").IsEnabled);
                await Press(refused, Button(refused, "Installer dans le jeu…"));
                var assistant = await Owned("Installer ma livrée");
                await Press(assistant, Button(assistant, "Mode manuel"));
                refused = await Owned("Installer la livrée");
                Assert.False(Button(refused, "Installer dans le jeu…").IsEnabled);
                Capture(refused, "01-garde-garage-reel");
                refused.Close();
                await Layout();
            }
            Call("OnLiveryGameOptions", null, new Avalonia.Interactivity.RoutedEventArgs());
            var actual = await Owned("Options du jeu");
            Capture(actual, "02-options-garage-reel");
            actual.Close(false);
            await Layout();


            window.EvoGarageRootForTests = root;
            var linked = Assert.IsType<AceEvoGarage.SavedCar>(AceEvoGarage.Find(root, document.Livery.AceEvo));
            Assert.Equal(AceEvoGarage.Compatibility.VerifiedTemplateProfile, linked.Status);
            Call("OnLiveryGameOptions", null, new Avalonia.Interactivity.RoutedEventArgs());
            var options = await Owned("Options du jeu");
            Assert.Contains(linked.Id.ToString("D")[..8], options.GetVisualDescendants().OfType<ComboBox>().Single().SelectedItem!.ToString()!);
            Capture(options, "03-porsche-reference-isolee");
            await Press(options, Button(options, "Appliquer"));
            await Layout();

            var bounds = document.PageBounds;
            var art = new Layer("Décoration recette EVO 030");
            var rectangle = new RectangleShape(new(bounds.CenterX, bounds.CenterY), bounds.Width / 6, bounds.Height / 14);
            rectangle.VisualStyle.FillEnabled = true;
            rectangle.VisualStyle.FillColor = VectorColor.Parse("#EDC32A");
            rectangle.VisualStyle.Stroke.IsEnabled = false;
            art.AddShape(rectangle);
            document.AddLayer(art);
            document.NotifyModified();
            Assert.True(await (Task<bool>)Call("SaveDocumentAsync", false)!);
            await (Task)Call("OpenOdlProjectAsync", projectFile)!;
            window = WorkshopRecipe.Active(window);
            document = WorkshopRecipe.DocumentOf(window);
            Assert.NotSame(savedTab, window);
            Assert.False(WorkshopRecipe.DocumentOf(savedTab).IsModified);
            savedTab.Close();
            window.EvoGarageRootForTests = root;
            await Layout();
            using (var reopened = File.OpenRead(projectFile))
                Assert.Equal(4, OdlArchive.Read(reopened).SchemaVersion);
            Assert.Single(document.Layers.Single(item => item.Name == art.Name).Shapes);
            await Press(window, Button(window, "Texture finale"));
            Capture(window, "04-apercu-final");
            var preview = Assert.IsType<Bitmap>(typeof(MainWindow).GetField("_finalExportBitmap", flags)!.GetValue(window));
            using var png = new MemoryStream();
            preview.Save(png, PngBitmapEncoderOptions.Default);

            await Install("05-confirmation-premiere-installation");
            var actualTarget = AceEvoDelivery.Inspect(root, document.OdlId, document.Title, linked.Id);
            Assert.NotNull(actualTarget.Files);
            using (var manifest = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(Path.Combine(actualTarget.Destination, AceEvoTextures.Manifest))))
                Assert.Equal(linked.Id, manifest.RootElement.GetProperty("car_guid").GetGuid());
            Assert.True(LiveryTextures.ReadRenderedPng(png.ToArray()).Rgba.SequenceEqual(
                LiveryTextures.ReadPng(Path.Combine(actualTarget.Destination, AceEvoTextures.Color)).Rgba));

            await Press(window, Button(window, "Création"));
            document.Title = "Porsche Cup · recette renommée";
            var shape = (RectangleShape)document.Layers.Single(item => item.Name == art.Name).Shapes.Single();
            shape.VisualStyle.FillColor = VectorColor.Parse("#107ED8");
            document.NotifyModified();
            await Install("06-confirmation-mise-a-jour");
            var after = AceEvoDelivery.Inspect(root, document.OdlId, document.Title, linked.Id);
            Assert.Equal(actualTarget.Destination, after.Destination);
            Assert.NotEqual(actualTarget.Files![AceEvoTextures.Color], after.Files![AceEvoTextures.Color]);
            Assert.Single(Directory.GetDirectories(Path.Combine(root, "ExternalLiveries")));
            Assert.Single(AceEvoDelivery.BackupPaths(root, after));

            await Press(window, Button(window, "Préflight"));
            var preflight = await Owned("Préflight de la livrée");
            await Press(preflight, Button(preflight, "Restaurer une version…"));
            var versions = await Owned("Versions de la livrée AC EVO");
            Capture(versions, "07-choix-de-restauration");
            await Press(versions, Button(versions, "Choisir cette version"));
            var confirm = await Owned("Restaurer la livrée AC EVO");
            await Press(confirm, Button(confirm, "Sauvegarder et restaurer"));
            var restored = await Owned("Livrée restaurée");
            Capture(restored, "08-restauration");
            restored.Close();
            var final = AceEvoDelivery.Inspect(root, document.OdlId, document.Title, linked.Id);
            Assert.Equal(actualTarget.Files!.OrderBy(pair => pair.Key), final.Files!.OrderBy(pair => pair.Key));

            await Layout();
            Assert.True(await (Task<bool>)Call("SaveDocumentAsync", false)!);
            var previousId = document.OdlId;
            var template = Path.Combine(recipe, "Templates", "Porsche_992_GT3_Cup", "EXT_Skin.psd");
            Call("BeginWorkshopCreation", false, null, template);
            window = WorkshopRecipe.Active(window);
            document = WorkshopRecipe.DocumentOf(window);
            window.EvoGarageRootForTests = root;
            await Layout();
            var evo = Assert.Single(window.GetVisualDescendants().OfType<ToggleButton>(),
                button => AutomationProperties.GetName(button) == "Assetto Corsa EVO" && button.IsEffectivelyVisible);
            await Press(window, evo);
            var garagePicker = Assert.Single(window.GetVisualDescendants().OfType<ComboBox>(),
                control => control.Items.OfType<AceEvoGarage.SavedCar>().Any() && control.IsEffectivelyVisible);
            garagePicker.SelectedItem = garagePicker.Items.OfType<AceEvoGarage.SavedCar>().Single();
            await Press(window, Button(window, "Ouvrir les ressources de cette voiture"));
            var import = await Until(() => window.GetVisualDescendants().OfType<Button>().FirstOrDefault(
                button => Equals(button.Content, "Importer et ouvrir l’atelier") && button.IsEffectivelyEnabled));
            Capture(window, "09-gabarit-kunos");
            await Press(window, import);
            var created = await Until(() => document.OdlId != previousId ? document.Livery : null);
            Assert.Equal(linked.Id, created.AceEvo!.CarGuid);
            Assert.Null(created.Model);
            Assert.NotNull(document.LayeredSource);
            window.OdlPathPickerForTests = (_, _) => Task.FromResult<string?>(Path.Combine(output, "Porsche-Cup-Kunos-UV.odl"));
            Assert.True(await (Task<bool>)Call("SaveDocumentAsync", true)!);
            Capture(window, "10-atelier-uv-sans-obj");

            async Task Install(string capture)
            {
                await Press(window, Button(window, "Préflight"));
                var preflight = await Owned("Préflight de la livrée");
                Assert.Contains("Prêt à exporter", Labels(preflight));
                Assert.True(Button(preflight, "Exporter un ZIP…").IsEnabled);
                await Press(preflight, Button(preflight, "Installer dans le jeu…"));
                var guided = await Owned("Installer ma livrée");
                await Press(guided, Button(guided, "Mode manuel"));
                var manual = await Owned("Installer la livrée");
                Assert.Contains(root, Labels(manual));
                await Press(manual, Button(manual, "Installer dans le jeu…"));
                var confirmation = await Owned("Confirmer l’installation active");
                Assert.Contains(root, Labels(confirmation));
                Capture(confirmation, capture);
                await Press(confirmation, Button(confirmation, "Autoriser et installer"));
                var success = await Owned("Livrée installée");
                success.Close();
                await Layout();
                if (typeof(MainWindow).GetField("_liveryGuide", flags)!.GetValue(window) is Window guide) guide.Close();
            }

            async Task<Window> Owned(string title)
            {
                for (var attempt = 0; attempt < 150; attempt++)
                {
                    if (window.OwnedWindows.FirstOrDefault(child => child.Title == title && child.IsVisible) is { } child) return child;
                    var error = window.OwnedWindows.FirstOrDefault(child => child.Title == "Livrée non transférée" && child.IsVisible);
                    if (error != null) throw new IOException(Labels(error));
                    await Task.Delay(200);
                }
                throw new IOException("Fenêtre absente : " + title);
            }
            static async Task<T> Until<T>(Func<T?> result) where T : class
            {
                for (var attempt = 0; attempt < 200; attempt++)
                {
                    if (result() is { } value) return value;
                    await Task.Delay(150);
                }
                throw new IOException("Contrôle ou état de création absent.");
            }
            object? Call(string method, params object?[] args) => typeof(MainWindow).GetMethod(method, flags)!.Invoke(window, args);
        }

        void Capture(Window window, string name)
        {
            window.UpdateLayout();
            var scale = window.RenderScaling;
            using var frame = new RenderTargetBitmap(new((int)Math.Ceiling(window.ClientSize.Width * scale),
                (int)Math.Ceiling(window.ClientSize.Height * scale)), new Vector(scale * 96, scale * 96));
            frame.Render(window);
            frame.Save(Path.Combine(output, name + ".png"), PngBitmapEncoderOptions.Default);
        }
        static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
    }
}
